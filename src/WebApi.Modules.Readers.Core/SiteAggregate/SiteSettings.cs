using System.Text.Json;
using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.Readers.Core.SiteAggregate;

/// <summary>
/// The site's name per culture, its host names and cultures, the kind of CDN purge the cloud side runs, and how readers
/// get a post's format (<see cref="FormatValues"/>; null: <see cref="FormatValues.Default"/>).
/// </summary>
public sealed record SiteValues(IReadOnlyDictionary<string, string> Name, IReadOnlyList<string> Hosts, string DefaultCulture,
    IReadOnlyList<string> Cultures, string CdnPurgeKind, SiteBrandingValues? Branding = null,
    IReadOnlyList<SiteNavValue>? Navigation = null, FormatValues? Formats = null);

/// <summary>What apps draw the site with: an https logo address and two <c>#RRGGBB</c> colors; each may be empty.</summary>
public sealed record SiteBrandingValues(string? LogoUrl, string? PrimaryColor, string? AccentColor);

/// <summary>
/// One entry of the apps' navigation, in order: <c>section</c> (id <c>u-...</c> or <c>t-...</c>) or <c>category</c>
/// (<c>c-...</c>), as the export names them, with its names by culture.
/// </summary>
public sealed record SiteNavValue(string Kind, string Id, IReadOnlyDictionary<string, string> Names);

/// <summary>
/// How the public site chooses a post's format for a reader (Personalized Formatter F3). A format is a page display of
/// the post kind: <c>full</c> (Standard) or <c>full-{name}</c>.
/// <list type="bullet">
/// <item><see cref="Off"/>: every reader gets the post's own page;</item>
/// <item><see cref="Contextual"/> (the default): chosen from the device, the language and the post; nothing is stored
/// in the browser or sent anywhere, so no consent is asked;</item>
/// <item><see cref="Personalized"/>: after the reader agrees, also from a profile kept in their browser only;</item>
/// <item><see cref="Measure"/>: as personalized, and the consented browser also sends anonymous counts (format, device,
/// how far the reader got) to the public service.</item>
/// </list>
/// <see cref="Exploration"/> is the percent of consented readers shown another allowed format, so new formats get data.
/// </summary>
public sealed partial record FormatValues(string Consent, int Exploration, IReadOnlyList<string> Allowed)
{
    public const string Off = "off";
    public const string Contextual = "contextual";
    public const string Personalized = "personalized";
    public const string Measure = "measure";
    public const int MaxExploration = 50;
    public const int MaxAllowed = 20;
    public const int KeyLength = 64;

    public static IReadOnlyList<string> Modes { get; } = [Off, Contextual, Personalized, Measure];

    /// <summary>The starter formats of DynamicFields: Standard, Visual, Skim, Long read, Listen.</summary>
    public static IReadOnlyList<string> StarterKeys { get; } = ["full", "full-visual", "full-skim", "full-long-read", "full-listen"];

    public static FormatValues Default { get; } = new(Contextual, 10, StarterKeys);

    public static bool IsKey(string? key) => key is { Length: <= KeyLength } && Key().IsMatch(key);

    /// <summary>The values as stored; throws for a mode, share or key the site could not use.</summary>
    public static FormatValues Normalize(FormatValues? values)
    {
        if (values is null) return Default;
        var consent = (values.Consent ?? "").Trim().ToLowerInvariant();
        if (!Modes.Contains(consent)) throw new DomainException($"The reader formats mode is one of: {string.Join(", ", Modes)}.");
        if (values.Exploration is < 0 or > MaxExploration)
            throw new DomainException($"The share of readers shown another format is 0 to {MaxExploration} percent.");
        var allowed = (values.Allowed ?? []).Select(k => (k ?? "").Trim().ToLowerInvariant()).Where(k => k.Length > 0)
            .Distinct(StringComparer.Ordinal).ToList();
        if (allowed.FirstOrDefault(k => !IsKey(k)) is { } bad)
            throw new DomainException($"'{bad}' is not a format key such as full or full-skim.");
        if (allowed.Count is 0 or > MaxAllowed) throw new DomainException($"Allow 1 to {MaxAllowed} formats.");
        return new FormatValues(consent, values.Exploration, allowed);
    }

    [GeneratedRegex(@"^full(-[a-z0-9]+)*$")]
    private static partial Regex Key();
}

/// <summary>
/// The tenant's site (one per tenant, aggregate root). Saving it for the first time switches the export on: until then
/// nothing leaves the deployment. No secret is kept here: the cloud side holds the CDN keys in its own configuration.
/// </summary>
public sealed partial class SiteSettings : AggregateRoot<int>, ITenantOwned
{
    public const int MaxHosts = 10;
    public const int MaxCultures = 20;
    public const int NameLength = 200;
    public const int JsonLength = 4000;
    public const int MaxNavigation = 20;

    public static readonly IReadOnlyList<string> PurgeKinds = ["none", "cloudflare", "fastly"];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private SiteSettings() { } // EF Core

    public SiteSettings(SiteValues values, string by, DateTimeOffset now) => Set(values, by, now);

    public string TenantId { get; set; } = "";
    /// <summary><see cref="SiteValues"/> as JSON.</summary>
    public string ValuesJson { get; private set; } = "{}";
    public string UpdatedBy { get; private set; } = "";
    public DateTimeOffset UpdatedAt { get; private set; }
    public int Version { get; private set; }

