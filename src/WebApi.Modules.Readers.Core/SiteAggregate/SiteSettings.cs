using System.Text.Json;
using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.Readers.Core.SiteAggregate;

/// <summary>The site's name per culture, its host names and cultures, and the kind of CDN purge the cloud side runs.</summary>
public sealed record SiteValues(IReadOnlyDictionary<string, string> Name, IReadOnlyList<string> Hosts, string DefaultCulture,
    IReadOnlyList<string> Cultures, string CdnPurgeKind, SiteBrandingValues? Branding = null,
    IReadOnlyList<SiteNavValue>? Navigation = null);

/// <summary>What apps draw the site with: an https logo address and two <c>#RRGGBB</c> colors; each may be empty.</summary>
public sealed record SiteBrandingValues(string? LogoUrl, string? PrimaryColor, string? AccentColor);

/// <summary>
/// One entry of the apps' navigation, in order: <c>section</c> (id <c>u-...</c> or <c>t-...</c>) or <c>category</c>
/// (<c>c-...</c>), as the export names them, with its names by culture.
/// </summary>
public sealed record SiteNavValue(string Kind, string Id, IReadOnlyDictionary<string, string> Names);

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

    public SiteValues Values => JsonSerializer.Deserialize<SiteValues>(ValuesJson, Json)!;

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
        return new SiteValues(name, hosts, preferred, cultures, purge, Branding(values.Branding), Navigation(values.Navigation));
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
