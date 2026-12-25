using System.Net;
using System.Text.Json;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.Infrastructure.Http;

/// <summary>Content over its HTTP API (<c>/api/content</c>).</summary>
public sealed class ContentHttp(ModuleGateway gateway) : IPublishedContent, IContentRecords, IPublicAuthors
{
    private const string Source = "Content";

    public async Task<PublishedPost?> GetAsync(string publicId, string? culture, CancellationToken ct)
    {
        // The culture picks the post's text, and would also pick the language of Content's messages: ui-culture keeps
        // those English, which is how its "no such published post" is told apart below.
        var path = $"/api/content/public/{Uri.EscapeDataString(publicId)}?ui-culture=en";
        if (!string.IsNullOrEmpty(culture)) path += $"&culture={Uri.EscapeDataString(culture)}";
        using var response = await gateway.GetPublicAsync(Source, path, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            // Only Content's own "there is no such published post" counts. A gateway that cannot route to Content (not
            // installed, restarting) also answers 404, and must never make everything look unpublished.
            if (await IsContentsAnswerAsync(response, "Published Post", ct)) return null;
            throw new SourceUnavailableException(Source, "it is not there (404 without Content's own answer)");
        }
        if (!response.IsSuccessStatusCode) throw ModuleGateway.Failure(Source, response);

        var post = await ModuleGateway.ReadAsync<PublishedPost>(Source, response, ct);
        return string.IsNullOrEmpty(post.PublicId) || post.Document.ValueKind != JsonValueKind.Object
            ? throw new SourceUnavailableException(Source, "its published post was incomplete")
            : post;
    }

    private static async Task<bool> IsContentsAnswerAsync(HttpResponseMessage response, string says, CancellationToken ct)
    {
        try
        {
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return problem.RootElement.ValueKind == JsonValueKind.Object
                && problem.RootElement.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String
                && detail.GetString()!.Contains(says, StringComparison.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public async Task<PublicAuthor?> AuthorAsync(string slug, string language, CancellationToken ct)
    {
        using var response = await gateway.GetPublicAsync(Source, AuthorsPath(language, "/" + Uri.EscapeDataString(slug)), ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            // As above: only Content's own words withdraw an author.
            if (await IsContentsAnswerAsync(response, "No author", ct)) return null;
            throw new SourceUnavailableException(Source, "it is not there (404 without Content's own answer)");
        }
        if (!response.IsSuccessStatusCode) throw ModuleGateway.Failure(Source, response);
        // Content answers with a list here too, of the one record.
        return (await ModuleGateway.ReadAsync<List<PublicAuthor>>(Source, response, ct)).FirstOrDefault()
            ?? throw new SourceUnavailableException(Source, "it answered without the author");
    }

    public async Task<IReadOnlyList<PublicAuthor>> AuthorsAsync(string language, CancellationToken ct)
    {
        using var response = await gateway.GetPublicAsync(Source, AuthorsPath(language, ""), ct);
        if (!response.IsSuccessStatusCode) throw ModuleGateway.Failure(Source, response);
        return await ModuleGateway.ReadAsync<List<PublicAuthor>>(Source, response, ct);
    }

    private static string AuthorsPath(string language, string slug) =>
        $"/api/content/public/authors/{Uri.EscapeDataString(language)}{slug}?ui-culture=en";

    // Only the filing: this answer also holds the draft the editors work on, which is never read from it.
    private sealed record FilingWire(string? PublicId, string? CategoryId, IReadOnlyList<string>? Categories, Guid? UnitId);

    public async Task<SourceAnswer<PostFiling>> GetFilingAsync(int postId, CancellationToken ct)
    {
        var answer = await gateway.GetAsync<FilingWire>(Source, $"/api/content/posts/{postId}", ct);
        if (answer.Value is not { PublicId: { Length: > 0 } publicId } wire) return new SourceAnswer<PostFiling>(answer.Status == SourceStatus.Ok ? SourceStatus.NotFound : answer.Status);
        var categories = wire.Categories is { Count: > 0 } list ? list : wire.CategoryId is { Length: > 0 } one ? [one] : (IReadOnlyList<string>)[];
        return SourceAnswer<PostFiling>.Ok(new PostFiling(publicId, wire.CategoryId ?? "", categories, wire.UnitId));
    }

    private sealed record CategoryWire(string Id, string? Name, string? NameEn, string? NameAr);

    public async Task<SourceAnswer<IReadOnlyDictionary<string, LocalName>>> CategoryNamesAsync(CancellationToken ct)
    {
        var answer = await gateway.GetAsync<List<CategoryWire>>(Source, "/api/content/categories", ct);
        if (answer.Value is not { } list) return new(answer.Status);
        return SourceAnswer<IReadOnlyDictionary<string, LocalName>>.Ok(list.DistinctBy(c => c.Id).ToDictionary(
            c => c.Id, c => new LocalName(c.Name ?? c.NameEn ?? c.Id, c.NameEn, c.NameAr), StringComparer.Ordinal));
    }

    public async Task<SourceAnswer<FeedSlice>> ReadFeedAsync(long after, int take, CancellationToken ct) =>
        await gateway.GetAsync<FeedSlice>(Source, $"/api/content/events?after={after}&take={take}", ct);
}
