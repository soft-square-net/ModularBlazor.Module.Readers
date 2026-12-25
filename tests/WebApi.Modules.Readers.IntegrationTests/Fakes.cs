using System.Text.Json;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Readers.Core.BreakingAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.SiteAggregate;
using soft.square.net.WebApi.Modules.Readers.IntegrationTests.Data;
using soft.square.net.WebApi.Modules.Readers.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Readers.UseCases;
using soft.square.net.WebApi.Modules.Readers.UseCases.Breaking;
using soft.square.net.WebApi.Modules.Readers.UseCases.Contract;
using soft.square.net.WebApi.Modules.Readers.UseCases.Events;
using soft.square.net.WebApi.Modules.Readers.UseCases.Export;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.IntegrationTests;

public sealed class TestClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);
    public void Advance(TimeSpan by) => Now += by;
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>What was handed to the outbox, with its data as it would travel.</summary>
public sealed class RecordedEvents : IIntegrationEvents
{
    public List<(string Type, string Subject, JsonElement Data)> Sent { get; } = [];

    public IntegrationEnvelope Publish(string type, object data, string subject, string? unitPath = null, string? orgId = null)
    {
        var json = JsonSerializer.SerializeToElement(data, data.GetType(), JsonSerializerOptions.Web);
        Sent.Add((type, subject, json));
        return new IntegrationEnvelope(Guid.NewGuid(), type, "acme", subject, DateTimeOffset.UnixEpoch, "test", "readers", json, orgId, unitPath);
    }

    public IEnumerable<JsonElement> OfType(string type) => Sent.Where(e => e.Type == type).Select(e => e.Data);

    /// <summary>Everything sent, as text: what could possibly have left.</summary>
    public string Everything => string.Join('\n', Sent.Select(e => e.Data.GetRawText()));
}

/// <summary>
/// Content as the export sees it: the public snapshots (what an anonymous reader gets) and, apart from them, the filing,
/// which a signed-in call answers for drafts too.
/// </summary>
public sealed class FakeContent : IPublishedContent, IContentRecords
{
    public sealed record Public(PublishedPost Post, Dictionary<string, PublishedPost> Translations);

    public Dictionary<int, Public> Published { get; } = [];
    public Dictionary<int, PostFiling> Filings { get; } = [];
    public List<FeedRow> Feed { get; } = [];
    public bool FilingUnavailable { get; set; }
    public bool PublicUnavailable { get; set; }
    public SourceStatus FeedStatus { get; set; } = SourceStatus.Ok;
    public int PublicReads { get; private set; }
    /// <summary>Runs before each public read, with the number of reads before it: for changes made mid-export.</summary>
    public Func<int, Task>? BeforePublicRead { get; set; }

    public static string Id(int postId) => $"pid{postId}";

