using GetTrainMate.Api.Models;

namespace GetTrainMate.Api.Services.PartnerOutreach;

public sealed class AutomatedMarketDiscoveryService
{
    readonly IPartnerOutreachService _outreach;
    readonly OverpassFitnessDiscoveryProvider _overpass;
    readonly PublicBusinessContactVerifier _contactVerifier;
    readonly ILogger<AutomatedMarketDiscoveryService> _log;

    public AutomatedMarketDiscoveryService(
        IPartnerOutreachService outreach,
        OverpassFitnessDiscoveryProvider overpass,
        PublicBusinessContactVerifier contactVerifier,
        ILogger<AutomatedMarketDiscoveryService> log)
    {
        _outreach = outreach;
        _overpass = overpass;
        _contactVerifier = contactVerifier;
        _log = log;
    }

    public Task<DiscoveryRunReport> RunAsync(
        bool prepareDrafts = true,
        int maxPerMarket = 35,
        bool seedsOnly = false,
        string? onlyCampaignId = null,
        string? onlyPartnerCode = null,
        CancellationToken ct = default)
        => RunInternalAsync(
            prepareDrafts,
            maxPerMarket,
            seedsOnly,
            onlyCampaignId,
            onlyPartnerCode,
            maxProspects: null,
            maxResearchAttempts: null,
            maxDrafts: null,
            startMarketIndex: 0,
            maxMarketsPerRun: int.MaxValue,
            ct);

    /// <summary>
    /// Lambda-safe limited discovery: stops when prospect/research/draft caps are hit.
    /// Each prospect is persisted as found via CreateProspectAsync.
    /// When <paramref name="maxResearchAttempts"/> is 0, orgs are saved as CONTACT_NEEDED
    /// without site probing so inventory can replenish quickly.
    /// </summary>
    public Task<DiscoveryRunReport> RunLimitedAsync(
        int maxProspects,
        int maxResearchAttempts,
        int maxDrafts,
        string? onlyCampaignId = null,
        bool seedsOnly = false,
        bool prepareDrafts = true,
        int startMarketIndex = 0,
        int maxMarketsPerRun = 4,
        CancellationToken ct = default)
        => RunInternalAsync(
            prepareDrafts,
            maxPerMarket: Math.Max(maxProspects, 8),
            seedsOnly,
            onlyCampaignId,
            onlyPartnerCode: null,
            maxProspects,
            maxResearchAttempts,
            maxDrafts,
            startMarketIndex,
            maxMarketsPerRun <= 0 ? 4 : maxMarketsPerRun,
            ct);

