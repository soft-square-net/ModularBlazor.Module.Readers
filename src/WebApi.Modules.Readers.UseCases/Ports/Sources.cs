using System.Text.Json;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

// What the exporter reads from the other modules, over their HTTP APIs through the gateway. The records hold only the
// fields it uses, so those modules can grow their answers freely; no package of theirs is referenced.

/// <summary>
/// Content's <c>GET /public/{publicId}?culture=</c>: the immutable published snapshot, as an anonymous reader gets it.
/// </summary>
public sealed record PublishedPost(
    int Id, string PublicId, string PostKind, string CategoryId, string Title, DateTimeOffset PublishedAt, string SchemaId,
    int SchemaVersion, JsonElement Document, IReadOnlyList<string>? Languages, IReadOnlyList<string>? ServedLanguages,
    string? UrlPrefix, string? CanonicalPath, string? Body = null, DateTimeOffset? ArchivedAt = null);

public interface IPublishedContent
{
    /// <summary>
    /// The published snapshot, read anonymously; null only when Content itself says there is none. Anything else (an
    /// unreachable or unrouted Content, an error) throws <see cref="SourceUnavailableException"/>: it must never be read
    /// as "unpublished".
    /// </summary>
    Task<PublishedPost?> GetAsync(string publicId, string? culture, CancellationToken ct);
}

/// <summary>A published author record in a language, as Content gives it to anyone (<c>GET /public/authors/{language}</c>).</summary>
public sealed record PublicAuthor(string Slug, string Language, string Name, string? Bio, string? PhotoUrl, IReadOnlyList<PublicAuthorLink>? Links);

public sealed record PublicAuthorLink(string Label, string Url);

public interface IPublicAuthors
{
    /// <summary>The published record at an address, read anonymously; null only when Content itself says there is none.</summary>
    Task<PublicAuthor?> AuthorAsync(string slug, string language, CancellationToken ct);

    /// <summary>Every published record in a language.</summary>
    Task<IReadOnlyList<PublicAuthor>> AuthorsAsync(string language, CancellationToken ct);
}

public enum SourceStatus
{
    Ok,
    /// <summary>The module says there is no such thing, or is not installed.</summary>
    NotFound,
    /// <summary>The service client may not read it, or none is configured.</summary>
    Denied
}

/// <summary>An answer the export can go on without; other failures throw <see cref="SourceUnavailableException"/>.</summary>
public sealed record SourceAnswer<T>(SourceStatus Status, T? Value = default)
{
    public static SourceAnswer<T> Ok(T value) => new(SourceStatus.Ok, value);
    public static SourceAnswer<T> NotFound { get; } = new(SourceStatus.NotFound);
    public static SourceAnswer<T> Denied { get; } = new(SourceStatus.Denied);
}

/// <summary>A module could not be asked: the export is tried again later.</summary>
public sealed class SourceUnavailableException(string source, string reason, Exception? inner = null)
    : Exception($"{source} could not be read: {reason}", inner);

/// <summary>A name in the languages its owner keeps; <see cref="Default"/> when there is no other.</summary>
public sealed record LocalName(string Default, string? En = null, string? Ar = null)
{
    public string In(string culture)
    {
        var language = culture.Split('-', 2)[0].ToLowerInvariant();
        var name = language == "ar" ? Ar : language == "en" ? En : null;
        return string.IsNullOrWhiteSpace(name) ? Default : name;
    }
}

/// <summary>How a post is filed (Content's post detail). Only these facts are read from it, never its text.</summary>
public sealed record PostFiling(string PublicId, string CategoryId, IReadOnlyList<string> Categories, Guid? UnitId);

/// <summary>A post id and state of one row of Content's event feed.</summary>
public sealed record FeedRow(long Id, string Type, int? PostId, string? PostState);

public sealed record FeedSlice(IReadOnlyList<FeedRow> Events, long Last, bool More);

public interface IContentRecords
{
    Task<SourceAnswer<PostFiling>> GetFilingAsync(int postId, CancellationToken ct);

