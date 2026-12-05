using System.Text.Json;
using soft.square.net.WebApi.Modules.Readers.UseCases.Contract;
using soft.square.net.WebApi.Modules.Readers.UseCases.Export;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.IntegrationTests;

/// <summary>What the export adds for native apps (M0): body blocks, image sizes, reading time, archive state, concepts.</summary>
public sealed class AppExportTests : IDisposable
{
    private readonly Lab _lab = new();

    public void Dispose() => _lab.Dispose();

    private JsonElement Upsert => _lab.Events.OfType(ReadersEventTypes.DocumentUpserted).Single();

    private static object Node(string schemaId, object content, object[]? children = null, object? style = null) =>
        new { schemaId, schemaVersion = 1, content, style = style ?? new { }, children = children ?? [] };

    /// <summary>Publishes post 1 with a body made of the given blocks.</summary>
    private void PublishWithBody(object[] blocks, DateTimeOffset? archivedAt = null, string content = """{ "headline": "H", "description": "D", "tags": [40, 41] }""")
    {
        var post = _lab.Content.Publish(1, content: content);
        var document = JsonSerializer.SerializeToElement(new
        {
            schemaId = "news", schemaVersion = 1, content = JsonDocument.Parse(content).RootElement, style = new { },
            children = new[] { Node("block.body", new { }, blocks) }
        });
        _lab.Content.Published[1] = new FakeContent.Public(post with { Document = document, ArchivedAt = archivedAt }, []);
    }

    private async Task ExportAsync()
    {
        await _lab.StateChangedAsync(1, "Published");
        (await _lab.ExportAsync(1)).ShouldBe(ExportOutcome.Published);
    }

