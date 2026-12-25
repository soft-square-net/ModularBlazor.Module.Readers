using System.Text.Json;
using System.Text.Json.Serialization;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Contract;

// The wire contract with the cloud Readers service (R1). This is the module's own copy: no type is shared with it.
// JSON with web defaults (camelCase). A change here needs the same change on the other side.

/// <summary>The <c>readers.*</c> events: the envelope's source is <c>readers</c>; the broker sends them one way.</summary>
public static class ReadersEventTypes
{
    public const string DocumentUpserted = "readers.document-upserted.v1";
    public const string DocumentRemoved = "readers.document-removed.v1";
    public const string TaxonomyChanged = "readers.taxonomy-changed.v1";
    public const string SiteSettingsChanged = "readers.site-settings-changed.v1";
    public const string Breaking = "readers.breaking.v1";
    /// <summary>Keywords concepts' labels and related ids, for the public search (synonyms, concept expansion).</summary>
    public const string ConceptsChanged = "readers.concepts-changed.v1";
    /// <summary>An author's public record: photo, biography and links, beside the names documents carry.</summary>
    public const string AuthorChanged = "readers.author-changed.v1";

    public static IReadOnlyList<string> All { get; } =
        [DocumentUpserted, DocumentRemoved, TaxonomyChanged, SiteSettingsChanged, Breaking, ConceptsChanged, AuthorChanged];

    public const string SiteSubject = "site";

    public static string PostSubject(string publicId) => $"post:{publicId}";

    public static string BreakingSubject(string id) => $"breaking:{id}";

    public static string AuthorSubject(string key) => $"author:{key}";
}

public sealed record NamedRef(string Id, string Name);

public sealed record CategoryRef(string Id, string Name, bool Primary);

public sealed record KeywordRef(int ConceptId, string Label);

