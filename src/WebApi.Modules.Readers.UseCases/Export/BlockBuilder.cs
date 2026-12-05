using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.Readers.UseCases.Contract;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Export;

/// <summary>
/// The post body as structured blocks for native apps (<c>views.blocks</c>, version 1), from the published document's
/// starter blocks: <c>block.body</c>, <c>block.section</c>, <c>block.heading</c>, <c>block.text</c>, <c>block.paragraph</c>
/// (formatted HTML, read into paragraphs, headings, lists and quotes), <c>block.quote</c>, <c>block.image</c>,
/// <c>block.gallery</c>, <c>block.video</c> and <c>block.audio</c>. Other fields are walked into for their children.
/// Only public files are named; a block whose file is not public is left out, except a withdrawn one (MD3), which keeps
/// its place with no address and no text of its own. Links are kept only to http(s), mailto and site paths. Nothing is
/// rendered: the app draws the blocks.
/// </summary>
internal static partial class BlockBuilder
{
    public const int Version = 1;
    private const int MaxBlocks = 2000;
    private const int MaxDepth = 12;

    /// <summary>The blocks (null when the post has none) and the minutes it takes to read them.</summary>
    public static async Task<(JsonElement? Blocks, int? ReadingMinutes)> BuildAsync(
        JsonElement document, string? legacyBody, string culture, Func<Guid, Task<string?>> publicUrl)
    {
        var blocks = new JsonArray();
        var walker = new Walker(blocks, publicUrl);
        await walker.NodeAsync(document, 0);
        if (blocks.Count == 0 && !string.IsNullOrWhiteSpace(legacyBody)) RichText(legacyBody, blocks);
        if (blocks.Count == 0) return (null, null);

        var words = Words().Count(TextOf(blocks));
        var perMinute = culture.StartsWith("ar", StringComparison.OrdinalIgnoreCase) ? 180 : 200;
        int? minutes = words == 0 ? null : Math.Max(1, (int)Math.Ceiling(words / (double)perMinute));
        var root = new JsonObject { ["v"] = Version, ["blocks"] = blocks };
        return (JsonSerializer.SerializeToElement(root), minutes);
    }

    private sealed class Walker(JsonArray blocks, Func<Guid, Task<string?>> publicUrl)
    {
        /// <param name="depth">How deep in sections: a section's heading is h2 at the body's level, h3 inside one, ...</param>
        public async Task NodeAsync(JsonElement node, int depth)
        {
            if (node.ValueKind != JsonValueKind.Object || depth > MaxDepth || blocks.Count >= MaxBlocks) return;
            var schema = DocumentParts.Text(node, "schemaId") ?? "";
            var content = node.TryGetProperty("content", out var c) ? c : default;

            switch (schema)
            {
                case "block.section":
                    if (DocumentParts.Text(content, "heading") is { } title)
                        blocks.Add(Heading(Math.Min(2 + depth, 6), title, DocumentParts.Text(content, "anchor")));
                    break;
                case "block.heading":
                    if (DocumentParts.Text(content, "text") is { } heading) blocks.Add(Heading(Level(node) ?? 2, heading, null));
                    return;
                case "block.text":
                    if (DocumentParts.Text(content, "text") is { } line)
                        blocks.Add(new JsonObject { ["type"] = "paragraph", ["spans"] = new JsonArray(Span(line, false, false, null)) });
                    return;
                case "block.paragraph":
                    if (DocumentParts.Text(content, "text") is { } html) RichText(html, blocks);
                    return;
                case "block.quote":
                    if (DocumentParts.Text(content, "text") is { } words)
                        blocks.Add(new JsonObject
                        {
                            ["type"] = "quote", ["text"] = words,
                            ["cite"] = DocumentParts.Text(content, "saidBy") ?? DocumentParts.Text(content, "source")
                        });
                    return;
                case "block.image":
                    if (await ImageAsync(content) is { } image) blocks.Add(image);
                    return;
                case "block.gallery":
                    await GalleryAsync(node, content);
                    return;
                case "block.video":
                    if (await VideoAsync(content) is { } video) blocks.Add(video);
                    return;
                case "block.audio":
                    if (Gone(content, "audio") is { } goneAudio)
                        blocks.Add(Placeholder("audio", goneAudio));
                    else if (await FileAsync(content, "audio") is { } audio)
                        blocks.Add(new JsonObject
                        {
                            ["type"] = "audio", ["url"] = audio.Url, ["title"] = DocumentParts.Text(content, "title")
                        });
                    return;
            }

            // The post itself, the body, a section and any other field: their children, in order.
            if (!node.TryGetProperty("children", out var children) || children.ValueKind != JsonValueKind.Array) return;
            foreach (var child in children.EnumerateArray())
                await NodeAsync(child, schema == "block.section" ? depth + 1 : depth);
        }

