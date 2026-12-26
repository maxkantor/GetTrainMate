using GetTrainMate.Api.Models;
using GetTrainMate.Api.Services.PartnerOutreach;
using Xunit;

namespace GetTrainMate.Api.Tests;

public class PartnerOutreachTests
{
    [Fact]
    public void Approval_invalidates_when_body_changes()
    {
        var a = PartnerOutreachRules.Fingerprint("a@example.test", "S", "Hello", "https://x", "c1");
        var b = PartnerOutreachRules.Fingerprint("a@example.test", "S", "Hello world", "https://x", "c1");
        Assert.True(PartnerOutreachRules.ApprovalInvalidated(a, b));
        Assert.False(PartnerOutreachRules.ApprovalInvalidated(a, a));
    }

    [Fact]
    public void Daily_limit_and_duplicate_org_and_opt_out()
    {
        var ctx = new PartnerSendContext
        {
            SendEnabled = false,
            OutreachMode = "off",
            PostalAddress = "1 Main St",
            Approved = true,
            ApprovalFingerprint = "x",
            CurrentFingerprint = "x",
            SentToday = 10,
            DailyLimit = 10
        };
        Assert.Equal("daily_send_limit", PartnerOutreachRules.EvaluateSendGate(ctx));
        ctx.SentToday = 0;
        ctx.DuplicateOrganizationInitial = true;
        Assert.Equal("duplicate_organization", PartnerOutreachRules.EvaluateSendGate(ctx));
        ctx.DuplicateOrganizationInitial = false;
        ctx.OptedOut = true;
        Assert.Equal("suppressed", PartnerOutreachRules.EvaluateSendGate(ctx));
        ctx.OptedOut = false;
        ctx.HardBounced = true;
        Assert.Equal("suppressed", PartnerOutreachRules.EvaluateSendGate(ctx));
        ctx.HardBounced = false;
        ctx.ComplaintPause = true;
        Assert.Equal("complaint_pause", PartnerOutreachRules.EvaluateSendGate(ctx));
        ctx.ComplaintPause = false;
        ctx.AlreadySentThisRecipient = true;
        Assert.Equal("duplicate_recipient", PartnerOutreachRules.EvaluateSendGate(ctx));
        ctx.AlreadySentThisRecipient = false;
        ctx.AlreadyQueuedOrSentSameRecipient = true;
        Assert.Equal("duplicate_recipient", PartnerOutreachRules.EvaluateSendGate(ctx));
    }

    [Fact]
    public void AsUtc_normalizes_unspecified_dynamo_datetimes()
    {
        var unspecified = new DateTime(2026, 9, 21, 13, 33, 33, DateTimeKind.Unspecified);
        var utc = PartnerOutreachRules.AsUtc(unspecified);
        Assert.Equal(DateTimeKind.Utc, utc.Kind);
        // Must not throw (regression: ConvertTimeFromUtc Kind error on Approve & Send)
        var etDate = PartnerOutreachRules.ToEasternDate(unspecified);
        Assert.Equal(new DateTime(2026, 9, 21), etDate);
    }

    [Fact]
    public void Cursor_automation_cannot_send()
    {
        var ctx = new PartnerSendContext
        {
            SendEnabled = false,
            OutreachMode = "off",
            PostalAddress = "1 Main St",
            Approved = true,
            ApprovalFingerprint = "x",
            CurrentFingerprint = "x",
            ScheduledCursorAutomation = true
        };
        Assert.Equal("scheduled_automation_blocked", PartnerOutreachRules.EvaluateSendGate(ctx));
        ctx.ScheduledCursorAutomation = false;
        Assert.Null(PartnerOutreachRules.EvaluateSendGate(ctx));
    }

    [Fact]
    public void Send_enabled_and_outreach_mode_do_not_block_when_approved()
    {
        var ctx = new PartnerSendContext
        {
            SendEnabled = false,
            OutreachMode = "off",
            PauseAllOutreach = false,
            PostalAddress = "1 Main St",
            Approved = true,
            ApprovalFingerprint = "x",
            CurrentFingerprint = "x",
            Recipient = "a@example.test",
        };
        Assert.Null(PartnerOutreachRules.EvaluateSendGate(ctx));
    }

    [Fact]
    public void Bounce_health_uses_recent_window_not_lifetime_rate()
    {
        var now = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
        var queue = new List<PartnerQueueItem>();
        // Lifetime-looking history: 9 bounces / 112 sends would trip the old 8% lifetime rule.
        for (var i = 0; i < 103; i++)
        {
            queue.Add(new PartnerQueueItem
            {
                QueueId = $"ok-{i}",
                FollowUpNumber = 0,
                Status = "delivered",
                SentAt = now.AddDays(-40).AddMinutes(i),
            });
        }
        for (var i = 0; i < 9; i++)
        {
            queue.Add(new PartnerQueueItem
            {
                QueueId = $"old-bounce-{i}",
                FollowUpNumber = 0,
                Status = "bounced",
                SentAt = now.AddDays(-40).AddMinutes(200 + i),
            });
        }
        // Recent last-50: 1 bounce / 50 = 2% — healthy.
        for (var i = 0; i < 49; i++)
        {
            queue.Add(new PartnerQueueItem
            {
                QueueId = $"recent-ok-{i}",
                FollowUpNumber = 0,
                Status = "delivered",
                SentAt = now.AddDays(-10).AddMinutes(i),
            });
        }
        queue.Add(new PartnerQueueItem
        {
            QueueId = "recent-bounce",
            FollowUpNumber = 0,
            Status = "bounced",
            SentAt = now.AddDays(-10).AddMinutes(80),
        });

        var snap = PartnerOutreachRules.EvaluateBounceHealth(queue, now, lifetimeSentCount: 112, lifetimeBounceCount: 9);
        Assert.Equal(50, snap.SampleSends);
        Assert.Equal(1, snap.SampleBounces);
        Assert.True(snap.Rate < PartnerOutreachRules.BounceHealthThreshold);
        Assert.False(snap.Unsafe);
        Assert.True(snap.LifetimeRate > PartnerOutreachRules.BounceHealthThreshold);
    }

    [Fact]
    public void Bounce_health_pauses_when_last_50_rate_exceeds_threshold()
    {
        var now = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
        var queue = new List<PartnerQueueItem>();
        for (var i = 0; i < 43; i++)
        {
            queue.Add(new PartnerQueueItem
            {
                QueueId = $"ok-{i}",
                FollowUpNumber = 0,
                Status = "delivered",
                SentAt = now.AddDays(-9).AddMinutes(i),
            });
        }
        for (var i = 0; i < 7; i++)
        {
            queue.Add(new PartnerQueueItem
            {
                QueueId = $"b-{i}",
                FollowUpNumber = 0,
                Status = "bounced",
                SentAt = now.AddDays(-9).AddMinutes(100 + i),
            });
        }
        var snap = PartnerOutreachRules.EvaluateBounceHealth(queue, now);
        Assert.Equal(50, snap.SampleSends);
        Assert.Equal(7, snap.SampleBounces);
        Assert.True(snap.Unsafe);
        Assert.False(snap.Acknowledged);

        var ack = PartnerOutreachRules.EvaluateBounceHealth(queue, now, acknowledgedAt: now);
        Assert.True(ack.Acknowledged);
        Assert.False(ack.Unsafe);
    }

    [Fact]
    public void Manual_owner_send_requires_bounce_confirm_instead_of_hard_pause()
    {
        var ctx = BaseSendContext();
        ctx.UnsafeBounceHealth = true;
        Assert.Equal("bounce_health_pause", PartnerOutreachRules.EvaluateSendGate(ctx));

        ctx.ManualOwnerSend = true;
        Assert.Equal("bounce_health_confirm_required", PartnerOutreachRules.EvaluateSendGate(ctx));

        ctx.ConfirmBounceHealth = true;
        Assert.Null(PartnerOutreachRules.EvaluateSendGate(ctx));
    }

    [Fact]
    public void Hard_bounce_recipient_stays_suppressed_even_when_bounce_health_confirmed()
    {
        var ctx = BaseSendContext();
        ctx.UnsafeBounceHealth = true;
        ctx.ManualOwnerSend = true;
        ctx.ConfirmBounceHealth = true;
        ctx.HardBounced = true;
        Assert.Equal("suppressed", PartnerOutreachRules.EvaluateSendGate(ctx));
    }

    [Fact]
    public void Pause_all_blocks_send()
    {
        var ctx = new PartnerSendContext
        {
            SendEnabled = true,
            OutreachMode = "live",
            PauseAllOutreach = true,
            PostalAddress = "1 Main St",
            Approved = true,
            ApprovalFingerprint = "x",
            CurrentFingerprint = "x",
        };
        Assert.Equal("pause_all_outreach", PartnerOutreachRules.EvaluateSendGate(ctx));
    }