    async Task<DiscoveryRunReport> RunInternalAsync(
        bool prepareDrafts,
        int maxPerMarket,
        bool seedsOnly,
        string? onlyCampaignId,
        string? onlyPartnerCode,
        int? maxProspects,
        int? maxResearchAttempts,
        int? maxDrafts,
        int startMarketIndex,
        int maxMarketsPerRun,
        CancellationToken ct)
    {
        var report = new DiscoveryRunReport { StartedAtUtc = DateTime.UtcNow, SeedsOnly = seedsOnly };
        var campaigns = await _outreach.ListCampaignsAsync();
        var existing = await _outreach.ListProspectsAsync(null);
        var evidence = await BuildEvidenceAsync(campaigns, existing);
        report.MarketsEvaluated = MarketCampaignCatalog.Candidates.Count;

        var targets = ExpandDiscoverableMarkets(
            MarketRanker.SelectDiscoveryTargets(
                MarketCampaignCatalog.Candidates,
                campaigns,
                evidence,
                MarketCampaignCatalog.MaxActiveMarkets).ToList());

        if (!string.IsNullOrWhiteSpace(onlyCampaignId))
        {
            targets = targets
                .Where(t => string.Equals(t.CampaignId, onlyCampaignId.Trim(), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t.Market, onlyCampaignId.Trim(), StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        report.MarketsActivated = targets.Count;
        report.StartMarketIndex = startMarketIndex;
        if (targets.Count == 0)
        {
            report.CompletedAtUtc = DateTime.UtcNow;
            report.StoppedReason = "no_markets";
            report.MarketsExhausted = true;
            return report;
        }

        // Rotate so each scheduled/manual run continues from the last checkpoint.
        var rotated = RotateTargets(targets, startMarketIndex);
        var contactPathLimit = seedsOnly ? 2 : (int?)null;
        var deferContactResearch = maxResearchAttempts is 0;
        var researchAttempts = 0;
        var prospectsCreated = 0;
        var draftsCreated = 0;
        var hitLimit = false;
        var marketsVisited = 0;

        for (var ti = 0; ti < rotated.Count; ti++)
        {
            if (hitLimit) break;
            if (maxMarketsPerRun < int.MaxValue && marketsVisited >= maxMarketsPerRun)
            {
                report.StoppedReason = "max_markets_per_run";
                break;
            }
            ct.ThrowIfCancellationRequested();
            var seed = rotated[ti];
            marketsVisited++;
            var absoluteIndex = (startMarketIndex + ti) % targets.Count;
            report.NextMarketIndex = (absoluteIndex + 1) % targets.Count;

            var marketReport = new DiscoveryMarketReport
            {
                CampaignId = seed.CampaignId,
                Country = seed.Country,
                Market = seed.Market,
                DisplayName = seed.DisplayName,
            };

            var orgs = new List<DiscoveredOrganization>();
            if (seed.Country == "us" && seed.Market == "atlanta")
            {
                foreach (var s in MarketCampaignCatalog.AtlantaTrainOrgWebsites)
                {
                    orgs.Add(new DiscoveredOrganization
                    {
                        OrganizationName = s.OrganizationName,
                        OrganizationType = s.OrganizationType,
                        Website = s.Website,
                        Country = seed.Country,
                        Market = seed.Market,
                        CampaignId = seed.CampaignId,
                        DisplayName = seed.DisplayName,
                        Timezone = seed.Timezone,
                        PrimaryLanguage = "en",
                        DiscoverySource = "seed_catalog",
                        PartnerCode = s.PartnerCode,
                    });
                }
            }

            var overpass = seedsOnly
                ? Array.Empty<DiscoveredOrganization>()
                : await _overpass.DiscoverAsync(seed, maxPerMarket, ct);
            orgs.AddRange(overpass);
            if (!string.IsNullOrWhiteSpace(onlyPartnerCode))
            {
                orgs = orgs
                    .Where(o => string.Equals(o.PartnerCode, onlyPartnerCode.Trim(), StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }
            marketReport.OrganizationsDiscovered = orgs.Count;

            foreach (var org in orgs)
            {
                if (maxProspects.HasValue && prospectsCreated >= maxProspects.Value)
                {
                    hitLimit = true;
                    report.StoppedReason = "max_prospects";
                    break;
                }
                if (!deferContactResearch
                    && maxResearchAttempts.HasValue
                    && maxResearchAttempts.Value > 0
                    && researchAttempts >= maxResearchAttempts.Value)
                {
                    hitLimit = true;
                    report.StoppedReason = "max_research_attempts";
                    break;
                }

                ct.ThrowIfCancellationRequested();
                if (existing.Any(p => PartnerOutreachDedupe.MatchesDiscoveredOrg(p, org, seed.CampaignId)))
                {
                    marketReport.SkippedDuplicate++;
                    report.DuplicatesSkipped++;
                    continue;
                }

                var partnerCode = org.PartnerCode ?? GeneratePartnerCode(seed, org);
                var landing = "https://gettrainmate.com" + MarketCampaignCatalog.PartnerPath(seed.Country, seed.Market, partnerCode);
                var lang = org.PrimaryLanguage;
                if (!MarketCampaignCatalog.IsApprovedOutreachLanguage(lang))
                    lang = seed.Languages?.FirstOrDefault(l => MarketCampaignCatalog.IsApprovedOutreachLanguage(l)) ?? "en";

                VerifiedPublicContact? verified = null;
                if (!deferContactResearch)
                {
                    researchAttempts++;
                    report.ResearchAttempts = researchAttempts;
                    if (Uri.TryCreate(org.Website, UriKind.Absolute, out var siteUri))
                        verified = await _contactVerifier.TryVerifyAsync(siteUri, ct, contactPathLimit);
                }

                // Contact accuracy: only attach an email that belongs to this prospect's own site
                // (or is a mailto published on it). Anything else is parked for review.
                ContactAssociation? mismatch = null;
                if (verified != null)
                {
                    var association = ContactDiscoveryRules.AssessEmailAssociation(
                        verified.Email, org.Website, null, verified.SourceUrl, verified.SourceType);
                    if (!association.Matches) mismatch = association;
                }

                var hasEmail = verified != null && mismatch == null;
                var scored = ScoreProspect(org, hasEmail);

                var modes = PartnerAudience.RelevantModesFor(org.OrganizationType, org.OrganizationName);
                var prospect = new PartnerProspect
                {
                    OrganizationName = org.OrganizationName,
                    OrganizationType = org.OrganizationType,
                    ProspectCategory = org.OrganizationType,
                    ProspectType = "organization",
                    Website = org.Website,
                    Country = seed.Country,
                    Region = seed.Country == "us" ? seed.Market : seed.Country,
                    City = seed.DisplayName,
                    Metro = seed.DisplayName,
                    Timezone = seed.Timezone,
                    PrimaryLanguage = org.PrimaryLanguage,
                    CampaignLanguage = lang,
                    Mode = PartnerAudience.PrimaryModeFor(modes),
                    RelevantModes = modes.ToList(),
                    CampaignId = seed.CampaignId,
                    Activity = ActivityForType(org.OrganizationType),
                    PartnerCode = partnerCode,
                    LandingUrl = landing,
                    DiscoverySource = org.DiscoverySource,
                    DiscoverySourceUrl = org.Website,
                    // Official domain is the prospect's own website host, never an email domain.
                    OfficialDomain = ContactDiscoveryRules.ResolveOfficialDomain(org.Website),
                    EmailSource = "public_listing",
                    FirstDiscoveredAt = DateTime.UtcNow,
                    LastEvaluatedAt = DateTime.UtcNow,
                    DiscoveryCount = 1,
                    AcquisitionScore = scored.AcquisitionScore,
                    AudienceFitScore = scored.AudienceFitScore,
                    MarketRelevanceScore = scored.MarketRelevanceScore,
                    CommunityFitScore = scored.CommunityFitScore,
                    ContactQualityScore = scored.ContactQualityScore,
                    HistoricalCategoryScore = scored.HistoricalCategoryScore,
                    ScoreExplanation = scored.ScoreExplanation,
                    FitScore = scored.AcquisitionScore,
                    CrmLifecycle = PartnerCrmLifecycle.New,
                    ContactState = PartnerCrmLifecycle.ContactUnknown,
                };

                if (verified != null && mismatch != null)
                {
                    // Conflicting evidence: keep the candidate for admin review only. No email attached,
                    // no qualification, no draft; OfficialDomain stays the website host.
                    var now = DateTime.UtcNow;
                    var conflict = mismatch.Conflict ?? mismatch.Method;
                    prospect.Email = "";
                    prospect.SourceUrl = org.Website;
                    prospect.PendingReviewEmail = verified.Email.Trim().ToLowerInvariant();
                    prospect.PendingReviewSourceUrl = verified.SourceUrl;
                    prospect.PendingReviewConfidence = ContactDiscoveryRules.ConfidenceMedium;
                    prospect.ContactConfidence = ContactDiscoveryRules.ConfidenceMedium;
                    prospect.ContactDiscoveryStatus = ContactDiscoveryRules.DiscoveryReviewRequired;
                    prospect.EmailVerificationStatus = "pending_review";
                    prospect.EmailValidationStatus = "REVIEW_REQUIRED";
                    prospect.EmailDiscoveryMethod = verified.SourceType ?? "website_page";
                    prospect.LastContactResearchAt = now;
                    prospect.LastContactResearchSummary =
                        $"{now:yyyy-MM-dd} Contact candidate {prospect.PendingReviewEmail} found at {verified.SourceUrl} "
                        + $"but not attached. Conflicting evidence: {conflict}";
                    prospect.Status = "discovered";
                    prospect.CrmLifecycle = PartnerCrmLifecycle.New;
                    prospect.ContactState = PartnerCrmLifecycle.ContactNeeded;
                    prospect.ContactabilityState = PartnerCrmLifecycle.ManualReview;
                    prospect.ContactabilityScore = 0;
                    prospect.ResearchAttempts = 1;
                    prospect.LastResearchAt = now;
                    prospect.NextResearchAt = null;
                    PartnerCrmLifecycle.AppendTimelineEvent(
                        prospect,
                        "contact_review_required",
                        $"Contact candidate needs review: {prospect.PendingReviewEmail}",
                        now,
                        new
                        {
                            pendingReviewEmail = prospect.PendingReviewEmail,
                            sourceUrl = verified.SourceUrl,
                            website = org.Website,
                            emailDomain = mismatch.EmailDomain,
                            siteHost = mismatch.SiteHost,
                            conflict,
                        });
                    _log.LogInformation(
                        "Contact mismatch for {Org}: {Conflict}", org.OrganizationName, conflict);
                    marketReport.ContactsUnavailable++;
                    report.ContactsUnavailable++;
                }
                else if (verified != null)
                {
                    prospect.Email = verified.Email;
                    prospect.EmailNormalized = verified.Email.Trim().ToLowerInvariant();
                    prospect.EmailSource = "public_listing";
                    prospect.EmailSourceUrl = verified.SourceUrl;
                    prospect.EmailDiscoveryMethod = verified.SourceType ?? "website_page";
                    prospect.EmailValidationStatus = "verified_public";
                    prospect.EmailDiscoveredAt = DateTime.UtcNow;
                    prospect.SourceUrl = verified.SourceUrl;
                    prospect.ContactSourceUrl = verified.SourceUrl;
                    prospect.ContactSourceType = verified.SourceType ?? "website_page";
                    if (!string.IsNullOrWhiteSpace(verified.ContactName))
                        prospect.ContactName = verified.ContactName;
                    prospect.SourceVerifiedOn = verified.VerifiedOnUtc.ToString("yyyy-MM-dd");
                    prospect.EmailVerifiedOn = verified.VerifiedOnUtc.ToString("yyyy-MM-dd");
                    prospect.EmailVerificationStatus = "verified_public";
                    prospect.ContactConfidence = ContactDiscoveryRules.ConfidenceHigh;
                    prospect.ContactDiscoveryStatus = ContactDiscoveryRules.DiscoveryEmailFound;
                    prospect.Status = "prospect";
                    prospect.CrmLifecycle = PartnerCrmLifecycle.Qualified;
                    prospect.ContactState = PartnerCrmLifecycle.ContactFound;
                    prospect.ContactabilityState = PartnerCrmLifecycle.ContactFound;
                    prospect.ContactabilityScore = scored.ContactQualityScore;
                    prospect.QualificationScore = scored.AcquisitionScore;
                    prospect.QualificationReasons = scored.ScoreExplanation;
                    if (PartnerAudience.IsQualified(
                            scored.AcquisitionScore,
                            PartnerOutreachRules.DefaultMinAcquisitionScore,
                            org.OrganizationType))
                        prospect.QualifiedAt = DateTime.UtcNow;
                    prospect.ResearchAttempts = 1;
                    prospect.LastResearchAt = DateTime.UtcNow;
                    marketReport.VerifiedPublicContacts++;
                    report.VerifiedPublicContacts++;
                }
                else
                {
                    // Never freeze inventory on first miss — leave CONTACT_NEEDED for progressive research.
                    prospect.Email = "";
                    prospect.SourceUrl = org.Website;
                    prospect.EmailVerificationStatus = "no_verified_public_email";
                    prospect.EmailValidationStatus = "NO_PUBLIC_EMAIL_FOUND";
                    prospect.EmailDiscoveryMethod = deferContactResearch ? "deferred" : "website_probe";
                    prospect.ContactDiscoveryStatus = ContactDiscoveryRules.DiscoveryContactNeeded;
                    prospect.Status = "no_verified_public_email";
                    prospect.CrmLifecycle = PartnerCrmLifecycle.New;
                    prospect.ContactState = PartnerCrmLifecycle.ContactNeeded;
                    prospect.ContactabilityState = PartnerCrmLifecycle.ContactNeeded;
                    prospect.ContactabilityScore = 0;
                    prospect.ResearchAttempts = deferContactResearch ? 0 : 1;
                    prospect.LastResearchAt = deferContactResearch ? null : DateTime.UtcNow;
                    prospect.NextResearchAt = deferContactResearch
                        ? DateTime.UtcNow
                        : ContactDiscoveryRules.NextResearchAtFor(
                            ContactDiscoveryRules.DiscoveryContactNeeded, 1, DateTime.UtcNow);
                    marketReport.ContactsUnavailable++;
                    report.ContactsUnavailable++;
                }

                prospect.ProspectKind = PartnerCrmLifecycle.NormalizeProspectKind(org.OrganizationType);

                try
                {
                    var saved = await _outreach.CreateProspectAsync(prospect, "automated_discovery");
                    existing.Add(saved);
                    prospectsCreated++;
                    marketReport.ProspectsCreated++;
                    report.OrganizationsDiscovered++;
                    report.InviteCodesGenerated++;

                    var canDraft = prepareDrafts
                        && saved.Status == "prospect"
                        && ContactDiscoveryRules.HasUsableEmail(saved)
                        && (!maxDrafts.HasValue || draftsCreated < maxDrafts.Value);

                    if (canDraft)
                    {
                        if (!MarketCampaignCatalog.IsApprovedOutreachLanguage(saved.CampaignLanguage))
                        {
                            await _outreach.UpdateProspectAsync(saved.ProspectId, new PartnerProspect
                            {
                                Status = "qualified_language_unavailable",
                                Notes = "Qualified prospect — language template unavailable",
                                CrmLifecycle = PartnerCrmLifecycle.Qualified,
                            });
                            marketReport.LanguageTemplateUnavailable++;
                            report.LanguageTemplateUnavailable++;
                        }
                        else
                        {
                            try
                            {
                                // PARTNER-001 is the authoritative send campaign.
                                await _outreach.CreateDraftAndQueuePreviewAsync(
                                    saved.ProspectId, PartnerOutreachService.Partner001Id);
                                draftsCreated++;
                                marketReport.DraftsGenerated++;
                                report.DraftsGenerated++;
                                report.ApprovalReadyRecipients++;
                            }
                            catch (Exception ex)
                            {
                                _log.LogDebug(ex, "Draft not queued for {Org}", org.OrganizationName);
                            }
                        }
                    }

                    if (saved.Status is "prospect" or "draft")
                    {
                        marketReport.QualifiedOrganizations++;
                        report.QualifiedOrganizations++;
                    }
                }
                catch (Exception ex)
                {
                    _log.LogWarning(ex, "Prospect create failed for {Org}", org.OrganizationName);
                    marketReport.Errors++;
                }
            }

            report.Markets.Add(marketReport);
        }

        report.CompletedAtUtc = DateTime.UtcNow;
        report.HitLimit = hitLimit;
        report.MarketsVisited = marketsVisited;
        if (!hitLimit && marketsVisited >= targets.Count && maxMarketsPerRun >= targets.Count)
            report.MarketsExhausted = true;
        if (string.IsNullOrWhiteSpace(report.StoppedReason) && report.MarketsExhausted)
            report.StoppedReason = "markets_exhausted";
        return report;
    }

    /// <summary>
    /// Drop multi/no-bounds seeds; ensure every MarketBounds metro is discoverable.
    /// </summary>
    public static List<MarketCampaignSeed> ExpandDiscoverableMarkets(IReadOnlyList<MarketCampaignSeed> ranked)
    {
        var result = new List<MarketCampaignSeed>();
        var seenMarket = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var seed in ranked)
        {
            if (string.Equals(seed.Market, "multi", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!MarketBounds.TryGet(seed.Market, out _))
                continue;
            if (!seenMarket.Add(seed.Market))
                continue;
            result.Add(seed);
        }

        foreach (var market in MarketBounds.ByMarket.Keys)
        {
            if (!seenMarket.Add(market)) continue;
            var fromCatalog = MarketCampaignCatalog.Candidates.FirstOrDefault(c =>
                string.Equals(c.Market, market, StringComparison.OrdinalIgnoreCase));
            if (fromCatalog != null)
            {
                result.Add(fromCatalog);
                continue;
            }

            var country = MarketBounds.CountryFor(market);
            result.Add(new MarketCampaignSeed(
                $"geo_{country}_{market}",
                country,
                market,
                TitleCaseMarket(market),
                "UTC",
                new[] { "en" },
                "candidate",
                "CROSS_MODE"));
        }

        return result;
    }

    static List<MarketCampaignSeed> RotateTargets(IReadOnlyList<MarketCampaignSeed> targets, int startIndex)
    {
        if (targets.Count == 0) return new List<MarketCampaignSeed>();
        var idx = ((startIndex % targets.Count) + targets.Count) % targets.Count;
        var rotated = new List<MarketCampaignSeed>(targets.Count);
        for (var i = 0; i < targets.Count; i++)
            rotated.Add(targets[(idx + i) % targets.Count]);
        return rotated;
    }

    static string TitleCaseMarket(string market)
    {
        var parts = market.Split('-', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts.Select(p =>
            p.Length == 0 ? p : char.ToUpperInvariant(p[0]) + p[1..]));
    }

    static async Task<List<MarketRanker.MarketEvidenceRow>> BuildEvidenceAsync(
        List<PartnerCampaign> campaigns,
        List<PartnerProspect> prospects)
    {
        var rows = new List<MarketRanker.MarketEvidenceRow>();
        foreach (var seed in MarketCampaignCatalog.Candidates)
        {
            var qualified = prospects.Count(p =>
                string.Equals(p.CampaignId, seed.CampaignId, StringComparison.OrdinalIgnoreCase)
                && p.Status is "prospect" or "draft" or "approved");
            rows.Add(new MarketRanker.MarketEvidenceRow
            {
                CampaignId = seed.CampaignId,
                Country = seed.Country,
                Market = seed.Market,
                DisplayName = seed.DisplayName,
                QualifiedOrganizations = qualified,
                LanguageSupported = seed.Languages.Any(MarketCampaignCatalog.IsApprovedOutreachLanguage),
                FounderAdvantage = seed.Market == "atlanta",
            });
        }
        await Task.CompletedTask;
        return rows;
    }

    static string GeneratePartnerCode(MarketCampaignSeed seed, DiscoveredOrganization org)
    {
        var slug = MarketCampaignCatalog.Slug(org.OrganizationName);
        if (slug.Length > 32) slug = slug[..32].Trim('-');
        return $"{seed.Country}-{seed.Market}-{slug}".Trim('-');
    }

    /// <summary>Max AcquisitionScore for org types outside the auto-qualify allowlist (below the 40 threshold).</summary>
    public const int NonQualifyingScoreCap = 25;

    /// <summary>
    /// Customer-acquisition likelihood 0–100 from audience + market + community + historical only.
    /// Contact quality is scored separately (ContactQualityScore / ContactabilityScore) and never
    /// mixed into AcquisitionScore. Only allowlisted sports/fitness types can reach the qualify
    /// threshold; community/creator/influencer/event_venue/unknown are capped below it.
    /// </summary>
    public static AcquisitionScoreResult ScoreProspect(DiscoveredOrganization org, bool hasEmail)
    {
        var type = (org.OrganizationType ?? "").Trim().ToLowerInvariant();
        var name = (org.OrganizationName ?? "").ToLowerInvariant();
        var source = (org.DiscoverySource ?? "").Trim().ToLowerInvariant();

        // Audience fit (0–30)
        var audience = type switch
        {
            "pickleball" => 30,
            "run_club" => 28,
            "cycling" => 26,
            "crossfit_hyrox" or "rec_sports" or "soccer" or "volleyball" or "tennis" or "swimming" => 24,
            "personal_trainer" => 22,
            "creator" or "influencer" or "community" => 27,
            "gym" => 16,
            _ => 14
        };
        if (name.Contains("pickleball") || name.Contains("pickle")) audience = Math.Max(audience, 30);
        // No name boosts for club/crew/community/collective/social — those words match
        // nightclubs, venues and non-sports orgs. Only the org type decides audience fit.
        if (name.Contains("planet fitness") || name.Contains("la fitness") || name.Contains("24 hour"))
            audience = Math.Min(audience, 12);

        // Market relevance (0–25)
        var market = 12;
        if (source == "seed_catalog") market = 25;
        else if (source.Contains("overpass") || source.Contains("osm")) market = 15;
        if (string.Equals(org.Market, "atlanta", StringComparison.OrdinalIgnoreCase)) market = Math.Min(25, market + 3);

        // Community fit (0–25)
        var community = type switch
        {
            "run_club" or "pickleball" or "cycling" or "rec_sports" => 25,
            "creator" or "influencer" or "community" => 24,
            "crossfit_hyrox" or "soccer" or "volleyball" or "tennis" or "swimming" => 22,
            "personal_trainer" => 16,
            "gym" => 12,
            _ => 13
        };
        // Historical category (0–20)
        var historical = type switch
        {
            "pickleball" => 20,
            "run_club" => 18,
            "cycling" or "rec_sports" => 15,
            "crossfit_hyrox" => 14,
            "creator" or "community" => 16,
            "personal_trainer" => 11,
            "gym" => 7,
            _ => 6
        };

        // Contactability is separate — never folded into AcquisitionScore
        var contact = hasEmail ? 90 : 0;
        if (hasEmail && source == "seed_catalog") contact = 95;

        var acquisition = Math.Clamp(audience + market + community + historical, 0, 100);

        // Commercial qualification: only allowlisted sports/fitness types can reach the auto-qualify
        // threshold. community / creator / influencer / event_venue / unknown stay below it even
        // with a verified email (contact quality never feeds this score).
        var autoQualifies = PartnerAudience.IsAutoQualifyingType(type);
        var capNote = "";
        if (!autoQualifies && acquisition > NonQualifyingScoreCap)
        {
            capNote = $" [capped from {acquisition}: type '{(type.Length == 0 ? "unknown" : type)}' is not auto-qualifying]";
            acquisition = NonQualifyingScoreCap;
        }

        var explanation =
            $"audience={audience}/30 ({type}), market={market}/25 ({source}), " +
            $"community={community}/25, category={historical}/20 → acquisition={acquisition}/100{capNote}; " +
            $"contactability={contact}/100 (email={hasEmail})";

        return new AcquisitionScoreResult
        {
            AcquisitionScore = acquisition,
            AudienceFitScore = audience,
            MarketRelevanceScore = market,
            CommunityFitScore = community,
            ContactQualityScore = contact,
            HistoricalCategoryScore = historical,
            ScoreExplanation = explanation,
        };
    }

    public static string NormalizeProspectKind(string? organizationType) =>
        PartnerCrmLifecycle.NormalizeProspectKind(organizationType);

    static string ActivityForType(string orgType) => orgType switch
    {
        "run_club" => "running",
        "pickleball" => "pickleball",
        "cycling" => "cycling",
        "crossfit_hyrox" => "training",
        "personal_trainer" => "training",
        "soccer" or "volleyball" or "tennis" or "swimming" or "rec_sports" => "sports",
        _ => "training",
    };
}

public sealed class DiscoveryRunReport
{
    public DateTime StartedAtUtc { get; set; }
    public DateTime CompletedAtUtc { get; set; }
    public int MarketsEvaluated { get; set; }
    public int MarketsActivated { get; set; }
    public int MarketsVisited { get; set; }
    public int StartMarketIndex { get; set; }
    public int NextMarketIndex { get; set; }
    public bool MarketsExhausted { get; set; }
    public int OrganizationsDiscovered { get; set; }
    public int DuplicatesSkipped { get; set; }
    public int QualifiedOrganizations { get; set; }
    public int VerifiedPublicContacts { get; set; }
    public int ContactsUnavailable { get; set; }
    public int InviteCodesGenerated { get; set; }
    public int DraftsGenerated { get; set; }
    public int ApprovalReadyRecipients { get; set; }
    public int LanguageTemplateUnavailable { get; set; }
    public int ResearchAttempts { get; set; }
    public bool SeedsOnly { get; set; }
    public bool HitLimit { get; set; }
    public string? StoppedReason { get; set; }
    public List<DiscoveryMarketReport> Markets { get; set; } = new();
}

public sealed class DiscoveryMarketReport
{
    public string CampaignId { get; set; } = "";
    public string Country { get; set; } = "";
    public string Market { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public int OrganizationsDiscovered { get; set; }
    public int ProspectsCreated { get; set; }
    public int QualifiedOrganizations { get; set; }
    public int VerifiedPublicContacts { get; set; }
    public int ContactsUnavailable { get; set; }
    public int DraftsGenerated { get; set; }
    public int SkippedDuplicate { get; set; }
    public int LanguageTemplateUnavailable { get; set; }
    public int Errors { get; set; }
}