        private static DocumentParts.WithdrawnFile? Gone(JsonElement content, string key) =>
            DocumentParts.Items(content, key).Select(DocumentParts.Withdrawn).FirstOrDefault(w => w is not null);

        /// <summary>A block whose file was withdrawn: its place and size, and why.</summary>
        private static JsonObject Placeholder(string type, DocumentParts.WithdrawnFile gone) => new()
        {
            ["type"] = type,
            ["mediaId"] = ReaderIds.File(gone.File.ToString()),
            ["url"] = null,
            ["width"] = gone.Width,
            ["height"] = gone.Height,
            ["withdrawn"] = JsonSerializer.SerializeToNode(new WithdrawnMedia(gone.Reason, gone.At), JsonSerializerOptions.Web)
        };

        private async Task<JsonObject?> ImageAsync(JsonElement content)
        {
            if (Gone(content, "image") is { } gone) return Placeholder("image", gone);
            if (await FileAsync(content, "image") is not { } file) return null;
            return new JsonObject
            {
                ["type"] = "image",
                ["mediaId"] = ReaderIds.File(file.Id.ToString()),
                ["url"] = file.Url,
                ["alt"] = DocumentParts.Text(content, "alt"),
                ["caption"] = DocumentParts.Text(content, "caption"),
                ["credit"] = DocumentParts.Text(content, "credit")
            };
        }

        private async Task GalleryAsync(JsonElement node, JsonElement content)
        {
            var ids = new JsonArray();
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
                foreach (var child in children.EnumerateArray())
                    if (child.ValueKind == JsonValueKind.Object && child.TryGetProperty("content", out var c)
                        && (Gone(c, "image")?.File ?? (await FileAsync(c, "image"))?.Id) is { } file)
                        ids.Add(ReaderIds.File(file.ToString()));
            if (ids.Count == 0) return;
            blocks.Add(new JsonObject
            {
                ["type"] = "gallery", ["mediaIds"] = ids,
                ["caption"] = DocumentParts.Text(content, "title") ?? DocumentParts.Text(content, "description")
            });
        }

        private async Task<JsonObject?> VideoAsync(JsonElement content)
        {
            if (DocumentParts.Text(content, "embedUrl") is { } embed && SafeLink(embed) is { } url && url.StartsWith("https://", StringComparison.Ordinal))
                return new JsonObject { ["type"] = "embed", ["provider"] = Provider(url), ["url"] = url, ["title"] = DocumentParts.Text(content, "title") };
            if (Gone(content, "video") is { } gone) return Placeholder("video", gone);
            if (await FileAsync(content, "video") is not { } file) return null;
            var poster = await FileAsync(content, "thumbnail");
            return new JsonObject
            {
                ["type"] = "video", ["url"] = file.Url, ["title"] = DocumentParts.Text(content, "title"),
                ["posterMediaId"] = poster is null ? null : ReaderIds.File(poster.Value.Id.ToString())
            };
        }

        private async Task<(Guid Id, string Url)?> FileAsync(JsonElement content, string key)
        {
            foreach (var text in DocumentParts.Texts(content, key))
                if (Guid.TryParse(text, out var id) && await publicUrl(id) is { } url)
                    return (id, url);
            return null;
        }
    }

    private static JsonObject Heading(int level, string text, string? anchor) =>
        new() { ["type"] = "heading", ["level"] = Math.Clamp(level, 2, 6), ["text"] = text, ["anchor"] = anchor };

    /// <summary>The heading level a block's style names (<c>h3</c>, <c>3</c>), if any.</summary>
    private static int? Level(JsonElement node)
    {
        if (!node.TryGetProperty("style", out var style)) return null;
        var text = DocumentParts.Texts(style, "level").FirstOrDefault();
        var digits = text is null ? "" : new string(text.Where(char.IsAsciiDigit).ToArray());
        return int.TryParse(digits, out var level) ? level : null;
    }

