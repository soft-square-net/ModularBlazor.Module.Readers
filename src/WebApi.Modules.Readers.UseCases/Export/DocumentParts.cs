using System.Text.Json;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Export;

/// <summary>Reads Content's post document (<c>{ schemaId, schemaVersion, content, style, children: [...] }</c>).</summary>
internal static class DocumentParts
{
    private const int MaxNodes = 500;

    public sealed record Node(string SchemaId, int SchemaVersion, JsonElement Content);

    /// <summary>The root first, then every nested content in reading order.</summary>
    public static IReadOnlyList<Node> Nodes(JsonElement document)
    {
        var nodes = new List<Node>();
        Walk(document, nodes);
        return nodes;
    }

    private static void Walk(JsonElement node, List<Node> nodes)
    {
        if (node.ValueKind != JsonValueKind.Object || nodes.Count >= MaxNodes) return;
        var version = node.TryGetProperty("schemaVersion", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;
        var content = node.TryGetProperty("content", out var c) ? c : default;
        nodes.Add(new Node(Text(node, "schemaId") ?? "", version, content));
        if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            foreach (var child in children.EnumerateArray()) Walk(child, nodes);
    }

    /// <summary>A string value, or null.</summary>
    public static string? Text(JsonElement content, string key) =>
        content.ValueKind == JsonValueKind.Object && content.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? string.IsNullOrWhiteSpace(value.GetString()) ? null : value.GetString()!.Trim()
            : null;

    /// <summary>A value's strings, whether it holds one or a list; numbers as they are written.</summary>
    public static IEnumerable<string> Texts(JsonElement content, string key)
    {
        if (content.ValueKind != JsonValueKind.Object || !content.TryGetProperty(key, out var value)) yield break;
        var items = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().ToList() : [value];
        foreach (var item in items)
        {
            var text = item.ValueKind switch
            {
                JsonValueKind.String => item.GetString(),
                JsonValueKind.Number => item.GetRawText(),
                _ => null
            };
            if (!string.IsNullOrWhiteSpace(text)) yield return text.Trim();
        }
    }

    /// <summary>A whole number above zero, written as a number or as text.</summary>
    public static int? Size(JsonElement content, string key) =>
        Texts(content, key).Select(t => int.TryParse(t, out var n) && n > 0 ? n : (int?)null).FirstOrDefault();
}
