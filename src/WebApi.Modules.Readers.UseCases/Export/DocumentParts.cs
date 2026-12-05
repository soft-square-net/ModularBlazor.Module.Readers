using System.Text.Json;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Export;

/// <summary>Reads Content's post document (<c>{ schemaId, schemaVersion, content, style, children: [...] }</c>).</summary>
internal static class DocumentParts
{
    private const int MaxNodes = 500;

    public sealed record Node(string SchemaId, int SchemaVersion, JsonElement Content);

    /// <summary>
    /// A file Content replaced in a live post (MD3):
    /// <c>{ withdrawn: { reason, at }, mediaId, itemId, width?, height? }</c> where the file's id was.
    /// </summary>
    public sealed record WithdrawnFile(Guid File, string Reason, DateTimeOffset At, int? Width, int? Height);

    /// <summary>A value's items, whether it holds one or a list.</summary>
    public static IReadOnlyList<JsonElement> Items(JsonElement content, string key) =>
        content.ValueKind != JsonValueKind.Object || !content.TryGetProperty(key, out var value) ? []
        : value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray()] : [value];

    /// <summary>The file id an item names (a string), or null.</summary>
    public static Guid? FileId(JsonElement item) =>
        item.ValueKind == JsonValueKind.String && Guid.TryParse(item.GetString()?.Trim(), out var id) ? id : null;

    /// <summary>The withdrawn file an item stands for, or null when it is not a placeholder.</summary>
    public static WithdrawnFile? Withdrawn(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object
            || !item.TryGetProperty("withdrawn", out var withdrawn) || withdrawn.ValueKind != JsonValueKind.Object
            || !item.TryGetProperty("itemId", out var itemId) || FileId(itemId) is not { } file)
            return null;
        var reason = Text(withdrawn, "reason") is "legal" or "rights" ? Text(withdrawn, "reason")! : "editorial";
        var at = withdrawn.TryGetProperty("at", out var when) && when.ValueKind == JsonValueKind.String
            && when.TryGetDateTimeOffset(out var parsed) ? parsed : DateTimeOffset.UnixEpoch;
        return new WithdrawnFile(file, reason, at, Size(item, "width"), Size(item, "height"));
    }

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