    private static string Provider(string url)
    {
        var host = new Uri(url).Host.ToLowerInvariant();
        return host.Contains("youtube") || host == "youtu.be" ? "youtube"
            : host.Contains("vimeo") ? "vimeo"
            : host.Contains("x.com") || host.Contains("twitter") ? "x"
            : host.Contains("facebook") ? "facebook"
            : host.Contains("instagram") ? "instagram"
            : "web";
    }

    // ---- formatted text ----

    private sealed class Inline
    {
        public int Bold;
        public int Italic;
        public readonly Stack<string?> Links = new();
        public string? Href => Links.Count == 0 ? null : Links.Peek();
    }

    /// <summary>
    /// Reads the editor's formatted HTML (already limited to text structure and links) into blocks. Block tags start a new
    /// block; <c>b/strong</c>, <c>i/em</c> and <c>a</c> mark spans; everything else is unwrapped; script-like elements are
    /// dropped with their text.
    /// </summary>
    internal static void RichText(string html, JsonArray blocks)
    {
        var inline = new Inline();
        JsonObject? block = null;      // the open paragraph, heading or quote
        JsonObject? list = null;       // the open list
        JsonArray? item = null;        // the open list item's spans
        var skip = 0;

        void Close()
        {
            if (block is not null && !Empty(block)) blocks.Add(block);
            block = null;
        }

        void CloseList()
        {
            if (item is not null && item.Count > 0) ((JsonArray)list!["items"]!).Add(item);
            item = null;
            if (list is not null && ((JsonArray)list["items"]!).Count > 0) blocks.Add(list);
            list = null;
        }

        JsonArray Spans()
        {
            if (item is not null) return item;
            block ??= new JsonObject { ["type"] = "paragraph", ["spans"] = new JsonArray() };
            return (JsonArray)block["spans"]!;
        }

        foreach (Match token in Token().Matches(html))
        {
            if (token.Groups["text"].Success)
            {
                if (skip > 0) continue;
                var text = Whitespace().Replace(WebUtility.HtmlDecode(token.Groups["text"].Value), " ");
                if (text.Length == 0 || (text == " " && block is null && item is null)) continue;
                Append(Spans(), text, inline);
                continue;
            }

            var closing = token.Groups["close"].Value == "/";
            var tag = token.Groups["tag"].Value.ToLowerInvariant();
            var attributes = token.Groups["attrs"].Value;
            if (Dropped.Contains(tag))
            {
                skip = Math.Max(0, skip + (closing ? -1 : attributes.TrimEnd().EndsWith('/') ? 0 : 1));
                continue;
            }
            if (skip > 0) continue;

            switch (tag)
            {
                case "p" or "div" or "pre":
                    if (item is null) Close();
                    break;
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    CloseList();
                    Close();
                    if (!closing)
                        block = new JsonObject { ["type"] = "heading", ["level"] = Math.Max(2, tag[1] - '0'), ["spans"] = new JsonArray() };
                    break;
                case "blockquote":
                    CloseList();
                    Close();
                    if (!closing) block = new JsonObject { ["type"] = "quote", ["spans"] = new JsonArray() };
                    break;
                case "ul" or "ol":
                    Close();
                    if (closing) CloseList();
                    else if (list is null) list = new JsonObject { ["type"] = "list", ["ordered"] = tag == "ol", ["items"] = new JsonArray() };
                    break;
                case "li":
                    Close();
                    list ??= new JsonObject { ["type"] = "list", ["ordered"] = false, ["items"] = new JsonArray() };
                    if (item is not null && item.Count > 0) ((JsonArray)list["items"]!).Add(item);
                    item = closing ? null : new JsonArray();
                    break;
                case "br":
                    Append(Spans(), "\n", inline);
                    break;
                case "hr":
                    CloseList();
                    Close();
                    blocks.Add(new JsonObject { ["type"] = "divider" });
                    break;
                case "b" or "strong":
                    inline.Bold = Math.Max(0, inline.Bold + (closing ? -1 : 1));
                    break;
                case "i" or "em":
                    inline.Italic = Math.Max(0, inline.Italic + (closing ? -1 : 1));
                    break;
                case "a":
                    if (closing) { if (inline.Links.Count > 0) inline.Links.Pop(); }
                    else inline.Links.Push(SafeLink(Href().Match(attributes) is { Success: true } m ? WebUtility.HtmlDecode(m.Groups["href"].Value) : null));
                    break;
            }
        }
        CloseList();
        Close();

        // A heading or quote is plain text in the shape; a paragraph keeps its spans.
        foreach (var node in blocks.OfType<JsonObject>().Where(b => (string?)b["type"] is "heading" or "quote" && b["spans"] is not null))
        {
            node["text"] = Trim(string.Concat(((JsonArray)node["spans"]!).Select(s => (string?)s!["text"])));
            node.Remove("spans");
        }
        foreach (var node in blocks.OfType<JsonObject>().Where(b => (string?)b["type"] == "paragraph" && b["spans"] is JsonArray))
            TrimSpans((JsonArray)node["spans"]!);
        foreach (var node in blocks.OfType<JsonObject>().Where(b => (string?)b["type"] == "list"))
            foreach (var spans in ((JsonArray)node["items"]!).OfType<JsonArray>()) TrimSpans(spans);
    }