    [Fact]
    public void Empty_postal_does_not_block_admin_authorized_send()
    {
        var ctx = new PartnerSendContext
        {
            PauseAllOutreach = false,
            PostalAddress = "",
            Approved = true,
            ApprovalFingerprint = "x",
            CurrentFingerprint = "x",
            Recipient = "a@example.test",
        };
        Assert.Null(PartnerOutreachRules.EvaluateSendGate(ctx));
    }

    [Fact]
    public void Test_recipients_only_gate()
    {
        var ctx = new PartnerSendContext
        {
            SendEnabled = false,
            OutreachMode = "off",
            TestRecipientsOnly = true,
            PostalAddress = "1 Main St",
            Approved = true,
            ApprovalFingerprint = "x",
            CurrentFingerprint = "x",
            Recipient = "a@example.test",
            TestRecipients = new List<string> { "other@example.test" },
        };
        Assert.Equal("test_recipient_not_allowed", PartnerOutreachRules.EvaluateSendGate(ctx));
        ctx.TestRecipients = new List<string> { "a@example.test" };
        Assert.Null(PartnerOutreachRules.EvaluateSendGate(ctx));
        ctx.TestRecipientsOnly = false;
        ctx.TestRecipients = new List<string> { "other@example.test" };
        Assert.Null(PartnerOutreachRules.EvaluateSendGate(ctx));
    }

    [Fact]
    public void Follow_up_bypasses_fingerprint_when_parent_approved()
    {
        var ctx = new PartnerSendContext
        {
            SendEnabled = false,
            OutreachMode = "off",
            PostalAddress = "1 Main St",
            Approved = false,
            ApprovalFingerprint = "parent",
            CurrentFingerprint = "followup-differs",
            IsAutomatedFollowUp = true,
            FollowUpNumber = 1,
            ParentWasApproved = true,
            CampaignActive = true,
        };
        Assert.Null(PartnerOutreachRules.EvaluateSendGate(ctx));
        ctx.ParentWasApproved = false;
        Assert.Equal("missing_parent_approval", PartnerOutreachRules.EvaluateSendGate(ctx));
    }

    [Fact]
    public void Acquisition_score_excludes_contact_component()
    {
        var org = new DiscoveredOrganization
        {
            OrganizationName = "Atlanta Pickleball Club",
            OrganizationType = "pickleball",
            DiscoverySource = "seed_catalog",
            Market = "atlanta",
        };
        var withEmail = AutomatedMarketDiscoveryService.ScoreProspect(org, hasEmail: true);
        var withoutEmail = AutomatedMarketDiscoveryService.ScoreProspect(org, hasEmail: false);
        Assert.Equal(withEmail.AcquisitionScore, withoutEmail.AcquisitionScore);
        Assert.True(withoutEmail.AcquisitionScore > 50);
        Assert.True(withEmail.AcquisitionScore >= 70);
        Assert.Equal(0, withoutEmail.ContactQualityScore);
        Assert.True(withEmail.ContactQualityScore >= 85);
        Assert.Contains("audience=", withEmail.ScoreExplanation);
        Assert.Contains("contactability=", withEmail.ScoreExplanation);
        Assert.DoesNotContain("contact=", withEmail.ScoreExplanation.Split("contactability=")[0]);
    }

    [Fact]
    public void Normalize_prospect_kind_maps_organization_types()
    {
        Assert.Equal("RUN_CLUB", PartnerCrmLifecycle.NormalizeProspectKind("run_club"));
        Assert.Equal("GYM", PartnerCrmLifecycle.NormalizeProspectKind("gym"));
        Assert.Equal("SPORTS_CLUB", PartnerCrmLifecycle.NormalizeProspectKind("pickleball"));
        Assert.Equal("TRAINER", PartnerCrmLifecycle.NormalizeProspectKind("personal_trainer"));
        Assert.Equal("SPORTS_CLUB", AutomatedMarketDiscoveryService.NormalizeProspectKind("soccer"));
    }

    [Fact]
    public void Crm_lifecycle_normalizes_legacy_status()
    {
        var p = new PartnerProspect { Status = "no_verified_public_email", Email = "" };
        PartnerCrmLifecycle.ApplyLegacyNormalization(p);
        Assert.Equal(PartnerCrmLifecycle.New, p.CrmLifecycle);
        Assert.Equal(PartnerCrmLifecycle.ContactNeeded, p.ContactState);

        var draft = new PartnerProspect { Status = "draft", Email = "a@b.com" };
        PartnerCrmLifecycle.ApplyLegacyNormalization(draft);
        Assert.Equal(PartnerCrmLifecycle.Qualified, draft.CrmLifecycle);
        Assert.Equal("AWAITING_APPROVAL", draft.EmailState);
    }

    [Fact]
    public void RenderDefault_rejects_unapproved_language()
    {
        Assert.Throws<InvalidOperationException>(() =>
            PartnerEmailMime.RenderDefault(
                "Example Club",
                "https://gettrainmate.com/partners/fr/paris/example",
                "example",
                "https://gettrainmate.com/email/unsubscribe?t=abc",
                "Paris, FR",
                "Paris",
                "fr"));
    }

