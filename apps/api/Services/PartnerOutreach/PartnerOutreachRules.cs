using System.Security.Cryptography;
using System.Text;
using GetTrainMate.Api.Models;

namespace GetTrainMate.Api.Services.PartnerOutreach;

public static class PartnerOutreachRules
{
    public const int DefaultDailyLimit = 100;
    public const int MinDailyLimit = 1;
    public const int MaxDailyLimit = 500;
    public const int MinContactGapDays = 14;
    public const int DefaultMinAcquisitionScore = 40;
    public const string PartnerFromEmail = "admin@gettrainmate.com";
    public const string PartnerFromName = "GetTrainMate";
    public const string TemplateVersion = "partner-v5-2026-09-21";
    public const double BounceHealthThreshold = 0.08;
    public const int BounceHealthMinSample = 20;
    public const int BounceHealthWindowDays = 7;
    public const int BounceHealthLastN = 50;

    public static readonly string[] MojibakeMarkers = { "Â", "â€™", "â€œ", "â€", "â†’" };

    /// <summary>Detects obsolete personal-identity / partnership pitch copy in unsent drafts.</summary>
    public static bool ContainsObsoleteOutreachCopy(string? subject, string? bodyText, string? bodyHtml = null)
    {
        var hay = $"{subject}\n{bodyText}\n{bodyHtml}";
        if (string.IsNullOrWhiteSpace(hay)) return false;
        string[] markers =
        {
            "I'm Max",
            "I’m Max",
            "I\u2019m Max",
            "Founder, GetTrainMate",
            "Founder of GetTrainMate",
            "founder of GetTrainMate",
            "Max from GetTrainMate",
            "Partner code",
            "already have a partnership",
            "Soy Max",
            "Fundador, GetTrainMate",
            "Я Макс",
            "Основатель, GetTrainMate",
            "Unsubscribe from partnership emails",
            "partner member lists",
        };
        foreach (var m in markers)
        {
            if (hay.Contains(m, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        if (System.Text.RegularExpressions.Regex.IsMatch(hay, @"(?im)^Thanks,?\s*\r?\nMax\b"))
            return true;
        return false;
    }

    public static string Fingerprint(string recipient, string subject, string bodyText, string partnerUrl, string campaignId)
    {
        var canonical = string.Join('\n', new[]
        {
            recipient.Trim().ToLowerInvariant(),
            subject.Trim(),
            bodyText.Replace("\r\n", "\n").Trim(),
            partnerUrl.Trim(),
            campaignId.Trim()
        });
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static void AssertNoMojibake(string text, string label)
    {
        foreach (var marker in MojibakeMarkers)
        {
            if (text.Contains(marker, StringComparison.Ordinal))
                throw new InvalidOperationException($"Mojibake marker in {label}");
        }
    }

    public static TimeZoneInfo EasternTimeZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("America/New_York"); }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        }
    }

    /// <summary>
    /// DynamoDB DateTimes often deserialize as <see cref="DateTimeKind.Unspecified"/>.
    /// ConvertTimeFromUtc throws unless Kind is Utc — normalize first.
    /// </summary>
    public static DateTime AsUtc(DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };
    }

    public static DateTime ToEasternDate(DateTime utcOrUnspecified)
    {
        var utc = AsUtc(utcOrUnspecified);
        return TimeZoneInfo.ConvertTimeFromUtc(utc, EasternTimeZone()).Date;
    }

    public static DateTime EasternNowDate() => ToEasternDate(DateTime.UtcNow);