    [Fact]
    public async Task The_body_goes_out_as_blocks_with_only_public_files_and_safe_links()
    {
        await _lab.SetUpSiteAsync("en");
        var open = Guid.NewGuid();
        var other = Guid.NewGuid();
        var hidden = Guid.NewGuid();
        _lab.Media.Public.UnionWith([open, other]);
        PublishWithBody(
        [
            Node("block.paragraph", new
            {
                text = "<p>The <strong>team</strong> won, <a href=\"https://example.com/x?a=1&amp;b=2\">read more</a>"
                       + " and <a href=\"javascript:alert(1)\">this</a>.<script>steal()</script></p>"
                       + "<ul><li>One</li><li><em>Two</em></li></ul><h3>Next part</h3><blockquote>Said it</blockquote>"
            }),
            Node("block.section", new { heading = "Background", anchor = "bg" },
            [
                Node("block.heading", new { text = "Deeper" }, style: new { level = "h4" }),
                Node("block.text", new { text = "A plain line." }),
                Node("block.image", new { image = open.ToString(), alt = "A goal", caption = "The goal", credit = "Agency" }),
                Node("block.image", new { image = hidden.ToString(), alt = "Private" }),
                Node("block.section", new { heading = "Inner" }, [Node("block.quote", new { text = "Words", saidBy = "Coach" })])
            ]),
            Node("block.gallery", new { title = "Photos" },
                [Node("block.image", new { image = open.ToString() }), Node("block.image", new { image = hidden.ToString() }),
                 Node("block.image", new { image = other.ToString() })]),
            Node("block.video", new { title = "Clip", embedUrl = "https://www.youtube.com/embed/abc" }),
            Node("block.video", new { title = "Private clip", video = hidden.ToString() })
        ]);

        await ExportAsync();

        var root = Upsert.GetProperty("views").GetProperty("blocks");
        root.GetProperty("v").GetInt32().ShouldBe(1);
        var blocks = root.GetProperty("blocks").EnumerateArray().ToList();
        blocks.Select(b => b.GetProperty("type").GetString()).ShouldBe(
            ["paragraph", "list", "heading", "quote", "heading", "heading", "paragraph", "image", "heading", "quote", "gallery", "embed"]);

        var spans = blocks[0].GetProperty("spans").EnumerateArray().ToList();
        string.Concat(spans.Select(s => s.GetProperty("text").GetString())).ShouldBe("The team won, read more and this.");
        spans.Single(s => s.TryGetProperty("bold", out _)).GetProperty("text").GetString().ShouldBe("team");
        spans.Single(s => s.TryGetProperty("href", out _)).GetProperty("href").GetString().ShouldBe("https://example.com/x?a=1&b=2");
        Upsert.GetProperty("views").GetRawText().ShouldNotContain("javascript");
        Upsert.GetProperty("views").GetProperty("blocks").GetRawText().ShouldNotContain("steal");

        blocks[1].GetProperty("ordered").GetBoolean().ShouldBeFalse();
        blocks[1].GetProperty("items")[1][0].GetProperty("italic").GetBoolean().ShouldBeTrue();
        blocks[2].GetProperty("level").GetInt32().ShouldBe(3);
        blocks[3].GetProperty("text").GetString().ShouldBe("Said it");
        blocks[4].GetProperty("text").GetString().ShouldBe("Background");
        blocks[4].GetProperty("level").GetInt32().ShouldBe(2);
        blocks[4].GetProperty("anchor").GetString().ShouldBe("bg");
        blocks[5].GetProperty("level").GetInt32().ShouldBe(4);
        blocks[7].GetProperty("mediaId").GetString().ShouldBe($"f-{open}");
        blocks[7].GetProperty("credit").GetString().ShouldBe("Agency");
        blocks[8].GetProperty("level").GetInt32().ShouldBe(3);
        blocks[9].GetProperty("cite").GetString().ShouldBe("Coach");
        blocks[10].GetProperty("mediaIds").EnumerateArray().Select(m => m.GetString()).ShouldBe([$"f-{open}", $"f-{other}"]);
        blocks[11].GetProperty("provider").GetString().ShouldBe("youtube");
        // Only "document" (Content's own public JSON, unchanged) may name a private file.
        foreach (var property in Upsert.EnumerateObject().Where(p => p.Name != "document"))
            property.Value.GetRawText().ShouldNotContain(hidden.ToString());

        Upsert.GetProperty("readingMinutes").GetInt32().ShouldBe(1);
        Upsert.GetProperty("archived").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Images_carry_their_renditions_and_reading_time_follows_the_text()
    {
        await _lab.SetUpSiteAsync("ar");
        var lead = Guid.NewGuid();
        _lab.Media.Public.Add(lead);
        var words = string.Join(' ', Enumerable.Repeat("كلمة", 400));
        PublishWithBody([Node("block.paragraph", new { text = $"<p>{words}</p>" })],
            content: $$"""{ "headline": "H", "description": "D", "lead": "{{lead}}" }""");

        await ExportAsync();

        var media = Upsert.GetProperty("media").EnumerateArray().Single();
        media.GetProperty("sizes").EnumerateArray().Select(s => s.GetProperty("width").GetInt32()).ShouldBe([320, 640]);
        // The root's picture takes its size from the largest rendition.
        media.GetProperty("width").GetInt32().ShouldBe(640);
        // 400 Arabic words at 180 a minute.
        Upsert.GetProperty("readingMinutes").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task A_withdrawn_file_goes_out_marked_without_an_address()
    {
        await _lab.SetUpSiteAsync("en");
        var lead = Guid.NewGuid();
        var body = Guid.NewGuid();
        // Public on purpose: a placeholder must not even ask Storage.
        _lab.Media.Public.UnionWith([lead, body]);
        object Placeholder(Guid file, int? width = null, int? height = null) => new
        {
            withdrawn = new { reason = "legal", at = "2026-12-05T10:00:00Z" }, mediaId = (string?)null, itemId = file.ToString(),
            width, height
        };
        var content = JsonSerializer.Serialize(new { headline = "H", description = "D", lead = Placeholder(lead, 1200, 675) });
        PublishWithBody(
        [
            Node("block.image", new { image = Placeholder(body) }),
            Node("block.gallery", new { title = "Photos" }, [Node("block.image", new { image = Placeholder(body) })]),
            Node("block.video", new { title = "Clip", video = Placeholder(body) }),
            Node("block.audio", new { title = "Sound", audio = Placeholder(body) })
        ], content: content);

        await ExportAsync();

        var media = Upsert.GetProperty("media").EnumerateArray().First();
        media.GetProperty("id").GetString().ShouldBe($"f-{lead}");
        media.GetProperty("role").GetString().ShouldBe("lead");
        media.GetProperty("url").ValueKind.ShouldBe(JsonValueKind.Null);
        media.GetProperty("alt").GetString().ShouldBe("");
        media.GetProperty("width").GetInt32().ShouldBe(1200);
        media.GetProperty("height").GetInt32().ShouldBe(675);
        media.GetProperty("withdrawn").GetProperty("reason").GetString().ShouldBe("legal");
        media.GetProperty("withdrawn").GetProperty("at").GetDateTimeOffset()
            .ShouldBe(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));

        var blocks = Upsert.GetProperty("views").GetProperty("blocks").GetProperty("blocks").EnumerateArray().ToList();
        blocks.Select(b => b.GetProperty("type").GetString()).ShouldBe(["image", "gallery", "video", "audio"]);
        foreach (var block in blocks.Where(b => b.GetProperty("type").GetString() != "gallery"))
        {
            block.GetProperty("mediaId").GetString().ShouldBe($"f-{body}");
            block.GetProperty("url").ValueKind.ShouldBe(JsonValueKind.Null);
            block.GetProperty("withdrawn").GetProperty("reason").GetString().ShouldBe("legal");
        }
        blocks[1].GetProperty("mediaIds")[0].GetString().ShouldBe($"f-{body}");
        // No address of either file anywhere in what left.
        _lab.Events.Everything.ShouldNotContain("files.example.com");
    }

    [Fact]
    public async Task A_document_without_withdrawn_files_does_not_mention_them()
    {
        await _lab.SetUpSiteAsync("en");
        var lead = Guid.NewGuid();
        _lab.Media.Public.Add(lead);
        PublishWithBody([], content: $$"""{ "headline": "H", "description": "D", "lead": "{{lead}}" }""");

        await ExportAsync();

        Upsert.GetProperty("media")[0].TryGetProperty("withdrawn", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task An_archived_post_says_so_and_a_post_without_body_blocks_has_none()
    {
        await _lab.SetUpSiteAsync("en");
        var at = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        PublishWithBody([], archivedAt: at);

        await ExportAsync();

        Upsert.GetProperty("archived").GetBoolean().ShouldBeTrue();
        Upsert.GetProperty("archivedAt").GetDateTimeOffset().ShouldBe(at);
        Upsert.GetProperty("views").ValueKind.ShouldBe(JsonValueKind.Null);
        Upsert.GetProperty("readingMinutes").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task The_post_concepts_go_out_with_every_label_for_search()
    {
        await _lab.SetUpSiteAsync("en");
        PublishWithBody([]);

        await ExportAsync();

        var sent = _lab.Events.Sent.Single(e => e.Type == ReadersEventTypes.ConceptsChanged);
        sent.Subject.ShouldBe(ReadersEventTypes.SiteSubject);
        var concepts = sent.Data.GetProperty("concepts").EnumerateArray().ToList();
        concepts.Select(c => c.GetProperty("id").GetInt32()).ShouldBe([40, 41]);
        var ar = concepts[0].GetProperty("labels").GetProperty("ar");
        ar.GetProperty("preferred")[0].GetString().ShouldBe("مفهوم 40");
        ar.GetProperty("alternate")[0].GetString().ShouldBe("مرادف 40");
        concepts[0].GetProperty("labels").GetProperty("en").GetProperty("hidden")[0].GetString().ShouldBe("Concpet 40");
        concepts[0].GetProperty("related")[0].GetInt32().ShouldBe(140);
        concepts[1].GetProperty("retired").GetBoolean().ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Without_Keywords_the_post_still_goes_out_and_says_why(bool unreachable)
    {
        await _lab.SetUpSiteAsync("en");
        if (unreachable) _lab.Names.ConceptsUnreachable = true;
        else _lab.Names.ConceptsStatus = SourceStatus.Denied;
        PublishWithBody([]);

        await ExportAsync();

        _lab.Events.OfType(ReadersEventTypes.ConceptsChanged).ShouldBeEmpty();
        _lab.Events.OfType(ReadersEventTypes.DocumentUpserted).ShouldHaveSingleItem();
        (await _lab.RowAsync(1))!.Warnings!.ShouldContain("concept labels");
    }
}
