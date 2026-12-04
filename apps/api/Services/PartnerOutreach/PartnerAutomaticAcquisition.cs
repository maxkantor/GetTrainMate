using Amazon.DynamoDBv2.DataModel;
using GetTrainMate.Api.Models;
using GetTrainMate.Api.Services;
using Microsoft.Extensions.DependencyInjection;

namespace GetTrainMate.Api.Services.PartnerOutreach;

public sealed partial class PartnerOutreachService
{
    public const string Partner001Id = "PARTNER-001";

    public async Task<object> BootstrapProductionCampaignAsync()
    {
        var settings = await LoadSettingsAsync();
        var campaign = await EnsurePartner001Async();
        return new
        {
            ok = true,
            campaignId = campaign.CampaignId,
            name = campaign.Name,
            enabled = campaign.Status == "active",
            automatic = settings.AutomaticSending,
            dryRun = settings.DryRun,
            dailyLimit = settings.DailyLimit,
            autoDiscoverProspects = settings.AutoDiscoverProspects,
            autoDiscoverContacts = settings.AutoDiscoverContacts,
            autoPrepareMessages = settings.AutoPrepareMessages,
            followUpsEnabled = settings.FollowUpsEnabled,
            sendQualifiedAutomatically = settings.SendQualifiedAutomatically,
        };
    }

    /// <summary>
    /// True skip reason for a prospect with a due follow-up: run the actual send
    /// gate on the earliest due follow-up row instead of the FO0-draft heuristic.
    /// A prospect whose parent initial was deleted (prospect dedupe) or drifted
    /// has no FO0 row, so the FO0 heuristic reports DRAFT_MISSING even though
    /// the follow-up draft exists and is waiting. Returns FOLLOW_UP_DUE when the
    /// gate passes.
    /// </summary>
    async Task<string> DueFollowUpSkipReasonAsync(
        List<PartnerQueueItem> followItems,
        List<PartnerQueueItem> allQueue,
        PartnerOutreachSettingsRow settings)
    {
        var nowUtc = DateTime.UtcNow;
        var due = followItems
            .Where(q => q.Status == "scheduled"
                && q.AllowAutomatedFollowUp
                && (q.ScheduledAt == null || q.ScheduledAt <= nowUtc))
            .OrderBy(q => q.ScheduledAt ?? DateTime.MinValue)
            .First();
        var gate = await BuildGateAsync(due, settings, scheduled: false, allQueue: allQueue);
        var code = PartnerOutreachRules.EvaluateSendGate(gate);
        return code == null ? WhyNotSent.FollowUpDue : WhyNotSent.FromGateCode(code, gate);
    }