    public PublishedPost Publish(int postId, string title = "The news", string? content = null,
        DateTimeOffset? at = null, string category = "politics", params (string Culture, string Title)[] translations)
    {
        // Like Content: Title is the post's own language; a translation changes only the document's text.
        JsonElement Document(string headline) => JsonSerializer.SerializeToElement(new
        {
            schemaId = "news", schemaVersion = 1,
            content = JsonDocument.Parse(content ?? $$"""{ "headline": {{JsonSerializer.Serialize(headline)}}, "description": "Short." }""").RootElement,
            style = new { }, children = Array.Empty<object>()
        });
        var document = Document(title);
        var post = new PublishedPost(postId, Id(postId), "news", category, title,
            at ?? new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero), "news", 1, document,
            [.. translations.Select(t => t.Culture)], [], "news", $"/news/post-{postId}");
        Published[postId] = new Public(post, translations.ToDictionary(t => t.Culture,
            t => post with { Document = Document(t.Title), ServedLanguages = [t.Culture] }));
        Filings[postId] = new PostFiling(Id(postId), category, [category], null);
        return post;
    }

    public void Unpublish(int postId) => Published.Remove(postId);

    public async Task<PublishedPost?> GetAsync(string publicId, string? culture, CancellationToken ct)
    {
        if (BeforePublicRead is not null) await BeforePublicRead(PublicReads);
        PublicReads++;
        if (PublicUnavailable) throw new SourceUnavailableException("Content", "down");
        var found = Published.Values.FirstOrDefault(p => p.Post.PublicId == publicId || publicId == $"legacy-{p.Post.Id}");
        if (found is null) return null;
        return culture is not null && found.Translations.TryGetValue(culture, out var translated) ? translated : found.Post;
    }

    public Task<SourceAnswer<PostFiling>> GetFilingAsync(int postId, CancellationToken ct) =>
        FilingUnavailable ? throw new SourceUnavailableException("The identity service", "down")
        : Task.FromResult(Filings.TryGetValue(postId, out var f) ? SourceAnswer<PostFiling>.Ok(f) : SourceAnswer<PostFiling>.NotFound);

    public Task<SourceAnswer<IReadOnlyDictionary<string, LocalName>>> CategoryNamesAsync(CancellationToken ct) =>
        Task.FromResult(SourceAnswer<IReadOnlyDictionary<string, LocalName>>.Ok(new Dictionary<string, LocalName>
        {
            ["politics"] = new("Politics", "Politics", "سياسة"),
            ["sport"] = new("Sport", "Sport", "رياضة")
        }));

    public Task<SourceAnswer<FeedSlice>> ReadFeedAsync(long after, int take, CancellationToken ct)
    {
        if (FeedStatus != SourceStatus.Ok) return Task.FromResult(new SourceAnswer<FeedSlice>(FeedStatus));
        var page = Feed.Where(r => r.Id > after).OrderBy(r => r.Id).Take(take).ToList();
        var last = page.Count > 0 ? page[^1].Id : after;
        return Task.FromResult(SourceAnswer<FeedSlice>.Ok(new FeedSlice(page, last, Feed.Any(r => r.Id > last))));
    }
}

public sealed class FakeAuthors : IPublicAuthors
{
    /// <summary>The published records: by address, then by language.</summary>
    public Dictionary<string, Dictionary<string, PublicAuthor>> Published { get; } = [];
    public bool Unavailable { get; set; }

    public void Publish(string slug, params PublicAuthor[] texts) => Published[slug] = texts.ToDictionary(t => t.Language);

    public Task<PublicAuthor?> AuthorAsync(string slug, string language, CancellationToken ct) => Unavailable
        ? throw new SourceUnavailableException("Content", "it is away")
        : Task.FromResult(Published.TryGetValue(slug, out var texts) ? texts.GetValueOrDefault(language) ?? texts.Values.First() : null);

    public async Task<IReadOnlyList<PublicAuthor>> AuthorsAsync(string language, CancellationToken ct)
    {
        var all = new List<PublicAuthor>();
        foreach (var slug in Published.Keys) all.Add((await AuthorAsync(slug, language, ct))!);
        return Unavailable ? throw new SourceUnavailableException("Content", "it is away") : all;
    }
}

public sealed class FakeNames : INameSources
{
    public FieldShape News { get; set; } = new("news", 1,
    [
        new("headline", "Text", "headline"), new("description", "Text", "description"), new("author", "Text", "author"),
        new("lead", "Asset", "image"), new("gallery", "Asset", null), new("tags", "Keyword", "keywords"),
        new("section", "Term", "articleSection")
    ]);

    public bool Denied { get; set; }

    private Task<SourceAnswer<T>> Answer<T>(T value) =>
        Task.FromResult(Denied ? SourceAnswer<T>.Denied : SourceAnswer<T>.Ok(value));

    public Task<SourceAnswer<FieldShape>> FieldAsync(string key, int version, CancellationToken ct) => Answer(News);

    public Task<SourceAnswer<IReadOnlyDictionary<int, string>>> KeywordLabelsAsync(IReadOnlyCollection<int> ids, string language, CancellationToken ct) =>
        Answer<IReadOnlyDictionary<int, string>>(ids.ToDictionary(i => i, i => $"keyword {i} {language}"));