    private static readonly HashSet<string> Dropped = new(StringComparer.Ordinal)
    {
        "script", "style", "template", "noscript", "iframe", "object", "embed", "svg", "math", "form", "select", "textarea",
        "button", "head", "title"
    };

    private static void Append(JsonArray spans, string text, Inline inline)
    {
        var bold = inline.Bold > 0;
        var italic = inline.Italic > 0;
        var href = inline.Href;
        if (spans.Count > 0 && spans[^1] is JsonObject last
            && (bool?)last["bold"] == (bold ? true : null) && (bool?)last["italic"] == (italic ? true : null)
            && (string?)last["href"] == href)
        {
            var joined = (string?)last["text"] + text;
            last["text"] = joined.Replace("  ", " ");
            return;
        }
        spans.Add(Span(text, bold, italic, href));
    }

    private static JsonObject Span(string text, bool bold, bool italic, string? href)
    {
        var span = new JsonObject { ["text"] = text };
        if (bold) span["bold"] = true;
        if (italic) span["italic"] = true;
        if (href is not null) span["href"] = href;
        return span;
    }

    private static void TrimSpans(JsonArray spans)
    {
        if (spans.Count == 0) return;
        if (spans[0] is JsonObject first) first["text"] = ((string?)first["text"] ?? "").TrimStart(' ');
        if (spans[^1] is JsonObject last) last["text"] = ((string?)last["text"] ?? "").TrimEnd(' ', '\n');
        for (var i = spans.Count - 1; i >= 0; i--)
            if (spans[i] is JsonObject s && string.IsNullOrEmpty((string?)s["text"])) spans.RemoveAt(i);
    }

    private static string Trim(string text) => Whitespace().Replace(text, " ").Trim();

    private static bool Empty(JsonObject block) =>
        block["spans"] is JsonArray spans && string.IsNullOrWhiteSpace(string.Concat(spans.Select(s => (string?)s!["text"])));

    /// <summary>An http(s) or mailto address, or a path of the site; anything else is no link.</summary>
    internal static string? SafeLink(string? href)
    {
        if (string.IsNullOrWhiteSpace(href)) return null;
        href = href.Trim();
        if (href.Length > 2048 || href.Any(char.IsControl)) return null;
        if (href.StartsWith('/') && !href.StartsWith("//", StringComparison.Ordinal) && !href.Contains('\\')) return href;
        return Uri.TryCreate(href, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" or "mailto" ? uri.AbsoluteUri : null;
    }

    private static string TextOf(JsonArray blocks)
    {
        var text = new StringBuilder();
        foreach (var block in blocks.OfType<JsonObject>())
        {
            text.Append(' ').Append((string?)block["text"]);
            if (block["spans"] is JsonArray spans) foreach (var s in spans) text.Append(' ').Append((string?)s!["text"]);
            if (block["items"] is JsonArray items)
                foreach (var spansOfItem in items.OfType<JsonArray>())
                    foreach (var s in spansOfItem) text.Append(' ').Append((string?)s!["text"]);
        }
        return text.ToString();
    }

    [GeneratedRegex(@"<(?<close>/?)(?<tag>[a-zA-Z][a-zA-Z0-9]*)(?<attrs>[^>]*)>|<!--.*?-->|(?<text>[^<]+)", RegexOptions.Singleline, 2000)]
    private static partial Regex Token();

    [GeneratedRegex("""href\s*=\s*(?:"(?<href>[^"]*)"|'(?<href>[^']*)'|(?<href>[^\s>]+))""", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex Href();

    [GeneratedRegex(@"[ \t\r\n\f]+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"\w+")]
    private static partial Regex Words();
}