    public static bool IsWeekdayEastern(DateTime utc, TimeZoneInfo tz)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(AsUtc(utc), tz);
        return local.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday;
    }

    public static bool IsDispatchWindow(DateTime utc, TimeZoneInfo tz, int hour = 10)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(AsUtc(utc), tz);
        // Daily schedule (including weekends) — only the Eastern hour gate remains.
        return local.Hour == hour;
    }

    /// <summary>
    /// Authorization-to-send gate. Admin Approve &amp; Send is the send authorization;
    /// Lambda PARTNER_OUTREACH_SEND_ENABLED and OutreachMode are not send gates.
    /// </summary>
    public static string? EvaluateSendGate(PartnerSendContext ctx)
    {
        if (ctx.ScheduledCursorAutomation) return "scheduled_automation_blocked";
        if (ctx.DryRun) return "dry_run";
        if (ctx.PauseAllOutreach) return "pause_all_outreach";
        if (ctx.SesQuotaExhausted) return "ses_quota_reached";

        if (ctx.TestRecipientsOnly)
        {
            var recipient = (ctx.Recipient ?? "").Trim().ToLowerInvariant();
            var allowed = ctx.TestRecipients ?? new List<string>();
            if (!allowed.Any(r => string.Equals(r?.Trim(), recipient, StringComparison.OrdinalIgnoreCase)))
                return "test_recipient_not_allowed";
        }

        // Postal address is recommended for CAN-SPAM but not a hard send gate —
        // many solo operators start without one; footer includes it when configured.
        if (!string.Equals(ctx.FromEmail, PartnerFromEmail, StringComparison.OrdinalIgnoreCase))
            return "from_identity_invalid";
        if (ctx.ReplyToEmail.Contains("gmail.com", StringComparison.OrdinalIgnoreCase)
            || ctx.FromEmail.Contains("noreply@", StringComparison.OrdinalIgnoreCase))
            return "gmail_or_noreply_forbidden";
        if (ctx.ComplaintPause) return "complaint_pause";

        var isFollowUp = ctx.IsAutomatedFollowUp && ctx.FollowUpNumber > 0;
        if (isFollowUp)
        {
            if (!ctx.ParentWasApproved) return "missing_parent_approval";
            if (!ctx.CampaignActive) return "campaign_not_active";
            // Follow-up content differs from the parent approval fingerprint by design.
        }
        else
        {
            // Initials always require an explicit owner approval record.
            // AutomaticQualifiedSend must never substitute for Approved.
            if (!ctx.Approved) return "missing_authorization_record";
            if (ctx.ApprovalFingerprint != ctx.CurrentFingerprint) return "approval_invalidated";
            if (ctx.ProspectIneligible) return "prospect_ineligible";
        }

        if (ctx.OptedOut || ctx.Complained || ctx.HardBounced) return "suppressed";
        if (ctx.AlreadySentThisRecipient && !isFollowUp) return "duplicate_recipient";
        if (ctx.DuplicateOrganizationInitial && !isFollowUp) return "duplicate_organization";
        if (ctx.RecentlyContacted && !isFollowUp) return "recent_contact";
        if (ctx.AlreadyQueuedOrSentSameRecipient && !isFollowUp) return "duplicate_recipient";
        if (ctx.SentToday >= ctx.DailyLimit) return "daily_send_limit";
        if (ctx.UnsafeBounceHealth)
        {
            // Owner-approved manual send: warn + explicit confirm. Automatic/dispatch stays hard-paused.
            if (ctx.ManualOwnerSend)
            {
                if (ctx.BounceHealthAcknowledged || ctx.ConfirmBounceHealth)
                    return null;
                return "bounce_health_confirm_required";
            }
            return "bounce_health_pause";
        }
        return null;
    }

    /// <summary>
    /// Bounce health over a recent window: last 7 days of FO0 sends when the sample is large enough,
    /// otherwise the last 50 FO0 sends. Lifetime counters are reported but do not trigger the pause.
    /// </summary>
    public static BounceHealthSnapshot EvaluateBounceHealth(
        IEnumerable<PartnerQueueItem> queue,
        DateTime utcNow,
        int lifetimeSentCount = 0,
        int lifetimeBounceCount = 0,
        DateTime? acknowledgedAt = null)
    {
        var fo0 = queue
            .Where(q => q.FollowUpNumber == 0 && q.SentAt != null)
            .Select(q => new { Item = q, SentAt = AsUtc(q.SentAt!.Value) })
            .OrderByDescending(x => x.SentAt)
            .ToList();

        var cutoff = utcNow.AddDays(-BounceHealthWindowDays);
        var last7 = fo0.Where(x => x.SentAt >= cutoff).ToList();
        string window;
        List<(PartnerQueueItem Item, DateTime SentAt)> sample;
        if (last7.Count >= BounceHealthMinSample)
        {
            window = "last_7_days";
            sample = last7.Select(x => (x.Item, x.SentAt)).ToList();
        }
        else
        {
            window = last7.Count > 0 ? "last_50_sends_fallback" : "last_50_sends";
            sample = fo0.Take(BounceHealthLastN).Select(x => (x.Item, x.SentAt)).ToList();
        }

        var sends = sample.Count;
        var bounces = sample.Count(x => string.Equals(x.Item.Status, "bounced", StringComparison.OrdinalIgnoreCase));
        var rate = sends > 0 ? bounces / (double)sends : 0;
        var lastBounceAt = fo0
            .Where(x => string.Equals(x.Item.Status, "bounced", StringComparison.OrdinalIgnoreCase))
            .Select(x => (DateTime?)x.SentAt)
            .FirstOrDefault();
        var unsafeRate = sends >= BounceHealthMinSample && rate > BounceHealthThreshold;
        var acknowledged = acknowledgedAt != null
            && (lastBounceAt == null || AsUtc(acknowledgedAt.Value) >= lastBounceAt.Value);

        return new BounceHealthSnapshot
        {
            Window = window,
            SampleSends = sends,
            SampleBounces = bounces,
            Rate = rate,
            Threshold = BounceHealthThreshold,
            MinSample = BounceHealthMinSample,
            WindowDays = BounceHealthWindowDays,
            LastN = BounceHealthLastN,
            Unsafe = unsafeRate && !acknowledged,
            RateUnsafe = unsafeRate,
            Acknowledged = acknowledged,
            LastBounceAt = lastBounceAt,
            LifetimeSentCount = lifetimeSentCount,
            LifetimeBounceCount = lifetimeBounceCount,
            QueueBouncedCount = fo0.Count(x => string.Equals(x.Item.Status, "bounced", StringComparison.OrdinalIgnoreCase)),
            LifetimeRate = lifetimeSentCount > 0 ? lifetimeBounceCount / (double)lifetimeSentCount : 0,
        };
    }

    public static bool ApprovalInvalidated(string storedFingerprint, string currentFingerprint)
        => !string.Equals(storedFingerprint, currentFingerprint, StringComparison.Ordinal);

    public static int ClampDailyLimit(int value)
    {
        if (value <= 0) return DefaultDailyLimit;
        return Math.Clamp(value, MinDailyLimit, MaxDailyLimit);
    }
}

