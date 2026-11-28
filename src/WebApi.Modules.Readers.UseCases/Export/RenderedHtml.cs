using System.Text.Json;
using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Export;

/// <summary>What the export does with ContentDesigner's rendered pages.</summary>
public static partial class RenderedHtml
{
    /// <summary>
    /// A signed-in file address (<c>/api/storage/items/{id}/content</c>, with or without a host and a query), which a reader
    /// cannot open: each one is replaced by what <paramref name="publicUrl"/> answers for its file, or by nothing.
    /// </summary>
    public static async Task<string> RewriteFilesAsync(string html, Func<Guid, Task<string?>> publicUrl)
    {
        var matches = FileAddress().Matches(html);
        if (matches.Count == 0) return html;
        var urls = new Dictionary<Guid, string?>();
        foreach (var id in matches.Select(m => Guid.Parse(m.Groups["id"].Value)).Distinct())
            urls[id] = await publicUrl(id);
        return FileAddress().Replace(html, m => urls.GetValueOrDefault(Guid.Parse(m.Groups["id"].Value)) ?? "");
    }

    /// <summary>The page's first JSON-LD block; null when it has none, or one that is not JSON.</summary>
    public static JsonElement? JsonLd(string html)
    {
        var match = JsonLdScript().Match(html);
        if (!match.Success) return null;
        try
        {
            using var json = JsonDocument.Parse(match.Groups["json"].Value);
            return json.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [GeneratedRegex("""(?:(?:https?:)?//[^/"'\s()<>]+)?/api/storage/items/(?<id>[0-9a-fA-F]{8}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{12})/content(?:\?[^"'\s()<>]*)?""",
        RegexOptions.None, 2000)]
    private static partial Regex FileAddress();

    [GeneratedRegex("""<script[^>]*type\s*=\s*["']application/ld\+json["'][^>]*>(?<json>.*?)</script>""",
        RegexOptions.Singleline | RegexOptions.IgnoreCase, 2000)]
    private static partial Regex JsonLdScript();
}
