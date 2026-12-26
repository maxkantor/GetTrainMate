namespace GetTrainMate.Api.Services.PartnerOutreach;

/// <summary>Authoritative pre-SES / send-state reasons. Do not invent these in the UI.</summary>
public static class WhyNotSent
{
    public const string DiscoveryPending = "DISCOVERY_PENDING";
    public const string DiscoveryBackoff = "DISCOVERY_BACKOFF";
    public const string NoPublicEmail = "NO_PUBLIC_EMAIL";
    public const string NoPublicEmailLegacy = "NO_PUBLIC_EMAIL_FOUND";
    public const string PublicFormOnly = "PUBLIC_FORM_ONLY";
    public const string NeedsHumanReview = "NEEDS_HUMAN_REVIEW";
    public const string InvalidEmail = "INVALID_EMAIL";
    public const string AutomaticDisabled = "AUTOMATIC_DISABLED";
    public const string SesRejected = "SES_REJECTED";
    public const string NotQualified = "NOT_QUALIFIED";
    public const string DraftMissing = "DRAFT_MISSING";
    public const string DuplicateEmail = "DUPLICATE_EMAIL";
    public const string DuplicateOrganization = "DUPLICATE_ORGANIZATION";
    public const string AlreadyContacted = "ALREADY_CONTACTED";
    public const string FollowUpDue = "FOLLOW_UP_DUE";
    public const string FollowUpNotDue = "FOLLOW_UP_NOT_DUE";
    public const string MaxFollowUps = "MAX_FOLLOWUPS";
    public const string Cooldown = "COOLDOWN";
    public const string Unsubscribed = "GLOBAL_SUPPRESSION_UNSUBSCRIBED";
    public const string Bounced = "GLOBAL_SUPPRESSION_BOUNCED";
    public const string Complaint = "GLOBAL_SUPPRESSION_COMPLAINT";
    public const string ManualSuppression = "MANUAL_SUPPRESSION";
    public const string CampaignDisabled = "CAMPAIGN_DISABLED";
    public const string DryRun = "DRY_RUN";
    public const string ManualApprovalRequired = "MANUAL_APPROVAL_REQUIRED";
    public const string DailyLimitReached = "DAILY_LIMIT_REACHED";
    public const string SesQuotaReached = "SES_QUOTA_REACHED";
    public const string SafetyPaused = "SAFETY_PAUSED";
    public const string ReadyToSend = "READY_TO_SEND";

    public static string FromGateCode(string? code, PartnerSendContext? ctx = null)
    {
        return code switch
        {
            null => ReadyToSend,
            "dry_run" => DryRun,
            "pause_all_outreach" or "bounce_health_pause" or "bounce_health_confirm_required" or "complaint_pause" => SafetyPaused,
            "missing_authorization_record" => ctx?.AutomaticQualifiedSend == true
                ? AutomaticDisabled
                : ManualApprovalRequired,
            "daily_send_limit" => DailyLimitReached,
            "ses_quota_reached" => SesQuotaReached,
            "duplicate_recipient" => DuplicateEmail,
            "duplicate_organization" => DuplicateOrganization,
            "recent_contact" => Cooldown,
            "campaign_not_active" => CampaignDisabled,
            "suppressed" when ctx?.OptedOut == true => Unsubscribed,
            "suppressed" when ctx?.HardBounced == true => Bounced,
            "suppressed" when ctx?.Complained == true => Complaint,
            "suppressed" => ManualSuppression,
            _ => code.ToUpperInvariant(),
        };
    }

    public static string ForProspect(
        PartnerProspectState p,
        bool hasUnsentDraft,
        bool alreadySent,
        bool suppressedUnsub,
        bool suppressedBounce,
        bool suppressedComplaint,
        bool suppressedManual,
        bool automaticSending,
        bool dryRun,
        bool paused,
        int score,
        int minScore,
        bool followUpDue = false,
        bool followUpScheduledFuture = false,
        bool maxFollowUpsReached = false)
    {
        if (paused) return SafetyPaused;
        if (suppressedUnsub) return Unsubscribed;
        if (suppressedBounce) return Bounced;
        if (suppressedComplaint) return Complaint;
        if (suppressedManual) return ManualSuppression;
        if (alreadySent)
        {
            if (followUpDue) return FollowUpDue;
            if (maxFollowUpsReached) return MaxFollowUps;
            if (followUpScheduledFuture) return FollowUpNotDue;
            return AlreadyContacted;
        }
        if (!p.HasUsableEmail)
        {
            if (string.Equals(p.ContactDiscoveryStatus, "CONTACT_FORM_FOUND", StringComparison.OrdinalIgnoreCase))
                return PublicFormOnly;
            if (string.Equals(p.ContactDiscoveryStatus, "REVIEW_REQUIRED", StringComparison.OrdinalIgnoreCase))
                return NeedsHumanReview;
            if (string.Equals(p.ContactDiscoveryStatus, "NO_PUBLIC_CONTACT", StringComparison.OrdinalIgnoreCase))
                return NoPublicEmail;
            if (p.NextResearchAt is DateTime next && next > DateTime.UtcNow)
                return DiscoveryBackoff;
            if (string.Equals(p.EmailVerificationStatus, "invalid", StringComparison.OrdinalIgnoreCase))
                return InvalidEmail;
            return DiscoveryPending;
        }
        // Score 0 with a usable email is not sendable (unscored / below threshold).
        if (score < minScore) return NotQualified;
        if (dryRun) return DryRun;
        if (hasUnsentDraft && automaticSending) return ReadyToSend;
        if (hasUnsentDraft && !automaticSending) return ManualApprovalRequired;
        // Usable email + score, but no FO0 draft yet — automation should prepare one.
        return DraftMissing;
    }
}

public sealed class PartnerProspectState
{
    public bool HasUsableEmail { get; set; }
    public string? ContactDiscoveryStatus { get; set; }
    public string? EmailVerificationStatus { get; set; }
    public DateTime? NextResearchAt { get; set; }
}
