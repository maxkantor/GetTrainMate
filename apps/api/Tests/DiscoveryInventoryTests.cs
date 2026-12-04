using GetTrainMate.Api.Services.PartnerOutreach;
using Xunit;

namespace GetTrainMate.Api.Tests;

public class DiscoveryInventoryTests
{
    [Fact]
    public void ExpandDiscoverableMarkets_skips_multi_and_covers_all_bounds()
    {
        var expanded = AutomatedMarketDiscoveryService.ExpandDiscoverableMarkets(
            MarketCampaignCatalog.Candidates);

        Assert.DoesNotContain(expanded, m =>
            string.Equals(m.Market, "multi", StringComparison.OrdinalIgnoreCase));
        Assert.True(expanded.Count >= MarketBounds.ByMarket.Count);
        foreach (var market in MarketBounds.ByMarket.Keys)
            Assert.Contains(expanded, m => string.Equals(m.Market, market, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void First_miss_status_stays_contact_needed_not_no_public()
    {
        var signals = new ContactProbeSignals
        {
            WebsiteStatus = nameof(WebsiteProbeStatus.LiveNoEmail),
            Detail = "No public business email",
        };
        Assert.Equal(
            ContactDiscoveryRules.DiscoveryContactNeeded,
            ContactDiscoveryRules.DiscoveryStatusFor(signals, researchAttempts: 1));
        Assert.Equal(
            ContactDiscoveryRules.DiscoveryNoPublicContact,
            ContactDiscoveryRules.DiscoveryStatusFor(signals, researchAttempts: ContactDiscoveryRules.ExhaustedAttempts));
    }

    [Fact]
    public void ScoreProspect_still_scores_without_email()
    {
        var scored = AutomatedMarketDiscoveryService.ScoreProspect(
            new DiscoveredOrganization
            {
                OrganizationName = "Atlanta Pickleball Club",
                OrganizationType = "pickleball",
                DiscoverySource = "overpass_osm",
                Market = "atlanta",
            },
            hasEmail: false);
        Assert.True(scored.AcquisitionScore >= PartnerOutreachRules.DefaultMinAcquisitionScore);
        Assert.Equal(0, scored.ContactQualityScore);
    }

    static DiscoveredOrganization Org(string name, string type, string source = "overpass_osm") => new()
    {
        OrganizationName = name,
        OrganizationType = type,
        DiscoverySource = source,
        Market = "seattle",
    };

    [Theory]
    [InlineData("El Corazon", "event_venue")]
    [InlineData("Neumos", "event_venue")]
    [InlineData("Seattle Social Club Collective", "community")]
    [InlineData("Some Creator Crew", "creator")]
    [InlineData("Influencer Community", "influencer")]
    [InlineData("Mystery Org", "unknown")]
    [InlineData("Night Crew Social Club", "")]
    public void Non_allowlisted_types_never_auto_qualify_even_with_email(string name, string type)
    {
        var scored = AutomatedMarketDiscoveryService.ScoreProspect(Org(name, type, "seed_catalog"), hasEmail: true);
        Assert.True(scored.AcquisitionScore < PartnerOutreachRules.DefaultMinAcquisitionScore);
        Assert.False(PartnerAudience.IsQualified(
            scored.AcquisitionScore, PartnerOutreachRules.DefaultMinAcquisitionScore, type));
        // Even a high raw score is rejected by the type allowlist.
        Assert.False(PartnerAudience.IsQualified(95, PartnerOutreachRules.DefaultMinAcquisitionScore, type));
    }

    [Theory]
    [InlineData("Seattle Pickleball Club", "pickleball")]
    [InlineData("Emerald City Run Club", "run_club")]
    [InlineData("Capitol Hill CrossFit", "crossfit_hyrox")]
    [InlineData("Seattle Cycling Group", "cycling")]
    [InlineData("Rec League", "rec_sports")]
    [InlineData("Midtown Trainers", "personal_trainer")]
    [InlineData("Local Gym", "gym")]
    public void Allowlisted_types_still_qualify_with_verified_email(string name, string type)
    {
        var scored = AutomatedMarketDiscoveryService.ScoreProspect(Org(name, type), hasEmail: true);
        Assert.True(PartnerAudience.IsQualified(
            scored.AcquisitionScore, PartnerOutreachRules.DefaultMinAcquisitionScore, type),
            scored.ScoreExplanation);
    }

    [Fact]
    public void Club_crew_community_names_do_not_boost_score()
    {
        var plain = AutomatedMarketDiscoveryService.ScoreProspect(Org("Seattle Runners", "run_club"), hasEmail: false);
        var boosted = AutomatedMarketDiscoveryService.ScoreProspect(
            Org("Seattle Runners Club Crew Community Collective Social", "run_club"), hasEmail: false);
        Assert.Equal(plain.AcquisitionScore, boosted.AcquisitionScore);
    }

    [Theory]
    [InlineData("info@atlantapickleballclub.com", "https://atlantapickleballclub.com/", "website_mailto", true)]
    [InlineData("hello@club.de", "https://www.club.de/kontakt", "website_mailto", true)]
    [InlineData("a@club.co.uk", "https://club.co.uk", "website_page", true)]
    public void Email_on_prospect_domain_is_associated(string email, string website, string sourceType, bool expected)
    {
        var a = ContactDiscoveryRules.AssessEmailAssociation(email, website, null, website, sourceType);
        Assert.Equal(expected, a.Matches);
    }

    [Fact]
    public void Off_domain_email_is_rejected_unless_mailto_on_official_page()
    {
        var mismatch = ContactDiscoveryRules.AssessEmailAssociation(
            "booking@ticketagency.com", "https://elcorazon.example/", null,
            "https://ticketagency.com/venues/elcorazon", "website_page");
        Assert.False(mismatch.Matches);
        Assert.Equal("domain_mismatch", mismatch.Method);
        Assert.False(string.IsNullOrWhiteSpace(mismatch.Conflict));

        var bareTextOnOfficial = ContactDiscoveryRules.AssessEmailAssociation(
            "booking@ticketagency.com", "https://elcorazon.example/", null,
            "https://elcorazon.example/contact", "website_page");
        Assert.False(bareTextOnOfficial.Matches);

        var mailtoOnOfficial = ContactDiscoveryRules.AssessEmailAssociation(
            "myrunclub@gmail.com", "https://myrunclub.example/", null,
            "https://myrunclub.example/contact", "website_mailto");
        Assert.True(mailtoOnOfficial.Matches);
    }

    [Fact]
    public void Official_domain_comes_from_website_not_email()
    {
        Assert.Equal("club.example", ContactDiscoveryRules.ResolveOfficialDomain("https://www.club.example/about", "other.com"));
        Assert.Equal("kept.com", ContactDiscoveryRules.ResolveOfficialDomain(null, "kept.com"));
        Assert.Null(ContactDiscoveryRules.ResolveOfficialDomain(null, null));
    }
}