    public async Task<string> WhyNotSentAsync(string prospectId)
    {
        var p = await _db.LoadAsync<PartnerProspect>(prospectId);
        if (p == null) return WhyNotSent.DiscoveryPending;
        var settings = await LoadSettingsAsync();
        var queue = await ListQueueAsync(null);
        var email = (p.Email ?? "").Trim().ToLowerInvariant();
        var suppress = string.IsNullOrWhiteSpace(email) ? null : await _db.LoadAsync<PartnerSuppression>(email);
        var alreadySent = queue.Any(q =>
            string.Equals(q.ProspectId, prospectId, StringComparison.Ordinal)
            && (q.SentAt != null || q.Status is "sent" or "delivered" or "replied"));
        var hasDraft = queue.Any(q =>
            string.Equals(q.ProspectId, prospectId, StringComparison.Ordinal)
            && q.FollowUpNumber == 0
            && q.Status is "draft" or "approved" or "approved_for_next_send");
        var nowUtc = DateTime.UtcNow;
        var followItems = queue.Where(q =>
            string.Equals(q.ProspectId, prospectId, StringComparison.Ordinal) && q.FollowUpNumber > 0).ToList();
        var followUpDue = followItems.Any(q =>
            q.Status == "scheduled" && q.AllowAutomatedFollowUp
            && (q.ScheduledAt == null || q.ScheduledAt <= nowUtc));
        var followUpFuture = followItems.Any(q =>
            q.Status == "scheduled" && q.ScheduledAt is DateTime sat && sat > nowUtc);
        var maxFo = followItems.Count > 0 ? followItems.Max(q => q.FollowUpNumber) : 0;
        var maxReached = alreadySent && !followUpDue && !followUpFuture && maxFo >= 2
            && followItems.All(q => q.Status is "sent" or "delivered");
        // A due follow-up is the real state — report its actual gate outcome,
        // never DRAFT_MISSING (the FO0 heuristic below cannot see follow-up
        // rows, and the parent initial may be gone even though the follow-up
        // draft exists).
        if (followUpDue)
            return await DueFollowUpSkipReasonAsync(followItems, queue, settings);
        var reason = suppress?.Reason ?? "";
        return WhyNotSent.ForProspect(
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

    public async Task<object> RunAutomaticAcquisitionAsync(string actor, bool? dryRunOverride = null, int? budgetSeconds = null)
    {
        var started = DateTime.UtcNow;
        var budget = budgetSeconds is > 0 ? Math.Clamp(budgetSeconds.Value, 8, 80) : 70;
        var deadline = started.AddSeconds(budget);
        var settings = await LoadSettingsAsync();
        var campaign = await EnsurePartner001Async();
        var dryRun = dryRunOverride ?? settings.DryRun;

        var prospectsEvaluated = 0;
        var newProspects = 0;
        var publicContacts = 0;
        var validContacts = 0;
        var qualified = 0;
        var draftsPrepared = 0;
        var sesAttempted = 0;
        var sesAccepted = 0;
        var sesRejected = 0;
        var skipped = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        void Skip(string reason)
        {
            skipped[reason] = skipped.TryGetValue(reason, out var n) ? n + 1 : 1;
        }

        SesSendQuota? quota = null;
        try { quota = await _email.GetSendQuotaAsync(); } catch { /* optional */ }

        var queue = await ListQueueAsync(null);
        var todayEt = PartnerOutreachRules.EasternNowDate();
        var sentToday = queue.Count(q => q.SentAt != null && PartnerOutreachRules.ToEasternDate(q.SentAt.Value) == todayEt);
        var campaignRemaining = Math.Max(0, settings.DailyLimit - sentToday);
        var sesRemaining = quota != null ? (int)Math.Floor(quota.Remaining24Hours) : int.MaxValue;
        var remaining = Math.Min(campaignRemaining, sesRemaining);

        object? discovery = null;
        object? contacts = null;
        object? followUps = null;

        var prospects = await ListProspectsAsync(null);
        TallyQualification(prospects, ref publicContacts, ref validContacts, ref qualified);

        var inventoryTarget = settings.TargetProspectInventory > 0 ? settings.TargetProspectInventory : 200;
        var lowWatermark = settings.DiscoveryLowWatermark > 0 ? settings.DiscoveryLowWatermark : 100;
        var readyInventory = CountReadyInventory(prospects, queue);
        var inventoryDeficit = Math.Max(0, inventoryTarget - readyInventory);
        var lowInventory = readyInventory < lowWatermark
            || (settings.KeepPipelineFull && inventoryDeficit > 0);

        // 1) Due follow-ups first (preserve existing policy).
        if (settings.FollowUpsEnabled && !dryRun && DateTime.UtcNow < deadline)
        {
            followUps = await DispatchDueAsync(scheduledCursorAutomation: false);
        }

        // 1b) Send ready drafts BEFORE discovery replenish.
        // 2026-10-27: EventBridge run spent ~74s on Overpass discovery while 30 auto-eligible
        // drafts sat unsent (sentToday stayed 0). Ready outreach must not be starved by inventory fill.
        queue = await ListQueueAsync(null);
        var readyDrafts = queue.Count(q =>
            q.FollowUpNumber == 0 && q.Status is "draft" or "approved" or "approved_for_next_send");
        if (readyDrafts > 0
            && settings.AutomaticSending
            && settings.SendQualifiedAutomatically
            && DateTime.UtcNow < deadline)
        {
            remaining = await SendReadyAsync(
                queue, settings, dryRun, actor, deadline, quota, remaining, sesRemaining,
                skipped, (n) => sesAttempted += n, (n) => sesAccepted += n, (n) => sesRejected += n);
        }

        // HTTP/API Gateway (~29s) cannot finish Overpass + site scrapes. Replenish on the Lambda path
        // only while wall-clock remains. Leave 8s so send/stats persist before Lambda timeout.
        var replenishDeadline = deadline.AddSeconds(-8);
        var allowReplenish = budget > 20 && DateTime.UtcNow < replenishDeadline;
        // When drafts were already waiting, keep discovery short so a second send pass can still run.
        if (readyDrafts > 0 && sesAccepted == 0 && !dryRun)
            replenishDeadline = DateTime.UtcNow.AddSeconds(Math.Min(20, Math.Max(0, (deadline - DateTime.UtcNow).TotalSeconds - 12)));
        allowReplenish = budget > 20 && DateTime.UtcNow < replenishDeadline;

        // 1c) Advance an unfinished admin-started PartnerDiscoveryJob with the wall-clock left after sends.
        // Jobs no longer depend solely on admin UI polling (GET discovery/jobs/{id} advanced one chunk per
        // poll, and only while the page was open). Same AdvanceJobAsync, same ChunkBudget (26s) and
        // maxMarketsPerRun (4) — no new AWS resources, no extra API calls. When a job advanced, the ad-hoc
        // discovery below (steps 2 and 4) is skipped: the job already used this run's discovery capacity.
        if (settings.AutoDiscoverProspects && allowReplenish && discovery == null
            && DateTime.UtcNow < replenishDeadline)
        {
            var (jobSummary, jobNew) = await TryAdvanceMarketJobAsync(settings, replenishDeadline);
            if (jobSummary != null)
            {
                discovery = jobSummary;
                newProspects += jobNew;
            }
        }

        // 2) When inventory is below target/watermark, NEW discovery gets capacity (after sends).
        if (settings.AutoDiscoverProspects && allowReplenish && discovery == null
            && (lowInventory || settings.KeepPipelineFull))
        {
            try
            {
                var remain = replenishDeadline - DateTime.UtcNow;
                // Contact research was starved here: this step used the WHOLE replenish window (Overpass +
                // scrapes), so step 3 never ran while inventory was low. Reserve a slice for it when the
                // window is large enough and there is backlog to research.
                if (settings.AutoDiscoverContacts && remain.TotalSeconds >= ContactResearchReserveSeconds + 12
                    && HasContactResearchBacklog(prospects))
                    remain -= TimeSpan.FromSeconds(ContactResearchReserveSeconds);
                if (remain.TotalSeconds >= 10)
                {
                    using var cts = new CancellationTokenSource(remain);
                    var discoverySvc = _services.GetRequiredService<AutomatedMarketDiscoveryService>();
                    var maxProspects = lowInventory
                        ? Math.Min(Math.Max(inventoryDeficit, settings.ProspectsPerRun), 40)
                        : Math.Min(Math.Max(settings.ProspectsPerRun, 4), 12);
                    // Defer site probing when starved so discovery can create CONTACT_NEEDED inventory fast.
                    var maxResearch = lowInventory ? 0 : Math.Min(settings.ResearchAttemptsPerRun, 6);
                    var report = await discoverySvc.RunLimitedAsync(
                        maxProspects: maxProspects,
                        maxResearchAttempts: maxResearch,
                        maxDrafts: remain.TotalSeconds < 20 ? 1 : Math.Min(settings.DraftsPerRun, 4),
                        prepareDrafts: settings.AutoPrepareMessages && maxResearch > 0,
                        startMarketIndex: settings.LastDiscoveryMarketCursor,
                        ct: cts.Token);
                    discovery = report;
                    newProspects = report.OrganizationsDiscovered;
                    settings.LastDiscoveryMarketCursor = report.NextMarketIndex;
                    await _db.SaveAsync(settings);
                }
            }
            catch (OperationCanceledException)
            {
                Skip("DISCOVERY_DEADLINE");
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Automatic prospect discovery failed");
            }
        }

        // 3) Contact research for existing CONTACT_NEEDED (prefer never-researched).
        if (settings.AutoDiscoverContacts && allowReplenish && DateTime.UtcNow < replenishDeadline)
        {
            try
            {
                var remain = replenishDeadline - DateTime.UtcNow;
                var researchMax = remain.TotalSeconds < 12
                    ? 1
                    : Math.Min(settings.ResearchContactsPerRun, lowInventory ? 8 : 4);

                // 3a) An admin-started ContactDiscoveryJob (one prospect per advance) is also driven from here,
                // so contact research continues with the admin page closed. While it is still running it owns
                // this run's contact-research slot; once it completes the normal backoff-aware batch resumes.
                var (contactJobSummary, contactJobStillRunning) =
                    await TryAdvanceContactJobAsync(settings, replenishDeadline, researchMax);
                if (contactJobSummary != null)
                    contacts = contactJobSummary;
                remain = replenishDeadline - DateTime.UtcNow;
                if (!contactJobStillRunning && remain.TotalSeconds > 0)
                {
                    if (remain.TotalSeconds < 12) researchMax = 1;
                    contacts = await ResearchContactNeededBatchAsync(researchMax, actor, replenishDeadline);
                }
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Automatic contact discovery failed");
            }
        }

        // 4) If inventory was healthy earlier, still allow a small discovery top-up when enabled.
        if (settings.AutoDiscoverProspects && allowReplenish && discovery == null && DateTime.UtcNow < replenishDeadline)
        {
            try
            {
                var remain = replenishDeadline - DateTime.UtcNow;
                if (remain.TotalSeconds >= 12)
                {
                    using var cts = new CancellationTokenSource(remain);
                    var discoverySvc = _services.GetRequiredService<AutomatedMarketDiscoveryService>();
                    var report = await discoverySvc.RunLimitedAsync(
                        maxProspects: Math.Min(Math.Max(settings.ProspectsPerRun, 4), 8),
                        maxResearchAttempts: 0,
                        maxDrafts: 0,
                        prepareDrafts: false,
                        startMarketIndex: settings.LastDiscoveryMarketCursor,
                        ct: cts.Token);
                    discovery = report;
                    newProspects = report.OrganizationsDiscovered;
                    settings.LastDiscoveryMarketCursor = report.NextMarketIndex;
                    await _db.SaveAsync(settings);
                }
            }
            catch (OperationCanceledException)
            {
                Skip("DISCOVERY_DEADLINE");
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Automatic prospect discovery failed");
            }
        }

        prospects = await ListProspectsAsync(null);
        prospectsEvaluated = prospects.Count;
        publicContacts = 0;
        validContacts = 0;
        qualified = 0;
        TallyQualification(prospects, ref publicContacts, ref validContacts, ref qualified);
        readyInventory = CountReadyInventory(prospects, await ListQueueAsync(null));

        // 5) Qualify + prepare drafts.
        if (settings.AutoPrepareMessages && DateTime.UtcNow < deadline)
            draftsPrepared += await PrepareMissingDraftsAsync(prospects, campaign, settings, deadline, Skip);

        // 6) Send eligible outreach up to remaining daily capacity (never lower qualification).
        queue = await ListQueueAsync(null);
        remaining = await SendReadyAsync(
            queue, settings, dryRun, actor, deadline, quota, remaining, sesRemaining,
            skipped, (n) => sesAttempted += n, (n) => sesAccepted += n, (n) => sesRejected += n);

        settings.LastAutomaticRunAt = DateTime.UtcNow;
        await _db.SaveAsync(settings);

        var counters = await GetPipelineCountersAsync();
        return new
        {
            ok = true,
            dryRun,
            automatic = settings.AutomaticSending,
            dailyLimit = settings.DailyLimit,
            sentToday,
            remaining = Math.Max(0, remaining),
            campaignRemaining,
            ses = new
            {
                tracked = quota != null,
                remaining = quota == null ? (int?)null : sesRemaining,
                max24HourSend = quota?.Max24HourSend,
                sentLast24Hours = quota?.SentLast24Hours,
            },
            inventory = new
            {
                readyInventory,
                inventoryTarget,
                lowWatermark,
                inventoryDeficit = Math.Max(0, inventoryTarget - readyInventory),
                lowInventory,
                discoveryExpansionActive = lowInventory,
            },
            discovery = new
            {
                prospectsEvaluated,
                newProspects,
                publicContactsFound = publicContacts,
                validContacts,
                qualified,
                draftsPrepared,
                marketCursor = settings.LastDiscoveryMarketCursor,
                raw = discovery,
                contactResearch = contacts,
            },
            sending = new { sesAttempted, sesAccepted, sesRejected },
            skipped,
            followUps,
            pipeline = counters,
            elapsedMs = (int)(DateTime.UtcNow - started).TotalMilliseconds,
            budgetSeconds = budget,
        };
    }

    /// <summary>Wall-clock held back from ad-hoc discovery for contact research (SingleProbeBudget is 22s).</summary>
    const int ContactResearchReserveSeconds = 24;

    /// <summary>Idle time before the scheduler touches a job — anything fresher is being polled by the admin UI.</summary>
    static readonly TimeSpan MarketJobIdle = TimeSpan.FromSeconds(35);   // > ChunkBudget (26s) in-flight window
    static readonly TimeSpan ContactJobIdle = TimeSpan.FromSeconds(30);  // > one probe (22s) in-flight window

    /// <summary>Cheap pre-check (already-loaded prospects): is there contact-research work that is not in backoff?</summary>
    static bool HasContactResearchBacklog(List<PartnerProspect> prospects)
    {
        var now = DateTime.UtcNow;
        return prospects.Any(p =>
            !string.IsNullOrWhiteSpace(p.Website)
            && !ContactDiscoveryRules.HasUsableEmail(p)
            && p.ResearchAttempts < 5
            && (p.NextResearchAt == null || p.NextResearchAt <= now));
    }

    /// <summary>
    /// Advances one chunk of the oldest idle unfinished market job via the existing AdvanceJobAsync.
    /// Requires a full ChunkBudget of wall-clock; never throws.
    /// </summary>
    async Task<(object? Summary, int NewProspects)> TryAdvanceMarketJobAsync(
        PartnerOutreachSettingsRow settings, DateTime stopAt)
    {
        try
        {
            if (stopAt - DateTime.UtcNow < PartnerDiscoveryJobService.ChunkWallClock + TimeSpan.FromSeconds(2))
                return (null, 0);
            var jobs = _services.GetRequiredService<IPartnerDiscoveryJobService>();
            var job = await jobs.FindAdvanceableJobAsync(MarketJobIdle);
            if (job == null) return (null, 0);

            var before = job.ProspectsFound;
            var advanced = await jobs.AdvanceJobAsync(job.JobId);
            await RefreshJobOwnedSettingsAsync(settings);
            return (new
            {
                advancedBy = "scheduler",
                jobKind = "market",
                jobId = advanced.JobId,
                status = advanced.Status,
                stage = advanced.Stage,
                progressPct = advanced.ProgressPct,
                prospectsFound = advanced.ProspectsFound,
            }, Math.Max(0, advanced.ProspectsFound - before));
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Scheduler could not advance market discovery job");
            return (null, 0);
        }
    }

    /// <summary>
    /// Advances the active ContactDiscoveryJob (one prospect per AdvanceAsync) while a full probe budget
    /// remains, up to <paramref name="maxSteps"/>. Returns whether the job is still running afterwards.
    /// </summary>
    async Task<(object? Summary, bool StillRunning)> TryAdvanceContactJobAsync(
        PartnerOutreachSettingsRow settings, DateTime stopAt, int maxSteps)
    {
        try
        {
            var jobs = _services.GetRequiredService<IContactDiscoveryJobService>();
            var job = await jobs.GetActiveAsync();
            if (job == null || job.Status is not ("running" or "queued" or "starting"))
                return (null, false);
            // Fresh UpdatedAt means the admin UI (or an overlapping run) is already advancing it.
            if (DateTime.UtcNow - job.UpdatedAt < ContactJobIdle)
                return (null, true);

            var probe = ContactDiscoveryRules.SingleProbeBudget + TimeSpan.FromSeconds(4);
            var steps = 0;
            while (steps < Math.Max(1, maxSteps)
                && stopAt - DateTime.UtcNow >= probe
                && job.Status is "running" or "queued" or "starting")
            {
                job = await jobs.AdvanceAsync(job.JobId);
                steps++;
            }
            if (steps == 0) return (null, true);

            await RefreshJobOwnedSettingsAsync(settings);
            return (new
            {
                advancedBy = "scheduler",
                jobKind = "contact_discovery",
                jobId = job.JobId,
                status = job.Status,
                processed = job.Processed,
                total = job.Total,
                steps,
            }, job.Status is "running" or "queued" or "starting");
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Scheduler could not advance contact discovery job");
            return (null, false);
        }
    }

    /// <summary>
    /// Job services persist the market cursor / active contact job id on the settings row themselves.
    /// Copy those fields onto this run's settings object so a later SaveAsync(settings) in the send
    /// path does not overwrite them with stale values.
    /// </summary>
    async Task RefreshJobOwnedSettingsAsync(PartnerOutreachSettingsRow settings)
    {
        try
        {
            var fresh = await _db.LoadAsync<PartnerOutreachSettingsRow>("default");
            if (fresh == null) return;
            settings.LastDiscoveryMarketCursor = fresh.LastDiscoveryMarketCursor;
            settings.ActiveContactDiscoveryJobId = fresh.ActiveContactDiscoveryJobId;
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Could not refresh job-owned settings fields");
        }
    }

    static int CountReadyInventory(List<PartnerProspect> prospects, List<PartnerQueueItem> queue)
    {
        return prospects.Count(p =>
            ContactDiscoveryRules.HasUsableEmail(p)
            && (p.QualificationScore >= PartnerOutreachRules.DefaultMinAcquisitionScore
                || p.AcquisitionScore >= PartnerOutreachRules.DefaultMinAcquisitionScore)
            && p.LastContactedAt == null
            && !queue.Any(q =>
                string.Equals(q.ProspectId, p.ProspectId, StringComparison.Ordinal)
                && q.FollowUpNumber == 0
                && (q.SentAt != null || q.Status is "sent" or "delivered" or "replied")));
    }

    static void TallyQualification(
        List<PartnerProspect> prospects, ref int publicContacts, ref int validContacts, ref int qualified)
    {
        foreach (var p in prospects)
        {
            if (!ContactDiscoveryRules.HasUsableEmail(p)) continue;
            publicContacts++;
            validContacts++;
            var score = p.QualificationScore > 0 ? p.QualificationScore : p.AcquisitionScore;
            if (score >= PartnerOutreachRules.DefaultMinAcquisitionScore)
                qualified++;
        }
    }

    async Task<int> PrepareMissingDraftsAsync(
        List<PartnerProspect> prospects,
        PartnerCampaign campaign,
        PartnerOutreachSettingsRow settings,
        DateTime deadline,
        Action<string> skip)
    {
        var queue = await ListQueueAsync(null);
        var unsent = prospects.Where(p =>
            ContactDiscoveryRules.HasUsableEmail(p)
            && (p.QualificationScore >= PartnerOutreachRules.DefaultMinAcquisitionScore
                || p.AcquisitionScore >= PartnerOutreachRules.DefaultMinAcquisitionScore)
            && p.LastContactedAt == null
            && !queue.Any(q =>
                string.Equals(q.ProspectId, p.ProspectId, StringComparison.Ordinal)
                && q.FollowUpNumber == 0)).Take(settings.DraftsPerRun).ToList();
        var prepared = 0;
        foreach (var p in unsent)
        {
            if (DateTime.UtcNow >= deadline) break;
            try
            {
                if (p.QualifiedAt == null)
                {
                    p.QualificationScore = p.QualificationScore > 0 ? p.QualificationScore : p.AcquisitionScore;
                    p.QualificationReasons = p.ScoreExplanation ?? p.WhySelected;
                    p.QualifiedAt = DateTime.UtcNow;
                    p.EmailNormalized = (p.Email ?? "").Trim().ToLowerInvariant();
                }
                // Mint landing/partner identity before draft — CreateDraft requires both.
                if (string.IsNullOrWhiteSpace(p.PartnerCode))
                    p.PartnerCode = MarketCampaignCatalog.Slug(
                        $"{p.Country}-{p.Metro}-{p.OrganizationName}".Trim('-'));
                if (string.IsNullOrWhiteSpace(p.LandingUrl) && !string.IsNullOrWhiteSpace(p.PartnerCode))
                    p.LandingUrl = "https://gettrainmate.com"
                        + MarketCampaignCatalog.PartnerPath(p.Country, p.Metro, p.PartnerCode);
                if (string.IsNullOrWhiteSpace(p.CampaignLanguage))
                    p.CampaignLanguage = string.IsNullOrWhiteSpace(p.PrimaryLanguage) ? "en" : p.PrimaryLanguage;
                if (string.IsNullOrWhiteSpace(p.PrimaryLanguage))
                    p.PrimaryLanguage = p.CampaignLanguage;
                await _db.SaveAsync(p);
                // PARTNER-001 is the authoritative send campaign; market id is discovery only.
                await CreateDraftAndQueuePreviewAsync(p.ProspectId, Partner001Id);
                prepared++;
            }
            catch (Exception ex)
            {
                skip(ex.Message);
                _log.LogDebug(ex, "Draft prepare skipped {Id}", p.ProspectId);
            }
        }
        return prepared;
    }

    async Task<int> SendReadyAsync(
        List<PartnerQueueItem> queue,
        PartnerOutreachSettingsRow settings,
        bool dryRun,
        string actor,
        DateTime deadline,
        SesSendQuota? quota,
        int remaining,
        int sesRemaining,
        Dictionary<string, int> skipped,
        Action<int> onAttempted,
        Action<int> onAccepted,
        Action<int> onRejected)
    {
        void Skip(string reason) =>
            skipped[reason] = skipped.TryGetValue(reason, out var n) ? n + 1 : 1;

        // Only owner-approved initials. Drafts stay pending review — never auto-selected.
        var sendable = queue
            .Where(q => q.FollowUpNumber == 0 && q.Status is "approved" or "approved_for_next_send")
            .OrderBy(q => q.CreatedAt)
            .ToList();

        // Drafts awaiting owner approval — count as manual-approval skips for diagnostics.
        var pendingDrafts = queue.Count(q => q.FollowUpNumber == 0 && q.Status == "draft");
        for (var i = 0; i < pendingDrafts; i++) Skip(WhyNotSent.ManualApprovalRequired);

        if (!settings.AutomaticSending || !settings.SendQualifiedAutomatically)
        {
            foreach (var _ in sendable) Skip(WhyNotSent.ManualApprovalRequired);
            return remaining;
        }
        if (settings.PauseAllOutreach || settings.ComplaintPause)
        {
            foreach (var _ in sendable) Skip(WhyNotSent.SafetyPaused);
            return remaining;
        }

        foreach (var selected in sendable)
        {
            if (DateTime.UtcNow >= deadline) break;
            if (remaining <= 0)
            {
                Skip(sesRemaining <= 0 ? WhyNotSent.SesQuotaReached : WhyNotSent.DailyLimitReached);
                continue;
            }

            var item = await TryClaimQueueItemForSendAsync(selected);
            if (item == null)
            {
                Skip(WhyNotSent.ManualApprovalRequired);
                continue;
            }

            var gate = await BuildGateAsync(item, settings, scheduled: false, allQueue: queue);
            // Do not force AutomaticQualifiedSend — owner approval is required.
            gate.DryRun = dryRun;
            gate.SesQuotaExhausted = quota != null && quota.Remaining24Hours < 1;
            var code = PartnerOutreachRules.EvaluateSendGate(gate);
            if (code != null)
            {
                Skip(WhyNotSent.FromGateCode(code, gate));
                if (item.Status == "sending")
                    item.Status = "approved";
                // Permanent blocks stay in Approvals forever unless retired — clear inventory noise.
                // Never mutate queue during dry-run; never send.
                if (!dryRun && IsPermanentSendBlock(code))
                    await RetireUnsendableDraftAsync(item, code, actor);
                else if (!dryRun)
                    await _db.SaveAsync(item);
                continue;
            }

            if (dryRun)
            {
                if (item.Status == "sending")
                {
                    item.Status = "approved";
                    await _db.SaveAsync(item);
                }
                Skip(WhyNotSent.DryRun);
                continue;
            }

            try
            {
                // Never stamp automatic approval for initials — owner ApprovalId required.
                onAttempted(1);
                await SendQueueItemAsync(item, queue);
                onAccepted(1);
                remaining--;
                settings.SentCount++;
                await _db.SaveAsync(settings);
            }
            catch (Exception ex)
            {
                onRejected(1);
                Skip("SES_ERROR");
                item.Status = "failed";
                item.LastError = "send_failed";
                await _db.SaveAsync(item);
                _log.LogError(ex, "Automatic send failed {Id}", item.QueueId);
            }
        }
        return remaining;
    }

    async Task<PartnerCampaign> EnsurePartner001Async()
    {
        var row = await _db.LoadAsync<PartnerCampaign>(Partner001Id);
        if (row == null)
        {
            row = new PartnerCampaign
            {
                CampaignId = Partner001Id,
                Name = "GetTrainMate Partner Acquisition",
                DisplayName = "GetTrainMate Partner Acquisition",
                Status = "active",
                Country = "us",
                Market = "multi",
                PrimaryMode = "CROSS_MODE",
                Timezone = "America/New_York",
                Languages = new List<string> { "en", "es", "ru" },
                DailyOutreachLimit = 100,
                DailyDiscoveryLimit = 40,
                SendingMode = "automatic",
                SendQualifiedAutomatically = true,
                AutoDiscoverProspects = true,
                AutoDiscoverContacts = true,
                AutoPrepareMessages = true,
                FollowUpsEnabled = true,
                CampaignRole = "outreach",
                MinAcquisitionScore = PartnerOutreachRules.DefaultMinAcquisitionScore,
                FollowUpDays = new List<int> { 4, 9 },
                MaxFollowUps = 2,
                UtmSource = "partner_outreach",
                UtmMedium = "email",
                UtmCampaign = Partner001Id,
            };
            await _db.SaveAsync(row);
        }
        else
        {
            var dirty = false;
            if (row.Status != "active") { row.Status = "active"; dirty = true; }
            if (row.DailyOutreachLimit < 100) { row.DailyOutreachLimit = 100; dirty = true; }
            if (!string.Equals(row.SendingMode, "automatic", StringComparison.OrdinalIgnoreCase))
            {
                row.SendingMode = "automatic";
                dirty = true;
            }
            row.SendQualifiedAutomatically = true;
            row.AutoDiscoverProspects = true;
            row.AutoDiscoverContacts = true;
            row.AutoPrepareMessages = true;
            row.FollowUpsEnabled = true;
            if (!string.Equals(row.CampaignRole, "outreach", StringComparison.OrdinalIgnoreCase))
            {
                row.CampaignRole = "outreach";
                dirty = true;
            }
            if (dirty) await _db.SaveAsync(row);
        }
        return row;
    }

    async Task StampAutomaticApprovalAsync(PartnerQueueItem item, string actor)
    {
        var approval = new PartnerApproval
        {
            CampaignId = item.CampaignId,
            ProspectId = item.ProspectId,
            Recipient = item.Recipient,
            Subject = item.Subject,
            BodyText = item.BodyText,
            PartnerUrl = item.PartnerUrl,
            Fingerprint = item.Fingerprint,
            TemplateVersion = item.TemplateVersion,
            Approver = string.IsNullOrWhiteSpace(actor) ? "automatic" : actor,
            Status = "automatic",
        };
        await _db.SaveAsync(approval);
        item.ApprovalId = approval.ApprovalId;
        item.ApprovedBy = approval.Approver;
        item.ApprovedAt = DateTime.UtcNow;
        item.Status = "approved";
        await _db.SaveAsync(item);
    }
}