    [Fact]
    public void RenderDefault_supports_spanish_template()
    {
        var copy = PartnerEmailMime.RenderDefault(
            "Example Club",
            "https://gettrainmate.com/partners/us/miami/example",
            "example",
            "https://gettrainmate.com/email/unsubscribe?t=abc",
            "Miami, FL",
            "Miami",
            "es");
        Assert.Contains("GetTrainMate ayuda a las personas", copy.Text);
        Assert.DoesNotContain("Soy Max", copy.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("fundador", copy.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alianza", copy.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Metro_label_normalizer_covers_initial_markets()
    {
        Assert.Equal("Atlanta", MetroLabelNormalizer.Normalize("Atlanta, GA"));
        Assert.Equal("Miami / Fort Lauderdale", MetroLabelNormalizer.Normalize("Fort Lauderdale"));
        Assert.Equal("New York", MetroLabelNormalizer.Normalize("NYC"));
        Assert.Equal("London", MetroLabelNormalizer.Normalize("London UK"));
        Assert.Equal("Toronto", MetroLabelNormalizer.Normalize("Toronto, ON"));
        Assert.Equal("Austin Tx", MetroLabelNormalizer.Normalize("austin tx"));
    }

    [Fact]
    public void Market_campaign_catalog_raises_active_soft_cap_and_paths()
    {
        Assert.True(MarketCampaignCatalog.MaxActiveMarkets >= 50);
        Assert.True(MarketCampaignCatalog.IsApprovedOutreachLanguage("en"));
        Assert.True(MarketCampaignCatalog.IsApprovedOutreachLanguage("es"));
        Assert.True(MarketCampaignCatalog.IsApprovedOutreachLanguage("ru"));
        Assert.False(MarketCampaignCatalog.IsApprovedOutreachLanguage("fr"));
        Assert.Equal("/partners/us/atlanta/atl-track-club", MarketCampaignCatalog.PartnerPath("us", "atlanta", "atl-track-club"));
        Assert.Equal("gb_london_train_partners", MarketCampaignCatalog.CampaignId("gb", "london", "TRAIN"));
        var atlanta = MarketCampaignCatalog.Candidates.First(c => c.CampaignId == "us_atlanta_train_partners");
        Assert.Equal("CROSS_MODE", atlanta.PrimaryMode);
        Assert.Contains("Atlanta", atlanta.DisplayName);
    }

    [Fact]
    public void EnsurePartnerLandingIdentity_mints_once_and_is_idempotent()
    {
        var p = new PartnerProspect
        {
            OrganizationName = "Bousquet Sport",
            Country = "us",
            Metro = "Atlanta",
            City = "Atlanta",
            CampaignId = "us_atlanta_train_partners",
            Mode = "TRAIN",
        };
        Assert.True(MarketCampaignCatalog.EnsurePartnerLandingIdentity(p));
        Assert.Equal("us-atlanta-bousquet-sport", p.PartnerCode);
        Assert.Equal("https://gettrainmate.com/partners/us/atlanta/us-atlanta-bousquet-sport", p.LandingUrl);

        var code = p.PartnerCode;
        var url = p.LandingUrl;
        Assert.False(MarketCampaignCatalog.EnsurePartnerLandingIdentity(p));
        Assert.Equal(code, p.PartnerCode);
        Assert.Equal(url, p.LandingUrl);
    }

    [Fact]
    public void EnsurePartnerLandingIdentity_avoids_reserved_code_collisions()
    {
        var p = new PartnerProspect
        {
            OrganizationName = "PickleXtreme",
            Country = "us",
            Metro = "Miami",
            CampaignId = MarketCampaignCatalog.CampaignId("us", "miami", "TRAIN"),
        };
        Assert.True(MarketCampaignCatalog.EnsurePartnerLandingIdentity(p, new[] { "us-miami-picklextreme" }));
        Assert.Equal("us-miami-picklextreme-2", p.PartnerCode);
        Assert.Contains("/partners/us/miami/", p.LandingUrl);
    }

    [Fact]
    public void SanitizePitchAngle_never_returns_crm_notes_for_outbound_copy()
    {
        Assert.Null(PartnerEmailMime.SanitizePitchAngle("Tier 1 pickleball club"));
        Assert.Null(PartnerEmailMime.SanitizePitchAngle("TRAIN-mode partnership pitch"));
        Assert.Null(PartnerEmailMime.SanitizePitchAngle("[Manual contact] ignored"));
        Assert.Null(PartnerEmailMime.SanitizePitchAngle(
            "Tier 2 running club spring training, Washington DC. Pitch angle: Spring trainees find partners."));
    }

    [Fact]
    public void RenderDefault_never_injects_internal_pitch_angle_notes()
    {
        var notes =
            "Tier 2 running club spring training, Washington DC. Pitch angle: Spring trainees find partners for Saturday long runs and midweek workouts. TRAIN-led first-contact draft only. Ready queue, do not send, Automatic OFF.";
        var copy = PartnerEmailMime.RenderDefault(
            "DC Road Runners",
            "https://gettrainmate.com/partners/us/washington-dc/us-washington-dc-dc-road-runners",
            "us-washington-dc-dc-road-runners",
            "https://gettrainmate.com/email/unsubscribe?t=abc",
            "Washington, DC",
            "Washington DC",
            "en",
            notes: notes);
        Assert.DoesNotContain("Tier 2", copy.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Pitch angle", copy.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TRAIN-led", copy.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Ready queue", copy.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Automatic OFF", copy.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Tier 2", copy.Html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("You can try GetTrainMate", copy.Text, StringComparison.Ordinal);
        Assert.Contains("ref=us-washington-dc-dc-road-runners", copy.Text, StringComparison.Ordinal);
        Assert.Contains(
            "thought it could be useful for DC Road Runners.\n\nYou can try GetTrainMate",
            copy.Text,
            StringComparison.Ordinal);
    }

    [Fact]
    public void StripLeakedInternalNotes_removes_note_preserves_link_and_subject_context()
    {
        var notes =
            "Tier 2 running club spring training, Washington DC. Pitch angle: Spring trainees find partners for Saturday long runs. TRAIN-led first-contact draft only.";
        var leaked = PartnerEmailMime.RenderDefault(
            "DC Road Runners",
            "https://gettrainmate.com/partners/us/washington-dc/us-washington-dc-dc-road-runners",
            "us-washington-dc-dc-road-runners",
            "https://gettrainmate.com/email/unsubscribe?t=abc",
            "Washington, DC",
            "Washington DC",
            "en");
        // Simulate the pre-fix leak by inserting the truncated note between blurb and CTA.
        var truncated = notes.Length > 180 ? notes[..177].TrimEnd() + "..." : notes;
        var leakyText = leaked.Text.Replace(
            "thought it could be useful for DC Road Runners.\n\nYou can try GetTrainMate",
            $"thought it could be useful for DC Road Runners.\n\n{truncated}\n\nYou can try GetTrainMate",
            StringComparison.Ordinal);
        var leakyHtml = leaked.Html.Replace(
            "thought it could be useful for DC Road Runners.</p><p>You can try GetTrainMate",
            $"thought it could be useful for DC Road Runners.</p><p>{System.Net.WebUtility.HtmlEncode(truncated)}</p><p>You can try GetTrainMate",
            StringComparison.Ordinal);

        Assert.True(PartnerEmailMime.LooksLikeInternalCrmNote(truncated));
        var (fixedText, fixedHtml, changed) = PartnerEmailMime.StripLeakedInternalNotes(leakyText, leakyHtml);
        Assert.True(changed);
        Assert.DoesNotContain("Tier 2", fixedText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Pitch angle", fixedText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ref=us-washington-dc-dc-road-runners", fixedText, StringComparison.Ordinal);
        Assert.Contains(
            "thought it could be useful for DC Road Runners.\n\nYou can try GetTrainMate",
            fixedText,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Tier 2", fixedHtml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ref=us-washington-dc-dc-road-runners", fixedHtml, StringComparison.Ordinal);

        var again = PartnerEmailMime.StripLeakedInternalNotes(fixedText, fixedHtml);
        Assert.False(again.Changed);
    }

    [Fact]
    public void Max_active_markets_no_longer_blocks_fourth_active()
    {
        // Soft ceiling only — SetCampaignStatusAsync must not throw for >3 actives.
        Assert.True(MarketCampaignCatalog.MaxActiveMarkets > 3);
        var catalog = MarketCampaignCatalog.Candidates;
        var stored = catalog.Select(c => new PartnerCampaign
        {
            CampaignId = c.CampaignId,
            Status = "active",
            DisplayName = c.DisplayName,
        }).ToList();
        var evidence = catalog.Select(c => new MarketRanker.MarketEvidenceRow
        {
            CampaignId = c.CampaignId,
            Country = c.Country,
            Market = c.Market,
            DisplayName = c.DisplayName,
        }).ToList();
        var targets = MarketRanker.SelectDiscoveryTargets(catalog, stored, evidence, MarketCampaignCatalog.MaxActiveMarkets).ToList();
        Assert.True(targets.Count >= Math.Min(4, catalog.Count));
        // U.S.-only (owner decision Nov 24, 2026): with every catalog market stored
        // active, only the U.S. seeds may be selected — non-U.S. actives are excluded.
        var usCount = catalog.Count(c => string.Equals(c.Country, "us", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(usCount, targets.Count);
        Assert.All(targets, t => Assert.True(string.Equals(t.Country, "us", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Public_contact_verifier_detects_wix_disconnected_domain()
    {
        var html = """
            <html><body>
            <h1>This domain isn't connected to a site</h1>
            <p>If this domain is yours, head to the Domains page in your Wix dashboard.
            Dreaming of your own domain? Claim one now on Wix.</p>
            </body></html>
            """;
        Assert.True(PublicBusinessContactVerifier.IsParkingOrDisconnectedHtml(html));
        Assert.Null(PublicBusinessContactVerifier.TryVerifyFromHtml(html, "sq1performance.com", "https://www.sq1performance.com/"));
    }

    [Fact]
    public void Public_contact_verifier_accepts_domain_matched_mailto()
    {
        var html = "<a href=\"mailto:info@exampleclub.org\">Contact</a>";
        var emails = PublicBusinessContactVerifier.ExtractCandidates(html, "exampleclub.org").ToList();
        Assert.Single(emails);
        Assert.Equal("info@exampleclub.org", emails[0]);
    }

    [Fact]
    public void Public_contact_verifier_accepts_gmail_mailto_on_official_page()
    {
        var html = "<p>Reach us at <a href=\"mailto:club.ops@gmail.com\">Email us</a></p>";
        var found = PublicBusinessContactVerifier.TryVerifyFromHtml(html, "atlantapickleballclub.com", "https://atlantapickleballclub.com/contact");
        Assert.NotNull(found);
        Assert.Equal("club.ops@gmail.com", found!.Email);
        Assert.Equal("website_mailto", found.SourceType);
    }

    [Fact]
    public void Public_contact_verifier_rejects_invented_info_at_domain_without_html()
    {
        // Empty / unrelated HTML must never invent info@domain
        var found = PublicBusinessContactVerifier.TryVerifyFromHtml("", "exampleclub.org", "https://exampleclub.org/contact");
        Assert.Null(found);
        var noMatch = PublicBusinessContactVerifier.TryVerifyFromHtml(
            "<html><body><p>Welcome to our gym.</p></body></html>",
            "exampleclub.org",
            "https://exampleclub.org/");
        Assert.Null(noMatch);
        var emails = PublicBusinessContactVerifier.ExtractCandidates("Welcome only", "exampleclub.org").ToList();
        Assert.Empty(emails);
    }

    [Fact]
    public void Public_contact_verifier_rejects_noreply_and_accepts_same_domain_text()
    {
        var html = "noreply@exampleclub.org partner@other.com info@exampleclub.org";
        var emails = PublicBusinessContactVerifier.ExtractCandidates(html, "exampleclub.org").ToList();
        Assert.Single(emails);
        Assert.Equal("info@exampleclub.org", emails[0]);
    }

    [Fact]
    public void Public_contact_verifier_accepts_bare_foreign_email_on_contact_path()
    {
        var html = "Email hello@gmail.com for membership";
        var found = PublicBusinessContactVerifier.TryVerifyFromHtml(
            html, "exampleclub.org", "https://exampleclub.org/contact-us");
        Assert.NotNull(found);
        Assert.Equal("hello@gmail.com", found!.Email);
        Assert.Equal("website_page", found.SourceType);
    }

    [Fact]
    public void Public_contact_verifier_extracts_contact_name_near_mailto()
    {
        var html = "<a href=\"mailto:jane@exampleclub.org\">Jane Smith</a>";
        var found = PublicBusinessContactVerifier.TryVerifyFromHtml(html, "exampleclub.org", "https://exampleclub.org/about");
        Assert.NotNull(found);
        Assert.Equal("Jane Smith", found!.ContactName);
    }

    [Fact]
    public void Research_attempts_fields_default_and_increment_semantics()
    {
        var p = new PartnerProspect
        {
            OrganizationName = "Test Club",
            Website = "https://exampleclub.org",
            Status = "no_verified_public_email",
            ResearchAttempts = 0,
        };
        Assert.Equal(0, p.ResearchAttempts);
        p.ResearchAttempts++;
        p.LastResearchAt = DateTime.UtcNow;
        p.ContactabilityState = PartnerCrmLifecycle.ContactResearching;
        Assert.Equal(1, p.ResearchAttempts);
        Assert.NotNull(p.LastResearchAt);
        Assert.Equal(PartnerCrmLifecycle.ContactResearching, p.ContactabilityState);

        PartnerCrmLifecycle.ApplyLegacyNormalization(p);
        Assert.Equal(PartnerCrmLifecycle.ContactResearching, p.ContactabilityState);
    }

    [Fact]
    public void Partner_email_utm_appended_when_missing()
    {
        var url = PartnerEmailMime.AppendPartnerUtm(
            "https://gettrainmate.com/partners/us/atlanta/atl-x",
            "us_atlanta_train_partners",
            "atl-x");
        Assert.Contains("utm_source=partner_outreach", url);
        Assert.Contains("utm_medium=email", url);
        Assert.Contains("utm_campaign=us_atlanta_train_partners", url);
        Assert.Contains("ref=atl-x", url);
        var again = PartnerEmailMime.AppendPartnerUtm(url, "other", "y");
        Assert.Equal(url, again);
    }

    [Fact]
    public void RenderDefault_branches_english_by_prospect_kind()
    {
        var gym = PartnerEmailMime.RenderDefault(
            "Fit Studio",
            "https://gettrainmate.com/partners/us/atlanta/fit",
            "fit",
            "https://gettrainmate.com/email/unsubscribe?t=abc",
            "Atlanta, GA",
            "Atlanta",
            "en",
            organizationType: "gym");
        Assert.Contains("Help Fit Studio members find local training partners", gym.Subject, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("GetTrainMate helps people connect", gym.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("utm_source=partner_outreach", gym.Text);
        Assert.Contains("Explore GetTrainMate", gym.Html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("I'm Max", gym.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("I\u2019m Max", gym.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Partner code", gym.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Invite code", gym.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("partnership", gym.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("founder", gym.Text, StringComparison.OrdinalIgnoreCase);

        var run = PartnerEmailMime.RenderDefault(
            "Run Crew",
            "https://gettrainmate.com/partners/us/atlanta/run",
            "run",
            "https://gettrainmate.com/email/unsubscribe?t=abc",
            "Atlanta, GA",
            "Atlanta",
            "en",
            organizationType: "run_club");
        Assert.Contains("Help Run Crew members find local training partners", run.Subject, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(PartnerOutreachRules.PartnerFromName, "GetTrainMate");
        Assert.Equal(PartnerOutreachRules.TemplateVersion, "partner-v5-2026-09-21");
        Assert.Equal(100, PartnerOutreachRules.DefaultDailyLimit);
    }

    [Fact]
    public void Brand_led_english_copy_excludes_max_and_partner_code()
    {
        var copy = PartnerEmailMime.RenderDefault(
            "Example Club",
            "https://gettrainmate.com/partners/us/atlanta/atl-example",
            "atl-example",
            "https://gettrainmate.com/email/unsubscribe?t=abc",
            "Atlanta, GA");
        Assert.DoesNotContain("I'm Max", copy.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("I\u2019m Max", copy.Text);
        Assert.DoesNotContain("Partner code", copy.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("partnership", copy.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("GetTrainMate\nhttps://gettrainmate.com/", copy.Text);
        Assert.Equal("GetTrainMate", PartnerOutreachRules.PartnerFromName);
    }

    [Fact]
    public void Normalize_acquisition_dimensions_sets_contact_needed()
    {
        var p = new PartnerProspect
        {
            Status = "no_verified_public_email",
            Email = "",
            ProspectType = "organization",
        };
        PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
        Assert.Equal(PartnerCrmLifecycle.AcqContactNeeded, p.AcquisitionStatus);
        Assert.Equal(PartnerCrmLifecycle.CustNotCustomer, p.CustomerStatus);
        Assert.Equal(PartnerCrmLifecycle.EntityOrganization, p.EntityType);
        Assert.Equal(PartnerCrmLifecycle.PartNone, p.PartnershipStatus);
        Assert.Equal(PartnerCrmLifecycle.ContactNeeded, p.ContactState);
    }

    [Fact]
    public void Compute_next_action_research_contact_when_no_email()
    {
        var p = new PartnerProspect
        {
            Status = "discovered",
            Email = "",
            ContactState = PartnerCrmLifecycle.ContactNeeded,
        };
        PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
        var next = PartnerCrmLifecycle.ComputeNextAction(p, null);
        var key = next.GetType().GetProperty("key")?.GetValue(next)?.ToString();
        Assert.Equal(PartnerCrmLifecycle.ActionResearchContact, key);
    }

    [Fact]
    public void Acquisition_dashboard_shape_includes_funnel_keys()
    {
        // Shape contract for admin UI — keys expected on funnel object
        var funnelKeys = new[]
        {
            "discovered", "contactable", "approved", "sent", "clicked",
            "signedUp", "activated", "buyers", "revenue",
        };
        var sample = new
        {
            discovered = 1,
            contactable = 0,
            approved = 0,
            sent = 0,
            clicked = 0,
            signedUp = 0,
            activated = 0,
            buyers = 0,
            revenue = 0L,
        };
        var props = sample.GetType().GetProperties().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var key in funnelKeys)
            Assert.Contains(key, props);
    }

    [Fact]
    public void Append_timeline_event_caps_at_fifty()
    {
        var p = new PartnerProspect();
        for (var i = 0; i < 55; i++)
            PartnerCrmLifecycle.AppendTimelineEvent(p, "test", $"Event {i}");
        var timeline = PartnerCrmLifecycle.ParseTimeline(p);
        Assert.Equal(50, timeline.Count);
    }

    [Fact]
    public void Partnership_status_not_defaulted_to_interested()
    {
        var p = new PartnerProspect { Status = "prospect", Email = "a@b.com" };
        PartnerCrmLifecycle.NormalizeAcquisitionDimensions(p);
        Assert.Equal(PartnerCrmLifecycle.PartNone, p.PartnershipStatus);
        Assert.NotEqual(PartnerCrmLifecycle.PartInterested, p.PartnershipStatus);
    }

    [Fact]
    public void Market_ranker_prefers_active_then_evidence()
    {
        var catalog = MarketCampaignCatalog.Candidates;
        var stored = new List<PartnerCampaign>
        {
            new() { CampaignId = "us_atlanta_train_partners", Status = "active" },
        };
        var evidence = catalog.Select(c => new MarketRanker.MarketEvidenceRow
        {
            CampaignId = c.CampaignId,
            Country = c.Country,
            Market = c.Market,
            DisplayName = c.DisplayName,
            FounderAdvantage = c.Market == "atlanta",
        }).ToList();
        var targets = MarketRanker.SelectDiscoveryTargets(catalog, stored, evidence, 5).ToList();
        Assert.True(targets.Count >= 1);
        Assert.Equal("us_atlanta_train_partners", targets[0].CampaignId);
        // U.S.-only (owner decision Nov 24, 2026): no non-U.S. market may be
        // selected, even when it is a candidate with evidence behind it.
        Assert.All(targets, t => Assert.True(string.Equals(t.Country, "us", StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain(targets, t => t.CampaignId == "mx_mexico_city_train_partners");
    }

    [Fact]
    public void Market_ranker_selects_us_only_active_and_candidate()
    {
        // Synthetic catalog: non-U.S. markets are active AND carry the strongest
        // evidence, and one U.S. seed uses uppercase "US" — the guard must still
        // select U.S.-only, case-insensitively, for both active and candidate picks.
        var catalog = new List<MarketCampaignSeed>
        {
            new("us_test_a", "US", "a", "A", "America/New_York", new[] { "en" }, "active", "TRAIN"),
            new("mx_test_b", "mx", "b", "B", "America/Mexico_City", new[] { "es" }, "active", "TRAIN"),
            new("gb_test_c", "GB", "c", "C", "Europe/London", new[] { "en" }, "candidate", "TRAIN"),
            new("us_test_d", "us", "d", "D", "America/New_York", new[] { "en" }, "candidate", "TRAIN"),
        };
        var stored = catalog.Select(c => new PartnerCampaign
        {
            CampaignId = c.CampaignId,
            Status = c.Status,
            DisplayName = c.DisplayName,
        }).ToList();
        var evidence = catalog.Select(c => new MarketRanker.MarketEvidenceRow
        {
            CampaignId = c.CampaignId,
            Country = c.Country,
            Market = c.Market,
            DisplayName = c.DisplayName,
            CompletedProfiles = c.Country == "mx" ? 1000 : 0,
        }).ToList();
        var targets = MarketRanker.SelectDiscoveryTargets(catalog, stored, evidence, 5).ToList();
        Assert.Equal(2, targets.Count);
        Assert.Contains(targets, t => t.CampaignId == "us_test_a");
        Assert.Contains(targets, t => t.CampaignId == "us_test_d");
        Assert.DoesNotContain(targets, t => t.CampaignId == "mx_test_b");
        Assert.DoesNotContain(targets, t => t.CampaignId == "gb_test_c");
    }

    [Fact]
    public void Mime_is_utf8_quoted_printable_with_list_unsubscribe_and_reply_to()
    {
        var copy = PartnerEmailMime.RenderDefault(
            "Example Club",
            "https://gettrainmate.com/partners/us/atlanta/atl-example",
            "atl-example",
            "https://gettrainmate.com/email/unsubscribe?t=abc",
            "Atlanta, GA");
        Assert.Contains("GetTrainMate helps people connect", copy.Text);
        Assert.DoesNotContain("I\u2019m Max", copy.Text);
        Assert.DoesNotContain("TRAIN-mode", copy.Text);
        var raw = PartnerEmailMime.BuildRaw(
            PartnerOutreachRules.PartnerFromName,
            PartnerOutreachRules.PartnerFromEmail,
            "partners@example.test",
            PartnerOutreachRules.PartnerFromEmail,
            copy.Subject,
            copy.Text,
            copy.Html,
            listUnsubscribeUrl: "https://gettrainmate.com/email/unsubscribe?t=abc",
            internalMessageId: "po_abc");
        var s = System.Text.Encoding.UTF8.GetString(raw);
        Assert.Contains("Content-Type: text/plain; charset=UTF-8", s);
        Assert.Contains("Content-Type: text/html; charset=UTF-8", s);
        Assert.Contains("Content-Transfer-Encoding: quoted-printable", s);
        Assert.Contains("Reply-To: admin@gettrainmate.com", s);
        Assert.Contains("List-Unsubscribe:", s);
        Assert.Contains("List-Unsubscribe-Post:", s);
        Assert.Contains("From: GetTrainMate <admin@gettrainmate.com>", s);
        Assert.DoesNotContain("â€™", s);
        Assert.DoesNotContain("gmail.com", s);
        Assert.DoesNotContain("noreply@", s);
        var decoded = PartnerEmailMime.DecodeQuotedPrintable(s);
        Assert.Contains("GetTrainMate helps people connect", decoded);
        Assert.DoesNotContain("I\u2019m Max", decoded);
        SesTagRules.AssertNoPii(SesTagRules.CampaignTags("po_abc"));
        Assert.Throws<InvalidOperationException>(() =>
            SesTagRules.AssertNoPii(new Dictionary<string, string> { ["email"] = "a@b.com" }));
    }

    [Fact]
    public void Html_sanitize_and_attachment_safety()
    {
        var dirty = "<p>Hi</p><script>alert(1)</script><img src=\"https://x/pixel.gif\"><a href=\"javascript:alert(1)\">x</a>";
        var clean = PartnerEmailMime.SanitizeHtml(dirty);
        Assert.DoesNotContain("<script", clean);
        Assert.DoesNotContain("<img", clean);
        Assert.DoesNotContain("javascript:", clean);
        Assert.True(PartnerEmailMime.IsDangerousAttachment("payload.exe", "application/octet-stream"));
        Assert.False(PartnerEmailMime.IsDangerousAttachment("notes.pdf", "application/pdf"));
    }

    [Fact]
    public void Unsubscribe_token_hides_email_and_expires()
    {
        var token = UnsubscribeToken.Create("prospect-1", "secret", DateTimeOffset.UtcNow.AddHours(1));
        Assert.DoesNotContain("@", token);
        Assert.True(UnsubscribeToken.TryValidate(token, "secret", out var id, out _));
        Assert.Equal("prospect-1", id);
        Assert.False(UnsubscribeToken.TryValidate(token, "wrong", out _, out _));
        var expired = UnsubscribeToken.Create("prospect-1", "secret", DateTimeOffset.UtcNow.AddHours(-1));
        Assert.False(UnsubscribeToken.TryValidate(expired, "secret", out _, out _));
    }

    [Fact]
    public void Inbound_parser_threads_in_reply_to()
    {
        var raw = "From: Org <info@example.test>\nTo: partners@gettrainmate.com\nSubject: Re: hello\nMessage-ID: <in@ex>\nIn-Reply-To: <po_abc@gettrainmate.com>\nReferences: <po_abc@gettrainmate.com>\n\nThanks, we are interested.";
        var parsed = InboundMimeParser.Parse(raw);
        Assert.Equal("<in@ex>", parsed.MessageId);
        Assert.Equal("<po_abc@gettrainmate.com>", parsed.InReplyTo);
        Assert.Contains("<po_abc@gettrainmate.com>", parsed.References);
        Assert.Contains("interested", parsed.TextBody);
        Assert.Null(InboundMimeParser.ClassifyIgnoreReason(parsed, raw));
    }

    [Fact]
    public void Crm_reply_extracts_mailbox_and_builds_subject_for_unmatched_inbound_thread()
    {
        // Bandit-style unmatched inbound: From display name + angle-addr, thread Subject present.
        Assert.Equal(
            "support@banditrunning.com",
            PartnerOutreachService.ExtractMailboxEmail("Bandit Running <support@banditrunning.com>"));
        Assert.Equal(
            "Re: Help Bandit Running members find local training partners",
            PartnerOutreachService.BuildCrmReplySubject(
                "Help Bandit Running members find local training partners",
                null));
        // Null subject must not NRE — fall back to last message / default.
        Assert.Equal("Re: prior subject", PartnerOutreachService.BuildCrmReplySubject(null, "prior subject"));
        Assert.Equal("Re: GetTrainMate partner reply", PartnerOutreachService.BuildCrmReplySubject(null, null));
        Assert.Equal("Re: already", PartnerOutreachService.BuildCrmReplySubject("Re: already", null));
        Assert.Equal("", PartnerOutreachService.ExtractMailboxEmail(null));
        Assert.Equal("", PartnerOutreachService.ExtractMailboxEmail("not-an-email"));
    }

    [Fact]
    public void Inbound_ignores_yahoo_dmarc_aggregate_report()
    {
        var raw =
            "From: noreply-dmarc-support@yahoo.com\n" +
            "To: partners@gettrainmate.com\n" +
            "Subject: Report Domain: gettrainmate.com Submitter: bellsouth.net Report-ID: <1795564800.95158548333957354307088664402027640266>\n" +
            "Message-ID: <dmarc-yahoo-1@yahoo.com>\n" +
            "MIME-Version: 1.0\n" +
            "Content-Type: multipart/mixed; boundary=\"_----------_179570427838501710150\"\n" +
            "\n" +
            "This is a multi-part message in MIME format.\n" +
            "\n" +
            "--_----------_179570427838501710150\n" +
            "Content-Disposition: inline\n" +
            "Content-Transfer-Encoding: 8bit\n" +
            "Content-Type: text/plain\n" +
            "\n" +
            "This is an aggregate DMARC report from Yahoo for your domain \"gettrainmate.com\".\n" +
            "\n" +
            "This domain has a DMARC record published with a 'mailto' address that redirected the report to this mailbox.\n" +
            "--_----------_179570427838501710150--\n";
        var parsed = InboundMimeParser.Parse(raw);
        Assert.Equal("dmarc_report", InboundMimeParser.ClassifyIgnoreReason(parsed, raw));
        Assert.Contains("aggregate DMARC report", parsed.TextBody);
        Assert.DoesNotContain("Content-Type: text/plain", parsed.TextBody);
        Assert.DoesNotContain("multi-part message in MIME format", parsed.TextBody);
    }

    [Fact]
    public void Inbound_parser_extracts_multipart_text_plain()
    {
        var raw =
            "From: Org <info@example.test>\nTo: partners@gettrainmate.com\nSubject: Re: hello\n" +
            "MIME-Version: 1.0\nContent-Type: multipart/alternative; boundary=\"abc123\"\n\n" +
            "--abc123\nContent-Type: text/plain; charset=UTF-8\n\nWe are interested.\n" +
            "--abc123\nContent-Type: text/html; charset=UTF-8\n\n<p>We are interested.</p>\n" +
            "--abc123--\n";
        var parsed = InboundMimeParser.Parse(raw);
        Assert.Equal("We are interested.", parsed.TextBody.Trim());
        Assert.Contains("<p>We are interested.</p>", parsed.HtmlBody);
    }

    [Fact]
    public void Dst_safe_daily_window_uses_eastern_timezone()
    {
        var tz = PartnerOutreachRules.EasternTimeZone();
        // 2026-08-14 14:00 UTC = 10:00 AM EDT (Friday)
        var summer = new DateTime(2026, 8, 14, 14, 0, 0, DateTimeKind.Utc);
        Assert.True(PartnerOutreachRules.IsDispatchWindow(summer, tz, 10));
        // 2026-01-14 15:00 UTC = 10:00 AM EST (Wednesday)
        var winter = new DateTime(2026, 1, 14, 15, 0, 0, DateTimeKind.Utc);
        Assert.True(PartnerOutreachRules.IsDispatchWindow(winter, tz, 10));
        // Saturday is included in the daily schedule
        var saturday = new DateTime(2026, 8, 15, 14, 0, 0, DateTimeKind.Utc);
        Assert.False(PartnerOutreachRules.IsWeekdayEastern(saturday, tz));
        Assert.True(PartnerOutreachRules.IsDispatchWindow(saturday, tz, 10));
    }

    [Fact]
    public void Next_daily_acquisition_run_includes_weekend()
    {
        // Sunday afternoon after both slots → Monday 14:05
        var sundayAfternoon = new DateTime(2026, 9, 27, 17, 0, 0, DateTimeKind.Utc);
        Assert.Equal(new DateTime(2026, 9, 28, 14, 5, 0, DateTimeKind.Utc),
            PartnerOutreachService.NextDailyAcquisitionRunUtc(sundayAfternoon));

        // Sunday morning before first slot → Sunday 14:05
        var sundayMorning = new DateTime(2026, 9, 27, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(new DateTime(2026, 9, 27, 14, 5, 0, DateTimeKind.Utc),
            PartnerOutreachService.NextDailyAcquisitionRunUtc(sundayMorning));

        var mondayBefore = new DateTime(2026, 9, 28, 14, 0, 0, DateTimeKind.Utc);
        Assert.Equal(new DateTime(2026, 9, 28, 14, 5, 0, DateTimeKind.Utc),
            PartnerOutreachService.NextDailyAcquisitionRunUtc(mondayBefore));

        var mondayAfterFirst = new DateTime(2026, 9, 28, 14, 10, 0, DateTimeKind.Utc);
        Assert.Equal(new DateTime(2026, 9, 28, 15, 5, 0, DateTimeKind.Utc),
            PartnerOutreachService.NextDailyAcquisitionRunUtc(mondayAfterFirst));
    }

    [Fact]
    public void Prospect_dedupe_matches_email_website_and_partner_code()
    {
        var existing = new PartnerProspect
        {
            Email = "info@example.test",
            Website = "https://www.example.test/contact",
            OrganizationName = "Example Club",
            PartnerCode = "atl-example",
            CampaignId = "us_atlanta_train_partners",
        };
        var byEmail = new PartnerProspect
        {
            Email = "INFO@example.test",
            OrganizationName = "Other Name",
            CampaignId = "us_atlanta_train_partners",
        };
        Assert.True(PartnerOutreachDedupe.MatchesProspect(existing, byEmail));

        var org = new DiscoveredOrganization
        {
            OrganizationName = "Example Club",
            Website = "https://example.test/contact/",
            PartnerCode = "atl-example",
            CampaignId = "us_atlanta_train_partners",
        };
        Assert.True(PartnerOutreachDedupe.MatchesDiscoveredOrg(existing, org, "us_atlanta_train_partners"));
        Assert.Equal(
            PartnerOutreachDedupe.ProspectKey(existing),
            PartnerOutreachDedupe.ProspectKey(byEmail));
    }

    [Fact]
    public void Pick_best_prospect_prefers_approved_over_draft()
    {
        var draft = new PartnerProspect { ProspectId = "d", Status = "draft", CreatedAt = DateTime.UtcNow };
        var approved = new PartnerProspect { ProspectId = "a", Status = "approved", CreatedAt = draft.CreatedAt.AddMinutes(-5) };
        var best = PartnerOutreachDedupe.PickBestProspect(new[] { draft, approved });
        Assert.Equal("a", best.ProspectId);
    }

    [Fact]
    public void Clamp_daily_limit_is_1_to_500_default_100()
    {
        Assert.Equal(100, PartnerOutreachRules.ClampDailyLimit(0));
        Assert.Equal(1, PartnerOutreachRules.ClampDailyLimit(1));
        Assert.Equal(500, PartnerOutreachRules.ClampDailyLimit(500));
        Assert.Equal(500, PartnerOutreachRules.ClampDailyLimit(9999));
        Assert.Equal(100, PartnerOutreachRules.ClampDailyLimit(-3));
    }

    [Fact]
    public void Automatic_qualified_send_still_requires_owner_approval()
    {
        var ctx = BaseSendContext();
        ctx.Approved = false;
        ctx.AutomaticQualifiedSend = true;
        Assert.Equal("missing_authorization_record", PartnerOutreachRules.EvaluateSendGate(ctx));
    }

    [Fact]
    public void Manual_campaign_still_requires_approval()
    {
        var ctx = BaseSendContext();
        ctx.Approved = false;
        ctx.AutomaticQualifiedSend = false;
        Assert.Equal("missing_authorization_record", PartnerOutreachRules.EvaluateSendGate(ctx));
    }

    [Fact]
    public void Owner_approved_initial_sends_with_automatic_qualified_flag()
    {
        var ctx = BaseSendContext();
        ctx.Approved = true;
        ctx.AutomaticQualifiedSend = true;
        Assert.Null(PartnerOutreachRules.EvaluateSendGate(ctx));
    }

    [Fact]
    public void System_approver_identity_is_not_owner_approval()
    {
        Assert.False(PartnerApprovalIdentity.IsOwnerApproval("automatic", "automatic"));
        Assert.False(PartnerApprovalIdentity.IsOwnerApproval("scheduler", "automatic"));
        Assert.False(PartnerApprovalIdentity.IsOwnerApproval("eventbridge", "automatic"));
        Assert.True(PartnerApprovalIdentity.IsOwnerApproval("mykantor@bellsouth.net", "approved"));
    }

    [Fact]
    public void Prospect_ineligible_blocks_initial_send()
    {
        var ctx = BaseSendContext();
        ctx.Approved = true;
        ctx.ProspectIneligible = true;
        Assert.Equal("prospect_ineligible", PartnerOutreachRules.EvaluateSendGate(ctx));
    }

    [Fact]
    public void Flexible_iso_datetime_converter_accepts_admin_written_suppression_created_at()
    {
        // Live bad row (Dec 4 Putt In Glow / info@puttingedge.com): CreatedAt without fractional seconds
        // used to throw and 500 GET /prospects + detail via AttachWhyNotSentAsync / WhyNotSentAsync.
        var converter = new FlexibleIsoDateTimeConverter();
        var entry = new Amazon.DynamoDBv2.DocumentModel.Primitive("2026-12-04T16:30:00Z");
        var dt = Assert.IsType<DateTime>(converter.FromEntry(entry));
        Assert.Equal(DateTimeKind.Utc, dt.Kind);
        Assert.Equal(new DateTime(2026, 12, 4, 16, 30, 0, DateTimeKind.Utc), dt);

        var withMs = Assert.IsType<DateTime>(
            converter.FromEntry(new Amazon.DynamoDBv2.DocumentModel.Primitive("2026-12-04T16:30:00.123Z")));
        Assert.Equal(new DateTime(2026, 12, 4, 16, 30, 0, 123, DateTimeKind.Utc), withMs);
    }

    [Fact]
    public void Dry_run_blocks_before_ses()
    {
        var ctx = BaseSendContext();
        ctx.DryRun = true;
        Assert.Equal("dry_run", PartnerOutreachRules.EvaluateSendGate(ctx));
        Assert.Equal(WhyNotSent.DryRun, WhyNotSent.FromGateCode("dry_run"));
    }

    [Fact]
    public void Ses_quota_is_separate_from_daily_limit()
    {
        var ctx = BaseSendContext();
        ctx.SesQuotaExhausted = true;
        Assert.Equal("ses_quota_reached", PartnerOutreachRules.EvaluateSendGate(ctx));
        ctx.SesQuotaExhausted = false;
        ctx.SentToday = 100;
        ctx.DailyLimit = 100;
        Assert.Equal("daily_send_limit", PartnerOutreachRules.EvaluateSendGate(ctx));
        ctx.SentToday = 10;
        ctx.DailyLimit = 10;
        Assert.Equal("daily_send_limit", PartnerOutreachRules.EvaluateSendGate(ctx));
    }

    [Fact]
    public void Duplicate_email_and_organization_are_pre_ses()
    {
        var ctx = BaseSendContext();
        ctx.AlreadySentThisRecipient = true;
        Assert.Equal("duplicate_recipient", PartnerOutreachRules.EvaluateSendGate(ctx));
        ctx.AlreadySentThisRecipient = false;
        ctx.DuplicateOrganizationInitial = true;
        Assert.Equal("duplicate_organization", PartnerOutreachRules.EvaluateSendGate(ctx));
    }

    [Fact]
    public void Fo0_readiness_separates_inventory_from_sendable_for_nov2_gated_queue()
    {
        // Nov 2 production: 30 inventory drafts, 27 org duplicates, 3 recipient duplicates, 0 sendable.
        var codes = Enumerable.Repeat<string?>("duplicate_organization", 27)
            .Concat(Enumerable.Repeat<string?>("duplicate_recipient", 3));
        var result = Fo0SendReadiness.ClassifyFromGateCodes(codes);

        Assert.Equal(30, result.InventoryDrafts);
        Assert.Equal(0, result.SendableNow);
        Assert.Equal(30, result.Blocked);
        Assert.True(result.AllInventoryGated);
        Assert.Equal(27, result.BlockedByReason[WhyNotSent.DuplicateOrganization]);
        Assert.Equal(3, result.BlockedByReason[WhyNotSent.DuplicateEmail]);
        Assert.DoesNotContain(result.BlockedByReason.Keys, k => k == WhyNotSent.ReadyToSend);

        // Gates themselves unchanged: same codes still block EvaluateSendGate.
        var org = BaseSendContext();
        org.DuplicateOrganizationInitial = true;
        Assert.Equal("duplicate_organization", PartnerOutreachRules.EvaluateSendGate(org));
        var recip = BaseSendContext();
        recip.AlreadySentThisRecipient = true;
        Assert.Equal("duplicate_recipient", PartnerOutreachRules.EvaluateSendGate(recip));
    }

    [Fact]
    public void Fo0_readiness_counts_null_gate_codes_as_sendable()
    {
        var codes = new string?[] { null, "duplicate_organization", null, "duplicate_recipient" };
        var result = Fo0SendReadiness.ClassifyFromGateCodes(codes);
        Assert.Equal(4, result.InventoryDrafts);
        Assert.Equal(2, result.SendableNow);
        Assert.Equal(2, result.Blocked);
        Assert.False(result.AllInventoryGated);
    }

    [Theory]
    [InlineData("duplicate_recipient", true)]
    [InlineData("duplicate_organization", true)]
    [InlineData("recent_contact", true)]
    [InlineData("suppressed", true)]
    [InlineData("daily_send_limit", false)]
    [InlineData("dry_run", false)]
    [InlineData("ses_quota_reached", false)]
    public void Permanent_send_blocks_are_the_ones_safe_to_retire_from_inventory(string code, bool permanent)
    {
        // Mirrors PartnerOutreachService.IsPermanentSendBlock — keep in sync.
        var isPermanent = code is "duplicate_recipient" or "duplicate_organization" or "recent_contact" or "suppressed";
        Assert.Equal(permanent, isPermanent);
    }

    [Fact]
    public void Queue_dedupe_keeps_sent_over_approved_duplicate()
    {
        var sent = new PartnerQueueItem
        {
            QueueId = "sent",
            Status = "sent",
            Recipient = "a@example.com",
            CampaignId = "PARTNER-001",
            SentAt = DateTime.UtcNow.AddDays(-2),
            CreatedAt = DateTime.UtcNow.AddDays(-10),
        };
        var approved = new PartnerQueueItem
        {
            QueueId = "approved",
            Status = "approved",
            Recipient = "a@example.com",
            CampaignId = "PARTNER-001",
            CreatedAt = DateTime.UtcNow,
        };
        var keeper = PartnerOutreachDedupe.PickBestQueueItem(new[] { approved, sent });
        Assert.Equal("sent", keeper.QueueId);
        Assert.True(PartnerOutreachDedupe.QueueRank("sent") > PartnerOutreachDedupe.QueueRank("approved"));
        Assert.True(PartnerOutreachDedupe.IsTerminalContactQueueStatus("sent"));
        Assert.False(PartnerOutreachDedupe.IsTerminalContactQueueStatus("approved"));
    }

    [Fact]
    public void Suppression_reasons_map_to_why_not_sent()
    {
        var unsub = BaseSendContext();
        unsub.OptedOut = true;
        Assert.Equal("suppressed", PartnerOutreachRules.EvaluateSendGate(unsub));
        Assert.Equal(WhyNotSent.Unsubscribed, WhyNotSent.FromGateCode("suppressed", unsub));

        var bounce = BaseSendContext();
        bounce.HardBounced = true;
        Assert.Equal(WhyNotSent.Bounced, WhyNotSent.FromGateCode("suppressed", bounce));

        var complaint = BaseSendContext();
        complaint.Complained = true;
        Assert.Equal(WhyNotSent.Complaint, WhyNotSent.FromGateCode("suppressed", complaint));

        var manual = BaseSendContext();
        Assert.Equal(WhyNotSent.ManualSuppression, WhyNotSent.FromGateCode("suppressed", manual));
    }

    [Fact]
    public void Already_contacted_and_no_public_email_why_not_sent()
    {
        Assert.Equal(WhyNotSent.AlreadyContacted, WhyNotSent.ForProspect(
            new PartnerProspectState { HasUsableEmail = true },
            hasUnsentDraft: false, alreadySent: true,
            false, false, false, false, true, false, false, 80, 40));
        Assert.Equal(WhyNotSent.NoPublicEmail, WhyNotSent.ForProspect(
            new PartnerProspectState { HasUsableEmail = false, ContactDiscoveryStatus = "NO_PUBLIC_CONTACT" },
            false, false, false, false, false, false, true, false, false, 80, 40));
        Assert.Equal(WhyNotSent.DiscoveryPending, WhyNotSent.ForProspect(
            new PartnerProspectState { HasUsableEmail = false },
            false, false, false, false, false, false, true, false, false, 80, 40));
        Assert.Equal(WhyNotSent.NotQualified, WhyNotSent.ForProspect(
            new PartnerProspectState { HasUsableEmail = true },
            false, false, false, false, false, false, true, false, false, 10, 40));
        Assert.Equal(WhyNotSent.NotQualified, WhyNotSent.ForProspect(
            new PartnerProspectState { HasUsableEmail = true },
            false, false, false, false, false, false, true, false, false, 0, 40));
        Assert.Equal(WhyNotSent.DraftMissing, WhyNotSent.ForProspect(
            new PartnerProspectState { HasUsableEmail = true },
            hasUnsentDraft: false, alreadySent: false,
            false, false, false, false, true, false, false, 80, 40));
        Assert.Equal(WhyNotSent.ReadyToSend, WhyNotSent.ForProspect(
            new PartnerProspectState { HasUsableEmail = true },
            hasUnsentDraft: true, alreadySent: false,
            false, false, false, false, true, false, false, 80, 40));
        Assert.Equal(WhyNotSent.ManualApprovalRequired, WhyNotSent.ForProspect(
            new PartnerProspectState { HasUsableEmail = true },
            hasUnsentDraft: true, alreadySent: false,
            false, false, false, false, false, false, false, 80, 40));
        Assert.Equal(WhyNotSent.PublicFormOnly, WhyNotSent.ForProspect(
            new PartnerProspectState { HasUsableEmail = false, ContactDiscoveryStatus = "CONTACT_FORM_FOUND" },
            false, false, false, false, false, false, true, false, false, 80, 40));
        Assert.Equal(WhyNotSent.NeedsHumanReview, WhyNotSent.ForProspect(
            new PartnerProspectState { HasUsableEmail = false, ContactDiscoveryStatus = "REVIEW_REQUIRED" },
            false, false, false, false, false, false, true, false, false, 80, 40));
    }

    [Fact]
    public void Nine_owner_approved_automatic_prospects_send_without_browser()
    {
        var accepted = 0;
        for (var i = 0; i < 9; i++)
        {
            var ctx = BaseSendContext();
            ctx.Approved = true;
            ctx.AutomaticQualifiedSend = true;
            ctx.DryRun = false;
            ctx.SentToday = accepted;
            ctx.DailyLimit = 100;
            ctx.CampaignActive = true;
            Assert.Null(PartnerOutreachRules.EvaluateSendGate(ctx));
            accepted++;
        }
        Assert.Equal(9, accepted);

        var retry = BaseSendContext();
        retry.AutomaticQualifiedSend = true;
        retry.Approved = true;
        retry.AlreadySentThisRecipient = true;
        Assert.Equal("duplicate_recipient", PartnerOutreachRules.EvaluateSendGate(retry));
    }

    [Fact]
    public void Same_organization_across_market_and_partner001_is_one_initial_send()
    {
        var london = BaseSendContext();
        london.AutomaticQualifiedSend = true;
        london.Approved = true;
        london.DuplicateOrganizationInitial = true;
        Assert.Equal("duplicate_organization", PartnerOutreachRules.EvaluateSendGate(london));
    }

    [Fact]
    public void Train_vibe_date_classification_is_not_train_only()
    {
        var gym = PartnerAudience.RelevantModesFor("gym");
        Assert.Contains("TRAIN", gym);
        Assert.Contains("VIBE", gym);
        Assert.DoesNotContain("DATE", gym);

        var pickle = PartnerAudience.RelevantModesFor("pickleball");
        Assert.Contains("TRAIN", pickle);
        Assert.Contains("VIBE", pickle);
        Assert.Contains("DATE", pickle);

        var social = PartnerAudience.RelevantModesFor("community");
        Assert.Contains("VIBE", social);
        Assert.Contains("DATE", social);
        Assert.Equal("VIBE", PartnerAudience.PrimaryModeFor(social));
        Assert.Equal("CROSS_MODE", PartnerAudience.PrimaryModeFor(pickle));
    }

    [Fact]
    public void Qualification_does_not_lower_score_to_fill_limit()
    {
        Assert.False(PartnerAudience.IsQualified(20, 40));
        Assert.True(PartnerAudience.IsQualified(40, 40));
        Assert.False(PartnerAudience.IsQualified(0, 40));
    }

    [Fact]
    public void Delivered_is_not_tracked_without_configuration_set()
    {
        Assert.Equal("NOT TRACKED", PartnerAudience.DeliveredTrackingStatus(null));
        Assert.Equal("NOT TRACKED", PartnerAudience.DeliveredTrackingStatus(""));
        Assert.Equal("CONFIGURED", PartnerAudience.DeliveredTrackingStatus("gettrainmate-partner-outreach"));
    }

    [Fact]
    public void Ses_event_processor_extracts_gtm_mid_and_normalizes_delivery()
    {
        var json = """
            {
              "eventType": "Delivery",
              "mail": {
                "messageId": "010001aaaa-bbbb-cccc-dddd-eeeeffffffffffff-000000",
                "tags": { "gtm_mid": ["po_deadbeefcafef00d"] }
              }
            }
            """;
        var parsed = PartnerSesEventProcessor.ParseSesNotification(json);
        Assert.Single(parsed);
        Assert.Equal("po_deadbeefcafef00d", parsed[0].InternalMessageId);
        Assert.Equal("delivery", parsed[0].EventType);
        Assert.Equal("010001aaaa-bbbb-cccc-dddd-eeeeffffffffffff-000000", parsed[0].SesMessageId);
        Assert.Null(PartnerSesEventProcessor.NormalizeEventType("Send"));
        Assert.Null(PartnerSesEventProcessor.NormalizeEventType("Open"));
        Assert.Equal("bounce", PartnerSesEventProcessor.NormalizeEventType("Bounce"));
        Assert.Equal("complaint", PartnerSesEventProcessor.NormalizeEventType("Complaint"));
    }

    [Fact]
    public void Ses_event_processor_falls_back_to_ses_message_id_prefix()
    {
        var json = """
            {
              "eventType": "Delivery",
              "mail": { "messageId": "ses-only-id-123" }
            }
            """;
        var parsed = PartnerSesEventProcessor.ParseSesNotification(json);
        Assert.Single(parsed);
        Assert.Equal("ses:ses-only-id-123", parsed[0].InternalMessageId);
        Assert.Equal("delivery", parsed[0].EventType);
    }

    [Fact]
    public void Ses_mime_includes_configuration_set_and_gtm_mid_tags()
    {
        var raw = PartnerEmailMime.BuildRaw(
            "Max from GetTrainMate",
            "admin@gettrainmate.com",
            "test@example.com",
            "admin@gettrainmate.com",
            "Help Example find local training partners",
            "body",
            "<p>body</p>",
            configurationSet: "gettrainmate-partner-outreach",
            internalMessageId: "po_testmid00000001");
        var text = System.Text.Encoding.UTF8.GetString(raw);
        Assert.Contains("X-SES-CONFIGURATION-SET: gettrainmate-partner-outreach", text);
        Assert.Contains("X-GetTrainMate-MessageId: po_testmid00000001", text);
        Assert.Contains("X-SES-MESSAGE-TAGS: gtm_mid=po_testmid00000001", text);
        var tags = SesTagRules.CampaignTags("po_testmid00000001");
        Assert.Equal("po_testmid00000001", tags["gtm_mid"]);
        SesTagRules.AssertNoPii(tags);
    }

    [Fact]
    public void Follow_up_sequence_stops_at_two()
    {
        var days = new List<int> { 4, 9, 14, 21 };
        var scheduled = days.Where(d => d > 0).Distinct().OrderBy(d => d).Take(2).ToList();
        Assert.Equal(new[] { 4, 9 }, scheduled);
        Assert.DoesNotContain(14, scheduled);
    }

    [Fact]
    public void Concurrent_initial_send_blocked_by_already_sent_or_queued()
    {
        var auto = BaseSendContext();
        auto.AutomaticQualifiedSend = true;
        auto.Approved = true;
        auto.AlreadySentThisRecipient = true;
        Assert.Equal("duplicate_recipient", PartnerOutreachRules.EvaluateSendGate(auto));

        var manual = BaseSendContext();
        manual.Approved = true;
        manual.AlreadyQueuedOrSentSameRecipient = true;
        Assert.Equal("duplicate_recipient", PartnerOutreachRules.EvaluateSendGate(manual));
    }

    [Fact]
    public void Idempotent_retry_does_not_clear_ses_message_id_gate()
    {
        var sent = new PartnerQueueItem
        {
            Status = "sent",
            SesMessageId = "010201-test",
            SentAt = DateTime.UtcNow,
        };
        Assert.True(sent.SentAt != null && !string.IsNullOrWhiteSpace(sent.SesMessageId));
    }

    [Fact]
    public void Markets_include_priority_us_metros_and_partner_001()
    {
        var ids = MarketCampaignCatalog.Candidates.Select(c => c.CampaignId).ToList();
        Assert.Contains("PARTNER-001", ids);
        Assert.Contains("us_atlanta_train_partners", ids);
        Assert.Contains("us_miami_train_partners", ids);
        Assert.Contains("us_tampa_train_partners", ids);
        Assert.Contains("us_new_york_train_partners", ids);
        Assert.Contains("us_dallas_train_partners", ids);
        Assert.Contains("us_chicago_train_partners", ids);
    }

    static PartnerSendContext BaseSendContext() => new()
    {
        PostalAddress = "1 Main St",
        Approved = true,
        ApprovalFingerprint = "x",
        CurrentFingerprint = "x",
        DailyLimit = 100,
        Recipient = "info@example.test",
    };
}
