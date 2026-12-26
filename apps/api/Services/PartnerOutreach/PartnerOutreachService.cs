using Amazon.DynamoDBv2.DataModel;
using GetTrainMate.Api.Models;
using Microsoft.Extensions.Configuration;

namespace GetTrainMate.Api.Services.PartnerOutreach;

public interface IPartnerOutreachService
{
    Task<PartnerProspect> CreateProspectAsync(PartnerProspect prospect, string actor);
    Task<List<PartnerProspect>> ListProspectsAsync(string? status);
    Task<PartnerProspect> UpdateProspectAsync(string id, PartnerProspect patch, string? actor = null);
    Task<PartnerQueueItem> CreateDraftAndQueuePreviewAsync(string prospectId, string campaignId);
    Task<PartnerApproval> ApproveAsync(string queueId, string approver, bool confirm);
    Task<PartnerQueueItem?> GetQueueAsync(string queueId);
    Task<List<PartnerQueueItem>> ListQueueAsync(string? status);
    Task<object> DispatchDueAsync(bool scheduledCursorAutomation);
    Task<object> SendCrmReplyAsync(string threadId, string bodyText, string actor, bool confirmSend);
    Task<object> IngestInboundAsync(string rawMime, string dedupeKey);
    Task ApplySesEventAsync(string internalMessageId, string eventType);
    Task UnsubscribeAsync(string recipientId);
    Task<object> MetricsAsync();
    Task<PartnerThread?> GetThreadAsync(string threadId);
    Task<List<PartnerMessage>> ListMessagesAsync(string threadId);
    Task<List<PartnerCampaign>> ListCampaignsAsync();
    Task<PartnerCampaign> SetCampaignStatusAsync(string campaignId, string status);
    Task<object> DiscoverAsync(string? country, string? market, string? language, string? mode);
    Task<object> DedupeAsync(bool dryRun = false);

    Task<object> AcquisitionDashboardAsync();
    Task<object> ListAcquisitionCustomersAsync();
    Task<object> GetProspectDetailAsync(string prospectId);
    Task<object> BulkApproveAsync(IEnumerable<string> queueIds, string actor, bool confirm);
    Task<object> RejectQueueAsync(string queueId, string actor, string? reason);
    Task<PartnerQueueItem> UpdateQueueDraftAsync(string queueId, string subject, string bodyText, string? bodyHtml, string actor);
    Task<object> GetOutreachSettingsAsync();
    Task<object> UpdateOutreachSettingsAsync(PartnerOutreachSettingsPatch patch);
    Task AttachWhyNotSentAsync(IEnumerable<PartnerProspect> prospects);
    Task<List<PartnerThread>> ListThreadsAsync();
    Task<object> ConvertToPartnerAsync(string prospectId, string actor);
    Task<object> MarkInterestedAsync(string prospectId, string actor);
    Task<object> ApproveAndSendAsync(string queueId, string actor, bool confirm, bool confirmOverride = false, bool confirmBounceHealth = false);
    Task<object> BulkApproveAndSendAsync(IEnumerable<string> queueIds, string actor, bool confirm, bool confirmOverride = false, bool confirmBounceHealth = false);
    Task<object> SendQueueItemByIdAsync(string queueId);
    Task<object> RescoreProspectAsync(string prospectId);
    Task<object> RescoreLowScoreProspectsAsync(int max = 50);
    /// <summary>
    /// Regenerates all unsent initial outreach drafts that still contain obsolete Max/partnership
    /// copy (or any unsent initial when forceAllUnsentInitial is true). Invalidates prior approval
    /// → status draft (NEEDS_APPROVAL). Does not modify sent history.
    /// </summary>
    Task<object> RegenerateObsoleteUnsentDraftsAsync(string actor, bool forceAllUnsentInitial = false);
    Task<object> ResearchContactAsync(string prospectId, string actor, bool force = false);
    Task<object> ResearchContactsBulkAsync(IEnumerable<string> prospectIds, string actor, int max = 20, bool force = false, DateTime? deadline = null);
    Task<object> ResearchContactNeededBatchAsync(int max, string actor, DateTime? deadline = null);
    /// <summary>
    /// Probes the prospect website for a public contact. High-confidence emails are saved,
    /// medium-confidence candidates are parked for admin review, contact forms are recorded.
    /// dryRun probes without persisting anything.
    /// </summary>
    Task<object> DiscoverContactAsync(string prospectId, string actor, bool force = true, bool dryRun = false);
    /// <summary>Sequential (timeout-safe) discovery over explicit ids or prospects missing a contact.</summary>
    Task<object> DiscoverContactsBatchAsync(DiscoverContactsBatchRequest req, string actor);
    /// <summary>Ordered prospect ids eligible for contact discovery (durable job queue).</summary>
    Task<List<string>> ListContactDiscoveryCandidateIdsAsync(
        IEnumerable<string>? prospectIds,
        bool filterMissingOnly,
        bool force,
        int? max);
    /// <summary>Single-prospect discovery step used by the durable contact job.</summary>
    Task<ContactDiscoveryResult> DiscoverContactForJobAsync(string prospectId, string actor, bool force = true);
    /// <summary>Operational counters for the Prospects acquisition control center.</summary>
    Task<object> GetPipelineCountersAsync();
    Task<object> RunAutomaticAcquisitionAsync(string actor, bool? dryRunOverride = null, int? budgetSeconds = null);
    Task<object> BootstrapProductionCampaignAsync();
    Task<string> WhyNotSentAsync(string prospectId);
    /// <summary>Promotes a medium-confidence pending candidate to the prospect email.</summary>
    Task<object> AcceptPendingContactAsync(string prospectId, string actor);
    /// <summary>Discards a pending candidate without touching the existing email.</summary>
    Task<object> RejectPendingContactAsync(string prospectId, string actor);
    /// <summary>
    /// Admin-entered contact. Does not send email. Does not auto-create drafts.
    /// </summary>
    Task<object> SetManualContactAsync(string prospectId, ManualContactRequest req, string actor);
    /// <summary>
    /// Idempotent backfill: mint PartnerCode/LandingUrl for prospects missing them.
    /// Optionally prepare first-contact drafts (status draft only — never sends).
    /// </summary>
    Task<object> EnsurePartnerLandingsAsync(
        IEnumerable<string>? prospectIds,
        bool prepareDrafts,
        bool dryRun,
        string actor);
    /// <summary>
    /// Strips leaked internal CRM note lines from unsent Ready drafts (draft/approved).
    /// Does not send. Does not modify Sent records. Preserves recipient/subject/partner URL.
    /// </summary>
    Task<object> StripLeakedInternalNotesFromUnsentDraftsAsync(string actor, bool dryRun = false);
    /// <summary>
    /// Increment attribution counters on a prospect matched by PartnerCode.
    /// eventType: signup | activated | paid
    /// Active user = Discover started (discover_started) after partner referral signup.
    /// isDirectCustomer: when true, paid revenue goes to DirectRevenueCents (org as customer);
    /// otherwise AttributedRevenueCents (referral path). Default false.
    /// </summary>
    Task<object> RecordPartnerAttributionAsync(string partnerOrRefCode, string eventType, long? revenueCents = null, bool isDirectCustomer = false);
}

public sealed partial class PartnerOutreachService : IPartnerOutreachService
{
    private readonly IDynamoDBContext _db;
    private readonly IEmailService _email;
    private readonly IConfiguration _cfg;
    private readonly ILogger<PartnerOutreachService> _log;
    private readonly IAuditLogService? _audit;
    private readonly PublicBusinessContactVerifier _contactVerifier;
    private readonly IServiceProvider _services;

    public PartnerOutreachService(
        IDynamoDBContext db,
        IEmailService email,
        IConfiguration cfg,
        ILogger<PartnerOutreachService> log,
        PublicBusinessContactVerifier contactVerifier,
        IServiceProvider services,
        IAuditLogService? audit = null)
    {
        _db = db;
        _email = email;
        _cfg = cfg;
        _log = log;
        _contactVerifier = contactVerifier;
        _services = services;
        _audit = audit;
    }

    bool SendEnabled => string.Equals(Env("PARTNER_OUTREACH_SEND_ENABLED"), "true", StringComparison.OrdinalIgnoreCase);
    string FromEmail => First(Env("PARTNER_FROM_EMAIL"), PartnerOutreachRules.PartnerFromEmail);
    string ReplyTo => First(Env("PARTNER_REPLY_TO_EMAIL"), PartnerOutreachRules.PartnerFromEmail);
    string Postal => Env("GETTRAINMATE_BUSINESS_POSTAL_ADDRESS");
    string Frontend => First(Env("FRONTEND_URL"), _cfg["Frontend:BaseUrl"], "https://gettrainmate.com").TrimEnd('/');
    string UnsubSecret => First(Env("PARTNER_UNSUBSCRIBE_SIGNING_SECRET"), Env("GETTRAINMATE_UNSUBSCRIBE_SECRET"));
    int EnvDailyLimit => int.TryParse(Env("PARTNER_DAILY_SEND_LIMIT"), out var n) && n > 0 ? n : 0;

    static string Env(string name) => Environment.GetEnvironmentVariable(name)?.Trim() ?? "";
    static string First(params string?[] xs)
    {
        foreach (var x in xs)
            if (!string.IsNullOrWhiteSpace(x)) return x.Trim();
        return "";
    }

    public async Task<PartnerProspect> CreateProspectAsync(PartnerProspect prospect, string actor)
    {
        prospect.Country = MarketCampaignCatalog.Slug(prospect.Country);
        prospect.City = (prospect.City ?? "").Trim();
        prospect.Metro = string.IsNullOrWhiteSpace(prospect.Metro) ? prospect.City : prospect.Metro.Trim();
        if (string.IsNullOrWhiteSpace(prospect.Country) || string.IsNullOrWhiteSpace(prospect.Metro))
            throw new InvalidOperationException("Country and city/metro are required. Non-Atlanta markets are valid.");
        prospect.Mode = string.IsNullOrWhiteSpace(prospect.Mode) ? "TRAIN" : prospect.Mode.Trim().ToUpperInvariant();
        prospect.CampaignLanguage = string.IsNullOrWhiteSpace(prospect.CampaignLanguage) ? "en" : prospect.CampaignLanguage.Trim().ToLowerInvariant();
        prospect.PrimaryLanguage = string.IsNullOrWhiteSpace(prospect.PrimaryLanguage) ? prospect.CampaignLanguage : prospect.PrimaryLanguage.Trim().ToLowerInvariant();
        prospect.CampaignId = string.IsNullOrWhiteSpace(prospect.CampaignId)
            ? MarketCampaignCatalog.CampaignId(prospect.Country, prospect.Metro, prospect.Mode)
            : prospect.CampaignId.Trim();
        if (string.IsNullOrWhiteSpace(prospect.ProspectType))
            prospect.ProspectType = "organization";

        var email = (prospect.Email ?? "").Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(email))
        {
            prospect.Email = "";
            if (string.Equals(prospect.EmailVerificationStatus, "no_verified_public_email", StringComparison.OrdinalIgnoreCase))
                prospect.Status = "no_verified_public_email";
            else if (string.IsNullOrWhiteSpace(prospect.Status) || prospect.Status == "prospect")
                prospect.Status = "discovered";
        }
        else
        {
            if (!email.Contains('@'))
                throw new InvalidOperationException("Public business email is required; never guess addresses.");
            var allowed = new[] { "public_listing", "owner_supplied", "prior_engagement" };
            if (!allowed.Contains(prospect.EmailSource))
                throw new InvalidOperationException("Email source must be public_listing, owner_supplied, or prior_engagement.");
            if (prospect.EmailSource == "public_listing" && string.IsNullOrWhiteSpace(prospect.SourceUrl))
                throw new InvalidOperationException("Source URL is required when the email comes from a public listing.");
            var suppress = await _db.LoadAsync<PartnerSuppression>(email);
            if (suppress != null && !string.IsNullOrWhiteSpace(suppress.Reason))
                throw new InvalidOperationException($"Email is suppressed ({suppress.Reason}) and cannot be used for a new prospect.");
            prospect.Email = email;
            prospect.Status = string.IsNullOrWhiteSpace(prospect.Status) || prospect.Status == "discovered"
                ? "prospect"
                : prospect.Status;
            if (string.IsNullOrWhiteSpace(prospect.EmailVerifiedOn))
                prospect.EmailVerifiedOn = DateTime.UtcNow.ToString("yyyy-MM-dd");
            prospect.EmailVerificationStatus ??= "verified_public";
            // OfficialDomain is the prospect's website host, never the email's domain.
            prospect.OfficialDomain = ContactDiscoveryRules.ResolveOfficialDomain(prospect.Website, prospect.OfficialDomain);
        }
        var existingProspects = await ListProspectsAsync(null);
        var duplicate = existingProspects.FirstOrDefault(p => PartnerOutreachDedupe.MatchesProspect(p, prospect));
        if (duplicate != null)
        {
            _log.LogDebug("Prospect dedupe: returning existing {Id} for {Org}", duplicate.ProspectId, prospect.OrganizationName);
            PartnerCrmLifecycle.NormalizeAcquisitionDimensions(duplicate);
            return duplicate;
        }

