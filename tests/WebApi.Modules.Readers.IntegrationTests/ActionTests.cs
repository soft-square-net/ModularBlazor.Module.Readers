using Ardalis.Result;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.SiteAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases;
using soft.square.net.WebApi.Modules.Readers.UseCases.Contract;
using soft.square.net.WebApi.Modules.Readers.UseCases.Exports;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;
using soft.square.net.WebApi.Modules.Readers.UseCases.Site;

namespace soft.square.net.WebApi.Modules.Readers.IntegrationTests;

/// <summary>What people do: breaking news, the site settings, the resync; and who may.</summary>
public sealed class ActionTests : IDisposable
{
    private readonly Lab _lab = new();
    private static CancellationToken Ct => Lab.Ct;

    public void Dispose() => _lab.Dispose();

    private async Task PublishedAsync(int postId = 1)
    {
        _lab.Content.Publish(postId);
        await _lab.StateChangedAsync(postId, "Published");
        await _lab.ExportAsync(postId);
    }

    private Task<Result<ResyncDto>> StartResyncAsync() => _lab.ScopeAsync(async (context, store) =>
        await new StartResyncHandler(store, new EfRepository<PostExport>(context), _lab.AuthorExporter(store), _lab.Access, _lab.Clock)
            .Handle(new StartResyncCommand(), Ct));

    private Task<Result<SiteDto>> SaveSiteAsync(int version, string host = "news.example.com", FormatValues? formats = null) =>
        _lab.ScopeAsync(async (_, store) =>
        await new SaveSiteHandler(store, _lab.Events, _lab.Access, _lab.Clock).Handle(new SaveSiteCommand(
            new SiteValues(new Dictionary<string, string> { ["ar"] = "اليومية" }, [host], "ar", ["ar", "en"], "cloudflare", Formats: formats), version), Ct));

    // ---- breaking news ----

    [Fact]
    public async Task Publishing_never_sends_breaking_news()
    {
        await _lab.SetUpSiteAsync();

        await PublishedAsync();

        _lab.Events.OfType(ReadersEventTypes.Breaking).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_published_post_is_sent_as_breaking_with_the_senders_name_only()
    {
        await _lab.SetUpSiteAsync();
        await PublishedAsync();

        var result = await _lab.SendBreakingAsync(1, "ar");

        result.IsSuccess.ShouldBeTrue();
        var sent = _lab.Events.OfType(ReadersEventTypes.Breaking).Single();
        sent.GetProperty("sentBy").GetString().ShouldBe("Mona Adel");
        sent.GetProperty("url").GetString().ShouldBe("https://news.example.com/news/post-1");
        sent.GetProperty("title").GetString().ShouldBe("The news");
        sent.GetRawText().ShouldNotContain(Lab.Editor);
        _lab.Events.Sent[^1].Subject.ShouldBe($"breaking:{sent.GetProperty("id").GetString()}");
    }

    [Theory]
    [InlineData("writer@example.com")]
    [InlineData(Lab.Editor)]
    [InlineData("")]
    public async Task An_address_or_an_id_is_never_sent_as_a_name(string name)
    {
        await _lab.SetUpSiteAsync();
        await PublishedAsync();
        _lab.UserNames.ResolveAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new UserDisplayName(Lab.Editor, name)]);