public sealed class PartnerSendContext
{
    /// <summary>Legacy Lambda flag — unused by EvaluateSendGate (kept for callers/metrics).</summary>
    public bool SendEnabled { get; set; }
    public bool ScheduledCursorAutomation { get; set; }
    public string PostalAddress { get; set; } = "";
    public string FromEmail { get; set; } = PartnerOutreachRules.PartnerFromEmail;
    public string ReplyToEmail { get; set; } = PartnerOutreachRules.PartnerFromEmail;
    public bool ComplaintPause { get; set; }
    public bool Approved { get; set; }
    public string ApprovalFingerprint { get; set; } = "";
    public string CurrentFingerprint { get; set; } = "";
    public bool OptedOut { get; set; }
    public bool Complained { get; set; }
    public bool HardBounced { get; set; }
    public bool DuplicateOrganizationInitial { get; set; }
    public bool AlreadySentThisRecipient { get; set; }
    public bool RecentlyContacted { get; set; }
    public bool AlreadyQueuedOrSentSameRecipient { get; set; }
    public int SentToday { get; set; }
    public int DailyLimit { get; set; } = PartnerOutreachRules.DefaultDailyLimit;
    public bool UnsafeBounceHealth { get; set; }
    /// <summary>True for owner Approve &amp; Send / bulk manual send. Automatic dispatch stays hard-paused.</summary>
    public bool ManualOwnerSend { get; set; }
    public bool ConfirmBounceHealth { get; set; }
    public bool BounceHealthAcknowledged { get; set; }

