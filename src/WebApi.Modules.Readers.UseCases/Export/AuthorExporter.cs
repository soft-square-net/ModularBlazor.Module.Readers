using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Readers.Core.SiteAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases.Contract;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Export;

/// <summary>
/// Sends Content's published author records. As with a post, what is sent is what Content gives an anonymous reader at this
/// moment, never the event that asked for it: a record that is not published cannot leave, and neither can the member it
/// is about. The events go with the caller's save.
/// </summary>
public sealed class AuthorExporter(IReadersStore store, IPublicAuthors authors, IIntegrationEvents events, IOptions<ReadersOptions> options)
{
    /// <summary>The record at an address, or its withdrawal, and the withdrawal of an address it left.</summary>
    public async Task SendAsync(string slug, string? previousSlug, CancellationToken ct)
    {
        if (await store.SiteAsync(ct) is not { } site) return;
        if (!string.IsNullOrWhiteSpace(previousSlug) && previousSlug != slug
            && await authors.AuthorAsync(previousSlug, site.Values.DefaultCulture, ct) is null)
            Remove(previousSlug);

        var texts = new List<(string Culture, PublicAuthor Author)>();
        foreach (var culture in site.Values.Cultures)
            if (await authors.AuthorAsync(slug, culture, ct) is { } author) texts.Add((culture, author));
        if (texts.Count == 0) Remove(slug);
        else Send(texts);
    }

    /// <summary>Every published record (a resync). Returns how many.</summary>
    public async Task<int> SendAllAsync(SiteValues site, CancellationToken ct)
    {
        var texts = new List<(string Culture, PublicAuthor Author)>();
        foreach (var culture in site.Cultures)
            texts.AddRange((await authors.AuthorsAsync(culture, ct)).Select(a => (culture, a)));
        var records = texts.GroupBy(t => t.Author.Slug, StringComparer.Ordinal).ToList();
        foreach (var record in records) Send([.. record]);
        return records.Count;
    }

    private void Send(List<(string Culture, PublicAuthor Author)> texts)
    {
        var any = texts[0].Author;
        var key = ReaderIds.Author(any.Slug);
        // A culture without a text of its own is given another one's: its name is right to show, its id is that name's.
        events.Publish(ReadersEventTypes.AuthorChanged, new AuthorChanged(key,
                [.. texts.Select(t => ReaderIds.Author(t.Author.Name)).Distinct(StringComparer.Ordinal)],
                texts.ToDictionary(t => t.Culture, t => t.Author.Name, StringComparer.Ordinal),
                texts.Where(t => !string.IsNullOrWhiteSpace(t.Author.Bio) && Speaks(t.Author.Language, t.Culture))
                    .ToDictionary(t => t.Culture, t => t.Author.Bio!, StringComparer.Ordinal),
                Photo(any.PhotoUrl), any.Links?.Select(l => new AuthorLinkRef(l.Label, l.Url)).ToList() ?? [], any.Slug),
            ReadersEventTypes.AuthorSubject(key));
    }

    private void Remove(string slug)
    {
        var key = ReaderIds.Author(slug);
        events.Publish(ReadersEventTypes.AuthorChanged, new AuthorChanged(key, [], new Dictionary<string, string>(), Removed: true),
            ReadersEventTypes.AuthorSubject(key));
    }

    /// <summary>Whether two tags name one language (ar and ar-EG do): a biography is not shown in a language it is not in.</summary>
    private static bool Speaks(string? language, string culture) =>
        string.Equals((language ?? "").Split('-')[0], culture.Split('-')[0], StringComparison.OrdinalIgnoreCase);

    /// <summary>A path of this deployment (a Storage public file) under the address readers load files from.</summary>
    private string? Photo(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var o = options.Value;
        return url[0] == '/' ? (string.IsNullOrWhiteSpace(o.MediaBaseUrl) ? o.ApiBaseUrl : o.MediaBaseUrl).TrimEnd('/') + url : url;
    }
}
