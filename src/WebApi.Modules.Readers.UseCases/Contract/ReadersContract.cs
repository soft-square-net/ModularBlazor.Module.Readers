using System.Text.Json;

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

    public static IReadOnlyList<string> All { get; } =
        [DocumentUpserted, DocumentRemoved, TaxonomyChanged, SiteSettingsChanged, Breaking];

    public const string SiteSubject = "site";

    public static string PostSubject(string publicId) => $"post:{publicId}";

    public static string BreakingSubject(string id) => $"breaking:{id}";
}

public sealed record NamedRef(string Id, string Name);

public sealed record CategoryRef(string Id, string Name, bool Primary);

public sealed record KeywordRef(int ConceptId, string Label);

public sealed record MediaRef(string Id, string Url, string Alt, int? Width, int? Height, string Role);

public sealed record DocumentViews(string? Html, string? Amp);

public sealed record DocumentSeo(string Description, string Canonical, JsonElement? JsonLd);

/// <summary>
/// <c>readers.document-upserted.v1</c>: one culture of a published post, complete. <see cref="Version"/> strictly increases
/// per post (about Unix milliseconds); the receiver applies only a version newer than the one it has.
/// </summary>
public sealed record DocumentUpserted(
    string PublicId, int PostId, string Culture, long Version, string Kind, string Permalink, string Slug, string Prefix,
    string Title, string Summary, DateTimeOffset PublishedAt, DateTimeOffset UpdatedAt, IReadOnlyList<string> Languages,
    NamedRef? Section, IReadOnlyList<CategoryRef> Categories, IReadOnlyList<KeywordRef> Keywords, IReadOnlyList<NamedRef> Authors,
    IReadOnlyList<MediaRef> Media, JsonElement Document, DocumentViews? Views, DocumentSeo Seo, IReadOnlyList<string> RedirectsFrom);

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

public sealed record CdnSettings(string PurgeKind);

/// <summary><c>readers.site-settings-changed.v1</c>. Secrets never travel.</summary>
public sealed record SiteSettingsChanged(IReadOnlyList<string> Hosts, string DefaultCulture, IReadOnlyList<string> Cultures,
    IReadOnlyDictionary<string, string> Name, CdnSettings Cdn, FormatSettings Formats);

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
