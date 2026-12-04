using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.ResyncAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.SiteAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases;
using soft.square.net.WebApi.Modules.Readers.UseCases.Contract;
using soft.square.net.WebApi.Modules.Readers.UseCases.Events;
using soft.square.net.WebApi.Modules.Readers.UseCases.Export;

namespace soft.square.net.WebApi.Modules.Readers.UnitTests;

public sealed class DomainTests
{
    private readonly TestClock _clock = new();

    private PostExport Row()
    {
        var row = new PostExport(1, _clock.Now);
        row.Request(ExportPriority.Event, _clock.Now);
        return row;
    }

    [Fact]
    public void Versions_only_go_up_even_when_the_clock_goes_back()
    {
        var row = Row();
        var first = row.NextVersion(_clock.Now);
        row.Exported(first, "pid", "{}", "T", "/p/pid", null, _clock.Now);

        row.NextVersion(_clock.Now.AddDays(-1)).ShouldBe(first + 1);
        Should.Throw<DomainException>(() => row.Removed(first, "unpublished", _clock.Now));
    }

    [Fact]
    public void A_resync_never_pushes_back_a_post_an_event_queued()
    {
        var row = Row();

        row.Request(ExportPriority.Resync, _clock.Now);

        row.Priority.ShouldBe(ExportPriority.Event);
    }

    [Fact]
    public void Failures_wait_longer_each_time_up_to_a_quarter_hour_and_a_new_request_does_not_wait()
    {
        var row = Row();
        var delays = new List<double>();
        for (var i = 0; i < 12; i++)
        {
            row.Failed("down", _clock.Now);
            delays.Add((row.NextAttemptAt - _clock.Now).TotalSeconds);
        }

        delays.Take(4).ShouldBe([5, 10, 20, 40]);
        delays[^1].ShouldBe(900);
        row.Request(ExportPriority.Event, _clock.Now);
        row.NextAttemptAt.ShouldBe(_clock.Now);
        row.Attempts.ShouldBe(0);
    }

    private static SiteValues Values(string host = "News.Example.com.", string culture = "ar", string purge = "none") =>
        new(new Dictionary<string, string> { ["ar"] = " اليومية " }, [host], culture, ["ar", "en"], purge);

    [Fact]
    public void The_site_is_stored_tidied()
    {
        var site = SiteSettings.Normalize(Values(culture: "AR"));

        site.Hosts.ShouldBe(["news.example.com"]);
        site.DefaultCulture.ShouldBe("ar");
        site.Name["ar"].ShouldBe("اليومية");
    }

    [Theory]
    [InlineData("https://news.example.com", "ar", "none")]
    [InlineData("news.example.com:443", "ar", "none")]
    [InlineData("news.example.com/path", "ar", "none")]
    [InlineData("user@news.example.com", "ar", "none")]
    [InlineData("news.example.com", "fr", "none")]
    [InlineData("news.example.com", "ar", "akamai")]
    public void A_site_the_public_side_could_not_use_is_refused(string host, string culture, string purge) =>
        Should.Throw<DomainException>(() => SiteSettings.Normalize(Values(host, culture, purge)));

    [Fact]
    public void Reader_formats_default_to_contextual_and_are_stored_tidied()
    {
        SiteSettings.Normalize(Values()).Formats.ShouldBe(FormatValues.Default);
        FormatValues.Default.Consent.ShouldBe("contextual");
        FormatValues.Default.Exploration.ShouldBe(10);

        var formats = SiteSettings.Normalize(Values() with
        {
            Formats = new FormatValues(" Measure ", 0, ["full", " Full-Skim ", "full-skim", "full-photo-story"])
        }).Formats!;
        formats.Consent.ShouldBe("measure");
        formats.Allowed.ShouldBe(["full", "full-skim", "full-photo-story"]);
    }

    [Theory]
    [InlineData("always", 10, "full")]
    [InlineData("contextual", -1, "full")]
    [InlineData("contextual", 51, "full")]
    [InlineData("contextual", 10, "card")]
    [InlineData("contextual", 10, "full.skim")]
    [InlineData("contextual", 10, "full-")]
    [InlineData("contextual", 10, "")]
    public void Reader_formats_the_site_could_not_use_are_refused(string consent, int exploration, string key) =>
        Should.Throw<DomainException>(() => SiteSettings.Normalize(Values() with
        {
            Formats = new FormatValues(consent, exploration, key.Length == 0 ? [] : [key])
        }));