    public Task<SourceAnswer<IReadOnlyDictionary<int, string>>> TermNamesAsync(IReadOnlyCollection<int> ids, CancellationToken ct) =>
        Answer<IReadOnlyDictionary<int, string>>(ids.ToDictionary(i => i, i => $"term {i}"));

    public Task<SourceAnswer<LocalName>> UnitNameAsync(Guid unitId, CancellationToken ct) =>
        Answer(new LocalName("Desk", "Desk", "المكتب"));

    /// <summary>Keywords' full concepts: each id has an Arabic and an English name, a synonym and a misspelling.</summary>
    public SourceStatus ConceptsStatus { get; set; } = SourceStatus.Ok;
    public bool ConceptsUnreachable { get; set; }

    public Task<SourceAnswer<IReadOnlyList<ConceptLabelsSource>>> ConceptsAsync(IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        if (ConceptsUnreachable) throw new SourceUnavailableException("Keywords", "it could not be reached");
        if (ConceptsStatus != SourceStatus.Ok) return Task.FromResult(new SourceAnswer<IReadOnlyList<ConceptLabelsSource>>(ConceptsStatus));
        return Task.FromResult(SourceAnswer<IReadOnlyList<ConceptLabelsSource>>.Ok(
        [
            .. ids.Select(id => new ConceptLabelsSource(id, id == 41,
            [
                new("ar", $"مفهوم {id}", "Preferred"), new("en", $"Concept {id}", "Preferred"),
                new("ar", $"مرادف {id}", "Alternate"), new("en", $"Concpet {id}", "Hidden")
            ], [id + 100]))
        ]));
    }
}

public sealed class FakeViews : IDesignViews
{
    public string? Html { get; set; }
    public string? Amp { get; set; }
    public bool Missing { get; set; }

    public Task<SourceAnswer<string>> RenderAsync(string publicId, string culture, bool amp, CancellationToken ct) =>
        Task.FromResult(Missing ? SourceAnswer<string>.Denied
            : (amp ? Amp : Html) is { } page ? SourceAnswer<string>.Ok(page)
            : SourceAnswer<string>.NotFound);
}

/// <summary>Storage: only the files listed are in a public folder.</summary>
public sealed class FakeMedia : IPublicMedia
{
    public HashSet<Guid> Public { get; } = [];

    public Task<string?> UrlAsync(string tenantId, Guid fileId, CancellationToken ct) => Task.FromResult(
        Public.Contains(fileId) ? $"https://files.example.com/api/storage/public/{tenantId}/{fileId:D}/media" : null);

    /// <summary>Public files are images with two renditions.</summary>
    public Task<IReadOnlyList<RenditionSize>?> SizesAsync(string tenantId, Guid fileId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<RenditionSize>?>(Public.Contains(fileId)
            ?
            [
                new(640, 360, $"https://files.example.com/api/storage/public/{tenantId}/{fileId:D}/640x360/pic.webp?v=1"),
                new(320, 180, $"https://files.example.com/api/storage/public/{tenantId}/{fileId:D}/320x180/pic.webp?v=1")
            ]
            : null);
}

/// <summary>
/// The module over a real database with fake neighbours. Every call runs on a context of its own, as a request, an event
/// delivery or a worker's export would.
/// </summary>
public sealed class Lab : IDisposable
{
    public const string Editor = "user-editor-1";

    public ReadersDatabase Database { get; } = new();
    public TestClock Clock { get; } = new();
    public FakeContent Content { get; } = new();
    public FakeNames Names { get; } = new();
    public FakeAuthors Authors { get; } = new();
    public FakeViews Views { get; } = new();
    public FakeMedia Media { get; } = new();
    public RecordedEvents Events { get; } = new();
    public ReadersOptions Options { get; } = new();

    /// <summary>The permissions the caller holds tenant-wide.</summary>
    public HashSet<string> Granted { get; } = [ReadersPermissions.Read, ReadersPermissions.Admin, ReadersPermissions.SendBreaking];

    public IUserNames UserNames { get; } = Substitute.For<IUserNames>();

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public Lab() => UserNames.ResolveAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
        .Returns([new UserDisplayName(Editor, "Mona Adel")]);