    /// <summary>Settings saved before reader formats existed read as <see cref="FormatValues.Default"/>.</summary>
    public SiteValues Values => JsonSerializer.Deserialize<SiteValues>(ValuesJson, Json) is { } v
        ? v with { Formats = v.Formats ?? FormatValues.Default }
        : throw new InvalidOperationException("The site settings are not readable.");

    public void Set(SiteValues values, string by, DateTimeOffset now)
    {
        var json = JsonSerializer.Serialize(Normalize(values), Json);
        if (json.Length > JsonLength) throw new DomainException("The site settings are too long.");
        ValuesJson = json;
        UpdatedBy = by;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>The values as they are stored (trimmed, hosts in lower case); throws for what the cloud side could not use.</summary>
    public static SiteValues Normalize(SiteValues values)
    {
        var hosts = (values.Hosts ?? []).Select(h => (h ?? "").Trim().TrimEnd('.').ToLowerInvariant())
            .Where(h => h.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (hosts.Count is 0 or > MaxHosts) throw new DomainException($"A site has 1 to {MaxHosts} host names.");
        if (hosts.FirstOrDefault(h => h.Length > 253 || !HostName().IsMatch(h)) is { } bad)
            throw new DomainException($"'{bad}' is not a host name such as news.example.com (no scheme, path or port).");

        var cultures = (values.Cultures ?? []).Select(c => (c ?? "").Trim()).Where(c => c.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (cultures.Count is 0 or > MaxCultures) throw new DomainException($"A site has 1 to {MaxCultures} cultures.");
        if (cultures.FirstOrDefault(c => !CultureTag().IsMatch(c)) is { } wrong)
            throw new DomainException($"'{wrong}' is not a culture such as ar, en or en-GB.");
        var preferred = cultures.FirstOrDefault(c => string.Equals(c, values.DefaultCulture?.Trim(), StringComparison.OrdinalIgnoreCase))
                        ?? throw new DomainException("The default culture is one of the site's cultures.");

        var name = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (culture, text) in values.Name ?? new Dictionary<string, string>())
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            if (!CultureTag().IsMatch(culture)) throw new DomainException($"'{culture}' is not a culture such as ar, en or en-GB.");
            if (text.Trim().Length > NameLength) throw new DomainException($"The site's name is at most {NameLength} characters.");
            name[culture] = text.Trim();
        }
        if (name.Count == 0) throw new DomainException("The site needs a name.");

        var purge = (values.CdnPurgeKind ?? "none").Trim().ToLowerInvariant();
        if (!PurgeKinds.Contains(purge)) throw new DomainException($"The CDN purge kind is one of: {string.Join(", ", PurgeKinds)}.");
        return new SiteValues(name, hosts, preferred, cultures, purge, Branding(values.Branding), Navigation(values.Navigation),
            FormatValues.Normalize(values.Formats));
    }

    private static SiteBrandingValues? Branding(SiteBrandingValues? branding)
    {
        if (branding is null) return null;
        var logo = string.IsNullOrWhiteSpace(branding.LogoUrl) ? null : branding.LogoUrl.Trim();
        if (logo is not null && (logo.Length > 500 || !Uri.TryCreate(logo, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps))
            throw new DomainException("The logo is an https address, such as https://cdn.example.com/logo.svg.");
        var primary = Color(branding.PrimaryColor);
        var accent = Color(branding.AccentColor);
        return logo is null && primary is null && accent is null ? null : new SiteBrandingValues(logo, primary, accent);

        static string? Color(string? color)
        {
            if (string.IsNullOrWhiteSpace(color)) return null;
            color = color.Trim();
            if (!ColorText().IsMatch(color)) throw new DomainException($"'{color}' is not a color such as #0A5C36.");
            return color.ToUpperInvariant();
        }
    }

    private static IReadOnlyList<SiteNavValue>? Navigation(IReadOnlyList<SiteNavValue>? items)
    {
        if (items is null || items.Count == 0) return null;
        if (items.Count > MaxNavigation) throw new DomainException($"The navigation has at most {MaxNavigation} entries.");
        var result = new List<SiteNavValue>();
        foreach (var item in items)
        {
            var kind = (item.Kind ?? "").Trim().ToLowerInvariant();
            if (kind is not ("section" or "category")) throw new DomainException("A navigation entry is a section or a category.");
            var id = (item.Id ?? "").Trim();
            if (!NavId().IsMatch(id)) throw new DomainException($"'{id}' is not a section or category id such as u-..., t-12 or c-sports.");
            var names = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var (culture, text) in item.Names ?? new Dictionary<string, string>())
            {
                if (string.IsNullOrWhiteSpace(text)) continue;
                if (!CultureTag().IsMatch(culture)) throw new DomainException($"'{culture}' is not a culture such as ar, en or en-GB.");
                names[culture] = text.Trim().Length > NameLength ? text.Trim()[..NameLength] : text.Trim();
            }
            if (names.Count == 0) throw new DomainException($"The navigation entry '{id}' needs a name.");
            if (result.Any(r => r.Kind == kind && r.Id == id)) continue;
            result.Add(new SiteNavValue(kind, id, names));
        }
        return result;
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex ColorText();

    [GeneratedRegex(@"^[utc]-[\x21-\x2B\x2D-\x7E]{1,120}$")]
    private static partial Regex NavId();

    [GeneratedRegex(@"^(?!-)[a-z0-9-]{1,63}(?<!-)(\.(?!-)[a-z0-9-]{1,63}(?<!-))*$")]
    private static partial Regex HostName();

    [GeneratedRegex(@"^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8}){0,2}$")]
    private static partial Regex CultureTag();
}
