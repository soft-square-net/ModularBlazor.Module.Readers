using System.Text.Json;
using soft.square.net.WebApi.Modules.Readers.UseCases.Contract;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Export;

/// <summary>Where a post is filed, as far as this export knows: its category ids (primary first) and its unit.</summary>
internal sealed record Filing(IReadOnlyList<string> Categories, Guid? UnitId);

/// <summary>
/// One culture's document, from the published snapshot of that culture only. Names come from the modules that own them; one
/// the module may not read is left out (with a warning), one that cannot be asked right now fails the export.
/// </summary>
internal sealed class DocumentBuilder(IContentRecords records, INameSources names, IDesignViews views, IPublicMedia media)
{
    private sealed record Described(DocumentParts.Node Node, bool Root, FieldShape? Shape)
    {
        public IEnumerable<FieldValue> Of(string kind) => Shape?.Values.Where(v => v.Kind == kind) ?? [];

        public IEnumerable<FieldValue> Meaning(params string[] properties) =>
            Shape?.Values.Where(v => v.SchemaProperty is { } p && properties.Contains(p, StringComparer.Ordinal)) ?? [];
    }

    /// <summary>The document, with <c>version</c> 0 and <c>updatedAt</c> equal to <c>publishedAt</c> (the exporter sets both).</summary>
    public async Task<DocumentUpserted> BuildAsync(ExportContext context, PublishedPost post, string culture, Filing filing,
        IReadOnlyList<string> languages, string host, CancellationToken ct)
    {
        var nodes = new List<Described>();
        foreach (var (node, index) in DocumentParts.Nodes(post.Document).Select((n, i) => (n, i)))
            nodes.Add(new Described(node, index == 0, await ShapeAsync(context, node, ct)));

        var root = nodes.Count > 0 ? nodes[0] : null;
        var summary = root is null ? "" : Summary(root);
        // Content's Title is the post's own language; the snapshot's document carries the culture's translation.
        var title = root is null ? post.Title : Headline(root) ?? post.Title;
        var permalink = string.IsNullOrWhiteSpace(post.CanonicalPath) ? $"/p/{context.PublicId}" : "/" + post.CanonicalPath.TrimStart('/');
        var slug = permalink[(permalink.TrimEnd('/').LastIndexOf('/') + 1)..].TrimEnd('/');
        var prefix = string.IsNullOrWhiteSpace(post.UrlPrefix) ? "p" : post.UrlPrefix.Trim('/');

        var categories = await CategoriesAsync(context, culture, post.CategoryId, filing.Categories, ct);
        var html = await ViewAsync(context, culture, amp: false, ct);
        var amp = await ViewAsync(context, culture, amp: true, ct);
        var mediaRefs = await MediaAsync(context, title, nodes, ct);
        var (blocks, readingMinutes) = await BlockBuilder.BuildAsync(post.Document, post.Body, culture,
            file => PublicUrlAsync(context, file, ct));

        return new DocumentUpserted(
            context.PublicId, post.Id, culture, 0, post.PostKind, permalink, slug, prefix, title, summary,
            post.PublishedAt, post.PublishedAt, languages,
            await SectionAsync(context, culture, filing.UnitId, root, ct) ?? PrimaryAsSection(categories),
            categories,
            await KeywordsAsync(context, culture, nodes, ct),
            root is null ? [] : Authors(root),
            mediaRefs,
            post.Document,
            html is null && amp is null && blocks is null ? null : new DocumentViews(html, amp, blocks),
            new DocumentSeo(summary, $"https://{host}{permalink}", html is null ? null : RenderedHtml.JsonLd(html)),
            [],
            post.ArchivedAt is not null, post.ArchivedAt, readingMinutes);
    }

    private async Task<FieldShape?> ShapeAsync(ExportContext context, DocumentParts.Node node, CancellationToken ct)
    {
        // The legacy title-and-body schema is no field of DynamicFields.
        if (node.SchemaId.Length == 0 || node.SchemaId == "legacy.basic" || node.SchemaVersion <= 0) return null;
        if (context.Fields.TryGetValue((node.SchemaId, node.SchemaVersion), out var known)) return known;
        var answer = await names.FieldAsync(node.SchemaId, node.SchemaVersion, ct);
        if (answer.Status != SourceStatus.Ok)
            context.Warn($"Field {node.SchemaId} v{node.SchemaVersion} could not be read ({answer.Status}): its pictures, keywords and authors are left out.");
        return context.Fields[(node.SchemaId, node.SchemaVersion)] = answer.Value;
    }