    public IAccessScopes Access
    {
        get
        {
            var access = Substitute.For<IAccessScopes>();
            access.UserId.Returns(Editor);
            access.ScopesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call =>
                Task.FromResult<IReadOnlyList<string>>(Granted.Contains(call.Arg<string>()) ? [AccessScope.Tenant] : ["unit:abc"]));
            return access;
        }
    }

    public async Task<T> ScopeAsync<T>(Func<ReadersDbContext, ReadersStore, Task<T>> work)
    {
        await using var context = Database.For("acme");
        return await work(context, new ReadersStore(context));
    }

    public Task SetUpSiteAsync(params string[] cultures) => ScopeAsync(async (_, store) =>
    {
        var all = cultures.Length > 0 ? cultures : ["ar", "en"];
        store.Add(new SiteSettings(new SiteValues(new Dictionary<string, string> { ["en"] = "The Daily" }, ["news.example.com"],
            all[0], all, "none"), Editor, Clock.Now));
        await store.SaveAsync(Ct);
        return 0;
    });

    /// <summary>An event arrives: its handler runs, and the platform saves.</summary>
    public Task DeliverAsync(string type, object data, string? unitPath = null) => ScopeAsync(async (context, store) =>
    {
        var envelope = new IntegrationEnvelope(Guid.NewGuid(), type, "acme", "post:1", Clock.Now, "test", "content",
            JsonSerializer.SerializeToElement(data, JsonSerializerOptions.Web), null, unitPath);
        IIntegrationEventHandler handler = type switch
        {
            ReadersSubscriptions.UnitUpdated => new UnitRenamedHandler(store, new EfRepository<PostExport>(context), Events),
            ReadersSubscriptions.AuthorChanged => new AuthorChangedHandler(AuthorExporter(store)),
            ReadersSubscriptions.PostCategoriesChanged or ReadersSubscriptions.PostUnitChanged => new PostFiledHandler(store, Clock),
            ReadersSubscriptions.PostPublished or ReadersSubscriptions.PostUpdated => new PostLiveHandler(store, Clock),
            ReadersSubscriptions.DesignPublished => new DesignPublishedHandler(store, Clock),
            ReadersSubscriptions.PostUnpublished => new PostRemovedHandler(store, Clock),
            _ => new PostEventHandler(store, Clock)
        };
        await handler.HandleAsync(envelope, Ct);
        await context.SaveChangesAsync(Ct);
        return 0;
    });

    public Task StateChangedAsync(int postId, string state, string? unitPath = null) => DeliverAsync(
        ReadersSubscriptions.PostStateChanged, new { feedType = "post.state-changed", postId, version = 2, postState = state }, unitPath);

    public Task<ExportOutcome> ExportAsync(int postId) => ScopeAsync((_, store) =>
        new PostExporter(store, Content, Content, Names, Views, Media, Events, new ReadersDatabase.TestTenant("acme"), Clock)
            .ExportAsync(postId, Ct));

    public AuthorExporter AuthorExporter(IReadersStore store) =>
        new(store, Authors, Events, Microsoft.Extensions.Options.Options.Create(Options));

    public Task<PostExport?> RowAsync(int postId) => ScopeAsync((_, store) => store.FindExportAsync(postId, Ct));

    public Task ScanAsync() => ScopeAsync(async (_, store) =>
    {
        await new ResyncScanner(store, Content, Microsoft.Extensions.Options.Options.Create(Options), Clock).StepAsync(Ct);
        return 0;
    });

    public Task<Ardalis.Result.Result<UseCases.Exports.BreakingDto>> SendBreakingAsync(int postId, string culture) =>
        ScopeAsync(async (context, store) => await new SendBreakingHandler(store, new EfRepository<BreakingSend>(context), Content,
            Events, Access, UserNames, Microsoft.Extensions.Options.Options.Create(Options), Clock)
            .Handle(new SendBreakingCommand(postId, culture), Ct));

    public void Dispose() => Database.Dispose();
}