    /// <summary>Deprecated for send gates; kept for UI/backward compat.</summary>
    public string OutreachMode { get; set; } = "off";
    public bool PauseAllOutreach { get; set; }
    /// <summary>When true, recipient must be in TestRecipients.</summary>
    public bool TestRecipientsOnly { get; set; }
    public List<string> TestRecipients { get; set; } = new();
    public string Recipient { get; set; } = "";
    public bool IsAutomatedFollowUp { get; set; }
    public int FollowUpNumber { get; set; }
    public bool ParentWasApproved { get; set; }
    public bool CampaignActive { get; set; } = true;
    /// <summary>
    /// Legacy flag: previously allowed initials without a human approval row.
    /// Kept for callers/metrics; EvaluateSendGate no longer treats it as authorization.
    /// Steady state: AutomaticSending ON means owner-approved + qualified may auto-dispatch.
    /// </summary>
    public bool AutomaticQualifiedSend { get; set; }
    public bool DryRun { get; set; }
    public bool SesQuotaExhausted { get; set; }
    /// <summary>Prospect marked ineligible/held — never re-queue or send.</summary>
    public bool ProspectIneligible { get; set; }
}

/// <summary>Owner vs system approval identity helpers for the initial-send gate.</summary>
public static class PartnerApprovalIdentity
{
    static readonly HashSet<string> SystemApprovers = new(StringComparer.OrdinalIgnoreCase)
    {
        "automatic", "scheduler", "eventbridge", "system", "dedupe",
    };

    public static bool IsSystemApprover(string? approver) =>
        string.IsNullOrWhiteSpace(approver) || SystemApprovers.Contains(approver.Trim());

    public static bool IsSystemApprovalStatus(string? status) =>
        string.Equals(status?.Trim(), "automatic", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the approval row was created by a human owner/admin — never a system stamp.</summary>
    public static bool IsOwnerApproval(string? approver, string? status) =>
        !IsSystemApprover(approver) && !IsSystemApprovalStatus(status);
}

public sealed class BounceHealthSnapshot
{
    public string Window { get; set; } = "last_50_sends";
    public int SampleSends { get; set; }
    public int SampleBounces { get; set; }
    public double Rate { get; set; }
    public double Threshold { get; set; } = PartnerOutreachRules.BounceHealthThreshold;
    public int MinSample { get; set; } = PartnerOutreachRules.BounceHealthMinSample;
    public int WindowDays { get; set; } = PartnerOutreachRules.BounceHealthWindowDays;
    public int LastN { get; set; } = PartnerOutreachRules.BounceHealthLastN;
    public bool Unsafe { get; set; }
    public bool RateUnsafe { get; set; }
    public bool Acknowledged { get; set; }
    public DateTime? LastBounceAt { get; set; }
    public int LifetimeSentCount { get; set; }
    public int LifetimeBounceCount { get; set; }
    public int QueueBouncedCount { get; set; }
    public double LifetimeRate { get; set; }
}

public sealed class AcquisitionScoreResult
{
    public int AcquisitionScore { get; set; }
    public int AudienceFitScore { get; set; }
    public int MarketRelevanceScore { get; set; }
    public int CommunityFitScore { get; set; }
    public int ContactQualityScore { get; set; }
    public int HistoricalCategoryScore { get; set; }
    public string ScoreExplanation { get; set; } = "";
}
