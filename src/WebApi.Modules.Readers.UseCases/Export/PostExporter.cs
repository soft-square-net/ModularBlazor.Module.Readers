using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.SiteAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases.Contract;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Export;

public enum ExportOutcome
{
    /// <summary>The site is not set up: nothing leaves the deployment.</summary>
    Off,
    /// <summary>The post does not wait for an export.</summary>
    Idle,
    Published,
    Removed,
    /// <summary>Nothing of the post is public, and nothing was sent.</summary>
    NotPublic
}

/// <summary>What was last sent for one culture: a hash of the document and when it last changed.</summary>
public sealed record CultureState(string Hash, DateTimeOffset UpdatedAt);

public static class CultureStates
{
    public static string Write(IReadOnlyDictionary<string, CultureState> states) => JsonSerializer.Serialize(states, JsonSerializerOptions.Web);

    public static IReadOnlyDictionary<string, CultureState> Read(string? json) =>
        (json is null ? null : JsonSerializer.Deserialize<Dictionary<string, CultureState>>(json, JsonSerializerOptions.Web))
        ?? new Dictionary<string, CultureState>();
}

public static class CategoryIds
{
    public static string Write(IReadOnlyList<string> ids) => JsonSerializer.Serialize(ids, JsonSerializerOptions.Web);

    public static IReadOnlyList<string> Read(string? json) =>
        (json is null ? null : JsonSerializer.Deserialize<List<string>>(json, JsonSerializerOptions.Web)) ?? [];
}

/// <summary>An earlier address of a post, as Content announces it.</summary>
public sealed record OldAddress(string? Culture, string? Path);

public static class Redirects
{
    public static string Write(IReadOnlyList<OldAddress> addresses) => JsonSerializer.Serialize(addresses, JsonSerializerOptions.Web);

    public static IReadOnlyList<OldAddress> Read(string? json) =>
        (json is null ? null : JsonSerializer.Deserialize<List<OldAddress>>(json, JsonSerializerOptions.Web)) ?? [];

    /// <summary>
    /// The old addresses one culture's document names: its own and those without a culture, and, when
    /// <paramref name="sent"/> is given, those of cultures that have no document. Only site paths, and never the
    /// document's own address.
    /// </summary>
    public static IReadOnlyList<string> For(IReadOnlyList<OldAddress> addresses, string culture, IReadOnlyList<string>? sent,
        string permalink) =>
    [
        .. addresses
            .Where(a => a.Culture is null || SameLanguage(a.Culture, culture)
                || (sent is not null && !sent.Any(s => SameLanguage(a.Culture, s))))
            .Select(a => a.Path ?? "")
            .Where(path => IsSitePath(path) && path != permalink)
            .Distinct(StringComparer.Ordinal)
    ];

    private static bool SameLanguage(string language, string culture) =>
        string.Equals(language, culture, StringComparison.OrdinalIgnoreCase)
        || culture.StartsWith(language + "-", StringComparison.OrdinalIgnoreCase);

    private static bool IsSitePath(string path) =>
        path.Length > 1 && path[0] == '/' && path[1] != '/' && !path.Contains('\\') && !path.Any(char.IsControl);
}