        // Same landing mint as discovery — required before Prepare draft can succeed.
        var reservedCodes = existingProspects
            .Select(x => x.PartnerCode)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!);
        MarketCampaignCatalog.EnsurePartnerLandingIdentity(prospect, reservedCodes);

        prospect.CreatedAt = DateTime.UtcNow;
        prospect.FirstDiscoveredAt ??= prospect.CreatedAt;
        if (prospect.DiscoveryCount <= 0) prospect.DiscoveryCount = 1;
        prospect.Owner = string.IsNullOrWhiteSpace(prospect.Owner) ? actor : prospect.Owner;
        if (string.IsNullOrWhiteSpace(prospect.ProspectKind))
            prospect.ProspectKind = PartnerCrmLifecycle.NormalizeProspectKind(prospect.OrganizationType);
        var hasEmailNow = !string.IsNullOrWhiteSpace(prospect.Email) && prospect.Email.Contains('@');
        if (string.IsNullOrWhiteSpace(prospect.ContactabilityState))
            prospect.ContactabilityState = hasEmailNow
                ? PartnerCrmLifecycle.ContactFound
                : PartnerCrmLifecycle.ContactNeeded;
        // Acquisition scoring does not require email
        if (prospect.AcquisitionScore <= 0 && !string.IsNullOrWhiteSpace(prospect.OrganizationType))
        {
            var scored = AutomatedMarketDiscoveryService.ScoreProspect(new DiscoveredOrganization
            {
                OrganizationName = prospect.OrganizationName,
                OrganizationType = prospect.OrganizationType,
                DiscoverySource = prospect.DiscoverySource ?? "",
                Market = prospect.Metro ?? prospect.City ?? "",
            }, hasEmailNow);
            prospect.AcquisitionScore = scored.AcquisitionScore;
            prospect.AudienceFitScore = scored.AudienceFitScore;
            prospect.MarketRelevanceScore = scored.MarketRelevanceScore;
            prospect.CommunityFitScore = scored.CommunityFitScore;
            prospect.ContactQualityScore = scored.ContactQualityScore;
            prospect.ContactabilityScore = scored.ContactQualityScore;
            prospect.HistoricalCategoryScore = scored.HistoricalCategoryScore;
            prospect.ScoreExplanation = scored.ScoreExplanation;
            prospect.FitScore = scored.AcquisitionScore;
        }
        else if (hasEmailNow && prospect.ContactabilityScore <= 0)
        {
            prospect.ContactabilityScore = Math.Max(prospect.ContactQualityScore, 90);
        }
        PartnerCrmLifecycle.NormalizeAcquisitionDimensions(prospect);
        PartnerCrmLifecycle.AppendTimelineEvent(prospect, "discovered", "Prospect discovered", prospect.CreatedAt,
            new { prospect.OrganizationName, prospect.EntityType });
        await _db.SaveAsync(prospect);
        return prospect;
    }

    public async Task<List<PartnerProspect>> ListProspectsAsync(string? status)
    {
        var all = await _db.ScanAsync<PartnerProspect>(new List<ScanCondition>()).GetRemainingAsync();
        if (!string.IsNullOrWhiteSpace(status))
            all = all.Where(p => string.Equals(p.Status, status, StringComparison.OrdinalIgnoreCase)).ToList();
        PartnerCrmLifecycle.ApplyToList(all);
        return all.OrderByDescending(p => p.CreatedAt).ToList();
    }

    static readonly string[] PatchableEmailVerificationStatuses =
    {
        "verified_public", "manual_unverified", "pending", "pending_review", "invalid", "no_verified_public_email",
    };

    static string? NormalizeUrlField(string? raw, string fieldName)
    {
        var value = (raw ?? "").Trim();
        if (value.Length == 0) return null;
        var candidate = value.Contains("://", StringComparison.Ordinal) ? value : "https://" + value;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(uri.Host))
            throw new InvalidOperationException($"{fieldName} is not a valid http(s) URL: {value}");
        return candidate;
    }

    public async Task<PartnerProspect> UpdateProspectAsync(string id, PartnerProspect patch, string? actor = null)
    {
        var existing = await _db.LoadAsync<PartnerProspect>(id) ?? throw new KeyNotFoundException("Prospect not found");
        var now = DateTime.UtcNow;
        actor = string.IsNullOrWhiteSpace(actor) ? "admin" : actor;

        // --- Identity / source fields (blank = unchanged, same as every other field here) ---
        if (!string.IsNullOrWhiteSpace(patch.Website))
        {
            existing.Website = NormalizeUrlField(patch.Website, "Website");
        }
        if (!string.IsNullOrWhiteSpace(patch.SourceUrl))
            existing.SourceUrl = NormalizeUrlField(patch.SourceUrl, "SourceUrl");
        var emailSourceUrlPatched = !string.IsNullOrWhiteSpace(patch.EmailSourceUrl);
        if (emailSourceUrlPatched)
            existing.EmailSourceUrl = NormalizeUrlField(patch.EmailSourceUrl, "EmailSourceUrl");
        if (!string.IsNullOrWhiteSpace(patch.Website) || !string.IsNullOrWhiteSpace(patch.OfficialDomain))
        {
            // OfficialDomain is the prospect's own website host. The website wins when present;
            // an email domain is never accepted implicitly (only an explicit OfficialDomain with no website).
            var officialPatch = ContactDiscoveryRules.NormalizeHost(patch.OfficialDomain);
            if (!string.IsNullOrWhiteSpace(patch.OfficialDomain) && officialPatch is null)
                throw new InvalidOperationException($"OfficialDomain is not a valid host: {patch.OfficialDomain}");
            existing.OfficialDomain = ContactDiscoveryRules.ResolveOfficialDomain(
                existing.Website, officialPatch ?? existing.OfficialDomain);
        }

        // --- Email correction: re-check association with the prospect's own site ---
        var newEmail = ManualContactRules.NormalizeEmail(patch.Email);
        var emailChanged = newEmail is not null
            && !string.Equals(newEmail, (existing.Email ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        var parkedForReview = false;
        if (newEmail is not null && !ManualContactRules.IsValidEmailSyntax(newEmail))
            throw new InvalidOperationException($"'{patch.Email!.Trim()}' is not a valid email address.");
        if (emailChanged)
        {
            var dup = (await ListProspectsAsync(null)).FirstOrDefault(x =>
                !string.Equals(x.ProspectId, id, StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(x.Email)
                && string.Equals(x.Email.Trim(), newEmail, StringComparison.OrdinalIgnoreCase));
            if (dup != null)
                throw new InvalidOperationException(
                    $"Email {newEmail} already belongs to prospect {dup.OrganizationName} ({dup.ProspectId}).");

            // A source URL supplied with the correction is an admin-attested mailto on that page.
            var sourceUrlForCheck = emailSourceUrlPatched ? existing.EmailSourceUrl : (existing.EmailSourceUrl ?? existing.SourceUrl);
            var association = ContactDiscoveryRules.AssessEmailAssociation(
                newEmail, existing.Website, existing.OfficialDomain, sourceUrlForCheck,
                emailSourceUrlPatched ? "admin_mailto" : null);
            if (association.Matches)
            {
                ManualContactRules.ApplyManualContact(
                    existing, newEmail!, null, null, null,
                    emailSourceUrlPatched ? existing.EmailSourceUrl : null, null, actor, now);
                existing.EmailNormalized = newEmail;
            }
            else
            {
                // Conflicting evidence: park for admin Accept/Reject — never attached, never sendable.
                var conflict = association.Conflict ?? association.Method;
                existing.PendingReviewEmail = newEmail;
                existing.PendingReviewSourceUrl = existing.EmailSourceUrl ?? existing.SourceUrl;
                existing.PendingReviewConfidence = ContactDiscoveryRules.ConfidenceMedium;
                existing.ContactDiscoveryStatus = ContactDiscoveryRules.DiscoveryReviewRequired;
                existing.EmailVerificationStatus = "pending_review";
                existing.EmailValidationStatus = "REVIEW_REQUIRED";
                existing.LastContactResearchAt = now;
                existing.LastContactResearchSummary =
                    $"{now:yyyy-MM-dd} Admin-entered email {newEmail} not attached. Conflicting evidence: {conflict}";
                PartnerCrmLifecycle.AppendTimelineEvent(existing, "contact_review_required",
                    $"Admin email correction needs review: {newEmail}", now,
                    new { pendingReviewEmail = newEmail, conflict, actor, website = existing.Website });
                parkedForReview = true;
            }
        }
        if (!string.IsNullOrWhiteSpace(patch.EmailVerificationStatus) && !parkedForReview)
        {
            var status = patch.EmailVerificationStatus.Trim().ToLowerInvariant();
            if (!PatchableEmailVerificationStatuses.Contains(status))
                throw new InvalidOperationException(
                    $"EmailVerificationStatus must be one of: {string.Join(", ", PatchableEmailVerificationStatuses)}.");
            existing.EmailVerificationStatus = status;
        }

        if (!string.IsNullOrWhiteSpace(patch.OrganizationName)) existing.OrganizationName = patch.OrganizationName;
        if (!string.IsNullOrWhiteSpace(patch.Notes)) existing.Notes = patch.Notes;
        if (!string.IsNullOrWhiteSpace(patch.Status)) existing.Status = patch.Status;
        if (!string.IsNullOrWhiteSpace(patch.PartnerCode)) existing.PartnerCode = patch.PartnerCode;
        if (!string.IsNullOrWhiteSpace(patch.LandingUrl)) existing.LandingUrl = patch.LandingUrl;
        if (!string.IsNullOrWhiteSpace(patch.CrmLifecycle)) existing.CrmLifecycle = patch.CrmLifecycle;
        if (!string.IsNullOrWhiteSpace(patch.ContactState)) existing.ContactState = patch.ContactState;
        if (!string.IsNullOrWhiteSpace(patch.EmailState)) existing.EmailState = patch.EmailState;
        if (!string.IsNullOrWhiteSpace(patch.Phone)) existing.Phone = patch.Phone;
        if (!string.IsNullOrWhiteSpace(patch.ContactRole)) existing.ContactRole = patch.ContactRole;
        if (!string.IsNullOrWhiteSpace(patch.FacebookUrl)) existing.FacebookUrl = patch.FacebookUrl;
        if (!string.IsNullOrWhiteSpace(patch.InstagramUrl)) existing.InstagramUrl = patch.InstagramUrl;
        if (!string.IsNullOrWhiteSpace(patch.LinkedInUrl)) existing.LinkedInUrl = patch.LinkedInUrl;
        PartnerCrmLifecycle.ApplyLegacyNormalization(existing);
        PartnerCrmLifecycle.NormalizeAcquisitionDimensions(existing);
        await _db.SaveAsync(existing);

        // A corrected, attached email must also fix any unsent initial draft addressed to the old one.
        if (emailChanged && !parkedForReview)
        {
            try
            {
                foreach (var q in (await ListQueueAsync(null)).Where(q =>
                             string.Equals(q.ProspectId, id, StringComparison.Ordinal)
                             && q.FollowUpNumber == 0
                             && q.Status is "draft" or "approved" or "queued"
                             && q.SentAt == null
                             && string.IsNullOrWhiteSpace(q.SesMessageId)))
                {
                    if (string.Equals(q.Recipient, newEmail, StringComparison.OrdinalIgnoreCase)) continue;
                    q.Recipient = newEmail!;
                    await _db.SaveAsync(q);
                }
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "Queue recipient sync after email correction skipped for {Id}", id);
            }
        }
        return existing;
    }

    public async Task<PartnerQueueItem> CreateDraftAndQueuePreviewAsync(string prospectId, string campaignId)
    {
        var p = await _db.LoadAsync<PartnerProspect>(prospectId) ?? throw new KeyNotFoundException("Prospect not found");
        if (string.IsNullOrWhiteSpace(p.Email) || !p.Email.Contains('@'))
            throw new InvalidOperationException("No verified public business email on an organization-controlled page. Status: no_verified_public_email. Never infer addresses.");
        if (!MarketCampaignCatalog.IsApprovedOutreachLanguage(p.CampaignLanguage))
            throw new InvalidOperationException("No approved human-reviewed template for this language. Prospect is prepared but email is not queued.");
        if (string.IsNullOrWhiteSpace(p.DiscoveryCampaignId))
        {
            p.DiscoveryCampaignId = string.IsNullOrWhiteSpace(p.CampaignId)
                ? MarketCampaignCatalog.CampaignId(p.Country, p.Metro, p.Mode)
                : p.CampaignId;
        }
        if (string.IsNullOrWhiteSpace(campaignId) || campaignId == "atlanta-default")
            campaignId = p.DiscoveryCampaignId ?? p.CampaignId ?? Partner001Id;
        var discoveryCampaignId = p.DiscoveryCampaignId ?? campaignId;
        var sendCampaignId = Partner001Id;
        var campaign = await _db.LoadAsync<PartnerCampaign>(sendCampaignId)
            ?? await _db.LoadAsync<PartnerCampaign>(campaignId);
        if (campaign == null)
        {
            campaign = new PartnerCampaign
            {
                CampaignId = campaignId,
                Name = string.IsNullOrWhiteSpace(p.Metro) ? campaignId : $"{p.Metro} partners",
                Status = "draft",
                Country = p.Country,
                Market = MarketCampaignCatalog.Slug(p.Metro),
                DisplayName = p.Metro,
                PrimaryMode = p.Mode,
                Timezone = p.Timezone ?? "",
                Languages = new List<string> { p.CampaignLanguage },
                FollowUpDays = new List<int> { 4, 9 },
                MaxFollowUps = 2,
            };
            await _db.SaveAsync(campaign);
        }
        // Mint missing landing identity (manual Add prospect historically skipped this).
        // Idempotent: never changes an existing PartnerCode / LandingUrl.
        if (string.IsNullOrWhiteSpace(p.LandingUrl) || string.IsNullOrWhiteSpace(p.PartnerCode))
        {
            var reserved = (await ListProspectsAsync(null))
                .Where(x => !string.Equals(x.ProspectId, p.ProspectId, StringComparison.Ordinal))
                .Select(x => x.PartnerCode)
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c!);
            if (MarketCampaignCatalog.EnsurePartnerLandingIdentity(p, reserved))
                await _db.SaveAsync(p);
        }
        if (string.IsNullOrWhiteSpace(p.LandingUrl) || string.IsNullOrWhiteSpace(p.PartnerCode))
            throw new InvalidOperationException("Partner landing URL and code are required.");

        var allQueueForDraft = await ListQueueAsync(null);
        var existingQueue = allQueueForDraft
            .Where(q => q.FollowUpNumber == 0
                && q.Status is "draft" or "approved" or "queued"
                && (string.Equals(q.ProspectId, p.ProspectId, StringComparison.Ordinal)
                    || string.Equals(q.Recipient, p.Email, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(q => PartnerOutreachDedupe.QueueRank(q.Status))
            .ThenByDescending(q => q.CreatedAt)
            .FirstOrDefault();
        if (existingQueue != null)
        {
            _log.LogDebug("Queue dedupe: returning existing {Id} for {Org}", existingQueue.QueueId, p.OrganizationName);
            if (p.Status != "draft" && existingQueue.Status is "draft" or "approved" or "queued")
            {
                p.Status = existingQueue.Status == "approved" ? "approved" : "draft";
                p.CrmLifecycle = PartnerCrmLifecycle.Qualified;
                p.EmailState = existingQueue.Status == "approved" ? "APPROVED" : "AUTO_ELIGIBLE";
                p.AcquisitionStatus = existingQueue.Status == "approved"
                    ? PartnerCrmLifecycle.AcqApproved
                    : "AUTO_ELIGIBLE";
                if (!string.IsNullOrWhiteSpace(p.PartnerCode))
                    p.DistributionStatus ??= PartnerCrmLifecycle.DistInviteCreated;
                PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
                await _db.SaveAsync(p);
            }
            return existingQueue;
        }

        // Never recreate a Ready draft for an email/org already contacted — Approvals SEND would only hit duplicate_*.
        // A sent follow-up is the same proof of contact as a sent initial: the pre-2026-11-19
        // dedupe deleted the sent FO0 rows, so matching FO0-only let contact discovery
        // recreate initial drafts for already-contacted prospects (2026-11-20 duplicates).
        var priorSent = allQueueForDraft.FirstOrDefault(q =>
            IsAlreadySentQueueItem(q)
            && (string.Equals(q.ProspectId, p.ProspectId, StringComparison.Ordinal)
                || string.Equals(q.Recipient, p.Email, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(p.OrganizationName)
                    && string.Equals(q.OrganizationName, p.OrganizationName, StringComparison.OrdinalIgnoreCase))));
        if (priorSent != null)
        {
            _log.LogInformation(
                "Queue dedupe: skip new draft for {Org} — prior contact {QueueId} ({Status})",
                p.OrganizationName, priorSent.QueueId, priorSent.Status);
            p.Status = "contacted";
            p.EmailState = "SENT";
            p.AcquisitionStatus = PartnerCrmLifecycle.AcqSent;
            p.CrmLifecycle = PartnerCrmLifecycle.Contacted;
            p.LastContactedAt ??= priorSent.SentAt ?? DateTime.UtcNow;
            PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
            await _db.SaveAsync(p);
            return priorSent;
        }

        // No sent queue row survives at all (all send history deleted): the prospect record
        // itself is the durable proof of contact. Never mint a new initial draft for them.
        // All three callers treat this as "draft skipped" (see their try/catch).
        if (ContactDiscoveryRules.AlreadyContacted(p))
        {
            _log.LogInformation(
                "Queue dedupe: skip new draft for {Org} — prospect record already contacted",
                p.OrganizationName);
            p.Status = "contacted";
            p.EmailState = "SENT";
            p.AcquisitionStatus = PartnerCrmLifecycle.AcqSent;
            p.CrmLifecycle = PartnerCrmLifecycle.Contacted;
            PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
            await _db.SaveAsync(p);
            throw new InvalidOperationException("Prospect already contacted — not creating a duplicate initial draft.");
        }

        var unsub = BuildUnsubUrl(p.ProspectId);
        var marketLabel = string.IsNullOrWhiteSpace(p.Metro) ? p.City : p.Metro;
        var landingWithUtm = PartnerEmailMime.AppendPartnerUtm(p.LandingUrl!, sendCampaignId, p.PartnerCode);
        var copy = PartnerEmailMime.RenderForProspect(p, landingWithUtm, unsub, Postal, marketLabel);
        var fp = PartnerOutreachRules.Fingerprint(p.Email, copy.Subject, copy.Text, landingWithUtm, sendCampaignId);
        var item = new PartnerQueueItem
        {
            ProspectId = p.ProspectId,
            CampaignId = sendCampaignId,
            DiscoveryCampaignId = discoveryCampaignId,
            Recipient = p.Email,
            OrganizationName = p.OrganizationName,
            Subject = copy.Subject,
            BodyText = copy.Text,
            BodyHtml = copy.Html,
            PartnerUrl = landingWithUtm,
            Fingerprint = fp,
            Status = "draft",
            TemplateVersion = PartnerOutreachRules.TemplateVersion,
            MessageVersion = 1,
            FollowUpNumber = 0,
        };
        await _db.SaveAsync(item);
        p.Status = "draft";
        p.CrmLifecycle = PartnerCrmLifecycle.Qualified;
        p.ContactState = PartnerCrmLifecycle.ContactFound;
        p.EmailState = "AUTO_ELIGIBLE";
        p.AcquisitionStatus = "AUTO_ELIGIBLE";
        if (!string.IsNullOrWhiteSpace(p.PartnerCode) || !string.IsNullOrWhiteSpace(p.LandingUrl))
            p.DistributionStatus = string.IsNullOrWhiteSpace(p.DistributionStatus) || p.DistributionStatus == PartnerCrmLifecycle.DistNone
                ? PartnerCrmLifecycle.DistInviteCreated
                : p.DistributionStatus;
        PartnerCrmLifecycle.AppendTimelineEvent(p, "draft_created", "Outreach draft created", DateTime.UtcNow,
            new { item.QueueId, item.Subject });
        PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
        await _db.SaveAsync(p);
        return item;
    }

    public async Task<PartnerApproval> ApproveAsync(string queueId, string approver, bool confirm)
    {
        if (!confirm) throw new InvalidOperationException("Explicit confirmation is required.");
        var item = await _db.LoadAsync<PartnerQueueItem>(queueId) ?? throw new KeyNotFoundException("Queue item not found");
        if (item.Status == "rejected")
            throw new InvalidOperationException("Cannot approve a rejected queue item.");
        if (IsAlreadySentQueueItem(item))
            throw new InvalidOperationException("Cannot re-approve an already-sent item.");
        // Approving authorizes the CURRENT draft body/subject/url (refresh fingerprint).
        // Do not reject on drift — Approve & Send is the human authorization of what's on screen.
        var current = PartnerOutreachRules.Fingerprint(item.Recipient, item.Subject, item.BodyText, item.PartnerUrl, item.CampaignId);
        var approval = new PartnerApproval
        {
            CampaignId = item.CampaignId,
            ProspectId = item.ProspectId,
            Recipient = item.Recipient,
            Subject = item.Subject,
            BodyText = item.BodyText,
            PartnerUrl = item.PartnerUrl,
            Fingerprint = current,
            TemplateVersion = PartnerOutreachRules.TemplateVersion,
            Approver = approver,
            ApprovedAt = DateTime.UtcNow
        };
        await _db.SaveAsync(approval);
        item.ApprovalId = approval.ApprovalId;
        item.Status = "approved";
        item.ApprovedBy = approver;
        item.ApprovedAt = DateTime.UtcNow;
        item.Fingerprint = current;
        await _db.SaveAsync(item);
        var p = await _db.LoadAsync<PartnerProspect>(item.ProspectId);
        if (p != null)
        {
            p.Status = "approved";
            p.CrmLifecycle = PartnerCrmLifecycle.Qualified;
            p.EmailState = "APPROVED";
            p.AcquisitionStatus = PartnerCrmLifecycle.AcqApproved;
            PartnerCrmLifecycle.AppendTimelineEvent(p, "approved", "Outreach approved", DateTime.UtcNow,
                new { approval.ApprovalId, queueId });
            PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
            await _db.SaveAsync(p);
        }
        await TryAuditAsync(approver, "partner_outreach.approve", "partner_queue", queueId, null, new { approval.ApprovalId });
        return approval;
    }

    public async Task<object> BulkApproveAsync(IEnumerable<string> queueIds, string actor, bool confirm)
    {
        if (!confirm) throw new InvalidOperationException("Explicit confirmation is required.");
        var approved = new List<string>();
        var errors = new List<object>();
        foreach (var id in queueIds.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal))
        {
            try
            {
                await ApproveAsync(id, actor, confirm: true);
                approved.Add(id);
            }
            catch (Exception ex)
            {
                errors.Add(new { queueId = id, error = ex.Message });
            }
        }
        return new { approved, errors, count = approved.Count };
    }

    public async Task<object> RejectQueueAsync(string queueId, string actor, string? reason)
    {
        var item = await _db.LoadAsync<PartnerQueueItem>(queueId) ?? throw new KeyNotFoundException("Queue item not found");
        if (item.Status is "sent" or "delivered" or "replied")
            throw new InvalidOperationException("Cannot reject an already-sent item.");
        item.Status = "rejected";
        item.RejectedAt = DateTime.UtcNow;
        item.RejectedBy = actor;
        item.RejectReason = reason ?? "";
        item.ApprovalId = "";
        await _db.SaveAsync(item);
        var p = await _db.LoadAsync<PartnerProspect>(item.ProspectId);
        if (p != null && item.FollowUpNumber == 0)
        {
            p.EmailState = "FAILED";
            await _db.SaveAsync(p);
        }
        await TryAuditAsync(actor, "partner_outreach.reject", "partner_queue", queueId, null, new { reason });
        return new { item.QueueId, item.Status, item.RejectReason };
    }

    public async Task<PartnerQueueItem> UpdateQueueDraftAsync(string queueId, string subject, string bodyText, string? bodyHtml, string actor)
    {
        var item = await _db.LoadAsync<PartnerQueueItem>(queueId) ?? throw new KeyNotFoundException("Queue item not found");
        if (item.Status is "sent" or "delivered" or "replied" or "queued")
            throw new InvalidOperationException("Cannot edit a sent or queued item.");
        var wasApproved = !string.IsNullOrWhiteSpace(item.ApprovalId) || item.Status == "approved";
        item.Subject = subject?.Trim() ?? "";
        item.BodyText = bodyText ?? "";
        if (bodyHtml != null) item.BodyHtml = bodyHtml;
        item.MessageVersion = Math.Max(1, item.MessageVersion) + 1;
        item.ApprovalId = "";
        item.ApprovedAt = null;
        item.ApprovedBy = null;
        item.Status = "draft";
        item.Fingerprint = PartnerOutreachRules.Fingerprint(item.Recipient, item.Subject, item.BodyText, item.PartnerUrl, item.CampaignId);
        await _db.SaveAsync(item);
        var p = await _db.LoadAsync<PartnerProspect>(item.ProspectId);
        if (p != null)
        {
            p.Status = "draft";
            p.CrmLifecycle = PartnerCrmLifecycle.Qualified;
            p.EmailState = "AWAITING_APPROVAL";
            await _db.SaveAsync(p);
        }
        if (wasApproved)
            await TryAuditAsync(actor, "partner_outreach.draft_invalidated", "partner_queue", queueId, null, new { item.MessageVersion });
        return item;
    }

    public async Task<object> ApproveAndSendAsync(string queueId, string actor, bool confirm, bool confirmOverride = false, bool confirmBounceHealth = false)
    {
        if (!confirm) throw new InvalidOperationException("Explicit confirmation is required.");

        var itemPre = await _db.LoadAsync<PartnerQueueItem>(queueId) ?? throw new KeyNotFoundException("Queue item not found");
        if (IsAlreadySentQueueItem(itemPre))
        {
            return new
            {
                approved = true,
                sent = true,
                alreadySent = true,
                status = itemPre.Status,
                sesMessageId = itemPre.SesMessageId,
                sentAt = itemPre.SentAt,
            };
        }

        var prospect = await _db.LoadAsync<PartnerProspect>(itemPre.ProspectId);
        if (prospect != null)
        {
            var scoreCheck = await EnsureAcquisitionScoreForSendAsync(prospect, itemPre.CampaignId, confirmOverride);
            if (scoreCheck != null) return scoreCheck;
        }

        await ApproveAsync(queueId, actor, confirm: true);

        var item = await _db.LoadAsync<PartnerQueueItem>(queueId) ?? throw new KeyNotFoundException("Queue item not found");
        if (IsAlreadySentQueueItem(item))
        {
            return new
            {
                approved = true,
                sent = true,
                alreadySent = true,
                status = item.Status,
                sesMessageId = item.SesMessageId,
                sentAt = item.SentAt,
            };
        }

        var settings = await LoadSettingsAsync();
        if (settings.PauseAllOutreach)
        {
            return new
            {
                approved = true,
                sent = false,
                status = "paused",
                error = "pause_all_outreach",
            };
        }

        var gate = await BuildGateAsync(item, settings, scheduled: false);
        gate.ManualOwnerSend = true;
        gate.ConfirmBounceHealth = confirmBounceHealth;
        var code = PartnerOutreachRules.EvaluateSendGate(gate);
        if (code == "bounce_health_confirm_required")
        {
            return new
            {
                approved = true,
                sent = false,
                needsBounceConfirm = true,
                error = code,
                bounceHealth = await BounceHealthPayloadAsync(settings),
            };
        }
        if (code == "daily_send_limit")
        {
            item.Status = "approved_for_next_send";
            item.LastError = null;
            await _db.SaveAsync(item);
            var p = await _db.LoadAsync<PartnerProspect>(item.ProspectId);
            if (p != null)
            {
                p.Status = "approved";
                p.EmailState = "APPROVED";
                p.AcquisitionStatus = PartnerCrmLifecycle.AcqQueued;
                PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
                await _db.SaveAsync(p);
            }
            return new
            {
                approved = true,
                sent = false,
                deferred = true,
                status = "approved_for_next_send",
                remainingCapacity = 0,
            };
        }

        if (code != null)
        {
            if (IsPermanentSendBlock(code))
                await RetireUnsendableDraftAsync(item, code, actor);
            return new
            {
                approved = true,
                sent = false,
                status = item.Status,
                error = code,
            };
        }

        await SendQueueItemAsync(item);
        settings.SentCount++;
        await _db.SaveAsync(settings);
        return new
        {
            approved = true,
            sent = true,
            sesMessageId = item.SesMessageId,
            sentAt = item.SentAt,
        };
    }

    static bool IsPermanentSendBlock(string? code) =>
        code is "duplicate_recipient" or "duplicate_organization" or "recent_contact" or "suppressed"
            or "prospect_ineligible";

    /// <summary>
    /// Remove permanently blocked FO0 drafts from Ready — Auto so Approvals SEND is not stuck on duplicates.
    /// </summary>
    async Task RetireUnsendableDraftAsync(PartnerQueueItem item, string code, string actor)
    {
        if (item.FollowUpNumber > 0) return;
        if (IsAlreadySentQueueItem(item)) return;
        item.Status = "rejected";
        item.LastError = code;
        item.RejectReason = code;
        item.RejectedAt = DateTime.UtcNow;
        item.RejectedBy = string.IsNullOrWhiteSpace(actor) ? "system" : actor;
        await _db.SaveAsync(item);
        var p = await _db.LoadAsync<PartnerProspect>(item.ProspectId);
        if (p == null) return;
        if (code is "duplicate_recipient" or "duplicate_organization" or "recent_contact")
        {
            p.Status = "contacted";
            p.EmailState = "SENT";
            p.AcquisitionStatus = PartnerCrmLifecycle.AcqSent;
            p.CrmLifecycle = PartnerCrmLifecycle.Contacted;
            p.LastContactedAt ??= DateTime.UtcNow;
        }
        else if (code == "suppressed")
        {
            p.Status = "opted_out";
            p.EmailState = "OPTED_OUT";
            p.AcquisitionStatus = "OPTED_OUT";
        }
        PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
        await _db.SaveAsync(p);
    }

    public async Task<object> BulkApproveAndSendAsync(IEnumerable<string> queueIds, string actor, bool confirm, bool confirmOverride = false, bool confirmBounceHealth = false)
    {
        if (!confirm) throw new InvalidOperationException("Explicit confirmation is required.");
        var ids = queueIds.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal).ToList();
        var settings = await LoadSettingsAsync();
        var allQueue = await ListQueueAsync(null);
        var todayEt = PartnerOutreachRules.EasternNowDate();
        var sentTodayBefore = allQueue.Count(x =>
            x.SentAt != null
            && PartnerOutreachRules.ToEasternDate(x.SentAt.Value) == todayEt);
        var dailyLimit = settings.DailyLimit > 0 ? settings.DailyLimit : PartnerOutreachRules.DefaultDailyLimit;
        var remaining = Math.Max(0, dailyLimit - sentTodayBefore);

        var ordered = new List<PartnerQueueItem>();
        foreach (var id in ids)
        {
            var item = await _db.LoadAsync<PartnerQueueItem>(id);
            if (item != null) ordered.Add(item);
        }
        ordered = ordered.OrderBy(x => x.CreatedAt).ToList();

        var sent = 0;
        var alreadySent = 0;
        var deferred = 0;
        var blocked = new List<object>();
        var selected = ordered.Count;
        // Stay under API Gateway ~29s so partial batches return a real JSON result.
        var deadline = DateTime.UtcNow.AddSeconds(18);
        var incomplete = false;

        foreach (var item in ordered)
        {
            if (DateTime.UtcNow >= deadline)
            {
                incomplete = true;
                break;
            }

            try
            {
                if (IsAlreadySentQueueItem(item))
                {
                    alreadySent++;
                    continue;
                }

                if (item.Status is "rejected" or "opted_out")
                {
                    blocked.Add(new { id = item.QueueId, error = $"invalid_status:{item.Status}" });
                    continue;
                }

                var prospect = await _db.LoadAsync<PartnerProspect>(item.ProspectId);
                if (prospect != null)
                {
                    var scoreCheck = await EnsureAcquisitionScoreForSendAsync(prospect, item.CampaignId, confirmOverride);
                    if (scoreCheck != null)
                    {
                        var err = scoreCheck.GetType().GetProperty("error")?.GetValue(scoreCheck)?.ToString()
                            ?? "needs_override";
                        blocked.Add(new { id = item.QueueId, error = err });
                        continue;
                    }
                }

                // Always re-authorize current content (fingerprint refresh) before send.
                await ApproveAsync(item.QueueId, actor, confirm: true);

                var fresh = await _db.LoadAsync<PartnerQueueItem>(item.QueueId)
                    ?? throw new KeyNotFoundException("Queue item not found");

                if (IsAlreadySentQueueItem(fresh))
                {
                    alreadySent++;
                    continue;
                }

                if (settings.PauseAllOutreach)
                {
                    blocked.Add(new { id = fresh.QueueId, error = "pause_all_outreach" });
                    continue;
                }

                if (remaining <= 0)
                {
                    fresh.Status = "approved_for_next_send";
                    await _db.SaveAsync(fresh);
                    var p = await _db.LoadAsync<PartnerProspect>(fresh.ProspectId);
                    if (p != null)
                    {
                        p.Status = "approved";
                        p.EmailState = "APPROVED";
                        p.AcquisitionStatus = PartnerCrmLifecycle.AcqQueued;
                        PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
                        await _db.SaveAsync(p);
                    }
                    deferred++;
                    continue;
                }

                var gate = await BuildGateAsync(fresh, settings, scheduled: false);
                gate.ManualOwnerSend = true;
                gate.ConfirmBounceHealth = confirmBounceHealth;
                // Treat capacity locally so batch doesn't double-count SentToday mid-loop incorrectly
                if (gate.SentToday + sent >= gate.DailyLimit)
                {
                    fresh.Status = "approved_for_next_send";
                    await _db.SaveAsync(fresh);
                    var p = await _db.LoadAsync<PartnerProspect>(fresh.ProspectId);
                    if (p != null)
                    {
                        p.Status = "approved";
                        p.EmailState = "APPROVED";
                        p.AcquisitionStatus = PartnerCrmLifecycle.AcqQueued;
                        PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
                        await _db.SaveAsync(p);
                    }
                    deferred++;
                    continue;
                }

                var code = PartnerOutreachRules.EvaluateSendGate(gate);
                if (code == "daily_send_limit")
                {
                    fresh.Status = "approved_for_next_send";
                    await _db.SaveAsync(fresh);
                    deferred++;
                    remaining = 0;
                    continue;
                }
                if (code != null)
                {
                    if (IsPermanentSendBlock(code))
                        await RetireUnsendableDraftAsync(fresh, code, actor);
                    blocked.Add(new { id = fresh.QueueId, error = code });
                    continue;
                }

                await SendQueueItemAsync(fresh, allQueue);
                settings.SentCount++;
                await _db.SaveAsync(settings);
                sent++;
                remaining = Math.Max(0, remaining - 1);
            }
            catch (Exception ex)
            {
                blocked.Add(new { id = item.QueueId, error = ex.Message });
            }
        }

        return new
        {
            selected,
            sent,
            alreadySent,
            deferred,
            blocked,
            incomplete,
            remainingCapacityAfter = remaining,
            dailyLimit,
            sentTodayBefore,
        };
    }

    public async Task<object> SendQueueItemByIdAsync(string queueId)
    {
        var item = await _db.LoadAsync<PartnerQueueItem>(queueId) ?? throw new KeyNotFoundException("Queue item not found");
        var settings = await LoadSettingsAsync();
        var gate = await BuildGateAsync(item, settings, scheduled: false);
        var code = PartnerOutreachRules.EvaluateSendGate(gate);
        if (code != null) throw new InvalidOperationException(code);
        await SendQueueItemAsync(item);
        settings.SentCount++;
        await _db.SaveAsync(settings);
        return new { item.QueueId, item.Status, item.SesMessageId, item.SentAt };
    }

    public async Task<object> DispatchDueAsync(bool scheduledCursorAutomation)
    {
        if (scheduledCursorAutomation)
            return new { sent = 0, error = "scheduled_automation_blocked" };

        var settings = await LoadSettingsAsync();
        if (settings.PauseAllOutreach)
            return new { sent = 0, error = "pause_all_outreach" };

        var tz = PartnerOutreachRules.EasternTimeZone();
        var now = DateTime.UtcNow;
        var ignoreWindow = settings.AutomaticSending && settings.SendQualifiedAutomatically;
        if (!ignoreWindow && !PartnerOutreachRules.IsDispatchWindow(now, tz))
            return new { sent = 0, error = "outside_dispatch_window" };

        var allQueue = await ListQueueAsync(null);
        // Initials: only owner-approved rows. Discovery drafts are never auto-selected.
        var due = allQueue
            .Where(x =>
                (x.FollowUpNumber == 0 && x.Status is "approved" or "approved_for_next_send")
                || (settings.FollowUpsEnabled
                    && x.Status == "scheduled"
                    && x.FollowUpNumber > 0
                    && x.AllowAutomatedFollowUp
                    && (x.ScheduledAt == null || x.ScheduledAt <= now)))
            .OrderBy(x => x.CreatedAt)
            .ToList();

        var sent = 0;
        var skippedUnsub = 0;
        var errors = new List<string>();
        var usedEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedOrgs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var limit = PartnerOutreachRules.ClampDailyLimit(
            settings.DailyLimit > 0 ? settings.DailyLimit : PartnerOutreachRules.DefaultDailyLimit);
        var todayEt = PartnerOutreachRules.EasternNowDate();
        var sentToday = allQueue.Count(x =>
            x.SentAt != null && PartnerOutreachRules.ToEasternDate(x.SentAt.Value) == todayEt);

        foreach (var selected in due)
        {
            if (sentToday + sent >= limit)
                break;
            var emailKey = selected.Recipient.Trim().ToLowerInvariant();
            var isFollowUp = selected.FollowUpNumber > 0 && selected.AllowAutomatedFollowUp;
            if (!isFollowUp && (usedEmails.Contains(emailKey) || usedOrgs.Contains(selected.OrganizationName.Trim())))
            {
                errors.Add($"{selected.QueueId}:duplicate_in_batch");
                continue;
            }

            // Re-load + claim immediately before send so mid-run rejection/approval
            // changes and concurrent dispatch cannot bypass a pending decision.
            var item = await TryClaimQueueItemForSendAsync(selected);
            if (item == null)
            {
                errors.Add($"{selected.QueueId}:claim_failed");
                continue;
            }

            var gate = await BuildGateAsync(item, settings, scheduledCursorAutomation, allQueue);
            var code = PartnerOutreachRules.EvaluateSendGate(gate);
            if (code != null)
            {
                // Persist the skip reason on the row itself: a gate-blocked item
                // must never fail silently for days. LastError is the durable
                // record the admin and the next run's diagnostics read.
                item.LastError = code;
                if (code == "suppressed")
                {
                    item.Status = "opted_out";
                    skippedUnsub++;
                }
                else if (item.Status == "sending")
                {
                    // Release claim back to approved so a transient gate miss can retry.
                    item.Status = item.FollowUpNumber > 0 ? "scheduled" : "approved";
                }
                if (IsPermanentSendBlock(code) || code == "prospect_ineligible")
                    await RetireUnsendableDraftAsync(item, code, "dispatch");
                else
                    await _db.SaveAsync(item);
                errors.Add($"{item.QueueId}:{code}");
                continue;
            }
            try
            {
                await SendQueueItemAsync(item, allQueue);
                // Clear any stale skip reason recorded by an earlier blocked run.
                if (item.LastError != null)
                {
                    item.LastError = null;
                    await _db.SaveAsync(item);
                }
                usedEmails.Add(emailKey);
                usedOrgs.Add(item.OrganizationName.Trim());
                sent++;
                settings.SentCount++;
                await _db.SaveAsync(settings);
            }
            catch (Exception ex)
            {
                item.Status = "failed";
                item.LastError = "send_failed";
                await _db.SaveAsync(item);
                errors.Add(item.QueueId + ":failed");
                _log.LogError(ex, "Partner queue send failed {Id}", item.QueueId);
            }
        }
        return new { sent, skippedUnsub, errors };
    }

    /// <summary>
    /// Atomically claim a queue row for send (status → sending). Returns null if
    /// the row is no longer sendable (rejected, draft, already sent, or claimed).
    /// </summary>
    async Task<PartnerQueueItem?> TryClaimQueueItemForSendAsync(PartnerQueueItem item)
    {
        var fresh = await _db.LoadAsync<PartnerQueueItem>(item.QueueId);
        if (fresh == null) return null;
        if (IsAlreadySentQueueItem(fresh)) return null;
        if (fresh.Status is "rejected" or "suppressed" or "opted_out" or "bounced" or "failed" or "ineligible")
            return null;
        if (fresh.FollowUpNumber == 0)
        {
            if (fresh.Status is not ("approved" or "approved_for_next_send" or "sending"))
                return null;
            if (string.IsNullOrWhiteSpace(fresh.ApprovalId))
                return null;
            if (!await HasOwnerApprovalAsync(fresh))
                return null;
        }
        else if (fresh.Status is not ("scheduled" or "approved" or "approved_for_next_send" or "sending"))
        {
            return null;
        }

        if (fresh.Status != "sending")
        {
            fresh.Status = "sending";
            await _db.SaveAsync(fresh);
        }
        return fresh;
    }

    async Task<bool> HasOwnerApprovalAsync(PartnerQueueItem item)
    {
        if (string.IsNullOrWhiteSpace(item.ApprovalId)) return false;
        // Prefer the approval row; fall back to ApprovedBy when the row is missing.
        var approval = await _db.LoadAsync<PartnerApproval>(item.ApprovalId);
        if (approval != null)
            return PartnerApprovalIdentity.IsOwnerApproval(approval.Approver, approval.Status);
        return PartnerApprovalIdentity.IsOwnerApproval(item.ApprovedBy, status: null);
    }

    public async Task<PartnerQueueItem?> GetQueueAsync(string queueId) =>
        await _db.LoadAsync<PartnerQueueItem>(queueId);

    public async Task<List<PartnerQueueItem>> ListQueueAsync(string? status)
    {
        var all = await _db.ScanAsync<PartnerQueueItem>(new List<ScanCondition>()).GetRemainingAsync();
        if (!string.IsNullOrWhiteSpace(status))
            all = all.Where(x => string.Equals(x.Status, status, StringComparison.OrdinalIgnoreCase)).ToList();
        return all.OrderByDescending(x => x.CreatedAt).ToList();
    }

    async Task<PartnerSendContext> BuildGateAsync(
        PartnerQueueItem item,
        PartnerOutreachSettingsRow settings,
        bool scheduled,
        List<PartnerQueueItem>? allQueue = null)
    {
        var suppress = await _db.LoadAsync<PartnerSuppression>(item.Recipient.ToLowerInvariant());
        var all = allQueue
            ?? await _db.ScanAsync<PartnerQueueItem>(new List<ScanCondition>()).GetRemainingAsync();
        var isFollowUp = item.FollowUpNumber > 0 && item.AllowAutomatedFollowUp;
        var orgDup = !isFollowUp && all.Any(x =>
            x.QueueId != item.QueueId
            && string.Equals(x.OrganizationName, item.OrganizationName, StringComparison.OrdinalIgnoreCase)
            && x.Status is "sent" or "delivered" or "replied");
        var recent = !isFollowUp && all.Any(x =>
            string.Equals(x.Recipient, item.Recipient, StringComparison.OrdinalIgnoreCase)
            && x.SentAt != null
            && x.SentAt > DateTime.UtcNow.AddDays(-PartnerOutreachRules.MinContactGapDays));
        var todayEt = PartnerOutreachRules.EasternNowDate();
        var sentToday = all.Count(x => x.SentAt != null && PartnerOutreachRules.ToEasternDate(x.SentAt.Value) == todayEt);
        var current = PartnerOutreachRules.Fingerprint(item.Recipient, item.Subject, item.BodyText, item.PartnerUrl, item.CampaignId);
        var bounceHealth = PartnerOutreachRules.EvaluateBounceHealth(
            all,
            DateTime.UtcNow,
            settings.SentCount,
            settings.BounceCount,
            settings.BounceHealthAcknowledgedAt);
        var bounceRate = bounceHealth.Unsafe;

        // PARTNER-001 is the sole send identity. Market campaigns are discovery cohorts
        // and must not disable or cap automatic outreach.
        var outreach = await _db.LoadAsync<PartnerCampaign>(Partner001Id);
        var campaignActive = outreach == null
            || string.Equals(outreach.Status, "active", StringComparison.OrdinalIgnoreCase);

        // Follow-up rows carry their own approval, copied from the parent at
        // creation time by ScheduleFollowUpsAsync — which only runs from
        // FinalizeSentQueueItemAsync, i.e. after the parent was actually
        // SES-sent. That stored approval IS the authorization for the follow-up.
        // The parent row may since have been deleted (prospect dedupe) or had its
        // status rewritten by a later SES event (bounce / complaint / failed /
        // deferred — see the SES event handler); neither must retroactively
        // un-approve an already-authorized follow-up. Only consult the parent
        // row when the follow-up row itself stores no approval at all.
        // (Suppression is still enforced downstream: EvaluateSendGate blocks a
        // genuinely bounced / opted-out / complained recipient with "suppressed"
        // regardless of parent approval.)
        // Follow-ups: parent/own ApprovalId is authorization (copied at send time).
        // Initials: only a non-system owner approval satisfies Approved.
        var parentApproved = false;
        if (isFollowUp)
        {
            parentApproved = !string.IsNullOrWhiteSpace(item.ParentApprovalId)
                || !string.IsNullOrWhiteSpace(item.ApprovalId);
            if (!parentApproved && !string.IsNullOrWhiteSpace(item.ParentQueueId))
            {
                var parent = all.FirstOrDefault(x => x.QueueId == item.ParentQueueId)
                    ?? await _db.LoadAsync<PartnerQueueItem>(item.ParentQueueId);
                parentApproved = parent != null
                    && !string.IsNullOrWhiteSpace(parent.ApprovalId)
                    && parent.Status is "sent" or "delivered" or "replied" or "approved" or "approved_for_next_send";
            }
        }

        var ownerApproved = isFollowUp
            ? parentApproved
            : await HasOwnerApprovalAsync(item);

        var prospect = await _db.LoadAsync<PartnerProspect>(item.ProspectId);
        var prospectIneligible = prospect != null && IsProspectIneligible(prospect);

        // Settings DailyLimit is the authoritative global cap. PARTNER-001 must not raise it.
        var dailyCap = settings.DailyLimit > 0 ? settings.DailyLimit : PartnerOutreachRules.DefaultDailyLimit;
        dailyCap = PartnerOutreachRules.ClampDailyLimit(dailyCap);

        return new PartnerSendContext
        {
            SendEnabled = !settings.PauseAllOutreach,
            ScheduledCursorAutomation = scheduled,
            PostalAddress = Postal,
            FromEmail = FromEmail,
            ReplyToEmail = ReplyTo,
            ComplaintPause = settings.ComplaintPause,
            Approved = ownerApproved,
            ApprovalFingerprint = item.Fingerprint,
            CurrentFingerprint = current,
            OptedOut = suppress != null && suppress.Reason is "opt_out" or "unsubscribe" or "list_unsubscribe",
            Complained = suppress?.Reason == "complaint",
            HardBounced = suppress?.Reason is "hard_bounce" or "bounce",
            DuplicateOrganizationInitial = orgDup,
            AlreadySentThisRecipient = all.Any(x =>
                x.QueueId != item.QueueId
                && x.FollowUpNumber == 0
                && string.Equals(x.Recipient, item.Recipient, StringComparison.OrdinalIgnoreCase)
                && x.Status is "sent" or "delivered" or "replied" or "queued"),
            RecentlyContacted = recent,
            AlreadyQueuedOrSentSameRecipient = all.Any(x =>
                x.QueueId != item.QueueId
                && x.FollowUpNumber == 0
                && string.Equals(x.Recipient, item.Recipient, StringComparison.OrdinalIgnoreCase)
                && x.Status is "sent" or "queued" or "delivered" or "replied"),
            SentToday = sentToday,
            DailyLimit = dailyCap,
            UnsafeBounceHealth = bounceRate,
            BounceHealthAcknowledged = bounceHealth.Acknowledged,
            OutreachMode = string.IsNullOrWhiteSpace(settings.OutreachMode) ? "off" : settings.OutreachMode,
            PauseAllOutreach = settings.PauseAllOutreach,
            TestRecipientsOnly = settings.TestRecipientsOnly,
            TestRecipients = settings.TestRecipients ?? new List<string>(),
            Recipient = item.Recipient,
            IsAutomatedFollowUp = isFollowUp,
            FollowUpNumber = item.FollowUpNumber,
            ParentWasApproved = parentApproved,
            CampaignActive = campaignActive,
            AutomaticQualifiedSend = settings.AutomaticSending && settings.SendQualifiedAutomatically,
            DryRun = settings.DryRun,
            ProspectIneligible = prospectIneligible,
        };
    }

    internal static bool IsProspectIneligible(PartnerProspect p) =>
        string.Equals(p.Status, "ineligible", StringComparison.OrdinalIgnoreCase)
        || string.Equals(p.AcquisitionStatus, "INELIGIBLE", StringComparison.OrdinalIgnoreCase)
        || string.Equals(p.AcquisitionStatus, "REJECTED", StringComparison.OrdinalIgnoreCase);

    static bool IsAlreadySentQueueItem(PartnerQueueItem item) =>
        item.SentAt != null
        || !string.IsNullOrWhiteSpace(item.SesMessageId)
        || item.Status is "sent" or "delivered" or "replied";

    /// <summary>
    /// Inventory FO0 drafts vs drafts that currently pass production send gates.
    /// Read-only — does not retire or mutate queue rows.
    /// </summary>
    async Task<Fo0SendReadinessResult> ClassifyFo0SendReadinessAsync(
        List<PartnerQueueItem> queue,
        PartnerOutreachSettingsRow settings)
    {
        var inventory = queue.Where(Fo0SendReadiness.IsInventoryDraft).OrderBy(q => q.CreatedAt).ToList();
        var codes = new List<string?>(inventory.Count);
        foreach (var item in inventory)
        {
            var gate = await BuildGateAsync(item, settings, scheduled: false, allQueue: queue);
            gate.AutomaticQualifiedSend = settings.AutomaticSending && settings.SendQualifiedAutomatically;
            gate.DryRun = settings.DryRun;
            codes.Add(PartnerOutreachRules.EvaluateSendGate(gate));
        }
        return Fo0SendReadiness.ClassifyFromGateCodes(codes);
    }

    async Task SendQueueItemAsync(PartnerQueueItem item, List<PartnerQueueItem>? queueSnapshot = null)
    {
        // Idempotent: never SES-send the same queue row twice (bulk timeout / retry safety).
        var fresh = await _db.LoadAsync<PartnerQueueItem>(item.QueueId) ?? item;
        if (fresh.Status is "sent" or "delivered" or "replied" || fresh.SentAt != null
            || !string.IsNullOrWhiteSpace(fresh.SesMessageId))
        {
            item.Status = fresh.Status;
            item.SentAt = fresh.SentAt;
            item.SesMessageId = fresh.SesMessageId;
            if (!string.IsNullOrWhiteSpace(fresh.SesMessageId))
                await FinalizeSentQueueItemAsync(item, queueSnapshot);
            return;
        }
        item.InternalMessageId = fresh.InternalMessageId;
        item.RfcMessageId = fresh.RfcMessageId;

        if (PartnerOutreachRules.ContainsObsoleteOutreachCopy(item.Subject, item.BodyText, item.BodyHtml))
            throw new InvalidOperationException("obsolete_outreach_copy_blocked");

        var internalId = "po_" + Guid.NewGuid().ToString("N")[..16];
        SesTagRules.AssertNoPii(SesTagRules.CampaignTags(internalId));
        var rfcId = $"<{internalId}@gettrainmate.com>";
        var unsub = BuildUnsubUrl(item.ProspectId);
        var raw = PartnerEmailMime.BuildRaw(
            PartnerOutreachRules.PartnerFromName,
            FromEmail,
            item.Recipient,
            ReplyTo,
            item.Subject,
            item.BodyText,
            item.BodyHtml,
            listUnsubscribeUrl: unsub,
            configurationSet: Env("PARTNER_SES_CONFIGURATION_SET"),
            internalMessageId: internalId);
        item.Status = "sending";
        item.InternalMessageId = internalId;
        item.RfcMessageId = rfcId;
        item.IdempotencyKey ??= $"send:{item.ProspectId}:{item.FollowUpNumber}:{item.Recipient.Trim().ToLowerInvariant()}";
        await _db.SaveAsync(item);

        var tags = SesTagRules.CampaignTags(internalId);
        SesTagRules.AssertNoPii(tags);
        var sesId = await _email.SendRawEmailAsync(
            FromEmail,
            item.Recipient,
            raw,
            Env("PARTNER_SES_CONFIGURATION_SET"),
            tags);
        // Persist SES acceptance immediately so a Lambda/API timeout cannot leave a
        // successfully-accepted email stuck as draft/approved and re-sendable.
        item.SesMessageId = sesId;
        item.Status = "sent";
        item.SentAt = DateTime.UtcNow;
        await _db.SaveAsync(item);

        await FinalizeSentQueueItemAsync(item, queueSnapshot, skipStatusPersist: true);
    }

    async Task FinalizeSentQueueItemAsync(
        PartnerQueueItem item,
        List<PartnerQueueItem>? queueSnapshot = null,
        bool skipStatusPersist = false)
    {
        if (!skipStatusPersist)
        {
            item.Status = "sent";
            item.SentAt ??= DateTime.UtcNow;
            await _db.SaveAsync(item);
        }

        var thread = new PartnerThread
        {
            ProspectId = item.ProspectId,
            QueueId = item.QueueId,
            Subject = item.Subject,
            LastMessageAt = DateTime.UtcNow,
            MessageCount = 1
        };
        await _db.SaveAsync(thread);
        await _db.SaveAsync(new PartnerMessage
        {
            ThreadId = thread.ThreadId,
            MessageId = $"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ}#{Guid.NewGuid()}",
            Direction = "outbound",
            From = $"{PartnerOutreachRules.PartnerFromName} <{FromEmail}>",
            To = item.Recipient,
            Subject = item.Subject,
            BodyText = item.BodyText,
            BodyHtmlSafe = PartnerEmailMime.SanitizeHtml(item.BodyHtml),
            DeliveryStatus = "sent",
            RfcMessageId = item.RfcMessageId,
            SesMessageId = item.SesMessageId,
            InternalMessageId = item.InternalMessageId,
            CreatedAt = DateTime.UtcNow
        });
        var p = await _db.LoadAsync<PartnerProspect>(item.ProspectId);
        if (p != null)
        {
            p.Status = "sent";
            p.CrmLifecycle = item.FollowUpNumber > 0 ? PartnerCrmLifecycle.FollowUp : PartnerCrmLifecycle.Contacted;
            p.EmailState = "SENT";
            p.AcquisitionStatus = PartnerCrmLifecycle.AcqSent;
            if (p.DistributionStatus is null or "" or PartnerCrmLifecycle.DistNone or PartnerCrmLifecycle.DistInviteCreated)
                p.DistributionStatus = PartnerCrmLifecycle.DistSharing;
            p.LastContactedAt = DateTime.UtcNow;
            p.FirstContactedAt ??= DateTime.UtcNow;
            p.LastSesMessageId = item.SesMessageId;
            p.FollowUpStep = item.FollowUpNumber;
            PartnerCrmLifecycle.AppendTimelineEvent(p, "sent", "Outreach sent", DateTime.UtcNow,
                new { item.QueueId, item.FollowUpNumber });
            PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
            await _db.SaveAsync(p);
        }

        if (item.FollowUpNumber == 0 && !string.IsNullOrWhiteSpace(item.ApprovalId))
            await ScheduleFollowUpsAsync(item, queueSnapshot);
    }

    async Task ScheduleFollowUpsAsync(PartnerQueueItem parent, List<PartnerQueueItem>? queueSnapshot = null)
    {
        var campaign = await _db.LoadAsync<PartnerCampaign>(parent.CampaignId);
        var days = campaign?.FollowUpDays?.Where(d => d > 0).Distinct().OrderBy(d => d).ToList()
            ?? new List<int> { 4, 9 };
        var max = campaign?.MaxFollowUps > 0 ? campaign.MaxFollowUps : 2;
        days = days.Take(max).ToList();
        if (days.Count == 0) return;

        var existing = queueSnapshot ?? await ListQueueAsync(null);
        var n = 0;
        foreach (var day in days)
        {
            n++;
            var idem = $"fu:{parent.QueueId}:{n}";
            if (existing.Any(x => x.IdempotencyKey == idem || (x.ParentQueueId == parent.QueueId && x.FollowUpNumber == n)))
                continue;

            var subject = parent.Subject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase)
                ? parent.Subject
                : "Re: " + parent.Subject;
            var bodyText = BuildFollowUpBody(parent.BodyText, n, parent.OrganizationName);
            var bodyHtml = $"<p>{System.Net.WebUtility.HtmlEncode(bodyText).Replace("\n", "<br>")}</p>";
            var fp = PartnerOutreachRules.Fingerprint(parent.Recipient, subject, bodyText, parent.PartnerUrl, parent.CampaignId);
            var followUp = new PartnerQueueItem
            {
                ProspectId = parent.ProspectId,
                CampaignId = parent.CampaignId,
                Recipient = parent.Recipient,
                OrganizationName = parent.OrganizationName,
                Subject = subject,
                BodyText = bodyText,
                BodyHtml = bodyHtml,
                PartnerUrl = parent.PartnerUrl,
                Fingerprint = fp,
                Status = "scheduled",
                FollowUpNumber = n,
                ParentQueueId = parent.QueueId,
                ParentApprovalId = parent.ApprovalId,
                ApprovalId = parent.ApprovalId,
                AllowAutomatedFollowUp = true,
                ScheduledAt = DateTime.UtcNow.AddDays(day),
                IdempotencyKey = idem,
                MessageVersion = 1,
                ApprovedBy = parent.ApprovedBy,
                ApprovedAt = parent.ApprovedAt,
            };
            await _db.SaveAsync(followUp);
            existing.Add(followUp);
        }

        var prospect = await _db.LoadAsync<PartnerProspect>(parent.ProspectId);
        if (prospect != null)
        {
            prospect.NextFollowUpAt = existing
                .Where(x => x.ParentQueueId == parent.QueueId && x.Status == "scheduled")
                .Select(x => x.ScheduledAt)
                .Where(d => d != null)
                .OrderBy(d => d)
                .FirstOrDefault();
            await _db.SaveAsync(prospect);
        }
    }

    async Task CancelPendingFollowUpsAsync(string prospectId, string reason)
    {
        var queue = await ListQueueAsync(null);
        foreach (var q in queue.Where(x =>
            string.Equals(x.ProspectId, prospectId, StringComparison.Ordinal)
            && x.FollowUpNumber > 0
            && x.Status is "scheduled" or "draft" or "approved" or "approved_for_next_send"))
        {
            q.Status = "cancelled";
            q.AllowAutomatedFollowUp = false;
            q.LastError = reason;
            await _db.SaveAsync(q);
        }
        var p = await _db.LoadAsync<PartnerProspect>(prospectId);
        if (p != null)
        {
            p.NextFollowUpAt = null;
            await _db.SaveAsync(p);
        }
    }

    static string BuildFollowUpBody(string originalBody, int followUpNumber, string orgName)
    {
        var intro = followUpNumber == 1
            ? $"Hi {orgName} team — just a quick follow-up on my note below.\n\n"
            : $"Hi {orgName} team — one last follow-up in case this is useful for your members.\n\n";
        return intro + originalBody.Trim();
    }

    public async Task<object> SendCrmReplyAsync(string threadId, string bodyText, string actor, bool confirmSend)
    {
        if (!confirmSend) throw new InvalidOperationException("Explicit Send confirmation is required.");
        if (string.IsNullOrWhiteSpace(bodyText))
            throw new InvalidOperationException("Reply body is required.");
        var settings = await LoadSettingsAsync();
        if (settings.PauseAllOutreach) throw new InvalidOperationException("pause_all_outreach");
        var thread = await _db.LoadAsync<PartnerThread>(threadId) ?? throw new KeyNotFoundException("Thread not found");
        var msgs = (await _db.QueryAsync<PartnerMessage>(threadId).GetRemainingAsync()).OrderBy(m => m.CreatedAt).ToList();
        var last = msgs.LastOrDefault();

        // Unmatched inbound threads (e.g. Bandit Dec 2) may lack ProspectId — never LoadAsync(null/"").
        var (prospect, toEmail) = await ResolveCrmReplyRecipientAsync(thread, msgs);
        if (string.IsNullOrWhiteSpace(toEmail))
            throw new InvalidOperationException("Reply recipient email is missing on this thread.");
        if (string.IsNullOrWhiteSpace(FromEmail))
            throw new InvalidOperationException("PARTNER_FROM_EMAIL is not configured.");

        var replySuppress = await _db.LoadAsync<PartnerSuppression>(toEmail.ToLowerInvariant());
        if (replySuppress != null)
            throw new InvalidOperationException("suppressed");

        var replySubject = BuildCrmReplySubject(thread.Subject, last?.Subject);
        var refs = msgs.Select(m => m.RfcMessageId).Where(s => !string.IsNullOrWhiteSpace(s)).Cast<string>().ToList();
        var rfcId = $"<po_reply_{Guid.NewGuid():N}@gettrainmate.com>";
        var html = $"<p>{System.Net.WebUtility.HtmlEncode(bodyText).Replace("\n", "<br>")}</p>";
        var raw = PartnerEmailMime.BuildRaw(
            PartnerOutreachRules.PartnerFromName,
            FromEmail,
            toEmail,
            string.IsNullOrWhiteSpace(ReplyTo) ? FromEmail : ReplyTo,
            replySubject,
            bodyText,
            html,
            inReplyTo: last?.RfcMessageId,
            references: refs);
        var pending = new PartnerMessage
        {
            ThreadId = threadId,
            MessageId = $"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ}#{Guid.NewGuid()}",
            Direction = "outbound",
            From = $"{PartnerOutreachRules.PartnerFromName} <{FromEmail}>",
            To = toEmail,
            Subject = replySubject,
            BodyText = bodyText,
            BodyHtmlSafe = html,
            DeliveryStatus = "queued",
            RfcMessageId = rfcId,
            InReplyTo = last?.RfcMessageId,
            References = refs,
            CreatedAt = DateTime.UtcNow
        };
        await _db.SaveAsync(pending);
        var configSet = Env("PARTNER_SES_CONFIGURATION_SET");
        var sesId = await _email.SendRawEmailAsync(
            FromEmail,
            toEmail,
            raw,
            string.IsNullOrWhiteSpace(configSet) ? null : configSet);
        pending.SesMessageId = sesId;
        pending.DeliveryStatus = "sent";
        await _db.SaveAsync(pending);
        if (prospect != null && string.IsNullOrWhiteSpace(thread.ProspectId))
            thread.ProspectId = prospect.ProspectId;
        thread.Subject = string.IsNullOrWhiteSpace(thread.Subject) ? replySubject : thread.Subject;
        thread.MessageCount++;
        thread.LastMessageAt = DateTime.UtcNow;
        await _db.SaveAsync(thread);
        _log.LogInformation(
            "CRM reply sent. ThreadId={ThreadId} ProspectId={ProspectId} To={To} SesMessageId={SesMessageId} Actor={Actor}",
            threadId,
            thread.ProspectId,
            toEmail,
            sesId,
            actor);
        return new { sesMessageId = sesId, threadId, to = toEmail, prospectId = thread.ProspectId };
    }

    /// <summary>
    /// Resolve prospect + recipient for CRM reply. Handles unmatched inbound threads that were
    /// stored without ProspectId (NullReferenceException on LoadAsync/Email before this fix).
    /// </summary>
    internal async Task<(PartnerProspect? Prospect, string ToEmail)> ResolveCrmReplyRecipientAsync(
        PartnerThread thread,
        IReadOnlyList<PartnerMessage> msgs)
    {
        if (!string.IsNullOrWhiteSpace(thread.ProspectId))
        {
            var byId = await _db.LoadAsync<PartnerProspect>(thread.ProspectId);
            if (byId != null && !string.IsNullOrWhiteSpace(byId.Email) && byId.Email.Contains('@'))
                return (byId, byId.Email.Trim());
        }

        var inboundFrom = msgs
            .Where(m => string.Equals(m.Direction, "inbound", StringComparison.OrdinalIgnoreCase))
            .Select(m => ExtractMailboxEmail(m.From))
            .LastOrDefault(e => !string.IsNullOrWhiteSpace(e));
        var outboundTo = msgs
            .Where(m => string.Equals(m.Direction, "outbound", StringComparison.OrdinalIgnoreCase))
            .Select(m => ExtractMailboxEmail(m.To))
            .LastOrDefault(e => !string.IsNullOrWhiteSpace(e));
        var candidate = inboundFrom ?? outboundTo;
        if (string.IsNullOrWhiteSpace(candidate))
            return (null, "");

        var prospects = await _db.ScanAsync<PartnerProspect>(new List<ScanCondition>()).GetRemainingAsync();
        var match = prospects.FirstOrDefault(p =>
            !string.IsNullOrWhiteSpace(p.Email)
            && string.Equals(p.Email.Trim(), candidate, StringComparison.OrdinalIgnoreCase));
        if (match != null)
            return (match, match.Email.Trim());

        // Still allow a human reply to the inbound address even if prospect row is missing.
        return (null, candidate);
    }

    internal static string BuildCrmReplySubject(string? threadSubject, string? lastMessageSubject)
    {
        var baseSubject = !string.IsNullOrWhiteSpace(threadSubject)
            ? threadSubject.Trim()
            : !string.IsNullOrWhiteSpace(lastMessageSubject)
                ? lastMessageSubject.Trim()
                : "GetTrainMate partner reply";
        return baseSubject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase)
            ? baseSubject
            : "Re: " + baseSubject;
    }

    internal static string ExtractMailboxEmail(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = raw.Trim();
        var lt = s.LastIndexOf('<');
        var gt = s.LastIndexOf('>');
        if (lt >= 0 && gt > lt)
            s = s[(lt + 1)..gt].Trim();
        return s.Contains('@') ? s.Trim().ToLowerInvariant() : "";
    }

    public async Task<object> IngestInboundAsync(string rawMime, string dedupeKey)
    {
        var existing = await _db.LoadAsync<PartnerInboundDedupe>(dedupeKey);
        if (existing != null) return new { ingested = false, reason = "duplicate" };
        await _db.SaveAsync(new PartnerInboundDedupe { DedupeKey = dedupeKey });

        var parsed = InboundMimeParser.Parse(rawMime);
        var ignoreReason = InboundMimeParser.ClassifyIgnoreReason(parsed, rawMime);
        if (!string.IsNullOrWhiteSpace(ignoreReason))
        {
            // Keep dedupe so SES redeliveries of DMARC/ARF noise are not reprocessed.
            return new { ingested = false, reason = ignoreReason, subject = parsed.Subject };
        }

        PartnerQueueItem? match = null;
        var queues = await _db.ScanAsync<PartnerQueueItem>(new List<ScanCondition>()).GetRemainingAsync();
        if (!string.IsNullOrWhiteSpace(parsed.InReplyTo))
            match = queues.FirstOrDefault(q => parsed.InReplyTo.Contains(q.InternalMessageId ?? "___", StringComparison.OrdinalIgnoreCase)
                || parsed.InReplyTo.Contains(q.RfcMessageId ?? "___", StringComparison.OrdinalIgnoreCase));
        match ??= queues.FirstOrDefault(q => parsed.References.Any(r =>
            r.Contains(q.InternalMessageId ?? "___", StringComparison.OrdinalIgnoreCase)));

        PartnerThread thread;
        if (match != null)
        {
            var threads = await _db.ScanAsync<PartnerThread>(new List<ScanCondition>()).GetRemainingAsync();
            thread = threads.FirstOrDefault(t => t.QueueId == match.QueueId)
                ?? new PartnerThread { ProspectId = match.ProspectId, QueueId = match.QueueId, Subject = parsed.Subject };
            match.Status = "replied";
            await _db.SaveAsync(match);
            var p = await _db.LoadAsync<PartnerProspect>(match.ProspectId);
            if (p != null)
            {
                p.Status = "replied";
                p.CrmLifecycle = PartnerCrmLifecycle.Replied;
                p.AcquisitionStatus = PartnerCrmLifecycle.AcqReplied;
                PartnerCrmLifecycle.AppendTimelineEvent(p, "replied", "Inbound reply received", DateTime.UtcNow,
                    new { match.QueueId, subject = parsed.Subject });
                PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
                await _db.SaveAsync(p);
                await CancelPendingFollowUpsAsync(match.ProspectId, "reply");
            }
        }
        else
        {
            thread = new PartnerThread { Subject = parsed.Subject };
        }

        var msg = new PartnerMessage
        {
            ThreadId = thread.ThreadId,
            MessageId = $"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ}#{Guid.NewGuid()}",
            Direction = "inbound",
            From = parsed.From,
            To = parsed.To,
            Subject = parsed.Subject,
            BodyText = parsed.TextBody,
            BodyHtmlSafe = PartnerEmailMime.SanitizeHtml(parsed.HtmlBody),
            DeliveryStatus = "replied",
            RfcMessageId = parsed.MessageId,
            InReplyTo = parsed.InReplyTo,
            References = parsed.References.ToList(),
            CreatedAt = DateTime.UtcNow
        };
        thread.LastMessageAt = DateTime.UtcNow;
        thread.MessageCount++;
        await _db.SaveAsync(thread);
        await _db.SaveAsync(msg);
        var settings = await LoadSettingsAsync();
        settings.ReplyCount++;
        await _db.SaveAsync(settings);

        // Only notify Admin for matched partner-thread replies — not unmatched inbox noise.
        if (match != null)
        {
            var preview = parsed.TextBody.Length > 280 ? parsed.TextBody[..280] + "…" : parsed.TextBody;
            var et = TimeZoneInfo.ConvertTimeFromUtc(PartnerOutreachRules.AsUtc(DateTime.UtcNow), PartnerOutreachRules.EasternTimeZone());
            var admin = First(Env("SES_ADMIN_EMAIL"), Env("ADMIN_EMAIL"));
            if (!string.IsNullOrWhiteSpace(admin))
            {
                var org = string.IsNullOrWhiteSpace(match.OrganizationName) ? "Unknown organization" : match.OrganizationName;
                var link = $"{Frontend}/admin/partner-outreach?thread={thread.ThreadId}";
                await _email.SendEmailAsync(
                    admin,
                    $"[GetTrainMate] Partner reply: {org}",
                    $"Organization: {org}\nSubject: {parsed.Subject}\nReceived: {et:MMM d, yyyy h:mm tt} ET\nCRM: {link}\n\nPreview:\n{preview}\n\nReply from the Admin CRM only.");
            }
        }
        return new { ingested = true, threadId = thread.ThreadId, matched = match != null };
    }

    public async Task ApplySesEventAsync(string internalMessageId, string eventType)
    {
        if (string.IsNullOrWhiteSpace(internalMessageId) || string.IsNullOrWhiteSpace(eventType))
            return;

        var items = await _db.ScanAsync<PartnerQueueItem>(new List<ScanCondition>()).GetRemainingAsync();
        PartnerQueueItem? item = null;
        if (internalMessageId.StartsWith("ses:", StringComparison.OrdinalIgnoreCase))
        {
            var sesId = internalMessageId["ses:".Length..];
            item = items.FirstOrDefault(x =>
                string.Equals(x.SesMessageId, sesId, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            item = items.FirstOrDefault(x =>
                string.Equals(x.InternalMessageId, internalMessageId, StringComparison.OrdinalIgnoreCase));
            if (item == null)
            {
                item = items.FirstOrDefault(x =>
                    string.Equals(x.SesMessageId, internalMessageId, StringComparison.OrdinalIgnoreCase));
            }
        }
        if (item == null) return;

        var settings = await LoadSettingsAsync();
        var p = await _db.LoadAsync<PartnerProspect>(item.ProspectId);
        var normalized = eventType.Trim().ToLowerInvariant();
        var priorStatus = item.Status;

        switch (normalized)
        {
            case "delivery":
                // Never invent delivery for historical accepts; only SES delivery events reach here.
                // Idempotent: already delivered/replied stays put.
                if (priorStatus is "delivered" or "replied" or "bounced" or "complained")
                    return;
                item.Status = "delivered";
                if (p != null)
                {
                    p.Status = "delivered";
                    p.EmailState = "DELIVERED";
                    p.CrmLifecycle ??= PartnerCrmLifecycle.Contacted;
                    p.AcquisitionStatus = PartnerCrmLifecycle.AcqDelivered;
                }
                break;
            case "bounce":
                if (priorStatus == "bounced")
                    return; // idempotent — do not double-count or re-write suppression
                item.Status = "bounced";
                settings.BounceCount++;
                await _db.SaveAsync(new PartnerSuppression { Email = item.Recipient.ToLowerInvariant(), Reason = "hard_bounce" });
                if (p != null)
                {
                    p.Status = "bounced";
                    p.EmailState = "BOUNCED";
                    p.AcquisitionStatus = PartnerCrmLifecycle.AcqBounced;
                }
                break;
            case "complaint":
                if (priorStatus == "complained")
                {
                    settings.ComplaintPause = true;
                    await _db.SaveAsync(settings);
                    return;
                }
                item.Status = "complained";
                settings.ComplaintCount++;
                settings.ComplaintPause = true;
                await _db.SaveAsync(new PartnerSuppression { Email = item.Recipient.ToLowerInvariant(), Reason = "complaint" });
                if (p != null)
                {
                    p.Status = "complained";
                    p.EmailState = "COMPLAINED";
                    p.CrmLifecycle = PartnerCrmLifecycle.Closed;
                    p.AcquisitionStatus = PartnerCrmLifecycle.AcqRejected;
                }
                break;
            case "reject":
            case "rendering failure":
                if (priorStatus is "failed" or "bounced" or "complained" or "delivered" or "replied")
                    return;
                item.Status = "failed";
                if (p != null) p.EmailState = "FAILED";
                break;
            case "delivery delay":
                if (priorStatus is "delivered" or "replied" or "bounced" or "complained" or "failed")
                    return;
                item.Status = "deferred";
                break;
            default:
                return;
        }
        await _db.SaveAsync(item);
        await _db.SaveAsync(settings);
        if (p != null) await _db.SaveAsync(p);
    }

    public async Task UnsubscribeAsync(string recipientId)
    {
        var p = await _db.LoadAsync<PartnerProspect>(recipientId);
        if (p == null && recipientId.Contains('@'))
        {
            var all = await _db.ScanAsync<PartnerProspect>(new List<ScanCondition>()).GetRemainingAsync();
            p = all.FirstOrDefault(x => string.Equals(x.Email, recipientId, StringComparison.OrdinalIgnoreCase));
        }
        var email = (p?.Email ?? recipientId).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            return;
        await _db.SaveAsync(new PartnerSuppression { Email = email, Reason = "opt_out", CreatedAt = DateTime.UtcNow });
        if (p != null)
        {
            p.Status = "opted_out";
            p.CrmLifecycle = PartnerCrmLifecycle.Closed;
            p.EmailState = "OPTED_OUT";
            await _db.SaveAsync(p);
        }
        var queue = await _db.ScanAsync<PartnerQueueItem>(new List<ScanCondition>()).GetRemainingAsync();
        foreach (var item in queue.Where(x =>
            string.Equals(x.Recipient, email, StringComparison.OrdinalIgnoreCase)
            && x.Status is "approved" or "queued" or "draft" or "scheduled" or "approved_for_next_send"))
        {
            item.Status = "opted_out";
            item.LastError = "unsubscribed";
            await _db.SaveAsync(item);
        }
    }

    public async Task<object> MetricsAsync()
    {
        var q = await ListQueueAsync(null);
        var p = await ListProspectsAsync(null);
        var s = await LoadSettingsAsync();
        return new
        {
            approvedRecipients = q.Count(x => x.Status == "approved"),
            sent = q.Count(x => x.Status is "sent" or "delivered" or "replied"),
            delivered = q.Count(x => x.Status == "delivered"),
            bounced = q.Count(x => x.Status == "bounced"),
            complaints = s.ComplaintCount,
            replies = s.ReplyCount,
            positiveReplies = "Unavailable",
            partnerLandingSessions = "Unavailable",
            partnerAttributedSignups = "Unavailable",
            sendEnabled = !s.PauseAllOutreach,
            complaintPause = s.ComplaintPause,
            outreachMode = s.OutreachMode,
            pauseAllOutreach = s.PauseAllOutreach,
            testRecipientsOnly = s.TestRecipientsOnly,
            adminApprovalSends = true,
            maxActiveMarkets = MarketCampaignCatalog.MaxActiveMarkets,
            approvedOutreachLanguages = MarketCampaignCatalog.ApprovedOutreachLanguages,
            pendingOutreachLanguages = MarketCampaignCatalog.PendingOutreachLanguages,
            organizationsDiscovered = p.Count,
            qualifiedOrganizations = p.Count(x => x.Status is "prospect" or "draft" or "approved"
                || x.CrmLifecycle is PartnerCrmLifecycle.Qualified or PartnerCrmLifecycle.Contacted),
            verifiedPublicContacts = p.Count(x => x.EmailVerificationStatus == "verified_public"),
            contactsUnavailable = p.Count(x => x.Status == "no_verified_public_email"),
            languageTemplateUnavailable = p.Count(x => x.Status == "qualified_language_unavailable"),
            inviteCodesGenerated = p.Count(x => !string.IsNullOrWhiteSpace(x.PartnerCode)),
            draftsGenerated = q.Count(x => x.Status == "draft"),
            approvalReadyRecipients = q.Count(x => x.Status == "draft"),
        };
    }

    public async Task<object> AcquisitionDashboardAsync()
    {
        var prospects = await ListProspectsAsync(null);
        var queue = await ListQueueAsync(null);
        var settings = await LoadSettingsAsync();

        static bool IsRegisteredPlus(PartnerProspect p) =>
            PartnerCrmLifecycle.IsCustomerStatus(p.CustomerStatus)
            || p.ReferralSignups > 0 || p.SignupAt != null;

        var referralSignupSum = prospects.Sum(p => p.ReferralSignups);
        var registeredStatusOnly = prospects.Count(p =>
            PartnerCrmLifecycle.IsCustomerStatus(p.CustomerStatus) && p.ReferralSignups <= 0);
        var newSignups = referralSignupSum + registeredStatusOnly;
        var activatedUsers = prospects.Sum(p => p.ActivatedUsers);
        var payingCustomers = Math.Max(
            prospects.Sum(p => p.PaidCustomers),
            prospects.Count(p => p.CustomerStatus == PartnerCrmLifecycle.CustPaying || p.FirstPurchaseAt != null));
        var creditPurchases = Math.Max(prospects.Sum(p => p.PaidCustomers), payingCustomers);
        var revenueCents = prospects.Sum(p => p.DirectRevenueCents + p.AttributedRevenueCents);

        static double Rate(int num, int den) => den <= 0 ? 0d : (double)num / den;

        var discovered = prospects.Count;
        var contactable = prospects.Count(p =>
            p.AcquisitionStatus is PartnerCrmLifecycle.AcqContactable or PartnerCrmLifecycle.AcqQualified
                or PartnerCrmLifecycle.AcqDraft or PartnerCrmLifecycle.AcqAwaitingApproval
                or PartnerCrmLifecycle.AcqApproved or PartnerCrmLifecycle.AcqQueued
                or PartnerCrmLifecycle.AcqSent or PartnerCrmLifecycle.AcqDelivered
                or PartnerCrmLifecycle.AcqOpened or PartnerCrmLifecycle.AcqClicked
                or PartnerCrmLifecycle.AcqReplied or PartnerCrmLifecycle.AcqInterested
                or PartnerCrmLifecycle.AcqConverted
            || (!string.IsNullOrWhiteSpace(p.Email) && p.Email.Contains('@')));
        var approved = queue.Count(q =>
            q.FollowUpNumber == 0 && q.Status is "approved" or "approved_for_next_send");
        var approvedProspects = prospects.Count(p =>
            p.AcquisitionStatus == PartnerCrmLifecycle.AcqApproved
            || p.Status == "approved"
            || string.Equals(p.EmailState, "APPROVED", StringComparison.OrdinalIgnoreCase));
        var sent = queue.Count(q => q.Status is "sent" or "delivered");
        var sentProspects = prospects.Count(p =>
            p.AcquisitionStatus is PartnerCrmLifecycle.AcqSent or PartnerCrmLifecycle.AcqDelivered
                or PartnerCrmLifecycle.AcqOpened or PartnerCrmLifecycle.AcqClicked
                or PartnerCrmLifecycle.AcqReplied or PartnerCrmLifecycle.AcqInterested
                or PartnerCrmLifecycle.AcqConverted
            || p.Status is "sent" or "delivered" or "replied");
        var clicked = prospects.Count(p =>
            p.AcquisitionStatus is PartnerCrmLifecycle.AcqClicked or PartnerCrmLifecycle.AcqConverted
            || p.ReferralSignups > 0 || IsRegisteredPlus(p));
        var signedUp = prospects.Count(IsRegisteredPlus);
        var activated = prospects.Count(p =>
            p.CustomerStatus is PartnerCrmLifecycle.CustActivated or PartnerCrmLifecycle.CustPaying
            || p.ActivatedUsers > 0 || p.ActivatedAt != null);
        var buyers = prospects.Count(p =>
            p.CustomerStatus == PartnerCrmLifecycle.CustPaying
            || p.PaidCustomers > 0 || p.FirstPurchaseAt != null || p.DirectRevenueCents > 0);

        // CURRENT inventory: email + score threshold, not yet initially contacted.
        // Do NOT count CrmLifecycle Contacted/FollowUp as "qualified" — that mixed lifetime
        // contacted prospects into the current funnel and produced Qualified>0 with Auto eligible=0.
        static int ScoreOf(PartnerProspect p) =>
            p.QualificationScore > 0 ? p.QualificationScore : p.AcquisitionScore;
        static bool InitiallyContacted(PartnerProspect p, List<PartnerQueueItem> q) =>
            p.LastContactedAt != null
            || q.Any(x =>
                string.Equals(x.ProspectId, p.ProspectId, StringComparison.Ordinal)
                && x.FollowUpNumber == 0
                && (x.SentAt != null || x.Status is "sent" or "delivered" or "replied"));

        var pipelineQualifiedLifetime = prospects.Count(p =>
            ContactDiscoveryRules.HasUsableEmail(p)
            && ScoreOf(p) >= PartnerOutreachRules.DefaultMinAcquisitionScore);
        var qualified = prospects.Count(p =>
            ContactDiscoveryRules.HasUsableEmail(p)
            && ScoreOf(p) >= PartnerOutreachRules.DefaultMinAcquisitionScore
            && !InitiallyContacted(p, queue));
        var alreadyContactedQualified = Math.Max(0, pipelineQualifiedLifetime - qualified);

        var contacted = prospects.Count(p =>
            p.CrmLifecycle is PartnerCrmLifecycle.Contacted or PartnerCrmLifecycle.FollowUp
                or PartnerCrmLifecycle.Replied or PartnerCrmLifecycle.Interested or PartnerCrmLifecycle.Partner
            || p.Status is "sent" or "delivered" or "replied"
            || InitiallyContacted(p, queue));
        // Replied = genuine inbound only (do not count outbound queue/thread rows).
        var replied = prospects.Count(p =>
            p.CrmLifecycle is PartnerCrmLifecycle.Replied or PartnerCrmLifecycle.Interested
            || p.AcquisitionStatus == PartnerCrmLifecycle.AcqReplied
            || p.Status == "replied");
        var interested = prospects.Count(p =>
            p.CrmLifecycle == PartnerCrmLifecycle.Interested
            || p.PartnershipStatus == PartnerCrmLifecycle.PartInterested
            || p.AcquisitionStatus == PartnerCrmLifecycle.AcqInterested);
        var partners = prospects.Count(p =>
            p.CrmLifecycle == PartnerCrmLifecycle.Partner
            || p.PartnershipStatus == PartnerCrmLifecycle.PartPartner);
        var drafts = queue.Count(q => q.Status == "draft" && q.FollowUpNumber == 0);
        var readiness = await ClassifyFo0SendReadinessAsync(queue, settings);
        // inventoryDrafts = FO0 draft/approved rows. sendableNow = pass EvaluateSendGate.
        // autoEligible kept as inventory count for backward-compatible field name.
        var inventoryDrafts = readiness.InventoryDrafts;
        var autoEligible = inventoryDrafts;
        var sendableNow = readiness.SendableNow;
        var humanReview = prospects.Count(p =>
            string.Equals(p.ContactDiscoveryStatus, ContactDiscoveryRules.DiscoveryReviewRequired, StringComparison.OrdinalIgnoreCase));
        // Always report true pending-approval draft counts (never hide when auto-send is on).
        var awaitingApproval = drafts;
        var scheduledFollowUps = queue.Count(q => q.Status == "scheduled" && q.FollowUpNumber > 0);
        var scheduled = scheduledFollowUps;
        var contactNeeded = prospects.Count(p =>
            p.AcquisitionStatus == PartnerCrmLifecycle.AcqContactNeeded
            || p.ContactState == PartnerCrmLifecycle.ContactNeeded
            || p.Status == "no_verified_public_email"
            || string.IsNullOrWhiteSpace(p.Email) || !p.Email.Contains('@'));

        var nowUtc = DateTime.UtcNow;
        var todayEt = PartnerOutreachRules.EasternNowDate();
        var dueFollowUps = queue.Count(q =>
            q.Status == "scheduled" && q.FollowUpNumber > 0
            && q.AllowAutomatedFollowUp
            && (q.ScheduledAt == null || q.ScheduledAt <= nowUtc));
        var futureFollowUps = Math.Max(0, scheduledFollowUps - dueFollowUps);
        var sentLifetime = Math.Max(sent, sentProspects);
        var sentToday = queue.Count(q =>
            q.SentAt != null && PartnerOutreachRules.ToEasternDate(q.SentAt.Value) == todayEt);
        var remainingToday = Math.Max(0, settings.DailyLimit - sentToday);

        var inventoryTarget = settings.TargetProspectInventory > 0 ? settings.TargetProspectInventory : 200;
        var lowWatermark = settings.DiscoveryLowWatermark > 0 ? settings.DiscoveryLowWatermark : 100;
        var readyInventory = qualified;

        var discoveryBackoff = prospects.Count(p =>
            !ContactDiscoveryRules.HasUsableEmail(p)
            && p.NextResearchAt is DateTime nr && nr > nowUtc
            && !string.Equals(p.ContactDiscoveryStatus, ContactDiscoveryRules.DiscoveryNoPublicContact, StringComparison.OrdinalIgnoreCase));
        var noPublicContact = prospects.Count(p =>
            string.Equals(p.ContactDiscoveryStatus, ContactDiscoveryRules.DiscoveryNoPublicContact, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.ContactState, PartnerCrmLifecycle.NoPublicContact, StringComparison.OrdinalIgnoreCase));
        var researchDue = Math.Max(0, contactNeeded - discoveryBackoff - noPublicContact);

        var blockedBreakdown = BuildBlockedBreakdown(
            prospects, queue, settings, alreadyContactedQualified, discoveryBackoff, noPublicContact,
            dueFollowUps, futureFollowUps);

        var bottleneck = BuildCurrentBottleneck(
            qualified, sendableNow, inventoryDrafts, alreadyContactedQualified, contactNeeded, discoveryBackoff,
            noPublicContact, researchDue, dueFollowUps, remainingToday, settings, readyInventory, inventoryTarget,
            lowWatermark, readiness);
        var nextAction = BuildNextAutomaticAction(
            settings, sendableNow, inventoryDrafts, dueFollowUps, researchDue, discoveryBackoff, remainingToday, nowUtc,
            readyInventory, inventoryTarget, lowWatermark);

        var inventoryDeficit = Math.Max(0, inventoryTarget - readyInventory);
        var discoveryExpansionActive = readyInventory < lowWatermark
            || (settings.KeepPipelineFull && inventoryDeficit > 0);

        return new
        {
            northStars = new
            {
                newSignups,
                activatedUsers,
                payingCustomers,
                creditPurchases,
                revenueCents,
                // backward-compatible aliases
                customersAcquired = payingCustomers,
                activeUsersAcquired = activatedUsers,
                revenueAttributedCents = revenueCents,
                referralSignups = referralSignupSum,
            },
            funnel = new
            {
                discovered,
                contactable,
                // CURRENT: unsent + email + score>=threshold
                qualified,
                // Lifetime pipeline-qualified (includes already contacted)
                qualifiedLifetime = pipelineQualifiedLifetime,
                alreadyContactedQualified,
                autoEligible,
                inventoryDrafts,
                sendableNow,
                inventoryBlocked = readiness.Blocked,
                sendGateSkips = readiness.BlockedByReason,
                allInventoryGated = readiness.AllInventoryGated,
                initialReady = sendableNow,
                followUpsReady = dueFollowUps,
                sent = sentLifetime,
                sentToday,
                clicked,
                signedUp,
                activated,
                buyers,
                revenue = revenueCents,
                humanReview,
                // True counts even when AutomaticSending is on (no longer forced to autoEligible/0).
                approved,
                contactNeeded,
                drafts,
                awaitingApproval,
                scheduled,
                scheduledFollowUps,
                contacted,
                replied,
                interested,
                partners,
                discoveryBackoff,
                noPublicContact,
                researchDue,
                readyInventory,
                inventoryTarget,
                inventoryDeficit,
                discoveryLowWatermark = lowWatermark,
            },
            inventory = new
            {
                dailySendLimit = settings.DailyLimit,
                sentToday,
                remainingToday,
                totalProspects = discovered,
                contactable,
                needContact = contactNeeded,
                qualified,
                readyNow = sendableNow,
                inventoryDrafts,
                sendableNow,
                followUpsDue = dueFollowUps,
                readyInventory,
                inventoryTarget,
                inventoryDeficit,
                discoveryLowWatermark = lowWatermark,
                discoveryExpansionActive,
                lastDiscoveryMarketCursor = settings.LastDiscoveryMarketCursor,
            },
            funnelScopes = new
            {
                discovered = "current_inventory",
                contactable = "current_inventory",
                qualified = "current_unsent_email_score",
                autoEligible = "current_fo0_draft_or_approved_inventory",
                inventoryDrafts = "current_fo0_draft_or_approved_inventory",
                sendableNow = "fo0_inventory_passing_EvaluateSendGate",
                sent = "lifetime_queue_or_prospect",
                clicked = "lifetime_attributed",
                signedUp = "lifetime_attributed",
                activated = "lifetime_attributed",
                buyers = "lifetime_attributed",
            },
            conversionRates = new
            {
                discoveredToContactable = Rate(contactable, discovered),
                contactableToQualified = Rate(qualified, contactable),
                qualifiedToAutoEligible = Rate(autoEligible, qualified),
                qualifiedToSendable = Rate(sendableNow, qualified),
                // Rate sendable inventory → do not treat gated drafts as conversion failures
                autoEligibleToSent = sendableNow > 0 ? Rate(0, sendableNow) : 0d,
                sendableToSent = sendableNow > 0 ? Rate(0, sendableNow) : 0d,
                contactableToApproved = Rate(autoEligible, contactable),
                approvedToSent = 0d,
                sentToClicked = Rate(clicked, sentLifetime),
                clickedToSignedUp = Rate(signedUp, Math.Max(clicked, 1)),
                signedUpToActivated = Rate(activated, signedUp),
                activatedToBuyers = Rate(buyers, activated),
                // legacy
                discoveredToQualified = Rate(qualified, discovered),
                qualifiedToContacted = Rate(contacted, Math.Max(pipelineQualifiedLifetime, 1)),
                contactedToReplied = Rate(replied, contacted),
                repliedToInterested = Rate(interested, replied),
                interestedToPartner = Rate(partners, interested),
                draftToApproved = Rate(approved, drafts + approved),
            },
            blockedBreakdown,
            currentBottleneck = bottleneck,
            nextAutomaticAction = nextAction,
            todaysActions = new object[]
            {
                new { key = "sendable_now", label = "Sendable now (pass send gates)", count = sendableNow, filter = "fo0_sendable" },
                new { key = "inventory_drafts", label = "Inventory drafts (FO0)", count = inventoryDrafts, filter = "status=draft|approved" },
                new { key = "follow_ups", label = "Due follow-ups", count = dueFollowUps, filter = "status=scheduled" },
                new { key = "research", label = "Contact research due", count = researchDue, filter = "contactState=CONTACT_NEEDED" },
                new { key = "human_review", label = "Human review", count = humanReview, filter = "contactDiscoveryStatus=REVIEW_REQUIRED" },
                new { key = "replies", label = "Replies to handle", count = replied, filter = "acquisitionStatus=REPLIED" },
            },
            settings = new
            {
                settings.OutreachMode,
                settings.PauseAllOutreach,
                settings.ComplaintPause,
                settings.TestRecipientsOnly,
                settings.AutomaticSending,
                settings.DryRun,
                settings.DailyLimit,
                settings.SendQualifiedAutomatically,
                settings.KeepPipelineFull,
                settings.TargetProspectInventory,
                settings.DiscoveryLowWatermark,
                sentToday,
                remainingToday,
                lastAutomaticRunAt = settings.LastAutomaticRunAt,
                adminApprovalSends = true,
                sendEnabled = !settings.PauseAllOutreach,
            },
        };
    }

    static object BuildBlockedBreakdown(
        List<PartnerProspect> prospects,
        List<PartnerQueueItem> queue,
        PartnerOutreachSettingsRow settings,
        int alreadyContactedQualified,
        int discoveryBackoff,
        int noPublicContact,
        int dueFollowUps,
        int futureFollowUps)
    {
        var lowScore = prospects.Count(p =>
            ContactDiscoveryRules.HasUsableEmail(p)
            && (p.QualificationScore > 0 ? p.QualificationScore : p.AcquisitionScore)
                < PartnerOutreachRules.DefaultMinAcquisitionScore
            && p.LastContactedAt == null
            && !queue.Any(q =>
                string.Equals(q.ProspectId, p.ProspectId, StringComparison.Ordinal)
                && q.FollowUpNumber == 0
                && (q.SentAt != null || q.Status is "sent" or "delivered")));
        var draftMissing = prospects.Count(p =>
            ContactDiscoveryRules.HasUsableEmail(p)
            && (p.QualificationScore > 0 ? p.QualificationScore : p.AcquisitionScore)
                >= PartnerOutreachRules.DefaultMinAcquisitionScore
            && p.LastContactedAt == null
            && !queue.Any(q =>
                string.Equals(q.ProspectId, p.ProspectId, StringComparison.Ordinal)
                && q.FollowUpNumber == 0));
        return new
        {
            NO_PUBLIC_CONTACT = noPublicContact,
            DISCOVERY_BACKOFF = discoveryBackoff,
            INVALID_EMAIL = 0,
            NOT_QUALIFIED = lowScore,
            DRAFT_MISSING = draftMissing,
            ALREADY_CONTACTED = alreadyContactedQualified,
            COOLDOWN = 0,
            FOLLOW_UP_NOT_DUE = futureFollowUps,
            FOLLOW_UP_DUE = dueFollowUps,
            MAX_FOLLOWUPS = 0,
            REPLIED = prospects.Count(p => p.AcquisitionStatus == PartnerCrmLifecycle.AcqReplied),
            CONVERTED = prospects.Count(p =>
                PartnerCrmLifecycle.IsCustomerStatus(p.CustomerStatus) || p.ReferralSignups > 0),
            SUPPRESSED = 0,
            UNSUBSCRIBED = 0,
            BOUNCED = 0,
            COMPLAINT = 0,
            OTHER = 0,
            automaticSending = settings.AutomaticSending,
        };
    }

    static object BuildCurrentBottleneck(
        int qualified,
        int sendableNow,
        int inventoryDrafts,
        int alreadyContactedQualified,
        int contactNeeded,
        int discoveryBackoff,
        int noPublicContact,
        int researchDue,
        int dueFollowUps,
        int remainingToday,
        PartnerOutreachSettingsRow settings,
        int readyInventory = 0,
        int inventoryTarget = 200,
        int lowWatermark = 100,
        Fo0SendReadinessResult? readiness = null)
    {
        if (!settings.AutomaticSending || !settings.SendQualifiedAutomatically)
        {
            return new
            {
                code = "AUTOMATIC_DISABLED",
                summary = "Automatic sending is off — drafts will not SES-send on the schedule.",
                details = Array.Empty<object>(),
            };
        }
        if (settings.DryRun)
        {
            return new
            {
                code = "DRY_RUN",
                summary = "Dry run is on — automation will prepare but not deliver live SES mail.",
                details = Array.Empty<object>(),
            };
        }
        if (settings.PauseAllOutreach || settings.ComplaintPause)
        {
            return new
            {
                code = "SAFETY_PAUSED",
                summary = "Outreach is paused (manual or complaint safety).",
                details = Array.Empty<object>(),
            };
        }

        var details = new List<object>();
        var deficit = Math.Max(0, inventoryTarget - readyInventory);
        if (readyInventory < lowWatermark || deficit > 0)
            details.Add(new { reason = "LOW_INVENTORY", count = deficit });
        if (alreadyContactedQualified > 0)
            details.Add(new { reason = "ALREADY_CONTACTED", count = alreadyContactedQualified });
        if (discoveryBackoff > 0)
            details.Add(new { reason = "DISCOVERY_BACKOFF", count = discoveryBackoff });
        if (noPublicContact > 0)
            details.Add(new { reason = "NO_PUBLIC_CONTACT", count = noPublicContact });
        if (researchDue > 0)
            details.Add(new { reason = "CONTACT_DISCOVERY_REQUIRED", count = researchDue });
        if (qualified > 0 && inventoryDrafts == 0)
            details.Add(new { reason = "DRAFT_MISSING", count = qualified });
        if (inventoryDrafts > 0 && sendableNow == 0)
        {
            details.Add(new
            {
                reason = "INVENTORY_GATED",
                count = inventoryDrafts,
                blockedByReason = readiness?.BlockedByReason ?? new Dictionary<string, int>(),
            });
        }
        if (dueFollowUps > 0)
            details.Add(new { reason = "FOLLOW_UP_DUE", count = dueFollowUps });

        string summary;
        if (readyInventory < lowWatermark)
        {
            summary =
                $"LOW INVENTORY — ready {readyInventory}/{inventoryTarget} (low-watermark {lowWatermark}). " +
                "Automatic discovery expansion active. " +
                $"{sendableNow} sendable now ({inventoryDrafts} inventory drafts), {researchDue} contacts to research, {remainingToday} send capacity left today.";
        }
        else if (inventoryDrafts > 0 && sendableNow == 0)
        {
            var skipParts = readiness?.BlockedByReason?
                .OrderByDescending(kv => kv.Value)
                .Select(kv => $"{kv.Key}={kv.Value}")
                .ToList() ?? new List<string>();
            var skipText = skipParts.Count > 0 ? string.Join(", ", skipParts) : "send gates";
            summary =
                $"{inventoryDrafts} inventory drafts are intentionally gated ({skipText}); " +
                $"0 sendable now" +
                (dueFollowUps > 0 ? $"; {dueFollowUps} follow-ups due" : "") +
                (researchDue > 0 ? $"; {researchDue} contacts to research" : "") +
                $" ({remainingToday} send capacity left today). Not a send-path outage.";
        }
        else if (sendableNow == 0 && qualified == 0 && alreadyContactedQualified > 0)
        {
            summary =
                $"{alreadyContactedQualified} score-qualified contacts already received initial outreach; " +
                $"{sendableNow} sendable now" +
                (dueFollowUps > 0 ? $"; {dueFollowUps} follow-ups due" : "") +
                (researchDue > 0 ? $"; {researchDue} contacts to research" : "") +
                $" ({remainingToday} send capacity left today).";
        }
        else if (sendableNow == 0 && qualified > 0 && inventoryDrafts == 0)
        {
            summary =
                $"{qualified} qualified prospects, but {sendableNow} sendable — drafts not ready.";
        }
        else if (sendableNow == 0 && dueFollowUps == 0 && contactNeeded > 0)
        {
            summary =
                $"No sendable initial drafts. {contactNeeded} prospects need contacts " +
                $"({discoveryBackoff} in backoff, {noPublicContact} no public email, {researchDue} researchable now).";
        }
        else
        {
            summary =
                $"{sendableNow} sendable now ({inventoryDrafts} inventory drafts), {dueFollowUps} follow-ups due, {researchDue} contacts to research.";
        }

        string code;
        if (readyInventory < lowWatermark)
            code = "LOW_INVENTORY";
        else if (inventoryDrafts > 0 && sendableNow == 0 && dueFollowUps == 0)
            code = "INVENTORY_GATED";
        else if (sendableNow == 0 && dueFollowUps == 0)
            code = "NO_INITIAL_READY";
        else
            code = "RUNNING";

        return new
        {
            code,
            summary,
            details,
        };
    }

    static object BuildNextAutomaticAction(
        PartnerOutreachSettingsRow settings,
        int sendableNow,
        int inventoryDrafts,
        int dueFollowUps,
        int researchDue,
        int discoveryBackoff,
        int remainingToday,
        DateTime nowUtc,
        int readyInventory = 0,
        int inventoryTarget = 200,
        int lowWatermark = 100)
    {
        var nextRun = NextDailyAcquisitionRunUtc(nowUtc);
        var parts = new List<string>();
        var low = readyInventory < lowWatermark || (settings.KeepPipelineFull && readyInventory < inventoryTarget);
        if (low)
            parts.Add($"discover new prospects → research contacts → qualify → prepare drafts (ready {readyInventory}/{inventoryTarget})");
        if (dueFollowUps > 0) parts.Add($"send {dueFollowUps} due follow-up{(dueFollowUps == 1 ? "" : "s")}");
        if (sendableNow > 0) parts.Add($"send {Math.Min(sendableNow, remainingToday)} initial outreach");
        else if (inventoryDrafts > 0)
            parts.Add($"{inventoryDrafts} inventory drafts remain gated (duplicates/suppressions/cooldowns) — not scheduled to SES-send");
        if (!low && researchDue > 0) parts.Add($"research up to {Math.Min(researchDue, settings.ResearchContactsPerRun)} contacts");
        else if (!low && discoveryBackoff > 0) parts.Add($"wait on {discoveryBackoff} contact-discovery backoff(s)");
        if (!low && settings.AutoDiscoverProspects) parts.Add("replenish prospect inventory if capacity remains");
        if (parts.Count == 0) parts.Add("re-evaluate inventory (no sends currently due)");

        return new
        {
            at = nextRun,
            atEt = PartnerOutreachRules.ToEasternDate(nextRun).ToString("yyyy-MM-dd")
                + " ~10:05 AM ET (daily schedule)",
            summary = string.Join("; ", parts) + $" at {nextRun:yyyy-MM-dd HH:mm} UTC.",
            dueFollowUps,
            initialReady = sendableNow,
            sendableNow,
            inventoryDrafts,
            researchDue,
            remainingCapacity = remainingToday,
            readyInventory,
            inventoryTarget,
            discoveryExpansionActive = low,
            scheduler = "gettrainmate-partner-outreach-weekday",
            scheduleExpression = "cron(5 14,15 ? * * *)",
        };
    }

    /// <summary>Next daily 14:05/15:05 UTC fire of gettrainmate-partner-outreach-weekday (includes weekends).</summary>
    public static DateTime NextDailyAcquisitionRunUtc(DateTime nowUtc)
    {
        var cursor = nowUtc;
        for (var i = 0; i < 3; i++)
        {
            var day = cursor.Date;
            var slot = day.AddHours(14).AddMinutes(5);
            if (slot > nowUtc) return DateTime.SpecifyKind(slot, DateTimeKind.Utc);
            var slot2 = day.AddHours(15).AddMinutes(5);
            if (slot2 > nowUtc) return DateTime.SpecifyKind(slot2, DateTimeKind.Utc);
            cursor = day.AddDays(1);
        }
        return DateTime.SpecifyKind(nowUtc.Date.AddDays(1).AddHours(14).AddMinutes(5), DateTimeKind.Utc);
    }

    /// <summary>Obsolete name — use <see cref="NextDailyAcquisitionRunUtc"/>.</summary>
    public static DateTime NextWeekdayAcquisitionRunUtc(DateTime nowUtc) =>
        NextDailyAcquisitionRunUtc(nowUtc);

    public async Task<object> ListAcquisitionCustomersAsync()
    {
        var prospects = await ListProspectsAsync(null);
        var customers = prospects
            .Where(p =>
                PartnerCrmLifecycle.IsCustomerStatus(p.CustomerStatus)
                || p.ReferralSignups > 0
                || p.PaidCustomers > 0
                || p.DirectRevenueCents > 0)
            .OrderByDescending(p => p.FirstPurchaseAt ?? p.ActivatedAt ?? p.SignupAt ?? p.CreatedAt)
            .Select(p => new
            {
                p.ProspectId,
                p.OrganizationName,
                entityType = p.EntityType ?? PartnerCrmLifecycle.EntityOrganization,
                prospectType = p.ProspectType,
                source = p.DiscoverySource ?? p.EmailSource,
                campaignId = p.CampaignId,
                partnerCode = p.PartnerCode,
                customerStatus = p.CustomerStatus,
                acquisitionStatus = p.AcquisitionStatus,
                distributionStatus = p.DistributionStatus,
                partnershipStatus = p.PartnershipStatus,
                signupAt = p.SignupAt,
                activatedAt = p.ActivatedAt,
                firstPurchaseAt = p.FirstPurchaseAt,
                referralSignups = p.ReferralSignups,
                activatedUsers = p.ActivatedUsers,
                paidCustomers = p.PaidCustomers,
                directRevenueCents = p.DirectRevenueCents,
                attributedRevenueCents = p.AttributedRevenueCents,
                revenueCents = p.DirectRevenueCents + p.AttributedRevenueCents,
                country = p.Country,
                metro = p.Metro,
                city = p.City,
            })
            .ToList();
        return new { count = customers.Count, customers };
    }

    public async Task<object> GetProspectDetailAsync(string prospectId)
    {
        var p = await _db.LoadAsync<PartnerProspect>(prospectId) ?? throw new KeyNotFoundException("Prospect not found");
        PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
        var queue = (await ListQueueAsync(null))
            .Where(q => string.Equals(q.ProspectId, prospectId, StringComparison.Ordinal))
            .OrderByDescending(q => q.CreatedAt)
            .ToList();
        var draftOrApproved = queue
            .Where(q => q.FollowUpNumber == 0 && q.Status is "draft" or "approved" or "queued" or "sent" or "delivered" or "replied")
            .OrderByDescending(q => PartnerOutreachDedupe.QueueRank(q.Status))
            .ThenByDescending(q => q.CreatedAt)
            .FirstOrDefault();
        var nextAction = PartnerCrmLifecycle.ComputeNextAction(p, draftOrApproved);
        var timeline = PartnerCrmLifecycle.ParseTimeline(p);
        var whyNotSent = await WhyNotSentAsync(prospectId);
        return new
        {
            prospect = p,
            whyNotSent,
            nextAction,
            timeline,
            queueItems = queue,
        };
    }

    public async Task<object> GetOutreachSettingsAsync()
    {
        var s = await LoadSettingsAsync();
        var queue = await ListQueueAsync(null);
        var todayEt = PartnerOutreachRules.EasternNowDate();
        var sentToday = queue.Count(x => x.SentAt != null && PartnerOutreachRules.ToEasternDate(x.SentAt.Value) == todayEt);
        SesSendQuota? quota = null;
        try { quota = await _email.GetSendQuotaAsync(); } catch { /* report unavailable */ }
        var remaining = Math.Max(0, s.DailyLimit - sentToday);
        var sesRemaining = quota != null ? (int)Math.Floor(quota.Remaining24Hours) : (int?)null;
        return new
        {
            s.Id,
            s.OutreachMode,
            s.PauseAllOutreach,
            s.TestRecipientsOnly,
            s.TestRecipients,
            s.ProspectsPerRun,
            s.ResearchAttemptsPerRun,
            s.ResearchContactsPerRun,
            s.DraftsPerRun,
            s.KeepPipelineFull,
            s.TargetProspectInventory,
            s.DiscoveryLowWatermark,
            s.LastDiscoveryMarketCursor,
            s.ActiveContactDiscoveryJobId,
            s.ComplaintPause,
            s.SentCount,
            s.BounceCount,
            s.ComplaintCount,
            s.ReplyCount,
            s.ProductionBootstrapped,
            automaticSending = s.AutomaticSending,
            dryRun = s.DryRun,
            dailyLimit = s.DailyLimit,
            autoDiscoverProspects = s.AutoDiscoverProspects,
            autoDiscoverContacts = s.AutoDiscoverContacts,
            autoPrepareMessages = s.AutoPrepareMessages,
            followUpsEnabled = s.FollowUpsEnabled,
            sendQualifiedAutomatically = s.SendQualifiedAutomatically,
            sentToday,
            remaining,
            sesMax24HourSend = quota?.Max24HourSend,
            sesSentLast24Hours = quota?.SentLast24Hours,
            sesRemaining,
            effectiveRemaining = sesRemaining == null ? remaining : Math.Min(remaining, sesRemaining.Value),
            deliveredTracking = PartnerAudience.DeliveredTrackingStatus(Env("PARTNER_SES_CONFIGURATION_SET")),
            adminApprovalSends = !s.AutomaticSending,
            sendEnabled = !s.PauseAllOutreach && s.AutomaticSending,
            bounceHealth = await BounceHealthPayloadAsync(s, queue),
            bounceHealthAcknowledgedAt = s.BounceHealthAcknowledgedAt,
            bounceHealthAcknowledgedBy = s.BounceHealthAcknowledgedBy,
        };
    }

    async Task<object> BounceHealthPayloadAsync(PartnerOutreachSettingsRow settings, List<PartnerQueueItem>? queue = null)
    {
        queue ??= await ListQueueAsync(null);
        var snap = PartnerOutreachRules.EvaluateBounceHealth(
            queue,
            DateTime.UtcNow,
            settings.SentCount,
            settings.BounceCount,
            settings.BounceHealthAcknowledgedAt);
        var status = snap.Acknowledged && snap.RateUnsafe
            ? "acknowledged"
            : snap.Unsafe
                ? "paused"
                : "ok";
        return new
        {
            status,
            window = snap.Window,
            sampleSends = snap.SampleSends,
            sampleBounces = snap.SampleBounces,
            rate = Math.Round(snap.Rate, 4),
            ratePct = Math.Round(snap.Rate * 100, 2),
            threshold = snap.Threshold,
            thresholdPct = Math.Round(snap.Threshold * 100, 2),
            minSample = snap.MinSample,
            windowDays = snap.WindowDays,
            lastN = snap.LastN,
            unsafePause = snap.Unsafe,
            rateUnsafe = snap.RateUnsafe,
            acknowledged = snap.Acknowledged,
            acknowledgedAt = settings.BounceHealthAcknowledgedAt,
            acknowledgedBy = settings.BounceHealthAcknowledgedBy,
            lastBounceAt = snap.LastBounceAt,
            lifetimeSentCount = snap.LifetimeSentCount,
            lifetimeBounceCount = snap.LifetimeBounceCount,
            lifetimeRatePct = Math.Round(snap.LifetimeRate * 100, 2),
            queueBouncedCount = snap.QueueBouncedCount,
            clearHint = snap.Unsafe
                ? "Pause clears when the windowed bounce rate drops to 8% or below, or when you acknowledge this window. A newer bounce re-opens the pause."
                : snap.Acknowledged
                    ? "Acknowledged for the current bounce window. A newer bounce will pause again."
                    : "Windowed bounce rate is within threshold.",
        };
    }

    public async Task<object> UpdateOutreachSettingsAsync(PartnerOutreachSettingsPatch patch)
    {
        var s = await LoadSettingsAsync();
        if (!string.IsNullOrWhiteSpace(patch.OutreachMode))
        {
            var mode = patch.OutreachMode.Trim().ToLowerInvariant();
            if (mode is not ("off" or "test" or "live"))
                throw new InvalidOperationException("OutreachMode must be off, test, or live.");
            s.OutreachMode = mode;
        }
        if (patch.PauseAllOutreach.HasValue) s.PauseAllOutreach = patch.PauseAllOutreach.Value;
        if (patch.TestRecipientsOnly.HasValue) s.TestRecipientsOnly = patch.TestRecipientsOnly.Value;
        if (patch.TestRecipients != null)
            s.TestRecipients = patch.TestRecipients
                .Where(e => !string.IsNullOrWhiteSpace(e) && e.Contains('@'))
                .Select(e => e.Trim().ToLowerInvariant())
                .Distinct()
                .ToList();
        if (patch.ProspectsPerRun is > 0) s.ProspectsPerRun = patch.ProspectsPerRun.Value;
        if (patch.ResearchAttemptsPerRun is > 0) s.ResearchAttemptsPerRun = patch.ResearchAttemptsPerRun.Value;
        if (patch.ResearchContactsPerRun is > 0) s.ResearchContactsPerRun = patch.ResearchContactsPerRun.Value;
        if (patch.DraftsPerRun is > 0) s.DraftsPerRun = patch.DraftsPerRun.Value;
        if (patch.KeepPipelineFull.HasValue) s.KeepPipelineFull = patch.KeepPipelineFull.Value;
        if (patch.TargetProspectInventory is > 0)
            s.TargetProspectInventory = Math.Clamp(patch.TargetProspectInventory.Value, 10, 5000);
        if (patch.DiscoveryLowWatermark is > 0)
            s.DiscoveryLowWatermark = Math.Clamp(patch.DiscoveryLowWatermark.Value, 5, 5000);
        if (patch.LastDiscoveryMarketCursor is >= 0)
            s.LastDiscoveryMarketCursor = patch.LastDiscoveryMarketCursor.Value;
        if (patch.AutomaticSending.HasValue) s.AutomaticSending = patch.AutomaticSending.Value;
        if (patch.DryRun.HasValue) s.DryRun = patch.DryRun.Value;
        if (patch.DailyLimit is > 0)
            s.DailyLimit = PartnerOutreachRules.ClampDailyLimit(patch.DailyLimit.Value);
        if (patch.AutoDiscoverProspects.HasValue) s.AutoDiscoverProspects = patch.AutoDiscoverProspects.Value;
        if (patch.AutoDiscoverContacts.HasValue) s.AutoDiscoverContacts = patch.AutoDiscoverContacts.Value;
        if (patch.AutoPrepareMessages.HasValue) s.AutoPrepareMessages = patch.AutoPrepareMessages.Value;
        if (patch.FollowUpsEnabled.HasValue) s.FollowUpsEnabled = patch.FollowUpsEnabled.Value;
        if (patch.SendQualifiedAutomatically.HasValue)
            s.SendQualifiedAutomatically = patch.SendQualifiedAutomatically.Value;
        if (patch.AcknowledgeBounceHealth == true)
        {
            s.BounceHealthAcknowledgedAt = DateTime.UtcNow;
            s.BounceHealthAcknowledgedBy = "owner";
        }
        await _db.SaveAsync(s);
        return await GetOutreachSettingsAsync();
    }

    public async Task AttachWhyNotSentAsync(IEnumerable<PartnerProspect> prospects)
    {
        var list = prospects as IList<PartnerProspect> ?? prospects.ToList();
        if (list.Count == 0) return;
        var settings = await LoadSettingsAsync();
        var queue = await ListQueueAsync(null);
        var emails = list
            .Select(p => (p.Email ?? "").Trim().ToLowerInvariant())
            .Where(e => e.Contains('@'))
            .Distinct()
            .ToList();
        var suppressions = new Dictionary<string, PartnerSuppression>(StringComparer.OrdinalIgnoreCase);
        foreach (var email in emails)
        {
            var row = await _db.LoadAsync<PartnerSuppression>(email);
            if (row != null) suppressions[email] = row;
        }

        foreach (var p in list)
        {
            var email = (p.Email ?? "").Trim().ToLowerInvariant();
            suppressions.TryGetValue(email, out var suppress);
            var reason = suppress?.Reason ?? "";
            var alreadySent = queue.Any(q =>
                string.Equals(q.ProspectId, p.ProspectId, StringComparison.Ordinal)
                && (q.SentAt != null || q.Status is "sent" or "delivered" or "replied"));
            var hasDraft = queue.Any(q =>
                string.Equals(q.ProspectId, p.ProspectId, StringComparison.Ordinal)
                && q.FollowUpNumber == 0
                && q.Status is "draft" or "approved" or "approved_for_next_send");
            var nowUtc = DateTime.UtcNow;
            var followItems = queue.Where(q =>
                string.Equals(q.ProspectId, p.ProspectId, StringComparison.Ordinal)
                && q.FollowUpNumber > 0).ToList();
            var followUpDue = followItems.Any(q =>
                q.Status == "scheduled"
                && q.AllowAutomatedFollowUp
                && (q.ScheduledAt == null || q.ScheduledAt <= nowUtc));
            var followUpFuture = followItems.Any(q =>
                q.Status == "scheduled"
                && q.ScheduledAt is DateTime sat
                && sat > nowUtc);
            var maxFo = followItems.Count > 0 ? followItems.Max(q => q.FollowUpNumber) : 0;
            var maxReached = alreadySent && !followUpDue && !followUpFuture && maxFo >= 2
                && followItems.All(q => q.Status is "sent" or "delivered");
            // A due follow-up is the real state — report its actual gate outcome,
            // never DRAFT_MISSING (the FO0 heuristic below cannot see follow-up
            // rows, and the parent initial may be gone even though the follow-up
            // draft exists).
            if (followUpDue)
            {
                p.WhyNotSent = await DueFollowUpSkipReasonAsync(followItems, queue, settings);
                continue;
            }
            p.WhyNotSent = WhyNotSent.ForProspect(
                new PartnerProspectState
                {
                    HasUsableEmail = ContactDiscoveryRules.HasUsableEmail(p),
                    ContactDiscoveryStatus = p.ContactDiscoveryStatus,
                    EmailVerificationStatus = p.EmailVerificationStatus,
                    NextResearchAt = p.NextResearchAt,
                },
                hasDraft,
                alreadySent,
                reason is "opt_out" or "unsubscribe" or "list_unsubscribe",
                reason is "hard_bounce" or "bounce",
                reason == "complaint",
                reason is "manual" or "owner",
                settings.AutomaticSending && settings.SendQualifiedAutomatically,
                settings.DryRun,
                settings.PauseAllOutreach || settings.ComplaintPause,
                p.QualificationScore > 0 ? p.QualificationScore : p.AcquisitionScore,
                PartnerOutreachRules.DefaultMinAcquisitionScore,
                followUpDue,
                followUpFuture,
                maxReached);
        }
    }

    public async Task<List<PartnerThread>> ListThreadsAsync()
    {
        var all = await _db.ScanAsync<PartnerThread>(new List<ScanCondition>()).GetRemainingAsync();
        return all.OrderByDescending(t => t.LastMessageAt).ToList();
    }

    public async Task<object> ConvertToPartnerAsync(string prospectId, string actor)
    {
        var p = await _db.LoadAsync<PartnerProspect>(prospectId) ?? throw new KeyNotFoundException("Prospect not found");
        // Partnership only — does not convert customer status.
        p.CrmLifecycle = PartnerCrmLifecycle.Partner;
        p.Status = "partner";
        p.PartnershipStatus = PartnerCrmLifecycle.PartPartner;
        PartnerCrmLifecycle.AppendTimelineEvent(p, "partner", "Marked as partner (partnership only)", DateTime.UtcNow);
        PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
        await _db.SaveAsync(p);
        await CancelPendingFollowUpsAsync(prospectId, "partner_conversion");
        await TryAuditAsync(actor, "partner_outreach.convert_partner", "partner_prospect", prospectId, null,
            new { p.CrmLifecycle, p.PartnershipStatus });
        return new { p.ProspectId, p.CrmLifecycle, p.Status, p.PartnershipStatus, note = "partnership_only" };
    }

    public async Task<object> MarkInterestedAsync(string prospectId, string actor)
    {
        var p = await _db.LoadAsync<PartnerProspect>(prospectId) ?? throw new KeyNotFoundException("Prospect not found");
        p.CrmLifecycle = PartnerCrmLifecycle.Interested;
        p.Status = "interested";
        p.PartnershipStatus = PartnerCrmLifecycle.PartInterested;
        p.AcquisitionStatus = PartnerCrmLifecycle.AcqInterested;
        PartnerCrmLifecycle.AppendTimelineEvent(p, "interested", "Marked interested (partnership)", DateTime.UtcNow);
        PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
        await _db.SaveAsync(p);
        await TryAuditAsync(actor, "partner_outreach.mark_interested", "partner_prospect", prospectId, null,
            new { p.CrmLifecycle, p.PartnershipStatus, p.AcquisitionStatus });
        return new { p.ProspectId, p.CrmLifecycle, p.Status, p.PartnershipStatus, p.AcquisitionStatus };
    }

    public async Task<List<PartnerCampaign>> ListCampaignsAsync()
    {
        var stored = await _db.ScanAsync<PartnerCampaign>(new List<ScanCondition>()).GetRemainingAsync();
        var byId = stored.ToDictionary(c => c.CampaignId, StringComparer.OrdinalIgnoreCase);
        foreach (var seed in MarketCampaignCatalog.Candidates)
        {
            if (byId.ContainsKey(seed.CampaignId)) continue;
            byId[seed.CampaignId] = new PartnerCampaign
            {
                CampaignId = seed.CampaignId,
                Name = seed.DisplayName,
                DisplayName = seed.DisplayName,
                Country = seed.Country,
                Market = seed.Market,
                Status = PartnerCrmLifecycle.NormalizeCampaignStatus(seed.Status),
                PrimaryMode = seed.PrimaryMode,
                Timezone = seed.Timezone,
                Languages = seed.Languages.ToList(),
                FollowUpDays = new List<int> { 4, 9 },
                MaxFollowUps = 2,
            };
        }
        foreach (var row in byId.Values)
        {
            var role = string.Equals(row.CampaignId, Partner001Id, StringComparison.OrdinalIgnoreCase)
                ? "outreach"
                : "discovery";
            if (!string.Equals(row.CampaignRole, role, StringComparison.OrdinalIgnoreCase))
            {
                row.CampaignRole = role;
                try { await _db.SaveAsync(row); } catch { /* best-effort role stamp */ }
            }
        }
        return byId.Values
            .OrderBy(c => string.Equals(c.CampaignRole, "outreach", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(c => c.Status == "active" ? 0 : c.Status is "paused" ? 1 : 2)
            .ThenBy(c => c.DisplayName)
            .ToList();
    }

    public async Task<PartnerCampaign> SetCampaignStatusAsync(string campaignId, string status)
    {
        status = PartnerCrmLifecycle.NormalizeCampaignStatus(status);
        if (status is not ("active" or "paused" or "draft" or "completed" or "candidate"))
            throw new InvalidOperationException("Status must be draft, active, paused, or completed (candidate maps to draft).");
        if (status == "candidate") status = "draft";
        var all = await ListCampaignsAsync();
        // Soft portfolio size via MaxActiveMarkets / daily discovery+outreach limits — do not hard-block activation.
        var row = await _db.LoadAsync<PartnerCampaign>(campaignId)
            ?? all.FirstOrDefault(c => string.Equals(c.CampaignId, campaignId, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException("Campaign not found");
        row.CampaignId = campaignId;
        row.Status = status;
        if (row.FollowUpDays == null || row.FollowUpDays.Count == 0)
            row.FollowUpDays = new List<int> { 4, 9 };
        if (row.MaxFollowUps <= 0) row.MaxFollowUps = 2;
        if (row.DailyDiscoveryLimit <= 0) row.DailyDiscoveryLimit = 10;
        row.CampaignRole = string.Equals(campaignId, Partner001Id, StringComparison.OrdinalIgnoreCase)
            ? "outreach"
            : "discovery";
        if (row.DailyOutreachLimit <= 0) row.DailyOutreachLimit = 100;
        if (row.MinAcquisitionScore <= 0) row.MinAcquisitionScore = PartnerOutreachRules.DefaultMinAcquisitionScore;
        await _db.SaveAsync(row);
        return row;
    }

    public Task<object> DiscoverAsync(string? country, string? market, string? language, string? mode)
    {
        return Task.FromResult<object>(new
        {
            note = "Prefer POST /api/admin/partner-outreach/discovery/jobs for chunked discovery. POST /discover/automated remains for short sync/seedsOnly runs.",
            country,
            market,
            language,
            mode,
        });
    }

    public async Task<object> DedupeAsync(bool dryRun = false)
    {
        var prospects = await ListProspectsAsync(null);
        var queue = await ListQueueAsync(null);
        var removedProspects = new List<object>();
        var removedQueue = new List<object>();
        var keptProspects = new List<object>();

        var prospectGroups = prospects
            .GroupBy(PartnerOutreachDedupe.ProspectKey)
            .Where(g => g.Count() > 1)
            .ToList();

        foreach (var group in prospectGroups)
        {
            var keeper = PartnerOutreachDedupe.PickBestProspect(group);
            keptProspects.Add(new { keeper.ProspectId, keeper.OrganizationName, keeper.Email, keeper.Status });
            foreach (var dup in group.Where(p => p.ProspectId != keeper.ProspectId))
            {
                removedProspects.Add(new { dup.ProspectId, dup.OrganizationName, dup.Email, dup.Status });
                if (!dryRun)
                {
                    foreach (var q in queue.Where(x => x.ProspectId == dup.ProspectId))
                    {
                        // Never destroy send history or pending authorized follow-ups.
                        // A sent parent is the approval evidence its follow-ups rely
                        // on (see BuildGateAsync), and a scheduled follow-up is
                        // already-authorized work — deleting either revives the
                        // missing_parent_approval failure and loses sent history
                        // (the previous incident noted in PartnerOutreachDedupe).
                        // Spared rows are re-pointed at the keeper prospect so
                        // admin views (history, WhyNotSent) stay coherent.
                        if (PartnerOutreachDedupe.IsTerminalContactQueueStatus(q.Status)
                            || q.SentAt != null
                            || !string.IsNullOrWhiteSpace(q.SesMessageId)
                            || q.FollowUpNumber > 0)
                        {
                            q.ProspectId = keeper.ProspectId;
                            await _db.SaveAsync(q);
                            continue;
                        }
                        removedQueue.Add(new { q.QueueId, q.Recipient, q.Status, reason = "orphan_prospect" });
                        await _db.DeleteAsync(q);
                    }
                    await _db.DeleteAsync(dup);
                }
            }
        }

        var queueGroups = (dryRun ? queue : await ListQueueAsync(null))
            .GroupBy(PartnerOutreachDedupe.QueueKey)
            .Where(g => g.Count() > 1)
            .ToList();

        foreach (var group in queueGroups)
        {
            var keeper = PartnerOutreachDedupe.PickBestQueueItem(group);
            foreach (var dup in group.Where(q => q.QueueId != keeper.QueueId))
            {
                // Never destroy send/delivery history — only drop unsent duplicates.
                if (PartnerOutreachDedupe.IsTerminalContactQueueStatus(dup.Status)
                    || dup.SentAt != null
                    || !string.IsNullOrWhiteSpace(dup.SesMessageId))
                {
                    continue;
                }
                removedQueue.Add(new { dup.QueueId, dup.Recipient, dup.Status, reason = "duplicate_recipient" });
                if (!dryRun)
                    await _db.DeleteAsync(dup);
            }
        }

        // FO0 inventory that fails permanent EvaluateSendGate blocks — retire so Approvals/autoEligible stay honest.
        var settings = await LoadSettingsAsync();
        var queueSnapshot = dryRun ? queue : await ListQueueAsync(null);
        var readyAgain = queueSnapshot.Where(Fo0SendReadiness.IsInventoryDraft).OrderBy(q => q.CreatedAt).ToList();
        var retiredReady = new List<object>();
        var gatedSkipped = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in readyAgain)
        {
            var gate = await BuildGateAsync(item, settings, scheduled: false, allQueue: queueSnapshot);
            gate.AutomaticQualifiedSend = settings.AutomaticSending && settings.SendQualifiedAutomatically;
            gate.DryRun = false; // classify real sendability, not settings DryRun
            var code = PartnerOutreachRules.EvaluateSendGate(gate);
            if (code == null || !IsPermanentSendBlock(code)) continue;
            var reason = WhyNotSent.FromGateCode(code, gate);
            gatedSkipped[reason] = gatedSkipped.TryGetValue(reason, out var n) ? n + 1 : 1;
            retiredReady.Add(new
            {
                item.QueueId,
                item.Recipient,
                item.OrganizationName,
                reason = code,
                whyNotSent = reason,
            });
            if (!dryRun)
                await RetireUnsendableDraftAsync(item, code, "dedupe");
        }

        return new
        {
            dryRun,
            duplicateProspectGroups = prospectGroups.Count,
            prospectsRemoved = removedProspects.Count,
            queueRemoved = removedQueue.Count,
            readyDraftsRetired = retiredReady.Count,
            inventoryDraftsScanned = readyAgain.Count,
            gatedSkipped,
            keptProspects,
            removedProspects,
            removedQueue,
            retiredReady,
        };
    }

    public async Task<object> ResearchContactAsync(string prospectId, string actor, bool force = false)
    {
        var result = await DiscoverContactCoreAsync(prospectId, actor, force, dryRun: false);
        return LegacyResearchShape(result);
    }

    /// <summary>Shape the admin Prospects UI parses (apps/web/.../partnerOutreach/researchContact.ts).</summary>
    static object LegacyResearchShape(ContactDiscoveryResult r) => new
    {
        ok = r.Ok,
        found = r.Found,
        skipped = r.Skipped,
        reason = r.Reason,
        error = r.Error,
        message = r.Message,
        email = r.FoundEmail,
        prospectId = r.ProspectId,
        website = r.Website,
        researchAttempts = r.ResearchAttempts,
        contactabilityState = r.ContactabilityState,
        nextResearchAt = r.NextResearchAt,
        websiteStatus = r.WebsiteStatus,
        websiteDetail = r.Detail,
        reasonCode = r.ReasonCode,
        sourcesCheckedSummary = r.SourcesCheckedSummary,
        contactSourceUrl = r.SourceUrl,
        contactSourceType = r.SourceType,
        contactName = r.ContactName,
        confidence = r.Confidence,
        contactFormUrl = r.ContactFormUrl,
        status = r.Status,
        pendingReviewEmail = r.PendingReviewEmail,
        pagesChecked = r.PagesChecked,
        summary = r.Summary,
        draft = r.Draft,
    };

    public async Task<object> DiscoverContactAsync(string prospectId, string actor, bool force = true, bool dryRun = false) =>
        await DiscoverContactCoreAsync(prospectId, actor, force, dryRun);

    async Task<ContactDiscoveryResult> DiscoverContactCoreAsync(
        string prospectId,
        string actor,
        bool force,
        bool dryRun,
        PartnerDomainContactCache? cachedContact = null,
        TimeSpan? probeBudget = null)
    {
        var p = await _db.LoadAsync<PartnerProspect>(prospectId) ?? throw new KeyNotFoundException("Prospect not found");
        var now = DateTime.UtcNow;
        var result = new ContactDiscoveryResult
        {
            ProspectId = p.ProspectId,
            OrganizationName = p.OrganizationName,
            Website = p.Website,
            DryRun = dryRun,
            ResearchAttempts = p.ResearchAttempts,
            ContactabilityState = p.ContactabilityState,
            Status = p.ContactDiscoveryStatus ?? ContactDiscoveryRules.DiscoveryContactNeeded,
            NextResearchAt = p.NextResearchAt,
        };

        if (string.IsNullOrWhiteSpace(p.Website) || !Uri.TryCreate(p.Website, UriKind.Absolute, out var siteUri))
        {
            result.Ok = false;
            result.Reason = "no_website";
            result.Error = "no_website";
            result.Message = "Prospect has no website to research.";
            return result;
        }

        if (p.ResearchAttempts >= 5 && !force)
        {
            if (!ContactDiscoveryRules.HasUsableEmail(p))
            {
                p.ContactabilityState = p.ResearchAttempts >= 8
                    ? PartnerCrmLifecycle.ManualReview
                    : PartnerCrmLifecycle.NoPublicContact;
                p.ContactState = PartnerCrmLifecycle.ContactNeeded;
                p.ContactDiscoveryStatus = ContactDiscoveryRules.DiscoveryNoPublicContact;
            }
            p.NextResearchAt = null;
            if (!dryRun) await _db.SaveAsync(p);
            result.Ok = false;
            result.Skipped = true;
            result.Reason = "max_research_attempts";
            result.Status = p.ContactDiscoveryStatus ?? ContactDiscoveryRules.DiscoveryNoPublicContact;
            result.ContactabilityState = p.ContactabilityState;
            result.NextResearchAt = null;
            return result;
        }

        if (!force && p.NextResearchAt is DateTime next && next > now)
        {
            result.Ok = false;
            result.Skipped = true;
            result.Reason = "retry_later";
            result.NextResearchAt = next;
            return result;
        }

        if (ContactDiscoveryRules.CanReuseCachedContact(p, cachedContact, now))
        {
            result.FromCache = true;
            var cachedSignals = new ContactProbeSignals
            {
                WebsiteStatus = nameof(WebsiteProbeStatus.EmailFound),
                Email = cachedContact!.Email,
                SourceUrl = cachedContact.SourceUrl,
                SourceType = cachedContact.SourceType ?? "website_page",
                Confidence = ContactDiscoveryRules.ConfidenceHigh,
                ReasonCode = ContactDiscoveryReason.EmailFound,
                Detail = $"Reused cached contact for {cachedContact.Domain}.",
                VerifiedOnUtc = cachedContact.CheckedAt ?? now,
            };
            return await ApplyDiscoveredEmailAsync(p, actor, cachedSignals, result, dryRun, now);
        }

        p.ContactabilityState = PartnerCrmLifecycle.ContactResearching;
        p.ContactState = PartnerCrmLifecycle.ContactResearching;
        p.ContactDiscoveryStatus = ContactDiscoveryRules.DiscoveryResearching;
        p.ResearchAttempts++;
        p.LastResearchAt = now;
        p.LastContactResearchAt = now;
        if (!dryRun) await _db.SaveAsync(p);
        result.ResearchAttempts = p.ResearchAttempts;

        var probe = await ProbeWebsiteAsync(siteUri, prospectId, probeBudget ?? ContactDiscoveryRules.SingleProbeBudget);
        var signals = ContactDiscoveryRules.FromProbe(probe);
        result.WebsiteStatus = signals.WebsiteStatus;
        result.ReasonCode = signals.ReasonCode;
        result.Detail = signals.Detail;
        result.PagesChecked = signals.PagesChecked.ToList();
        result.PagesCheckedCount = signals.PagesCheckedCount;
        result.SourcesCheckedSummary = signals.SourcesCheckedSummary;

        if (signals.HasEmail && signals.Confidence == ContactDiscoveryRules.ConfidenceHigh)
            return await ApplyDiscoveredEmailAsync(p, actor, signals, result, dryRun, now);
        if (signals.HasEmail)
            return await ApplyPendingReviewAsync(p, actor, signals, result, dryRun, now);
        return await ApplyNoEmailOutcomeAsync(p, actor, signals, result, dryRun, now);
    }

    /// <summary>Probes under a time budget; a timeout or failure is reported as an unreachable site.</summary>
    async Task<WebsiteProbeResult> ProbeWebsiteAsync(Uri siteUri, string prospectId, TimeSpan budget)
    {
        using var cts = new CancellationTokenSource(budget);
        try
        {
            return await _contactVerifier.ProbeAsync(siteUri, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return new WebsiteProbeResult
            {
                Status = WebsiteProbeStatus.Unreachable,
                ReasonCode = ContactDiscoveryReason.Unreachable,
                Detail = $"Website probe stopped after {budget.TotalSeconds:0}s.",
                SampleUrl = siteUri.ToString(),
            };
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Website probe failed for {Id}", prospectId);
            return new WebsiteProbeResult
            {
                Status = WebsiteProbeStatus.Unreachable,
                ReasonCode = ContactDiscoveryReason.Unreachable,
                Detail = ex.Message,
                SampleUrl = siteUri.ToString(),
            };
        }
    }

    async Task<ContactDiscoveryResult> ApplyDiscoveredEmailAsync(
        PartnerProspect p,
        string actor,
        ContactProbeSignals signals,
        ContactDiscoveryResult result,
        bool dryRun,
        DateTime now)
    {
        var prospectId = p.ProspectId;
        // Contact accuracy: the email must belong to this prospect's own site (or be a mailto on it).
        // Mismatches are parked for admin review with the conflicting evidence — never attached,
        // never qualified, never drafted, and OfficialDomain is never taken from the email.
        var association = ContactDiscoveryRules.AssessEmailAssociation(
            signals.Email, p.Website, p.OfficialDomain, signals.SourceUrl, signals.SourceType);
        if (!association.Matches)
        {
            return await ApplyPendingReviewAsync(
                p, actor, ContactDiscoveryRules.AsReviewSignals(signals, association), result, dryRun, now);
        }
        // A prospect already contacted keeps that state: re-finding their public email must
        // not rewind them to "contactable" or mint a second initial draft (2026-11-20
        // duplicates — the sent FO0 rows are gone, the prospect record is the proof).
        var alreadyContacted = ContactDiscoveryRules.AlreadyContacted(p);
        p.Email = signals.Email!.Trim().ToLowerInvariant();
        p.SourceUrl = signals.SourceUrl ?? p.SourceUrl;
        p.ContactSourceUrl = signals.SourceUrl ?? p.ContactSourceUrl;
        p.ContactSourceType = signals.SourceType ?? "website_mailto";
        if (!string.IsNullOrWhiteSpace(signals.ContactName))
            p.ContactName = signals.ContactName;
        p.SourceVerifiedOn = signals.VerifiedOnUtc.ToString("yyyy-MM-dd");
        p.EmailVerifiedOn = signals.VerifiedOnUtc.ToString("yyyy-MM-dd");
        p.OfficialDomain = ContactDiscoveryRules.ResolveOfficialDomain(p.Website, p.OfficialDomain);
        p.EmailVerificationStatus = "verified_public";
        p.EmailSource = "public_listing";
        p.ContactState = PartnerCrmLifecycle.ContactFound;
        p.ContactabilityState = PartnerCrmLifecycle.ContactFound;
        p.ContactDiscoveryStatus = ContactDiscoveryRules.DiscoveryEmailFound;
        p.ContactConfidence = ContactDiscoveryRules.ConfidenceHigh;
        if (!string.IsNullOrWhiteSpace(signals.ContactFormUrl))
            p.ContactFormUrl = signals.ContactFormUrl;
        p.LastContactResearchAt = now;
        p.LastContactResearchSummary = ContactDiscoveryRules.BuildResearchSummary(signals, now);
        p.PendingReviewEmail = null;
        p.PendingReviewSourceUrl = null;
        p.PendingReviewConfidence = null;
        p.NextResearchAt = null;
        if (string.Equals(p.Status, "no_verified_public_email", StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.Status, "discovered", StringComparison.OrdinalIgnoreCase))
            p.Status = "prospect";
        p.CrmLifecycle ??= PartnerCrmLifecycle.Qualified;
        if (p.CrmLifecycle == PartnerCrmLifecycle.New)
            p.CrmLifecycle = PartnerCrmLifecycle.Qualified;

        var scored = AutomatedMarketDiscoveryService.ScoreProspect(new DiscoveredOrganization
        {
            OrganizationName = p.OrganizationName,
            OrganizationType = p.OrganizationType,
            DiscoverySource = p.DiscoverySource ?? "",
            Market = p.Metro ?? p.City ?? "",
        }, hasEmail: true);
        p.AcquisitionScore = scored.AcquisitionScore;
        p.AudienceFitScore = scored.AudienceFitScore;
        p.MarketRelevanceScore = scored.MarketRelevanceScore;
        p.CommunityFitScore = scored.CommunityFitScore;
        p.ContactQualityScore = scored.ContactQualityScore;
        p.ContactabilityScore = scored.ContactQualityScore;
        p.HistoricalCategoryScore = scored.HistoricalCategoryScore;
        p.ScoreExplanation = scored.ScoreExplanation;
        p.FitScore = scored.AcquisitionScore;
        p.ProspectKind ??= PartnerCrmLifecycle.NormalizeProspectKind(p.OrganizationType);
        p.LastEvaluatedAt = now;
        if (!alreadyContacted)
            p.AcquisitionStatus = PartnerCrmLifecycle.AcqContactable;
        PartnerCrmLifecycle.AppendTimelineEvent(p, "contact_found", "Public contact verified", now,
            new { p.Email, p.ContactSourceUrl, confidence = ContactDiscoveryRules.ConfidenceHigh, fromCache = result.FromCache });
        PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);

        result.Ok = true;
        result.Found = true;
        result.FoundEmail = p.Email;
        result.SourceUrl = p.ContactSourceUrl;
        result.SourceType = p.ContactSourceType;
        result.ContactName = p.ContactName;
        result.Confidence = ContactDiscoveryRules.ConfidenceHigh;
        result.ContactFormUrl = p.ContactFormUrl;
        result.Status = ContactDiscoveryRules.DiscoveryEmailFound;
        result.Reason = ContactDiscoveryRules.ReasonContactFound;
        result.Message = ContactDiscoveryRules.MessageFor(signals);
        result.Summary = p.LastContactResearchSummary;
        result.Detail = signals.Detail;
        result.ResearchAttempts = p.ResearchAttempts;
        result.ContactabilityState = p.ContactabilityState;
        result.NextResearchAt = null;
        result.PendingReviewEmail = null;

        if (dryRun)
        {
            result.WouldSave = new
            {
                email = p.Email,
                emailSource = p.EmailSource,
                contactSourceUrl = p.ContactSourceUrl,
                contactSourceType = p.ContactSourceType,
                contactDiscoveryStatus = p.ContactDiscoveryStatus,
                contactConfidence = p.ContactConfidence,
                contactabilityState = p.ContactabilityState,
                acquisitionStatus = p.AcquisitionStatus,
                acquisitionScore = p.AcquisitionScore,
                lastContactResearchSummary = p.LastContactResearchSummary,
            };
            return result;
        }

        await _db.SaveAsync(p);

        if (!alreadyContacted && MarketCampaignCatalog.IsApprovedOutreachLanguage(p.CampaignLanguage))
        {
            try
            {
                result.Draft = await CreateDraftAndQueuePreviewAsync(p.ProspectId, p.CampaignId ?? "");
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "Draft after research skipped for {Id}", prospectId);
            }
        }

        await TryAuditAsync(actor, "partner_outreach.contact_email_found", "partner_prospect", prospectId, null,
            new
            {
                type = "CONTACT_EMAIL_FOUND",
                found = true,
                p.Email,
                p.ContactSourceUrl,
                confidence = ContactDiscoveryRules.ConfidenceHigh,
                fromCache = result.FromCache,
                p.ResearchAttempts,
            });
        return result;
    }

    /// <summary>
    /// Medium-confidence candidate (typically an off-domain address): parked for admin accept/reject.
    /// Any existing email is left untouched.
    /// </summary>
    async Task<ContactDiscoveryResult> ApplyPendingReviewAsync(
        PartnerProspect p,
        string actor,
        ContactProbeSignals signals,
        ContactDiscoveryResult result,
        bool dryRun,
        DateTime now)
    {
        var prospectId = p.ProspectId;
        p.PendingReviewEmail = signals.Email!.Trim().ToLowerInvariant();
        p.PendingReviewSourceUrl = signals.SourceUrl;
        p.PendingReviewConfidence = signals.Confidence;
        p.ContactDiscoveryStatus = ContactDiscoveryRules.DiscoveryReviewRequired;
        p.ContactConfidence = signals.Confidence;
        if (!string.IsNullOrWhiteSpace(signals.ContactFormUrl))
            p.ContactFormUrl = signals.ContactFormUrl;
        p.LastContactResearchAt = now;
        p.LastContactResearchSummary = ContactDiscoveryRules.BuildResearchSummary(signals, now);
        p.LastEvaluatedAt = now;
        p.NextResearchAt = null;
        if (ContactDiscoveryRules.HasUsableEmail(p))
        {
            p.ContactState = PartnerCrmLifecycle.ContactFound;
            p.ContactabilityState = PartnerCrmLifecycle.ContactFound;
        }
        else
        {
            p.ContactState = PartnerCrmLifecycle.ContactNeeded;
            p.ContactabilityState = PartnerCrmLifecycle.ManualReview;
        }
        PartnerCrmLifecycle.AppendTimelineEvent(
            p,
            "contact_review_required",
            $"Contact candidate needs review: {p.PendingReviewEmail}",
            now,
            new
            {
                pendingReviewEmail = p.PendingReviewEmail,
                sourceUrl = p.PendingReviewSourceUrl,
                confidence = p.PendingReviewConfidence,
                website = p.Website,
            });

        result.Ok = true;
        result.Found = false;
        result.Status = ContactDiscoveryRules.DiscoveryReviewRequired;
        result.Reason = ContactDiscoveryRules.ReasonReviewRequired;
        result.Message = ContactDiscoveryRules.MessageFor(signals);
        result.Summary = p.LastContactResearchSummary;
        result.PendingReviewEmail = p.PendingReviewEmail;
        result.SourceUrl = p.PendingReviewSourceUrl;
        result.SourceType = signals.SourceType;
        result.ContactName = signals.ContactName;
        result.Confidence = signals.Confidence;
        result.ContactFormUrl = p.ContactFormUrl;
        result.ContactabilityState = p.ContactabilityState;
        result.NextResearchAt = null;

        if (dryRun)
        {
            result.WouldSave = new
            {
                pendingReviewEmail = p.PendingReviewEmail,
                pendingReviewSourceUrl = p.PendingReviewSourceUrl,
                pendingReviewConfidence = p.PendingReviewConfidence,
                contactDiscoveryStatus = p.ContactDiscoveryStatus,
                contactabilityState = p.ContactabilityState,
                lastContactResearchSummary = p.LastContactResearchSummary,
            };
            return result;
        }

        await _db.SaveAsync(p);
        await TryAuditAsync(actor, "partner_outreach.contact_review_required", "partner_prospect", prospectId, null,
            new
            {
                type = "CONTACT_REVIEW_REQUIRED",
                pendingReviewEmail = p.PendingReviewEmail,
                p.PendingReviewSourceUrl,
                p.PendingReviewConfidence,
                p.ResearchAttempts,
            });
        return result;
    }

    /// <summary>No usable email: records a contact form when present, otherwise progresses toward NO_PUBLIC_CONTACT.</summary>
    async Task<ContactDiscoveryResult> ApplyNoEmailOutcomeAsync(
        PartnerProspect p,
        string actor,
        ContactProbeSignals signals,
        ContactDiscoveryResult result,
        bool dryRun,
        DateTime now)
    {
        var prospectId = p.ProspectId;
        var keepsExistingEmail = ContactDiscoveryRules.HasUsableEmail(p);
        var status = keepsExistingEmail
            ? ContactDiscoveryRules.StatusForExistingEmail(p)
            : ContactDiscoveryRules.DiscoveryStatusFor(signals, p.ResearchAttempts);
        var reason = ContactDiscoveryRules.ReasonFor(signals);
        var summary = ContactDiscoveryRules.BuildResearchSummary(signals, now);

        p.ContactDiscoveryStatus = status;
        p.LastContactResearchAt = now;
        p.LastContactResearchSummary = summary;
        p.LastEvaluatedAt = now;
        p.NextResearchAt = keepsExistingEmail
            ? null
            : ContactDiscoveryRules.NextResearchAtFor(status, p.ResearchAttempts, now);
        if (signals.HasContactForm)
            p.ContactFormUrl = signals.ContactFormUrl;

        if (keepsExistingEmail)
        {
            // The stored contact stands; this run only records what was checked.
            p.ContactState = PartnerCrmLifecycle.ContactFound;
            p.ContactabilityState = PartnerCrmLifecycle.ContactFound;
        }
        else if (signals.HasContactForm)
        {
            // A live contact form is still a usable channel — do not mark the org as having no contact.
            p.ContactState = PartnerCrmLifecycle.ContactNeeded;
            p.ContactConfidence = ContactDiscoveryRules.ConfidenceMedium;
            p.ContactabilityState = PartnerCrmLifecycle.ManualReview;
            p.ContactabilityScore = Math.Max(p.ContactabilityScore, 30);
        }
        else
        {
            p.ContactState = PartnerCrmLifecycle.ContactNeeded;
            p.ContactConfidence = ContactDiscoveryRules.ConfidenceLow;
            p.ContactabilityState = status == ContactDiscoveryRules.DiscoveryNoPublicContact
                ? PartnerCrmLifecycle.NoPublicContact
                : PartnerCrmLifecycle.RetryLater;
            p.EmailVerificationStatus = "no_verified_public_email";
            p.Status = "no_verified_public_email";
            p.ContactabilityScore = 0;
            p.ContactQualityScore = 0;
        }

        PartnerCrmLifecycle.AppendTimelineEvent(
            p,
            reason,
            signals.Detail ?? ContactDiscoveryRules.MessageFor(signals),
            now,
            new
            {
                websiteStatus = signals.WebsiteStatus,
                website = p.Website,
                contactFormUrl = p.ContactFormUrl,
                pagesChecked = signals.PagesCheckedCount,
                p.ResearchAttempts,
            });

        result.Ok = true;
        result.Found = false;
        result.Status = status;
        result.Reason = reason;
        result.Message = ContactDiscoveryRules.MessageFor(signals);
        result.Summary = summary;
        result.ContactFormUrl = p.ContactFormUrl;
        result.ContactabilityState = p.ContactabilityState;
        result.NextResearchAt = p.NextResearchAt;

        if (dryRun)
        {
            result.WouldSave = new
            {
                contactDiscoveryStatus = p.ContactDiscoveryStatus,
                contactFormUrl = p.ContactFormUrl,
                contactabilityState = p.ContactabilityState,
                emailVerificationStatus = p.EmailVerificationStatus,
                nextResearchAt = p.NextResearchAt,
                lastContactResearchSummary = p.LastContactResearchSummary,
            };
            return result;
        }

        await _db.SaveAsync(p);
        var auditType = signals.HasContactForm
            ? "CONTACT_FORM_FOUND"
            : status == ContactDiscoveryRules.DiscoveryNoPublicContact
                ? "CONTACT_NO_PUBLIC_CONTACT"
                : "CONTACT_NOT_FOUND";
        await TryAuditAsync(
            actor,
            "partner_outreach." + auditType.ToLowerInvariant(),
            "partner_prospect",
            prospectId,
            null,
            new
            {
                type = auditType,
                found = false,
                reason,
                websiteStatus = signals.WebsiteStatus,
                websiteDetail = signals.Detail,
                contactFormUrl = p.ContactFormUrl,
                summary,
                p.ResearchAttempts,
                p.ContactabilityState,
                p.NextResearchAt,
            });
        return result;
    }

    public async Task<object> ResearchContactsBulkAsync(IEnumerable<string> prospectIds, string actor, int max = 20, bool force = false, DateTime? deadline = null)
    {
        var ids = (prospectIds ?? Array.Empty<string>())
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .Take(Math.Clamp(max, 1, 50))
            .ToList();
        var results = new List<object>();
        foreach (var id in ids)
        {
            if (deadline is DateTime stop && DateTime.UtcNow >= stop)
            {
                results.Add(new { ok = true, prospectId = id, skipped = true, reason = "deadline" });
                break;
            }
            try
            {
                results.Add(await ResearchContactAsync(id, actor, force));
            }
            catch (Exception ex)
            {
                results.Add(new { ok = false, prospectId = id, error = ex.Message });
            }
        }
        return new { researched = results.Count, results };
    }

    public async Task<object> ResearchContactNeededBatchAsync(int max, string actor, DateTime? deadline = null)
    {
        max = Math.Clamp(max <= 0 ? 10 : max, 1, 50);
        var prospects = await ListProspectsAsync(null);
        var now = DateTime.UtcNow;
        var candidates = prospects
            .Where(p => !string.IsNullOrWhiteSpace(p.Website))
            .Where(p => string.IsNullOrWhiteSpace(p.Email) || !p.Email.Contains('@'))
            .Where(p =>
            {
                if (p.NextResearchAt is DateTime next && next > now) return false;
                if (p.ResearchAttempts >= 5) return false;
                var discovery = (p.ContactDiscoveryStatus ?? "").ToUpperInvariant();
                if (discovery is ContactDiscoveryRules.DiscoveryEmailFound
                    or ContactDiscoveryRules.DiscoveryReviewRequired
                    or ContactDiscoveryRules.DiscoveryContactFormFound
                    or ContactDiscoveryRules.DiscoveryManualContact)
                    return false;
                var state = (p.ContactabilityState ?? p.ContactState ?? "").ToUpperInvariant();
                if (state is PartnerCrmLifecycle.ContactFound) return false;
                if (state is PartnerCrmLifecycle.ManualReview) return false;
                // Allow NO_PUBLIC_CONTACT only after progressive cooldown (NextResearchAt elapsed).
                if (state is PartnerCrmLifecycle.NoPublicContact
                    || discovery == ContactDiscoveryRules.DiscoveryNoPublicContact)
                {
                    return p.NextResearchAt is DateTime due && due <= now;
                }
                return state is "" or PartnerCrmLifecycle.ContactNeeded or PartnerCrmLifecycle.RetryLater
                    or PartnerCrmLifecycle.ContactUnknown or PartnerCrmLifecycle.ContactResearching
                    || discovery == ContactDiscoveryRules.DiscoveryContactNeeded
                    || p.Status == "no_verified_public_email";
            })
            // Prefer never-researched inventory over repeated backoff retries.
            .OrderBy(p => p.ResearchAttempts)
            .ThenBy(p => p.NextResearchAt ?? DateTime.MinValue)
            .ThenBy(p => p.FirstDiscoveredAt ?? p.CreatedAt)
            .Take(max)
            .Select(p => p.ProspectId)
            .ToList();

        var result = await ResearchContactsBulkAsync(candidates, actor, max, force: false, deadline);
        if (candidates.Count > 0)
        {
            try
            {
                var s = await LoadSettingsAsync();
                s.LastContactResearchCursor = candidates[^1];
                s.LastAutomaticRunAt = now;
                await _db.SaveAsync(s);
            }
            catch { /* continuation stamp is best-effort */ }
        }
        return result;
    }

    public async Task<object> DiscoverContactsBatchAsync(DiscoverContactsBatchRequest req, string actor)
    {
        req ??= new DiscoverContactsBatchRequest();
        var max = ContactDiscoveryRules.ClampBatchMax(req.Max);
        var now = DateTime.UtcNow;
        var explicitIds = (req.ProspectIds ?? Array.Empty<string>())
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var all = await ListProspectsAsync(null);
        List<PartnerProspect> eligible;
        if (explicitIds.Count > 0)
        {
            var byId = all
                .GroupBy(x => x.ProspectId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            eligible = explicitIds.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
        }
        else
        {
            eligible = all
                .Where(p => ContactDiscoveryRules.IsBatchCandidate(p, req.FilterMissingOnly, req.Force, now))
                .OrderBy(p => p.ResearchAttempts)
                .ThenBy(p => p.LastContactResearchAt ?? DateTime.MinValue)
                .ToList();
        }

        var batch = eligible.Take(max).ToList();

        await TryAuditAsync(actor, "partner_outreach.contact_discovery_started", "partner_prospect", null, null,
            new
            {
                type = "CONTACT_DISCOVERY_STARTED",
                eligible = eligible.Count,
                processing = batch.Count,
                max,
                req.DryRun,
                req.Force,
                req.FilterMissingOnly,
            });

        var results = new List<ContactDiscoveryResult>();
        int emailsFound = 0, formsFound = 0, reviewRequired = 0, noContact = 0, errors = 0, cacheHits = 0;
        var deadline = now.Add(ContactDiscoveryRules.BatchRunBudget);
        var timedOut = false;

        // Sequential on purpose: keeps each run inside the API Gateway timeout and polite to sites.
        foreach (var prospect in batch)
        {
            if (DateTime.UtcNow >= deadline)
            {
                timedOut = true;
                break;
            }

            try
            {
                var cached = await LoadDomainContactCacheAsync(prospect.Website);
                var r = await DiscoverContactCoreAsync(
                    prospect.ProspectId,
                    actor,
                    req.Force,
                    req.DryRun,
                    cached,
                    ContactDiscoveryRules.BatchProbeBudget);
                results.Add(r);

                if (r.FromCache) cacheHits++;
                if (r.Found && r.Status == ContactDiscoveryRules.DiscoveryEmailFound) emailsFound++;
                else if (r.Status == ContactDiscoveryRules.DiscoveryReviewRequired) reviewRequired++;
                else if (r.Status == ContactDiscoveryRules.DiscoveryContactFormFound) formsFound++;
                else if (r.Status == ContactDiscoveryRules.DiscoveryNoPublicContact) noContact++;

                if (!req.DryRun && !r.FromCache) await SaveDomainContactCacheAsync(prospect.Website, r);
            }
            catch (Exception ex)
            {
                errors++;
                _log.LogDebug(ex, "Contact discovery failed for {Id}", prospect.ProspectId);
                results.Add(new ContactDiscoveryResult
                {
                    Ok = false,
                    ProspectId = prospect.ProspectId,
                    OrganizationName = prospect.OrganizationName,
                    Website = prospect.Website,
                    DryRun = req.DryRun,
                    Error = ex.Message,
                    Message = ex.Message,
                });
            }
        }

        return new
        {
            ok = true,
            dryRun = req.DryRun,
            processed = results.Count,
            emailsFound,
            formsFound,
            reviewRequired,
            noContact,
            errors,
            cacheHits,
            remaining = Math.Max(0, eligible.Count - results.Count),
            eligible = eligible.Count,
            stoppedEarly = timedOut,
            results = results.Select(r => new
            {
                prospectId = r.ProspectId,
                organizationName = r.OrganizationName,
                website = r.Website,
                found = r.Found,
                skipped = r.Skipped,
                dryRun = r.DryRun,
                fromCache = r.FromCache,
                foundEmail = r.FoundEmail,
                contactFormUrl = r.ContactFormUrl,
                confidence = r.Confidence,
                sourceUrl = r.SourceUrl,
                sourceType = r.SourceType,
                status = r.Status,
                websiteStatus = r.WebsiteStatus,
                reasonCode = r.ReasonCode,
                pagesChecked = r.PagesChecked,
                pagesCheckedCount = r.PagesCheckedCount,
                sourcesCheckedSummary = r.SourcesCheckedSummary,
                detail = r.Detail,
                reason = r.Reason,
                message = r.Message,
                error = r.Error,
                summary = r.Summary,
                researchAttempts = r.ResearchAttempts,
                contactabilityState = r.ContactabilityState,
                nextResearchAt = r.NextResearchAt,
                pendingReviewEmail = r.PendingReviewEmail,
                draft = r.Draft,
                wouldSave = r.WouldSave,
            }),
        };
    }

    public async Task<List<string>> ListContactDiscoveryCandidateIdsAsync(
        IEnumerable<string>? prospectIds,
        bool filterMissingOnly,
        bool force,
        int? max)
    {
        var clampMax = ContactDiscoveryRules.ClampBatchMax(max ?? 200);
        var now = DateTime.UtcNow;
        var explicitIds = (prospectIds ?? Array.Empty<string>())
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var all = await ListProspectsAsync(null);
        List<PartnerProspect> eligible;
        if (explicitIds.Count > 0)
        {
            var byId = all
                .GroupBy(x => x.ProspectId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            eligible = explicitIds.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
        }
        else
        {
            eligible = all
                .Where(p => ContactDiscoveryRules.IsBatchCandidate(p, filterMissingOnly, force, now))
                .OrderBy(p => p.ResearchAttempts)
                .ThenBy(p => p.LastContactResearchAt ?? DateTime.MinValue)
                .ToList();
        }

        return eligible.Take(clampMax).Select(p => p.ProspectId).ToList();
    }

    public Task<ContactDiscoveryResult> DiscoverContactForJobAsync(string prospectId, string actor, bool force = true) =>
        DiscoverContactCoreAsync(prospectId, actor, force, dryRun: false, probeBudget: ContactDiscoveryRules.BatchProbeBudget);

    public async Task<object> GetPipelineCountersAsync()
    {
        var prospects = await ListProspectsAsync(null);
        var queue = await ListQueueAsync(null);

        var emailsFound = prospects.Count(p =>
            ContactDiscoveryRules.HasUsableEmail(p)
            || string.Equals(p.ContactDiscoveryStatus, ContactDiscoveryRules.DiscoveryEmailFound, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.ContactDiscoveryStatus, ContactDiscoveryRules.DiscoveryManualContact, StringComparison.OrdinalIgnoreCase));
        var contactForms = prospects.Count(p =>
            !string.IsNullOrWhiteSpace(p.ContactFormUrl)
            || string.Equals(p.ContactDiscoveryStatus, ContactDiscoveryRules.DiscoveryContactFormFound, StringComparison.OrdinalIgnoreCase));
        var needContact = prospects.Count(p =>
            !ContactDiscoveryRules.HasUsableEmail(p)
            && (string.IsNullOrWhiteSpace(p.ContactDiscoveryStatus)
                || p.ContactDiscoveryStatus is ContactDiscoveryRules.DiscoveryContactNeeded
                    or ContactDiscoveryRules.DiscoveryResearching
                    or ContactDiscoveryRules.DiscoveryNoPublicContact
                || string.Equals(p.ContactabilityState, PartnerCrmLifecycle.ContactNeeded, StringComparison.OrdinalIgnoreCase)
                || string.Equals(p.ContactState, PartnerCrmLifecycle.ContactNeeded, StringComparison.OrdinalIgnoreCase)));
        var readyToReview = queue.Count(q =>
            string.Equals(q.Status, "draft", StringComparison.OrdinalIgnoreCase));
        var approved = queue.Count(q =>
            string.Equals(q.Status, "approved", StringComparison.OrdinalIgnoreCase)
            || string.Equals(q.Status, "queued", StringComparison.OrdinalIgnoreCase)
            || string.Equals(q.Status, "scheduled", StringComparison.OrdinalIgnoreCase));
        var sentToday = queue.Count(q =>
            q.SentAt is DateTime sent && PartnerOutreachRules.ToEasternDate(sent) == PartnerOutreachRules.EasternNowDate());
        var sent7d = queue.Count(q =>
            q.SentAt is DateTime sent && sent.ToUniversalTime() >= DateTime.UtcNow.AddDays(-7));
        var sentLifetime = queue.Count(q =>
            q.SentAt != null
            || string.Equals(q.Status, "sent", StringComparison.OrdinalIgnoreCase)
            || string.Equals(q.Status, "delivered", StringComparison.OrdinalIgnoreCase)
            || string.Equals(q.Status, "replied", StringComparison.OrdinalIgnoreCase));
        var isPartner = (PartnerProspect p) =>
            string.Equals(p.CrmLifecycle, PartnerCrmLifecycle.Partner, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.PartnershipStatus, PartnerCrmLifecycle.PartPartner, StringComparison.OrdinalIgnoreCase);
        var partnersLifetime = prospects.Count(isPartner);
        // No PartneredAt is stored; CreatedAt in the last 7 days is the conservative 7d window.
        var partners7d = prospects.Count(p => isPartner(p) && p.CreatedAt.ToUniversalTime() >= DateTime.UtcNow.AddDays(-7));
        var attributedSignupsLifetime = prospects.Sum(p => p.ReferralSignups);
        var attributedSignups7d = prospects
            .Where(p => p.SignupAt is DateTime signup && signup.ToUniversalTime() >= DateTime.UtcNow.AddDays(-7))
            .Sum(p => Math.Max(p.ReferralSignups, 1));
        var customers = prospects.Count(p =>
            p.PaidCustomers > 0
            || p.DirectRevenueCents > 0
            || p.FirstPurchaseAt != null
            || string.Equals(p.CustomerStatus, PartnerCrmLifecycle.CustPaying, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.CustomerStatus, "PAYING_CUSTOMER", StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.AcquisitionStatus, PartnerCrmLifecycle.AcqConverted, StringComparison.OrdinalIgnoreCase));

        var settings = await LoadSettingsAsync();
        var eligibleUnsent = prospects.Count(p =>
            ContactDiscoveryRules.HasUsableEmail(p)
            && !string.Equals(p.AcquisitionStatus, PartnerCrmLifecycle.AcqSent, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(p.EmailState, "SENT", StringComparison.OrdinalIgnoreCase)
            && p.LastContactedAt == null);
        var inventoryTarget = settings.TargetProspectInventory > 0 ? settings.TargetProspectInventory : 200;
        var lowWatermark = settings.DiscoveryLowWatermark > 0 ? settings.DiscoveryLowWatermark : 100;
        var readyInventory = prospects.Count(p =>
            ContactDiscoveryRules.HasUsableEmail(p)
            && (p.QualificationScore >= PartnerOutreachRules.DefaultMinAcquisitionScore
                || p.AcquisitionScore >= PartnerOutreachRules.DefaultMinAcquisitionScore)
            && p.LastContactedAt == null
            && !queue.Any(q =>
                string.Equals(q.ProspectId, p.ProspectId, StringComparison.Ordinal)
                && q.FollowUpNumber == 0
                && (q.SentAt != null || q.Status is "sent" or "delivered" or "replied")));

        var fo0 = await ClassifyFo0SendReadinessAsync(queue, settings);

        return new
        {
            prospects = prospects.Count,
            emailsFound,
            contactForms,
            needContact,
            readyToReview,
            approved,
            sentToday,
            sent7d,
            sentLifetime,
            partners7d,
            partnersLifetime,
            attributedSignups7d,
            attributedSignupsLifetime,
            customers,
            eligibleUnsent,
            readyInventory,
            inventoryTarget,
            discoveryLowWatermark = lowWatermark,
            inventoryDeficit = Math.Max(0, inventoryTarget - readyInventory),
            discoveryExpansionActive = readyInventory < lowWatermark
                || (settings.KeepPipelineFull && readyInventory < inventoryTarget),
            keepPipelineFull = settings.KeepPipelineFull,
            targetProspectInventory = inventoryTarget,
            automaticSending = settings.AutomaticSending,
            dryRun = settings.DryRun,
            dailyLimit = settings.DailyLimit,
            remaining = Math.Max(0, settings.DailyLimit - sentToday),
            sendQualifiedAutomatically = settings.SendQualifiedAutomatically,
            autoDiscoverProspects = settings.AutoDiscoverProspects,
            autoDiscoverContacts = settings.AutoDiscoverContacts,
            qualified = readyInventory,
            qualifiedLifetime = prospects.Count(p =>
                ContactDiscoveryRules.HasUsableEmail(p)
                && (p.QualificationScore >= PartnerOutreachRules.DefaultMinAcquisitionScore
                    || p.AcquisitionScore >= PartnerOutreachRules.DefaultMinAcquisitionScore)),
            readyToSend = fo0.SendableNow,
            autoEligible = fo0.InventoryDrafts,
            inventoryDrafts = fo0.InventoryDrafts,
            sendableNow = fo0.SendableNow,
            inventoryBlocked = fo0.Blocked,
            sendGateSkips = fo0.BlockedByReason,
            allInventoryGated = fo0.AllInventoryGated,
            humanReview = prospects.Count(p =>
                string.Equals(p.ContactDiscoveryStatus, ContactDiscoveryRules.DiscoveryReviewRequired, StringComparison.OrdinalIgnoreCase)),
            followUpsDue = queue.Count(q =>
                q.Status == "scheduled" && q.FollowUpNumber > 0 && q.AllowAutomatedFollowUp
                && (q.ScheduledAt == null || q.ScheduledAt <= DateTime.UtcNow)),
            followUpsWaiting = queue.Count(q =>
                q.Status == "scheduled" && q.FollowUpNumber > 0
                && q.ScheduledAt is DateTime sat && sat > DateTime.UtcNow),
            lastDiscoveryMarketCursor = settings.LastDiscoveryMarketCursor,
        };
    }

    public async Task<object> AcceptPendingContactAsync(string prospectId, string actor)
    {
        var p = await _db.LoadAsync<PartnerProspect>(prospectId) ?? throw new KeyNotFoundException("Prospect not found");
        var email = ManualContactRules.NormalizeEmail(p.PendingReviewEmail);
        if (email is null || !ManualContactRules.IsValidEmailSyntax(email))
        {
            return new
            {
                ok = false,
                error = "no_pending_contact",
                prospectId,
                message = "No pending contact candidate to accept.",
            };
        }

        var now = DateTime.UtcNow;
        var previousEmail = p.Email;
        var acceptedConfidence = ContactDiscoveryRules.NormalizeConfidence(p.PendingReviewConfidence);
        if (acceptedConfidence.Length == 0) acceptedConfidence = ContactDiscoveryRules.ConfidenceMedium;

        p.Email = email;
        p.EmailSource = "public_listing";
        p.ContactSourceUrl = p.PendingReviewSourceUrl ?? p.ContactSourceUrl;
        if (string.IsNullOrWhiteSpace(p.SourceUrl)) p.SourceUrl = p.ContactSourceUrl;
        p.ContactSourceType ??= "website_page";
        p.OfficialDomain = ContactDiscoveryRules.ResolveOfficialDomain(p.Website, p.OfficialDomain);
        p.EmailVerificationStatus = "verified_public";
        p.EmailVerifiedOn = now.ToString("yyyy-MM-dd");
        p.SourceVerifiedOn ??= p.EmailVerifiedOn;
        p.ContactState = PartnerCrmLifecycle.ContactFound;
        p.ContactabilityState = PartnerCrmLifecycle.ContactFound;
        p.ContactDiscoveryStatus = ContactDiscoveryRules.DiscoveryEmailFound;
        p.ContactConfidence = acceptedConfidence;
        p.PendingReviewEmail = null;
        p.PendingReviewSourceUrl = null;
        p.PendingReviewConfidence = null;
        p.NextResearchAt = null;
        if (string.Equals(p.Status, "no_verified_public_email", StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.Status, "discovered", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(p.Status))
            p.Status = "prospect";
        if (string.IsNullOrWhiteSpace(p.CrmLifecycle) || p.CrmLifecycle == PartnerCrmLifecycle.New)
            p.CrmLifecycle = PartnerCrmLifecycle.Qualified;

        try
        {
            var scored = AutomatedMarketDiscoveryService.ScoreProspect(new DiscoveredOrganization
            {
                OrganizationName = p.OrganizationName,
                OrganizationType = p.OrganizationType,
                DiscoverySource = p.DiscoverySource ?? "",
                Market = p.Metro ?? p.City ?? "",
            }, hasEmail: true);
            p.AcquisitionScore = Math.Max(p.AcquisitionScore, scored.AcquisitionScore);
            p.AudienceFitScore = Math.Max(p.AudienceFitScore, scored.AudienceFitScore);
            p.MarketRelevanceScore = Math.Max(p.MarketRelevanceScore, scored.MarketRelevanceScore);
            p.CommunityFitScore = Math.Max(p.CommunityFitScore, scored.CommunityFitScore);
            p.ContactQualityScore = Math.Max(p.ContactQualityScore, scored.ContactQualityScore);
            p.ContactabilityScore = Math.Max(p.ContactabilityScore, scored.ContactQualityScore);
            p.HistoricalCategoryScore = Math.Max(p.HistoricalCategoryScore, scored.HistoricalCategoryScore);
            p.ScoreExplanation = scored.ScoreExplanation;
            p.FitScore = Math.Max(p.FitScore, scored.AcquisitionScore);
            p.LastEvaluatedAt = now;
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Rescore after accepting pending contact skipped for {Id}", prospectId);
        }

        var priorAcq = (p.AcquisitionStatus ?? "").ToUpperInvariant();
        if (priorAcq is "" or PartnerCrmLifecycle.AcqContactNeeded or PartnerCrmLifecycle.AcqDiscovered)
            p.AcquisitionStatus = null;
        PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
        if (string.IsNullOrWhiteSpace(p.AcquisitionStatus)
            || p.AcquisitionStatus == PartnerCrmLifecycle.AcqContactNeeded
            || p.AcquisitionStatus == PartnerCrmLifecycle.AcqDiscovered)
            p.AcquisitionStatus = PartnerCrmLifecycle.AcqContactable;

        PartnerCrmLifecycle.AppendTimelineEvent(p, "contact_review_accepted", "Reviewed contact accepted by admin", now,
            new { email, previousEmail = string.IsNullOrWhiteSpace(previousEmail) ? null : previousEmail, confidence = acceptedConfidence, sourceUrl = p.ContactSourceUrl, actor });
        await _db.SaveAsync(p);
        await TryAuditAsync(actor, "partner_outreach.contact_review_accepted", "partner_prospect", prospectId,
            new { email = previousEmail },
            new { type = "CONTACT_REVIEW_ACCEPTED", email, confidence = acceptedConfidence, p.ContactSourceUrl });

        return new
        {
            ok = true,
            accepted = true,
            prospectId,
            email,
            previousEmail,
            confidence = p.ContactConfidence,
            contactDiscoveryStatus = p.ContactDiscoveryStatus,
            contactSourceUrl = p.ContactSourceUrl,
            contactabilityState = p.ContactabilityState,
            acquisitionStatus = p.AcquisitionStatus,
            acquisitionScore = p.AcquisitionScore,
        };
    }

    public async Task<object> RejectPendingContactAsync(string prospectId, string actor)
    {
        var p = await _db.LoadAsync<PartnerProspect>(prospectId) ?? throw new KeyNotFoundException("Prospect not found");
        var rejectedEmail = p.PendingReviewEmail;
        if (string.IsNullOrWhiteSpace(rejectedEmail))
        {
            return new
            {
                ok = false,
                error = "no_pending_contact",
                prospectId,
                message = "No pending contact candidate to reject.",
            };
        }

        var now = DateTime.UtcNow;
        var sourceUrl = p.PendingReviewSourceUrl;
        p.PendingReviewEmail = null;
        p.PendingReviewSourceUrl = null;
        p.PendingReviewConfidence = null;

        var hasEmail = ContactDiscoveryRules.HasUsableEmail(p);
        p.ContactDiscoveryStatus = hasEmail
            ? ContactDiscoveryRules.StatusForExistingEmail(p)
            : p.ResearchAttempts >= ContactDiscoveryRules.ExhaustedAttempts
                ? ContactDiscoveryRules.DiscoveryNoPublicContact
                : ContactDiscoveryRules.DiscoveryContactNeeded;
        if (!hasEmail)
        {
            p.ContactState = PartnerCrmLifecycle.ContactNeeded;
            p.ContactabilityState = p.ContactDiscoveryStatus == ContactDiscoveryRules.DiscoveryNoPublicContact
                ? PartnerCrmLifecycle.NoPublicContact
                : PartnerCrmLifecycle.ContactNeeded;
            p.ContactConfidence = ContactDiscoveryRules.ConfidenceLow;
        }
        p.LastEvaluatedAt = now;

        PartnerCrmLifecycle.AppendTimelineEvent(p, "contact_review_rejected", "Reviewed contact rejected by admin", now,
            new { rejectedEmail, sourceUrl, actor });
        await _db.SaveAsync(p);
        await TryAuditAsync(actor, "partner_outreach.contact_review_rejected", "partner_prospect", prospectId,
            new { pendingReviewEmail = rejectedEmail },
            new { type = "CONTACT_REVIEW_REJECTED", rejectedEmail, sourceUrl });

        return new
        {
            ok = true,
            rejected = true,
            prospectId,
            rejectedEmail,
            contactDiscoveryStatus = p.ContactDiscoveryStatus,
            contactabilityState = p.ContactabilityState,
        };
    }

    /// <summary>Optional per-host contact cache. A missing table must never fail discovery.</summary>
    async Task<PartnerDomainContactCache?> LoadDomainContactCacheAsync(string? website)
    {
        var host = ContactDiscoveryRules.NormalizeHost(website);
        if (host is null) return null;
        try
        {
            return await _db.LoadAsync<PartnerDomainContactCache>(host);
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Domain contact cache load skipped for {Host}", host);
            return null;
        }
    }

    async Task SaveDomainContactCacheAsync(string? website, ContactDiscoveryResult result)
    {
        var host = ContactDiscoveryRules.NormalizeHost(website);
        if (host is null) return;
        if (string.IsNullOrWhiteSpace(result.FoundEmail) && string.IsNullOrWhiteSpace(result.ContactFormUrl)) return;
        try
        {
            await _db.SaveAsync(new PartnerDomainContactCache
            {
                Domain = host,
                Email = result.FoundEmail,
                ContactFormUrl = result.ContactFormUrl,
                Confidence = result.Confidence,
                SourceUrl = result.SourceUrl,
                SourceType = result.SourceType,
                CheckedAt = DateTime.UtcNow,
                PagesCheckedJson = result.PagesChecked.Count > 0
                    ? System.Text.Json.JsonSerializer.Serialize(result.PagesChecked)
                    : null,
            });
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Domain contact cache save skipped for {Host}", host);
        }
    }

    public async Task<object> EnsurePartnerLandingsAsync(
        IEnumerable<string>? prospectIds,
        bool prepareDrafts,
        bool dryRun,
        string actor)
    {
        var idFilter = prospectIds?
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var all = await ListProspectsAsync(null);
        var reserved = all
            .Select(p => p.PartnerCode)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var targets = all
            .Where(p => idFilter == null || idFilter.Count == 0 || idFilter.Contains(p.ProspectId))
            .Where(p => string.IsNullOrWhiteSpace(p.PartnerCode) || string.IsNullOrWhiteSpace(p.LandingUrl))
            .OrderByDescending(p => p.CreatedAt)
            .ToList();

        var minted = new List<object>();
        var draftResults = new List<object>();
        var errors = new List<object>();
        var skippedExisting = all.Count(p =>
            (idFilter == null || idFilter.Count == 0 || idFilter.Contains(p.ProspectId))
            && !string.IsNullOrWhiteSpace(p.PartnerCode)
            && !string.IsNullOrWhiteSpace(p.LandingUrl));

        foreach (var p in targets)
        {
            try
            {
                var beforeCode = p.PartnerCode;
                var beforeUrl = p.LandingUrl;
                var changed = MarketCampaignCatalog.EnsurePartnerLandingIdentity(p, reserved);
                if (!string.IsNullOrWhiteSpace(p.PartnerCode))
                    reserved.Add(p.PartnerCode);
                if (!changed)
                    continue;
                if (!dryRun)
                    await _db.SaveAsync(p);
                minted.Add(new
                {
                    prospectId = p.ProspectId,
                    organizationName = p.OrganizationName,
                    partnerCode = p.PartnerCode,
                    landingUrl = p.LandingUrl,
                    previousPartnerCode = beforeCode,
                    previousLandingUrl = beforeUrl,
                    dryRun,
                });
            }
            catch (Exception ex)
            {
                errors.Add(new { prospectId = p.ProspectId, organizationName = p.OrganizationName, error = ex.Message });
            }
        }

        if (prepareDrafts)
        {
            var draftTargets = all
                .Where(p => idFilter == null || idFilter.Count == 0 || idFilter.Contains(p.ProspectId))
                .Where(p => ContactDiscoveryRules.HasUsableEmail(p)
                    && (p.QualificationScore >= PartnerOutreachRules.DefaultMinAcquisitionScore
                        || p.AcquisitionScore >= PartnerOutreachRules.DefaultMinAcquisitionScore)
                    && p.LastContactedAt == null
                    && !string.IsNullOrWhiteSpace(p.PartnerCode)
                    && !string.IsNullOrWhiteSpace(p.LandingUrl))
                .ToList();

            var queue = await ListQueueAsync(null);
            foreach (var p in draftTargets)
            {
                var hasDraft = queue.Any(q =>
                    string.Equals(q.ProspectId, p.ProspectId, StringComparison.Ordinal)
                    && q.FollowUpNumber == 0
                    && q.Status is "draft" or "approved" or "queued");
                if (hasDraft)
                {
                    draftResults.Add(new { prospectId = p.ProspectId, organizationName = p.OrganizationName, status = "already_draft" });
                    continue;
                }
                if (dryRun)
                {
                    draftResults.Add(new { prospectId = p.ProspectId, organizationName = p.OrganizationName, status = "would_prepare" });
                    continue;
                }
                try
                {
                    var item = await CreateDraftAndQueuePreviewAsync(p.ProspectId, Partner001Id);
                    draftResults.Add(new
                    {
                        prospectId = p.ProspectId,
                        organizationName = p.OrganizationName,
                        status = "draft",
                        queueId = item.QueueId,
                        partnerUrl = item.PartnerUrl,
                    });
                }
                catch (Exception ex)
                {
                    draftResults.Add(new { prospectId = p.ProspectId, organizationName = p.OrganizationName, status = "error", error = ex.Message });
                }
            }
        }

        _log.LogInformation(
            "EnsurePartnerLandings actor={Actor} missing={Missing} minted={Minted} drafts={Drafts} dryRun={DryRun}",
            actor, targets.Count, minted.Count, draftResults.Count, dryRun);

        return new
        {
            ok = true,
            dryRun,
            prepareDrafts,
            missingLandingCount = targets.Count,
            alreadyHadLandingCount = skippedExisting,
            mintedCount = minted.Count,
            minted,
            draftResults,
            errors,
        };
    }

    public async Task<object> StripLeakedInternalNotesFromUnsentDraftsAsync(string actor, bool dryRun = false)
    {
        var queue = await ListQueueAsync(null);
        var candidates = queue
            .Where(q =>
                q.FollowUpNumber == 0
                && q.SentAt == null
                && string.IsNullOrWhiteSpace(q.SesMessageId)
                && q.Status is "draft" or "approved" or "approved_for_next_send")
            .ToList();

        var repaired = new List<object>();
        var unchanged = 0;
        foreach (var item in candidates)
        {
            var (newText, newHtml, changed) = PartnerEmailMime.StripLeakedInternalNotes(item.BodyText, item.BodyHtml);
            if (!changed)
            {
                unchanged++;
                continue;
            }

            var beforeRecipient = item.Recipient;
            var beforeSubject = item.Subject;
            var beforeUrl = item.PartnerUrl;
            var beforeStatus = item.Status;

            if (dryRun)
            {
                repaired.Add(new
                {
                    queueId = item.QueueId,
                    organizationName = item.OrganizationName,
                    recipient = item.Recipient,
                    status = item.Status,
                    dryRun = true,
                });
                continue;
            }

            item.BodyText = newText;
            item.BodyHtml = newHtml;
            item.Fingerprint = PartnerOutreachRules.Fingerprint(
                item.Recipient, item.Subject, item.BodyText, item.PartnerUrl, item.CampaignId);
            item.MessageVersion = Math.Max(1, item.MessageVersion) + 1;
            await _db.SaveAsync(item);

            if (!string.IsNullOrWhiteSpace(item.ApprovalId))
            {
                var approval = await _db.LoadAsync<PartnerApproval>(item.ApprovalId);
                if (approval != null)
                {
                    approval.BodyText = item.BodyText;
                    approval.Fingerprint = item.Fingerprint;
                    await _db.SaveAsync(approval);
                }
            }

            await TryAuditAsync(actor, "strip_leaked_internal_notes", "queue", item.QueueId,
                new { beforeRecipient, beforeSubject, beforeUrl, beforeStatus },
                new { item.Recipient, item.Subject, item.PartnerUrl, item.Status, item.Fingerprint, item.MessageVersion });

            repaired.Add(new
            {
                queueId = item.QueueId,
                organizationName = item.OrganizationName,
                recipient = item.Recipient,
                status = item.Status,
                partnerUrl = item.PartnerUrl,
                subject = item.Subject,
                dryRun = false,
            });
        }

        _log.LogInformation(
            "StripLeakedInternalNotes actor={Actor} candidates={Candidates} repaired={Repaired} unchanged={Unchanged} dryRun={DryRun}",
            actor, candidates.Count, repaired.Count, unchanged, dryRun);

        return new
        {
            ok = true,
            dryRun,
            candidateCount = candidates.Count,
            repairedCount = repaired.Count,
            unchangedCount = unchanged,
            repaired,
        };
    }

    public async Task<object> SetManualContactAsync(string prospectId, ManualContactRequest req, string actor)
    {
        var p = await _db.LoadAsync<PartnerProspect>(prospectId) ?? throw new KeyNotFoundException("Prospect not found");
        var email = ManualContactRules.NormalizeEmail(req.Email);
        if (email is null || !ManualContactRules.IsValidEmailSyntax(email))
            throw new InvalidOperationException("A valid email address is required.");

        var previousEmail = p.Email;
        var isReplace = !string.IsNullOrWhiteSpace(previousEmail)
            && !string.Equals(previousEmail, email, StringComparison.OrdinalIgnoreCase);

        // Duplicate check across other prospects (same email) — includes attributed customers.
        var allProspects = await ListProspectsAsync(null);
        var duplicateProspect = allProspects.FirstOrDefault(x =>
            !string.Equals(x.ProspectId, prospectId, StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(x.Email)
            && string.Equals(x.Email.Trim(), email, StringComparison.OrdinalIgnoreCase));

        if (duplicateProspect != null && !req.ConfirmDuplicate)
        {
            var isCustomer = PartnerCrmLifecycle.IsCustomerStatus(duplicateProspect.CustomerStatus)
                || duplicateProspect.ReferralSignups > 0
                || duplicateProspect.PaidCustomers > 0;
            return new
            {
                ok = false,
                needsConfirm = true,
                reason = isCustomer ? "duplicate_customer" : "duplicate_prospect",
                message = isCustomer
                    ? $"Email already on customer {duplicateProspect.OrganizationName}."
                    : $"Email already on prospect {duplicateProspect.OrganizationName}.",
                duplicate = new
                {
                    type = isCustomer ? "customer" : "prospect",
                    prospectId = duplicateProspect.ProspectId,
                    organizationName = duplicateProspect.OrganizationName,
                    email = duplicateProspect.Email,
                    acquisitionStatus = duplicateProspect.AcquisitionStatus,
                    customerStatus = duplicateProspect.CustomerStatus,
                    campaignId = duplicateProspect.CampaignId,
                },
            };
        }

        // Suppression / unsubscribe — allow store, never make sendable via this path.
        var suppression = await _db.LoadAsync<PartnerSuppression>(email);
        var suppressed = suppression != null && !string.IsNullOrWhiteSpace(suppression.Reason);

        ManualContactRules.ApplyManualContact(
            p,
            email,
            req.ContactName,
            req.ContactRole ?? req.JobTitle,
            req.Phone,
            req.SourceUrl,
            req.Notes,
            actor,
            DateTime.UtcNow);

        // Re-score with email present (does not send).
        try
        {
            var scored = AutomatedMarketDiscoveryService.ScoreProspect(new DiscoveredOrganization
            {
                OrganizationName = p.OrganizationName,
                OrganizationType = p.OrganizationType,
                DiscoverySource = p.DiscoverySource ?? "",
                Market = p.Metro ?? p.City ?? "",
            }, hasEmail: true);
            p.AcquisitionScore = Math.Max(p.AcquisitionScore, scored.AcquisitionScore);
            p.AudienceFitScore = Math.Max(p.AudienceFitScore, scored.AudienceFitScore);
            p.MarketRelevanceScore = Math.Max(p.MarketRelevanceScore, scored.MarketRelevanceScore);
            p.CommunityFitScore = Math.Max(p.CommunityFitScore, scored.CommunityFitScore);
            p.ContactQualityScore = Math.Max(p.ContactQualityScore, scored.ContactQualityScore);
            p.ContactabilityScore = Math.Max(p.ContactabilityScore, scored.ContactQualityScore);
            p.HistoricalCategoryScore = Math.Max(p.HistoricalCategoryScore, scored.HistoricalCategoryScore);
            p.ScoreExplanation = scored.ScoreExplanation;
            p.FitScore = Math.Max(p.FitScore, scored.AcquisitionScore);
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Rescore after manual contact skipped for {Id}", prospectId);
        }

        if (suppressed)
        {
            // Keep contact stored but block send path at status level when reason is opt-out.
            var reason = (suppression!.Reason ?? "").ToLowerInvariant();
            if (reason is "opt_out" or "unsubscribe" or "list_unsubscribe")
            {
                p.Status = "opted_out";
                p.EmailState = "OPTED_OUT";
                p.AcquisitionStatus = PartnerCrmLifecycle.AcqOptedOut;
            }
            else if (reason is "complaint")
            {
                p.EmailState = "COMPLAINED";
                p.AcquisitionStatus = PartnerCrmLifecycle.AcqRejected;
            }
            else if (reason is "hard_bounce" or "bounce")
            {
                p.EmailState = "BOUNCED";
                p.AcquisitionStatus = PartnerCrmLifecycle.AcqBounced;
            }
        }

        await _db.SaveAsync(p);

        var queue = await ListQueueAsync(null);
        try
        {
            foreach (var q in queue.Where(q =>
                         string.Equals(q.ProspectId, prospectId, StringComparison.Ordinal)
                         && q.FollowUpNumber == 0
                         && q.Status is "draft" or "approved" or "queued"
                         && q.SentAt == null
                         && string.IsNullOrWhiteSpace(q.SesMessageId)))
            {
                if (!string.Equals(q.Recipient, email, StringComparison.OrdinalIgnoreCase))
                {
                    q.Recipient = email;
                    await _db.SaveAsync(q);
                }
            }
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Queue recipient sync after manual contact skipped for {Id}", prospectId);
        }

        // Reload queue after sync for accurate next action
        var refreshedQueue = (await ListQueueAsync(null))
            .Where(q => string.Equals(q.ProspectId, prospectId, StringComparison.Ordinal))
            .OrderByDescending(q => q.CreatedAt)
            .ToList();
        var draftOrApproved = refreshedQueue
            .Where(q => q.FollowUpNumber == 0 && q.Status is "draft" or "approved" or "queued" or "sent" or "delivered" or "replied")
            .OrderByDescending(q => PartnerOutreachDedupe.QueueRank(q.Status))
            .ThenByDescending(q => q.CreatedAt)
            .FirstOrDefault();
        PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
        var nextAction = PartnerCrmLifecycle.ComputeNextAction(p, draftOrApproved);

        await TryAuditAsync(
            actor,
            isReplace ? "partner_outreach.manual_contact_replaced" : "partner_outreach.manual_contact_added",
            "partner_prospect",
            prospectId,
            new { email = previousEmail },
            new
            {
                type = isReplace ? "CONTACT_MANUALLY_EDITED" : "CONTACT_MANUALLY_ADDED",
                email,
                p.ContactName,
                p.ContactRole,
                p.Phone,
                p.ContactSourceUrl,
                p.EmailSource,
                p.ContactSourceType,
                p.EmailVerificationStatus,
                suppressed,
                suppressionReason = suppression?.Reason,
                duplicateProspectId = duplicateProspect?.ProspectId,
            });

        return new
        {
            ok = true,
            saved = true,
            replaced = isReplace,
            sendable = !suppressed,
            suppressed,
            suppressionReason = suppression?.Reason,
            email,
            emailSource = p.EmailSource,
            contactSourceType = p.ContactSourceType,
            emailVerificationStatus = p.EmailVerificationStatus,
            contactName = p.ContactName,
            contactRole = p.ContactRole,
            phone = p.Phone,
            contactSourceUrl = p.ContactSourceUrl,
            acquisitionStatus = p.AcquisitionStatus,
            contactabilityState = p.ContactabilityState,
            prospect = p,
            nextAction,
            queueItems = refreshedQueue,
            timeline = PartnerCrmLifecycle.ParseTimeline(p),
        };
    }


    public async Task<object> RecordPartnerAttributionAsync(string partnerOrRefCode, string eventType, long? revenueCents = null, bool isDirectCustomer = false)
    {
        var code = (partnerOrRefCode ?? "").Trim();
        if (string.IsNullOrWhiteSpace(code))
            return new { ok = false, error = "missing_code" };
        var evt = (eventType ?? "").Trim().ToLowerInvariant();
        if (evt is not ("signup" or "activated" or "paid"))
            return new { ok = false, error = "invalid_event" };

        var all = await ListProspectsAsync(null);
        var p = all.FirstOrDefault(x =>
            string.Equals(x.PartnerCode, code, StringComparison.OrdinalIgnoreCase)
            || string.Equals(x.PartnerCode, MarketCampaignCatalog.Slug(code), StringComparison.OrdinalIgnoreCase));
        if (p == null)
            return new { ok = false, error = "prospect_not_found", code };

        switch (evt)
        {
            case "signup":
                p.ReferralSignups++;
                p.CustomerStatus = PartnerCrmLifecycle.CustRegistered;
                p.SignupAt ??= DateTime.UtcNow;
                p.AcquisitionStatus = PartnerCrmLifecycle.AcqConverted;
                p.DistributionStatus = PartnerCrmLifecycle.DistActiveSource;
                PartnerCrmLifecycle.AppendTimelineEvent(p, "signup", "Customer registered", DateTime.UtcNow,
                    new { isDirectCustomer });
                break;
            // Authoritative activation: product beacon eventType=activated (core product action),
            // not mere login/page_view. Incremented only via this attribution path.
            case "activated":
                p.ActivatedUsers++;
                p.CustomerStatus = PartnerCrmLifecycle.CustActivated;
                p.ActivatedAt ??= DateTime.UtcNow;
                p.AcquisitionStatus = PartnerCrmLifecycle.AcqConverted;
                p.DistributionStatus = PartnerCrmLifecycle.DistActiveSource;
                PartnerCrmLifecycle.AppendTimelineEvent(p, "activated", "Customer activated", DateTime.UtcNow,
                    new { isDirectCustomer });
                break;
            case "paid":
                p.PaidCustomers++;
                p.CustomerStatus = PartnerCrmLifecycle.CustPaying;
                p.FirstPurchaseAt ??= DateTime.UtcNow;
                p.AcquisitionStatus = PartnerCrmLifecycle.AcqConverted;
                p.DistributionStatus = PartnerCrmLifecycle.DistActiveSource;
                if (revenueCents is > 0)
                {
                    if (isDirectCustomer)
                        p.DirectRevenueCents += revenueCents.Value;
                    else
                        p.AttributedRevenueCents += revenueCents.Value;
                }
                PartnerCrmLifecycle.AppendTimelineEvent(p, "paid", "Paying customer", DateTime.UtcNow,
                    new { isDirectCustomer, revenueCents });
                break;
        }
        p.LastEvaluatedAt = DateTime.UtcNow;
        PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
        await _db.SaveAsync(p);
        return new
        {
            ok = true,
            prospectId = p.ProspectId,
            partnerCode = p.PartnerCode,
            evt,
            isDirectCustomer,
            p.ReferralSignups,
            p.ActivatedUsers,
            p.PaidCustomers,
            p.AttributedRevenueCents,
            p.DirectRevenueCents,
            p.CustomerStatus,
            p.SignupAt,
            p.ActivatedAt,
            p.FirstPurchaseAt,
        };
    }

    public async Task<PartnerThread?> GetThreadAsync(string threadId) =>
        await _db.LoadAsync<PartnerThread>(threadId);

    public async Task<List<PartnerMessage>> ListMessagesAsync(string threadId)
    {
        var msgs = await _db.QueryAsync<PartnerMessage>(threadId).GetRemainingAsync();
        return msgs.OrderBy(m => m.CreatedAt).ToList();
    }

    string BuildUnsubUrl(string prospectId)
    {
        var secret = string.IsNullOrWhiteSpace(UnsubSecret) ? "dev-unsub-secret-not-for-production" : UnsubSecret;
        var token = UnsubscribeToken.Create(prospectId, secret, DateTimeOffset.UtcNow.AddDays(30));
        return $"{Frontend}/email/unsubscribe?t={Uri.EscapeDataString(token)}";
    }

    public async Task<object> RescoreProspectAsync(string prospectId)
    {
        var p = await _db.LoadAsync<PartnerProspect>(prospectId) ?? throw new KeyNotFoundException("Prospect not found");
        ApplyScoreToProspect(p);
        await _db.SaveAsync(p);
        return new
        {
            p.ProspectId,
            p.AcquisitionScore,
            p.FitScore,
            p.AudienceFitScore,
            p.MarketRelevanceScore,
            p.CommunityFitScore,
            p.ContactQualityScore,
            p.HistoricalCategoryScore,
            p.ScoreExplanation,
            p.WhySelected,
        };
    }

    public async Task<object> RescoreLowScoreProspectsAsync(int max = 50)
    {
        if (max <= 0) max = 50;
        var queue = await ListQueueAsync(null);
        var draftOrApprovedIds = queue
            .Where(q => q.FollowUpNumber == 0 && q.Status is "draft" or "approved" or "approved_for_next_send" or "queued")
            .Select(q => q.ProspectId)
            .ToHashSet(StringComparer.Ordinal);
        var prospects = await ListProspectsAsync(null);
        var targets = prospects
            .Where(p => draftOrApprovedIds.Contains(p.ProspectId)
                && (p.AcquisitionScore == 0 || p.FitScore == 0))
            .Take(max)
            .ToList();
        var rescored = new List<object>();
        foreach (var p in targets)
        {
            ApplyScoreToProspect(p);
            await _db.SaveAsync(p);
            rescored.Add(new
            {
                p.ProspectId,
                p.OrganizationName,
                p.AcquisitionScore,
                p.FitScore,
                p.WhySelected,
            });
        }
        return new { count = rescored.Count, rescored };
    }

    public async Task<object> RegenerateObsoleteUnsentDraftsAsync(string actor, bool forceAllUnsentInitial = false)
    {
        var queue = await ListQueueAsync(null);
        var candidates = queue
            .Where(q =>
                q.FollowUpNumber == 0
                && q.SentAt == null
                && q.Status is "draft" or "approved" or "approved_for_next_send" or "queued" or "scheduled")
            .ToList();

        var found = candidates
            .Where(q => forceAllUnsentInitial
                || PartnerOutreachRules.ContainsObsoleteOutreachCopy(q.Subject, q.BodyText, q.BodyHtml)
                || !string.Equals(q.TemplateVersion, PartnerOutreachRules.TemplateVersion, StringComparison.Ordinal))
            .ToList();

        var regenerated = new List<object>();
        foreach (var item in found)
        {
            var p = await _db.LoadAsync<PartnerProspect>(item.ProspectId);
            if (p == null) continue;

            ApplyScoreToProspect(p);
            if (string.IsNullOrWhiteSpace(p.Email) || !p.Email.Contains('@'))
            {
                regenerated.Add(new
                {
                    item.QueueId,
                    p.OrganizationName,
                    regenerated = false,
                    error = "no_verified_email",
                });
                continue;
            }

            var campaignId = string.IsNullOrWhiteSpace(item.CampaignId) ? p.CampaignId : item.CampaignId;
            var landing = !string.IsNullOrWhiteSpace(item.PartnerUrl)
                ? item.PartnerUrl
                : PartnerEmailMime.AppendPartnerUtm(p.LandingUrl ?? "", campaignId, p.PartnerCode);
            var unsub = BuildUnsubUrl(p.ProspectId);
            var marketLabel = string.IsNullOrWhiteSpace(p.Metro) ? p.City : p.Metro;
            var copy = PartnerEmailMime.RenderForProspect(p, landing, unsub, Postal, marketLabel);
            var fp = PartnerOutreachRules.Fingerprint(p.Email, copy.Subject, copy.Text, landing, campaignId ?? "");

            var before = new { item.Status, item.Subject, item.ApprovalId, item.BodyText };
            item.Recipient = p.Email.Trim();
            item.OrganizationName = p.OrganizationName;
            item.Subject = copy.Subject;
            item.BodyText = copy.Text;
            item.BodyHtml = copy.Html;
            item.PartnerUrl = landing;
            item.Fingerprint = fp;
            item.TemplateVersion = PartnerOutreachRules.TemplateVersion;
            item.Status = "draft";
            item.ApprovalId = "";
            item.ApprovedAt = null;
            item.ApprovedBy = null;
            item.LastError = null;
            item.MessageVersion = Math.Max(1, item.MessageVersion) + 1;
            await _db.SaveAsync(item);

            p.Email = item.Recipient;
            p.Status = "draft";
            p.EmailState = "AWAITING_APPROVAL";
            p.AcquisitionStatus = PartnerCrmLifecycle.AcqAwaitingApproval;
            PartnerCrmLifecycle.AppendTimelineEvent(p, "draft_regenerated",
                "Obsolete outreach copy regenerated; approval invalidated", DateTime.UtcNow,
                new { item.QueueId, template = PartnerOutreachRules.TemplateVersion, actor });
            PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
            await _db.SaveAsync(p);

            await TryAuditAsync(actor, "regenerate_obsolete_draft", "queue", item.QueueId, before,
                new { item.Status, item.Subject, item.TemplateVersion, item.MessageVersion });

            regenerated.Add(new
            {
                item.QueueId,
                p.OrganizationName,
                regenerated = true,
                status = "draft",
                acquisitionScore = p.AcquisitionScore,
                subject = item.Subject,
            });
        }

        // Normalize settings so leftover OFF mode is not the operational default.
        var settings = await LoadSettingsAsync();
        if (string.Equals(settings.OutreachMode, "off", StringComparison.OrdinalIgnoreCase))
        {
            settings.OutreachMode = "live";
            await _db.SaveAsync(settings);
        }

        return new
        {
            obsoleteUnsentFound = found.Count,
            regenerated = regenerated.Count,
            items = regenerated,
            templateVersion = PartnerOutreachRules.TemplateVersion,
            outreachModeNormalized = settings.OutreachMode,
            pauseAllOutreach = settings.PauseAllOutreach,
        };
    }

    /// <summary>
    /// Returns a needsOverride payload when score is below campaign min and override not confirmed; otherwise null.
    /// Always recalculates when AcquisitionScore is exactly 0.
    /// </summary>
    async Task<object?> EnsureAcquisitionScoreForSendAsync(PartnerProspect prospect, string campaignId, bool confirmOverride)
    {
        var campaign = !string.IsNullOrWhiteSpace(campaignId)
            ? await _db.LoadAsync<PartnerCampaign>(campaignId)
            : null;
        var minScore = campaign?.MinAcquisitionScore > 0
            ? campaign.MinAcquisitionScore
            : PartnerOutreachRules.DefaultMinAcquisitionScore;

        var recalculated = false;
        if (prospect.AcquisitionScore == 0 || prospect.FitScore == 0)
        {
            ApplyScoreToProspect(prospect);
            await _db.SaveAsync(prospect);
            recalculated = true;
        }

        if (prospect.AcquisitionScore >= minScore)
            return null;

        if (confirmOverride)
            return null;

        return new
        {
            approved = false,
            sent = false,
            needsOverride = true,
            error = "acquisition_score_below_minimum",
            acquisitionScore = prospect.AcquisitionScore,
            minAcquisitionScore = minScore,
            recalculated,
            confirmOverrideRequired = true,
        };
    }

    static void ApplyScoreToProspect(PartnerProspect p)
    {
        var hasEmail = !string.IsNullOrWhiteSpace(p.Email) && p.Email.Contains('@');
        var scored = AutomatedMarketDiscoveryService.ScoreProspect(new DiscoveredOrganization
        {
            OrganizationName = p.OrganizationName,
            OrganizationType = p.OrganizationType,
            DiscoverySource = p.DiscoverySource ?? "",
            Market = p.Metro ?? p.City ?? "",
        }, hasEmail);
        p.AcquisitionScore = scored.AcquisitionScore;
        p.AudienceFitScore = scored.AudienceFitScore;
        p.MarketRelevanceScore = scored.MarketRelevanceScore;
        p.CommunityFitScore = scored.CommunityFitScore;
        p.ContactQualityScore = scored.ContactQualityScore;
        p.ContactabilityScore = Math.Max(p.ContactabilityScore, scored.ContactQualityScore);
        p.HistoricalCategoryScore = scored.HistoricalCategoryScore;
        p.ScoreExplanation = scored.ScoreExplanation;
        p.FitScore = scored.AcquisitionScore;
        p.WhySelected = scored.ScoreExplanation;
        p.LastEvaluatedAt = DateTime.UtcNow;
        if (string.IsNullOrWhiteSpace(p.ProspectKind))
            p.ProspectKind = PartnerCrmLifecycle.NormalizeProspectKind(p.OrganizationType);
    }

    async Task<PartnerOutreachSettingsRow> LoadSettingsAsync()
    {
        var row = await _db.LoadAsync<PartnerOutreachSettingsRow>("default")
            ?? new PartnerOutreachSettingsRow();
        if (string.IsNullOrWhiteSpace(row.OutreachMode) || string.Equals(row.OutreachMode, "off", StringComparison.OrdinalIgnoreCase))
            row.OutreachMode = "live";
        if (row.ProspectsPerRun <= 0) row.ProspectsPerRun = 8;
        if (row.ResearchAttemptsPerRun <= 0) row.ResearchAttemptsPerRun = 15;
        if (row.ResearchContactsPerRun <= 0) row.ResearchContactsPerRun = 10;
        if (row.DraftsPerRun <= 0) row.DraftsPerRun = 5;
        if (row.TargetProspectInventory <= 0) row.TargetProspectInventory = 200;
        if (row.DiscoveryLowWatermark <= 0) row.DiscoveryLowWatermark = 100;
        row.TestRecipients ??= new List<string>();
        if (!row.ProductionBootstrapped)
        {
            row.AutomaticSending = true;
            row.DryRun = false;
            row.DailyLimit = PartnerOutreachRules.DefaultDailyLimit;
            row.AutoDiscoverProspects = true;
            row.AutoDiscoverContacts = true;
            row.AutoPrepareMessages = true;
            row.FollowUpsEnabled = true;
            row.SendQualifiedAutomatically = true;
            row.KeepPipelineFull = true;
            row.TargetProspectInventory = 200;
            row.DiscoveryLowWatermark = 100;
            row.ProductionBootstrapped = true;
            await _db.SaveAsync(row);
            await EnsurePartner001Async();
        }
        else if (row.DailyLimit <= 0)
        {
            row.DailyLimit = EnvDailyLimit > 0
                ? PartnerOutreachRules.ClampDailyLimit(EnvDailyLimit)
                : PartnerOutreachRules.DefaultDailyLimit;
        }
        else
        {
            row.DailyLimit = PartnerOutreachRules.ClampDailyLimit(row.DailyLimit);
        }
        return row;
    }

    async Task TryAuditAsync(string actor, string action, string targetType, string? targetId, object? before, object? after)
    {
        if (_audit == null) return;
        try
        {
            await _audit.LogActionAsync(
                new AdminIdentity { Sub = actor, Email = actor, CognitoUsername = actor },
                action,
                targetType,
                targetId,
                before,
                after);
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Audit log skipped for {Action}", action);
        }
    }
}