    [Fact]
    public void Settings_saved_before_reader_formats_read_as_the_default()
    {
        var site = new SiteSettings(Values(), "u", _clock.Now);
        typeof(SiteSettings).GetProperty(nameof(SiteSettings.ValuesJson))!.SetValue(site,
            """{"name":{"ar":"اليومية"},"hosts":["news.example.com"],"defaultCulture":"ar","cultures":["ar"],"cdnPurgeKind":"none"}""");

        site.Values.Formats.ShouldBe(FormatValues.Default);
    }

    [Fact]
    public void Branding_and_navigation_are_stored_tidied()
    {
        var site = SiteSettings.Normalize(Values() with
        {
            Branding = new SiteBrandingValues(" https://cdn.example.com/logo.svg ", "#0a5c36", ""),
            Navigation =
            [
                new SiteNavValue("Section", " u-12 ", new Dictionary<string, string> { ["ar"] = " رياضة ", ["en"] = "" }),
                new SiteNavValue("section", "u-12", new Dictionary<string, string> { ["ar"] = "مكرر" }),
                new SiteNavValue("category", "c-sport", new Dictionary<string, string> { ["en"] = "Sport" })
            ]
        });

        site.Branding.ShouldBe(new SiteBrandingValues("https://cdn.example.com/logo.svg", "#0A5C36", null));
        site.Navigation!.Select(n => (n.Kind, n.Id)).ShouldBe([("section", "u-12"), ("category", "c-sport")]);
        site.Navigation![0].Names.ShouldBe(new Dictionary<string, string> { ["ar"] = "رياضة" });
        SiteSettings.Normalize(Values() with { Branding = new SiteBrandingValues(" ", null, null) }).Branding.ShouldBeNull();
    }

    [Theory]
    [InlineData("http://cdn.example.com/logo.svg", null, null, null)]
    [InlineData(null, "green", null, null)]
    [InlineData(null, null, "#12345", null)]
    [InlineData(null, null, null, "tag")]
    [InlineData(null, null, null, "bad id")]
    public void Branding_or_navigation_apps_could_not_use_is_refused(string? logo, string? primary, string? accent, string? nav) =>
        Should.Throw<DomainException>(() => SiteSettings.Normalize(Values() with
        {
            Branding = new SiteBrandingValues(logo, primary, accent),
            Navigation = nav is null ? null
                : [nav == "tag" ? new SiteNavValue("tag", "u-1", new Dictionary<string, string> { ["ar"] = "x" })
                    : new SiteNavValue("section", nav, new Dictionary<string, string> { ["ar"] = "x" })]
        }));

    [Fact]
    public void One_resync_at_a_time()
    {
        var run = new ResyncRun("u", _clock.Now);

        Should.Throw<DomainException>(() => run.Start("u", _clock.Now));
        run.Advance(10, more: false, _clock.Now);
        run.Start("u", _clock.Now);
        run.Cursor.ShouldBe(0);
    }

    [Fact]
    public void Authors_are_known_by_name_alone()
    {
        ReaderIds.Author("Salma Nabil").ShouldBe(ReaderIds.Author(" salma nabil "));
        ReaderIds.Author("Salma Nabil").ShouldStartWith("a-");
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("/11111111111111111111111111111111/22222222222222222222222222222222/", "22222222-2222-2222-2222-222222222222")]
    public void The_unit_is_the_end_of_the_unit_path(string? path, string? unit) =>
        PostEventHandler.UnitOf(path).ShouldBe(unit is null ? null : Guid.Parse(unit));

    [Fact]
    public async Task Signed_in_file_addresses_are_found_in_a_page_however_they_are_written()
    {
        var id = Guid.NewGuid();
        var html = $"a src='//host/api/storage/items/{id:N}/content' b url(/api/storage/items/{id}/content?v=1) c";

        var rewritten = await RenderedHtml.RewriteFilesAsync(html, _ => Task.FromResult<string?>("PUBLIC"));

        rewritten.ShouldBe("a src='PUBLIC' b url(PUBLIC) c");
    }

    [Fact]
    public void A_broken_JSON_LD_block_is_left_out() =>
        RenderedHtml.JsonLd("""<script type="application/ld+json">{ nope</script>""").ShouldBeNull();

    [Fact]
    public void Every_permission_is_the_modules_own() =>
        ReadersPermissions.All.ShouldAllBe(p => p.Name.StartsWith("readers."));
}