        (await _lab.SendBreakingAsync(1, "ar")).Value.SentBy.ShouldBe("Editor");
    }

    [Fact]
    public async Task Breaking_needs_its_own_permission_for_the_whole_tenant()
    {
        await _lab.SetUpSiteAsync();
        await PublishedAsync();
        _lab.Granted.Remove(ReadersPermissions.SendBreaking); // held for a unit only

        (await _lab.SendBreakingAsync(1, "ar")).Status.ShouldBe(ResultStatus.Forbidden);

        _lab.Events.OfType(ReadersEventTypes.Breaking).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_post_that_is_not_public_cannot_be_sent_as_breaking()
    {
        await _lab.SetUpSiteAsync();
        await PublishedAsync();
        _lab.Content.Unpublish(1); // not exported yet: the row still says published

        (await _lab.SendBreakingAsync(1, "ar")).Status.ShouldBe(ResultStatus.Conflict);
        (await _lab.SendBreakingAsync(1, "de")).Status.ShouldBe(ResultStatus.Conflict);
        (await _lab.SendBreakingAsync(99, "ar")).Status.ShouldBe(ResultStatus.Conflict);

        _lab.Events.OfType(ReadersEventTypes.Breaking).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_same_news_is_not_sent_twice_in_a_row()
    {
        await _lab.SetUpSiteAsync();
        await PublishedAsync();
        await _lab.SendBreakingAsync(1, "ar");

        (await _lab.SendBreakingAsync(1, "ar")).Status.ShouldBe(ResultStatus.Conflict);
        _lab.Clock.Advance(TimeSpan.FromMinutes(2));
        (await _lab.SendBreakingAsync(1, "ar")).IsSuccess.ShouldBeTrue();

        _lab.Events.OfType(ReadersEventTypes.Breaking).Count().ShouldBe(2);
    }

    // ---- settings ----

    [Fact]
    public async Task Saving_the_site_tells_the_public_side_without_secrets()
    {
        var saved = await SaveSiteAsync(0);

        saved.IsSuccess.ShouldBeTrue();
        var sent = _lab.Events.OfType(ReadersEventTypes.SiteSettingsChanged).Single();
        sent.EnumerateObject().Select(p => p.Name).ShouldBe(["hosts", "defaultCulture", "cultures", "name", "cdn", "branding", "navigation", "formats"]);
        sent.GetProperty("cdn").EnumerateObject().Select(p => p.Name).ShouldBe(["purgeKind"]);
        sent.GetProperty("formats").GetRawText()
            .ShouldBe("""{"consent":"contextual","exploration":10,"allowed":["full","full-visual","full-skim","full-long-read","full-listen"]}""");
        _lab.Events.Sent[^1].Subject.ShouldBe("site");
    }

    [Fact]
    public async Task The_reader_formats_mode_travels_with_the_site_and_is_kept_when_a_save_leaves_it_out()
    {
        (await SaveSiteAsync(0, formats: new FormatValues("measure", 20, ["full", "full-skim"]))).IsSuccess.ShouldBeTrue();
        var saved = await SaveSiteAsync(1);

        saved.Value.Formats.ShouldBe(new FormatsDto("measure", 20, ["full", "full-skim"]), new FormatsComparer());
        foreach (var sent in _lab.Events.OfType(ReadersEventTypes.SiteSettingsChanged))
        {
            sent.GetProperty("formats").GetProperty("consent").GetString().ShouldBe("measure");
            sent.GetProperty("formats").GetProperty("exploration").GetInt32().ShouldBe(20);
        }
        (await SaveSiteAsync(2, formats: new FormatValues("sometimes", 10, ["full"]))).Status.ShouldBe(ResultStatus.Invalid);
    }

    private sealed class FormatsComparer : IEqualityComparer<FormatsDto>
    {
        public bool Equals(FormatsDto? x, FormatsDto? y) =>
            x is not null && y is not null && x.Consent == y.Consent && x.Exploration == y.Exploration && x.Allowed.SequenceEqual(y.Allowed);

        public int GetHashCode(FormatsDto obj) => obj.Consent.GetHashCode();
    }

    [Fact]
    public async Task Stale_or_wrong_settings_are_refused()
    {
        await SaveSiteAsync(0);

        (await SaveSiteAsync(0)).Status.ShouldBe(ResultStatus.Conflict);
        (await SaveSiteAsync(1, "https://news.example.com/")).Status.ShouldBe(ResultStatus.Invalid);

        _lab.Events.Sent.Count.ShouldBe(1);
    }

    private sealed class Formats(Func<SourceAnswer<IReadOnlyList<FormatChoice>>> answer) : IFormatSources
    {
        public Task<SourceAnswer<IReadOnlyList<FormatChoice>>> FormatsAsync(CancellationToken ct) => Task.FromResult(answer());
    }

    [Fact]
    public async Task The_settings_offer_the_tenants_own_formats_and_say_when_they_could_not_be_read()
    {
        IReadOnlyList<FormatChoice> own = [new("full-quick-read", new Dictionary<string, string> { ["ar"] = "قراءة سريعة" }, ["post.news"])];

        var read = await new ListSiteFormatsHandler(new Formats(() => SourceAnswer<IReadOnlyList<FormatChoice>>.Ok(own)), _lab.Access)
            .Handle(new ListSiteFormatsQuery(), Ct);
        (read.Value.Read, read.Value.Formats.Single().Key).ShouldBe((true, "full-quick-read"));

        var denied = await new ListSiteFormatsHandler(new Formats(() => SourceAnswer<IReadOnlyList<FormatChoice>>.Denied), _lab.Access)
            .Handle(new ListSiteFormatsQuery(), Ct);
        (denied.Value.Read, denied.Value.Formats.Count).ShouldBe((false, 0));

        var down = await new ListSiteFormatsHandler(new Formats(() => throw new SourceUnavailableException("DynamicFields", "down")), _lab.Access)
            .Handle(new ListSiteFormatsQuery(), Ct);
        (down.Value.Read, down.Value.Formats.Count).ShouldBe((false, 0));

        _lab.Granted.Remove(ReadersPermissions.Admin);
        (await new ListSiteFormatsHandler(new Formats(() => SourceAnswer<IReadOnlyList<FormatChoice>>.Ok(own)), _lab.Access)
            .Handle(new ListSiteFormatsQuery(), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task Settings_and_resync_need_readers_admin_for_the_whole_tenant()
    {
        await _lab.SetUpSiteAsync();
        _lab.Granted.Remove(ReadersPermissions.Admin);

        (await SaveSiteAsync(1)).Status.ShouldBe(ResultStatus.Forbidden);
        (await StartResyncAsync()).Status.ShouldBe(ResultStatus.Forbidden);
        (await _lab.ScopeAsync(async (_, store) =>
            await new GetSiteHandler(store, _lab.Access).Handle(new GetSiteQuery(), Ct))).Status.ShouldBe(ResultStatus.Forbidden);
        (await _lab.ScopeAsync(async (_, store) =>
            await new RequestExportHandler(store, _lab.Access, _lab.Clock).Handle(new RequestExportCommand(1), Ct)))
            .Status.ShouldBe(ResultStatus.Forbidden);

        _lab.Events.Sent.ShouldBeEmpty();
    }

    // ---- resync ----

    [Fact]
    public async Task A_resync_sends_what_is_public_again_and_finds_what_the_module_never_saw()
    {
        await _lab.SetUpSiteAsync("en");
        await PublishedAsync(1);
        _lab.Content.Publish(2, "Published before the module was installed");
        _lab.Content.Filings[3] = new PostFiling("pid3", "politics", ["politics"], null); // a draft
        _lab.Content.Feed.AddRange(
        [
            new FeedRow(1, "post.state-changed", 1, "Published"),
            new FeedRow(2, "post.state-changed", 2, "Published"),
            new FeedRow(3, "post.state-changed", 3, "Submitted"),
            new FeedRow(4, "post.state-changed", 4, "Published"), // and since taken down
            new FeedRow(5, "post.state-changed", 2, "Published")
        ]);
        _lab.Options.ResyncFeedPageSize = 2;
        _lab.Events.Sent.Clear();
        _lab.Clock.Advance(TimeSpan.FromMinutes(5));

        (await StartResyncAsync()).Value.Queued.ShouldBe(1);
        (await StartResyncAsync()).Status.ShouldBe(ResultStatus.Conflict);
        for (var step = 0; step < 4; step++) await _lab.ScanAsync();
        var run = (await _lab.ScopeAsync((_, store) => store.ResyncAsync(Ct)))!;
        run.Scanning.ShouldBeFalse();
        run.Queued.ShouldBe(3); // 1 at the start, then 2 and 4
        foreach (var id in new[] { 1, 2, 4 })
        {
            (await _lab.RowAsync(id))!.Priority.ShouldBe(ExportPriority.Resync);
            await _lab.ExportAsync(id);
        }

        _lab.Events.OfType(ReadersEventTypes.DocumentUpserted).Select(u => u.GetProperty("postId").GetInt32())
            .ShouldBe([1, 2], ignoreOrder: true);
        (await _lab.RowAsync(3)).ShouldBeNull();
        (await _lab.RowAsync(4))!.Status.ShouldBe(ExportStatus.NotPublic);
    }

    [Fact]
    public async Task A_resync_that_may_not_read_the_feed_says_so_and_ends()
    {
        await _lab.SetUpSiteAsync();
        _lab.Content.FeedStatus = SourceStatus.Denied;
        await StartResyncAsync();

        await _lab.ScanAsync();

        var run = (await _lab.ScopeAsync((_, store) => store.ResyncAsync(Ct)))!;
        run.Scanning.ShouldBeFalse();
        run.Problem.ShouldBe("denied");
    }

    // ---- lists, on a database ----

    [Fact]
    public async Task The_queue_and_the_list_read_from_the_database()
    {
        await _lab.SetUpSiteAsync();
        await PublishedAsync(1);
        await _lab.StateChangedAsync(2, "Published");

        await _lab.ScopeAsync(async (context, _) =>
        {
            var exports = new EfRepository<PostExport>(context);
            (await exports.ListAsync(new DueExportsSpec(ExportPriority.Event, _lab.Clock.Now, 10), Ct)).Select(e => e.PostId).ShouldBe([2]);
            (await exports.ListAsync(new ExportListSpec(ExportFilter.All, 0, 10), Ct)).Count.ShouldBe(2);
            (await exports.CountAsync(new ExportCountSpec(ExportFilter.Published), Ct)).ShouldBe(1);
            (await exports.CountAsync(new ExportCountSpec(ExportFilter.Pending), Ct)).ShouldBe(1);
            return 0;
        });
    }
}