    /// <summary>The categories' names, by id.</summary>
    Task<SourceAnswer<IReadOnlyDictionary<string, LocalName>>> CategoryNamesAsync(CancellationToken ct);

    /// <summary>Content's event feed after an event id (needs <c>content.events</c> for the whole tenant).</summary>
    Task<SourceAnswer<FeedSlice>> ReadFeedAsync(long after, int take, CancellationToken ct);
}

/// <summary>One value of a published field version: what it holds and what it means.</summary>
public sealed record FieldValue(string Key, string Kind, string? SchemaProperty);

public sealed record FieldShape(string Key, int Version, IReadOnlyList<FieldValue> Values);

public interface INameSources
{
    /// <summary>DynamicFields' published field version, which says which values are files, keywords and terms.</summary>
    Task<SourceAnswer<FieldShape>> FieldAsync(string key, int version, CancellationToken ct);

    /// <summary>Keywords' concept names in a language, by id; unknown ids are left out.</summary>
    Task<SourceAnswer<IReadOnlyDictionary<int, string>>> KeywordLabelsAsync(IReadOnlyCollection<int> ids, string language, CancellationToken ct);

    /// <summary>Taxonomies' term names, by id.</summary>
    Task<SourceAnswer<IReadOnlyDictionary<int, string>>> TermNamesAsync(IReadOnlyCollection<int> ids, CancellationToken ct);

    /// <summary>A unit's names, from Organization's replica in this deployment.</summary>
    Task<SourceAnswer<LocalName>> UnitNameAsync(Guid unitId, CancellationToken ct);

    /// <summary>Keywords' concepts with every label (preferred, alternate, hidden) and related ids; unknown ids are left out.</summary>
    Task<SourceAnswer<IReadOnlyList<ConceptLabelsSource>>> ConceptsAsync(IReadOnlyCollection<int> ids, CancellationToken ct) =>
        Task.FromResult(SourceAnswer<IReadOnlyList<ConceptLabelsSource>>.NotFound);
}

/// <summary>One label of a concept: its language, text and kind (Preferred, Alternate or Hidden).</summary>
public sealed record ConceptLabelSource(string Language, string Text, string Kind);

public sealed record ConceptLabelsSource(int Id, bool Retired, IReadOnlyList<ConceptLabelSource> Labels, IReadOnlyList<int> Related);

public interface IDesignViews
{
    /// <summary>
    /// ContentDesigner's anonymous render of the published post under its published design: not found when it has none,
    /// denied when ContentDesigner does not answer anonymous readers here (it is not installed).
    /// </summary>
    Task<SourceAnswer<string>> RenderAsync(string publicId, string culture, bool amp, CancellationToken ct);
}

public interface IPublicMedia
{
    /// <summary>
    /// The file's public URL, only when Storage serves it to anyone (it is in a public folder); null otherwise. A private
    /// file's address never leaves the deployment.
    /// </summary>
    Task<string?> UrlAsync(string tenantId, Guid fileId, CancellationToken ct);

    /// <summary>
    /// A public image's renditions (Storage's anonymous image info: the whole picture's sizes, webp), smallest first, with
    /// URLs readers can load; null when the file is no public image.
    /// </summary>
    Task<IReadOnlyList<RenditionSize>?> SizesAsync(string tenantId, Guid fileId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<RenditionSize>?>(null);
}

public sealed record RenditionSize(int Width, int Height, string Url);

/// <summary>
/// A format the tenant has: a published page display <c>full-{name}</c> of one or more post kinds, with its title by
/// culture (DynamicFields').
/// </summary>
public sealed record FormatChoice(string Key, IReadOnlyDictionary<string, string> Title, IReadOnlyList<string> Kinds);

public interface IFormatSources
{
    /// <summary>
    /// The tenant's formats: Content's post kinds, then each kind's published <c>full-*</c> page displays in DynamicFields,
    /// one entry per key. Throws <see cref="SourceUnavailableException"/> when either cannot be asked.
    /// </summary>
    Task<SourceAnswer<IReadOnlyList<FormatChoice>>> FormatsAsync(CancellationToken ct);
}