    private static string? Headline(Described root) =>
        root.Meaning("headline", "name").Select(v => DocumentParts.Text(root.Node.Content, v.Key))
            .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))?.Trim()
        ?? (DocumentParts.Text(root.Node.Content, "headline") is { } text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null);

    /// <summary>
    /// With no unit and no articleSection, the primary category files the post: sites that organize by category still get
    /// sections (lists, the app's sections and the search facet).
    /// </summary>
    private static NamedRef? PrimaryAsSection(IReadOnlyList<CategoryRef> categories) =>
        categories.FirstOrDefault(c => c.Primary) is { } primary ? new NamedRef(primary.Id, primary.Name) : null;

    private static string Summary(Described root) =>
        root.Meaning("description").Select(v => DocumentParts.Text(root.Node.Content, v.Key)).FirstOrDefault(t => t is not null)
        ?? DocumentParts.Text(root.Node.Content, "description") ?? "";

    /// <summary>The names the post itself shows. Anything that looks like an account (an address or an id) is left out.</summary>
    private static IReadOnlyList<NamedRef> Authors(Described root) =>
    [
        .. root.Meaning("author", "creator")
            .Where(v => v.Kind == "Text")
            .SelectMany(v => DocumentParts.Texts(root.Node.Content, v.Key))
            .Where(name => !name.Contains('@') && !Guid.TryParse(name, out _))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => new NamedRef(ReaderIds.Author(name), name))
    ];

    private async Task<NamedRef?> SectionAsync(ExportContext context, string culture, Guid? unitId, Described? root, CancellationToken ct)
    {
        if (unitId is { } unit)
        {
            if (!context.UnitRead)
            {
                var answer = await names.UnitNameAsync(unit, ct);
                if (answer.Status != SourceStatus.Ok) context.Warn($"The section's name could not be read from Organization ({answer.Status}).");
                context.UnitName = answer.Value;
                context.UnitRead = true;
            }
            if (context.UnitName is { } name) return new NamedRef(ReaderIds.Unit(unit), name.In(culture));
        }
        if (root is null) return null;

        var term = root.Meaning("articleSection").Where(v => v.Kind == "Term")
            .SelectMany(v => DocumentParts.Texts(root.Node.Content, v.Key))
            .Select(t => int.TryParse(t, out var id) ? id : 0).FirstOrDefault(id => id > 0);
        if (term == 0) return null;
        var terms = await names.TermNamesAsync([term], ct);
        if (terms.Status != SourceStatus.Ok) context.Warn($"Taxonomies could not be read ({terms.Status}).");
        return terms.Value is { } found && found.TryGetValue(term, out var text)
            ? new NamedRef(ReaderIds.Term(term.ToString()), text)
            : null;
    }

    private async Task<IReadOnlyList<CategoryRef>> CategoriesAsync(ExportContext context, string culture, string primary,
        IReadOnlyList<string> filed, CancellationToken ct)
    {
        // The published snapshot says which category is the primary one; the filing adds the others.
        var ids = new[] { primary }.Concat(filed).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0) return [];
        if (context.CategoryNames is null)
        {
            var answer = await records.CategoryNamesAsync(ct);
            if (answer.Status != SourceStatus.Ok) context.Warn($"Category names could not be read from Content ({answer.Status}): their ids are sent.");
            context.CategoryNames = answer.Value ?? new Dictionary<string, LocalName>();
        }
        return
        [
            .. ids.Select(id => new CategoryRef(ReaderIds.Category(id),
                context.CategoryNames.TryGetValue(id, out var name) ? name.In(culture) : id, id == primary))
        ];
    }

    private async Task<IReadOnlyList<KeywordRef>> KeywordsAsync(ExportContext context, string culture, List<Described> nodes, CancellationToken ct)
    {
        var ids = nodes.SelectMany(n => n.Of("Keyword").SelectMany(v => DocumentParts.Texts(n.Node.Content, v.Key)))
            .Select(t => int.TryParse(t, out var id) ? id : 0).Where(id => id > 0).Distinct().Take(100).ToList();
        if (ids.Count == 0) return [];
        var answer = await names.KeywordLabelsAsync(ids, culture.Split('-', 2)[0], ct);
        if (answer.Status != SourceStatus.Ok) context.Warn($"Keywords could not be read ({answer.Status}).");
        return answer.Value is { } labels
            ? [.. ids.Where(labels.ContainsKey).Select(id => new KeywordRef(id, labels[id]))]
            : [];
    }

    private async Task<IReadOnlyList<MediaRef>> MediaAsync(ExportContext context, string title, List<Described> nodes, CancellationToken ct)
    {
        var result = new List<MediaRef>();
        var seen = new HashSet<Guid>();
        var led = false;
        foreach (var node in nodes)
        {
            foreach (var value in node.Of("Asset"))
            {
                foreach (var item in DocumentParts.Items(node.Node.Content, value.Key))
                {
                    var gone = DocumentParts.Withdrawn(item);
                    if ((gone?.File ?? DocumentParts.FileId(item)) is not { } file || !seen.Add(file)) continue;
                    // A withdrawn file is named without asking Storage: it has no address.
                    var url = gone is null ? await PublicUrlAsync(context, file, ct) : null;
                    if (gone is null && url is null) continue;
                    var role = node.Root && value.SchemaProperty == "image" && !led ? "lead"
                        : node.Root && value.SchemaProperty == "thumbnailUrl" ? "thumbnail"
                        : "body";
                    led |= role == "lead";
                    if (gone is not null)
                    {
                        result.Add(new MediaRef(ReaderIds.File(file.ToString()), null, "", gone.Width, gone.Height, role,
                            Withdrawn: new WithdrawnMedia(gone.Reason, gone.At)));
                        continue;
                    }
                    var content = node.Node.Content;
                    var alt = DocumentParts.Text(content, "alt") ?? DocumentParts.Text(content, "alternativeHeadline")
                        ?? DocumentParts.Text(content, "caption") ?? (role == "lead" ? title : "");
                    // The root's sizes would be the post's, not the picture's.
                    var sizes = await SizesAsync(context, file, ct);
                    result.Add(new MediaRef(ReaderIds.File(file.ToString()), url, alt,
                        node.Root ? sizes?[^1].Width : DocumentParts.Size(content, "width") ?? sizes?[^1].Width,
                        node.Root ? sizes?[^1].Height : DocumentParts.Size(content, "height") ?? sizes?[^1].Height, role,
                        sizes));
                }
            }
        }
        return result;
    }

    /// <summary>A public image's renditions, asked once per export; null for other files.</summary>
    private async Task<IReadOnlyList<ImageSize>?> SizesAsync(ExportContext context, Guid file, CancellationToken ct)
    {
        if (context.Sizes.TryGetValue(file, out var known)) return known;
        var sizes = await media.SizesAsync(context.TenantId, file, ct);
        return context.Sizes[file] = sizes is { Count: > 0 } ? [.. sizes.OrderBy(s => s.Width).Select(s => new ImageSize(s.Width, s.Height, s.Url))] : null;
    }

    private async Task<string?> PublicUrlAsync(ExportContext context, Guid file, CancellationToken ct)
    {
        if (context.PublicUrls.TryGetValue(file, out var known)) return known;
        var url = await media.UrlAsync(context.TenantId, file, ct);
        if (url is null) context.Warn($"File {file} is not public (it is in no public folder of Storage, or Storage does not answer here): it is left out.");
        return context.PublicUrls[file] = url;
    }

    private async Task<string?> ViewAsync(ExportContext context, string culture, bool amp, CancellationToken ct)
    {
        var answer = await views.RenderAsync(context.PublicId, culture, amp, ct);
        if (answer.Status == SourceStatus.Denied)
            context.Warn("ContentDesigner does not answer here: the post is sent without its designed views.");
        return answer.Value is not { } html ? null : await RenderedHtml.RewriteFilesAsync(html, file => PublicUrlAsync(context, file, ct));
    }
}