/// <param name="Url">The file's public address; null when it was withdrawn.</param>
/// <param name="Sizes">Storage renditions of a public image (webp, the whole picture), smallest first; null for other files.</param>
/// <param name="Withdrawn">
/// Set when the file was withdrawn (MD3): no address, no text; the width and height (when known) keep the layout. Readers
/// drop their cached copies of this id and draw a placeholder.
/// </param>
public sealed record MediaRef(string Id, string? Url, string Alt, int? Width, int? Height, string Role,
    IReadOnlyList<ImageSize>? Sizes = null,
    // Left out when null, so documents without a withdrawn file hash as before and keep their updatedAt.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WithdrawnMedia? Withdrawn = null);

/// <param name="Reason"><c>legal</c>, <c>rights</c> or <c>editorial</c>.</param>
public sealed record WithdrawnMedia(string Reason, DateTimeOffset At);

public sealed record ImageSize(int Width, int Height, string Url);

/// <summary>The rendered views, and the body as structured blocks for apps (<c>{v:1, blocks:[...]}</c>, see <c>BlockBuilder</c>).</summary>
public sealed record DocumentViews(string? Html, string? Amp, JsonElement? Blocks = null);

public sealed record DocumentSeo(string Description, string Canonical, JsonElement? JsonLd);

/// <summary>
/// <c>readers.document-upserted.v1</c>: one culture of a published post, complete. <see cref="Version"/> strictly increases
/// per post (about Unix milliseconds); the receiver applies only a version newer than the one it has.
/// </summary>
public sealed record DocumentUpserted(
    string PublicId, int PostId, string Culture, long Version, string Kind, string Permalink, string Slug, string Prefix,
    string Title, string Summary, DateTimeOffset PublishedAt, DateTimeOffset UpdatedAt, IReadOnlyList<string> Languages,
    NamedRef? Section, IReadOnlyList<CategoryRef> Categories, IReadOnlyList<KeywordRef> Keywords, IReadOnlyList<NamedRef> Authors,
    IReadOnlyList<MediaRef> Media, JsonElement Document, DocumentViews? Views, DocumentSeo Seo, IReadOnlyList<string> RedirectsFrom,
    bool Archived = false, DateTimeOffset? ArchivedAt = null, int? ReadingMinutes = null);

/// <summary><c>readers.document-removed.v1</c>. <see cref="Culture"/> null: every culture.</summary>
public sealed record DocumentRemoved(string PublicId, string? Culture, long Version, string Reason, bool Gone = true)
{
    public const string Unpublished = "unpublished";
    public const string Takedown = "takedown";
    public const string Deleted = "deleted";
}

/// <summary><c>readers.taxonomy-changed.v1</c>: rename in place. <see cref="Kind"/>: section, category, keyword or author.</summary>
public sealed record TaxonomyChanged(string Kind, string Id, IReadOnlyDictionary<string, string> Names)
{
    public const string Section = "section";
}

/// <summary>
/// <c>readers.author-changed.v1</c>: an author's whole public record, or its withdrawal. The newest event of a
/// <see cref="Key"/> (a hash of the record's address) wins. <see cref="Ids"/>: the ids documents name the author by, one for
/// each of their names (<see cref="ReaderIds.Author"/>).
/// </summary>
public sealed record AuthorChanged(string Key, IReadOnlyList<string> Ids, IReadOnlyDictionary<string, string> Names,
    IReadOnlyDictionary<string, string>? Bios = null, string? PhotoUrl = null, IReadOnlyList<AuthorLinkRef>? Links = null,
    string? Slug = null, bool Removed = false);

public sealed record AuthorLinkRef(string Label, string Url);

public sealed record CdnSettings(string PurgeKind);

/// <summary><c>readers.site-settings-changed.v1</c>. Secrets never travel.</summary>
public sealed record SiteSettingsChanged(IReadOnlyList<string> Hosts, string DefaultCulture, IReadOnlyList<string> Cultures,
    IReadOnlyDictionary<string, string> Name, CdnSettings Cdn, SiteBranding? Branding = null,
    IReadOnlyList<SiteNavItem>? Navigation = null, FormatSettings? Formats = null);

/// <summary>What apps draw the site with: an https logo and <c>#RRGGBB</c> colors.</summary>
public sealed record SiteBranding(string? LogoUrl, string? PrimaryColor, string? AccentColor);

/// <summary>One entry of the site's navigation: <c>section</c> or <c>category</c>, its contract id and names by culture.</summary>
public sealed record SiteNavItem(string Kind, string Id, IReadOnlyDictionary<string, string> Names);

/// <summary><c>readers.concepts-changed.v1</c>: the current labels of some concepts (at most 500).</summary>
public sealed record ConceptsChanged(IReadOnlyList<ReaderConcept> Concepts)
{
    public const int MaxConcepts = 500;
}

/// <summary>A concept as search needs it. A retired one is dropped from expansion; posts keep their tags.</summary>
public sealed record ReaderConcept(int Id, IReadOnlyDictionary<string, ConceptLabels> Labels, IReadOnlyList<int> Related, bool Retired);

public sealed record ConceptLabels(IReadOnlyList<string> Preferred, IReadOnlyList<string> Alternate, IReadOnlyList<string> Hidden);

/// <summary>
/// <c>formats</c> of <c>readers.site-settings-changed.v1</c> (formatter F3): the mode (<c>off</c>, <c>contextual</c>,
/// <c>personalized</c>, <c>measure</c>), the exploration percent and the allowed format keys. Module.Site reads the same
/// event on-prem.
/// </summary>
public sealed record FormatSettings(string Consent, int Exploration, IReadOnlyList<string> Allowed);

/// <summary><c>readers.breaking.v1</c>. <see cref="SentBy"/> is a display name.</summary>
public sealed record BreakingNews(string Id, string PublicId, string Culture, string Title, string Url, DateTimeOffset SentAt,
    string SentBy);

/// <summary>The ids the contract's references use.</summary>
public static class ReaderIds
{
    public static string Unit(Guid id) => $"u-{id:N}";

    public static string Term(string id) => $"t-{id}";

    public static string Category(string id) => $"c-{id}";

    public static string File(string id) => $"f-{id}";

    /// <summary>An author is known by the name the post shows: the id is a hash of it, never a user id.</summary>
    public static string Author(string name) => "a-" + Convert.ToHexStringLower(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name.Trim().ToUpperInvariant())))[..16];
}