/// <summary>
/// Exports one queued post. What is sent is decided now, never by the event that queued it: the post goes out only if
/// Content serves it to an anonymous reader at this moment, and only that published text is sent. A draft cannot leave,
/// because the only text read is the published one. Everything sent and the row's new state are saved in one transaction;
/// if the post was queued again meanwhile, that save fails and nothing is sent.
/// </summary>
public sealed class PostExporter(
    IReadersStore store, IPublishedContent published, IContentRecords records, INameSources names, IDesignViews views,
    IPublicMedia media, IIntegrationEvents events, ITenantContext tenant, TimeProvider clock)
{
    private readonly DocumentBuilder _documents = new(records, names, views, media);

    /// <exception cref="SourceUnavailableException">A module could not be asked; nothing was sent.</exception>
    public async Task<ExportOutcome> ExportAsync(int postId, CancellationToken ct)
    {
        if (await store.SiteAsync(ct) is not { } settings) return ExportOutcome.Off;
        if (await store.FindExportAsync(postId, ct) is not { Pending: true } row) return ExportOutcome.Idle;
        var site = settings.Values;

        // Before anything is read: what is read later is at least as new as this version says.
        var version = row.NextVersion(clock.GetUtcNow());

        // A filing that cannot be asked for must not keep a removal waiting: it is only needed to send a post.
        SourceAnswer<PostFiling>? filed = null;
        SourceUnavailableException? unfiled = null;
        try
        {
            filed = await records.GetFilingAsync(postId, ct);
        }
        catch (SourceUnavailableException e)
        {
            unfiled = e;
        }
        if (filed?.Value is { } filing)
        {
            row.File(filing.PublicId, CategoryIds.Write(filing.Categories));
            row.MoveTo(filing.UnitId);
        }

        // Without the filing, Content also answers to the post's number, for published posts only.
        var reference = filed?.Value?.PublicId ?? row.PublicId ?? $"legacy-{postId}";
        var first = await published.GetAsync(reference, site.DefaultCulture, ct);
        if (first is not null && first.Id != postId)
            throw new SourceUnavailableException("Content", $"'{reference}' is post {first.Id}, not post {postId}");

        if (first is null) return await RemoveAsync(row, version, ct);
        if (unfiled is not null) throw unfiled;

        var context = new ExportContext(tenant.Tenant!.Id, first.PublicId);
        var snapshots = await CulturesAsync(reference, first, site, ct);
        var categories = filed?.Value?.Categories ?? CategoryIds.Read(row.CategoriesJson);
        IReadOnlyList<string> languages = [.. snapshots.Select(s => s.Culture)];

        var redirects = Redirects.Read(row.RedirectsJson);
        var previous = CultureStates.Read(row.CulturesJson);
        var states = new SortedDictionary<string, CultureState>(StringComparer.Ordinal);
        var documents = new List<DocumentUpserted>();
        var heir = languages.Contains(site.DefaultCulture) ? site.DefaultCulture : languages[0];
        foreach (var (culture, snapshot) in snapshots)
        {
            var document = await _documents.BuildAsync(context, snapshot, culture, new Filing(categories, row.UnitId), languages,
                site.Hosts[0], ct);
            // Each culture takes its own old addresses; the default one (else the first) also takes those of cultures
            // that are not sent.
            document = document with
            {
                RedirectsFrom = Redirects.For(redirects, culture, culture == heir ? languages : null, document.Permalink)
            };
            var hash = Hash(document);
            var updatedAt = !previous.TryGetValue(culture, out var last) ? document.PublishedAt
                : last.Hash == hash ? last.UpdatedAt
                : clock.GetUtcNow();
            states[culture] = new CultureState(hash, updatedAt);
            documents.Add(document with { Version = version, UpdatedAt = updatedAt });
        }

        // Looked at once more, after everything else was read: the post may have left the public side meanwhile.
        var still = await published.GetAsync(reference, site.DefaultCulture, ct);
        if (still is null || still.Id != postId || still.PublishedAt != first.PublishedAt)
            throw new SourceUnavailableException("Content", "the post changed while it was being exported");

        var concepts = await ConceptsAsync(context, documents, ct);

        var subject = ReadersEventTypes.PostSubject(context.PublicId);
        foreach (var gone in previous.Keys.Where(c => !states.ContainsKey(c)))
            events.Publish(ReadersEventTypes.DocumentRemoved,
                new DocumentRemoved(context.PublicId, gone, version, DocumentRemoved.Unpublished), subject);
        foreach (var document in documents)
            events.Publish(ReadersEventTypes.DocumentUpserted, document, subject);
        if (concepts is not null) events.Publish(ReadersEventTypes.ConceptsChanged, concepts, ReadersEventTypes.SiteSubject);

        var shown = documents.FirstOrDefault(d => d.Culture == site.DefaultCulture) ?? documents[0];
        row.Exported(version, context.PublicId, CultureStates.Write(states), shown.Title, shown.Permalink, context.Warnings,
            clock.GetUtcNow());
        await store.SaveAsync(ct);
        return ExportOutcome.Published;
    }

    /// <summary>
    /// The labels of the post's concepts, for the public search's synonyms. Keywords has no events, so they travel with
    /// each export (and a resync). Without them the post is still sent, with a warning.
    /// </summary>
    private async Task<ConceptsChanged?> ConceptsAsync(ExportContext context, List<DocumentUpserted> documents, CancellationToken ct)
    {
        var ids = documents.SelectMany(d => d.Keywords.Select(k => k.ConceptId)).Distinct().Take(ConceptsChanged.MaxConcepts).ToList();
        if (ids.Count == 0) return null;
        try
        {
            var answer = await names.ConceptsAsync(ids, ct);
            if (answer.Status == SourceStatus.Denied)
                context.Warn("Keywords' concept labels could not be read (Denied): the public search has no synonyms for this post's topics.");
            if (answer.Value is not { Count: > 0 } found) return null;
            return new ConceptsChanged([.. found.Select(c => new ReaderConcept(c.Id,
                c.Labels.GroupBy(l => l.Language.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => new ConceptLabels(
                    [.. g.Where(l => l.Kind == "Preferred").Select(l => l.Text)],
                    [.. g.Where(l => l.Kind == "Alternate").Select(l => l.Text)],
                    [.. g.Where(l => l.Kind == "Hidden").Select(l => l.Text)])),
                c.Related, c.Retired))]);
        }
        catch (SourceUnavailableException)
        {
            context.Warn("Keywords could not be reached: this post's concept labels go with its next export.");
            return null;
        }
    }

    private async Task<ExportOutcome> RemoveAsync(PostExport row, long version, CancellationToken ct)
    {
        var reason = row.RemovalReason ?? DocumentRemoved.Unpublished;
        // Content's reason can arrive after the removal went out: it is then sent once more, with the reason.
        var corrected = row.Status == ExportStatus.Removed && row.SentReason != reason;
        if (row.Status != ExportStatus.Published && !corrected)
        {
            row.NothingToSend();
            await store.SaveAsync(ct);
            return row.Status == ExportStatus.Removed ? ExportOutcome.Removed : ExportOutcome.NotPublic;
        }

        events.Publish(ReadersEventTypes.DocumentRemoved,
            new DocumentRemoved(row.PublicId!, null, version, reason),
            ReadersEventTypes.PostSubject(row.PublicId!));
        row.Removed(version, reason, clock.GetUtcNow());
        await store.SaveAsync(ct);
        return ExportOutcome.Removed;
    }

    /// <summary>
    /// The cultures of the site the post has text in: each one Content has a translation for, and the post's own text for the
    /// default culture (when that one is not a translation) or for the only culture that is none. Content does not say which
    /// language a post's own text is in, so it is never sent as two.
    /// </summary>
    private async Task<List<(string Culture, PublishedPost Post)>> CulturesAsync(string reference, PublishedPost first,
        SiteValues site, CancellationToken ct)
    {
        var translated = new List<(string, PublishedPost)>();
        var own = new List<(string Culture, PublishedPost Post)>();
        foreach (var culture in site.Cultures.OrderByDescending(c => c == site.DefaultCulture))
        {
            var post = culture == site.DefaultCulture ? first : await published.GetAsync(reference, culture, ct);
            if (post is null || post.PublishedAt != first.PublishedAt)
                throw new SourceUnavailableException("Content", "the post changed while it was being exported");
            if (post.ServedLanguages is [var served, ..] && Covers(served, culture)) translated.Add((culture, post));
            else own.Add((culture, post));
        }

        var original = own.FirstOrDefault(o => o.Culture == site.DefaultCulture);
        if (original.Post is null && own.Count == 1) original = own[0];
        if (original.Post is not null) translated.Add(original);
        return translated;
    }

    /// <summary>Whether text in <paramref name="language"/> is text for <paramref name="culture"/> (itself or its parent).</summary>
    private static bool Covers(string language, string culture) =>
        string.Equals(language, culture, StringComparison.OrdinalIgnoreCase)
        || culture.StartsWith(language + "-", StringComparison.OrdinalIgnoreCase);

    /// <summary>Of everything that is sent but the two values that change on every export.</summary>
    private static string Hash(DocumentUpserted document) => Convert.ToHexStringLower(
        SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(document, JsonSerializerOptions.Web))));
}
