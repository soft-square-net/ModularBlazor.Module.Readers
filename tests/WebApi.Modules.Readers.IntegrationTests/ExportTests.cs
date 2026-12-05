using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases.Contract;
using soft.square.net.WebApi.Modules.Readers.UseCases.Events;
using soft.square.net.WebApi.Modules.Readers.UseCases.Export;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.IntegrationTests;

/// <summary>The rule the module exists to keep: only what is public goes out, and it comes back down when it stops.</summary>
public sealed class ExportTests : IDisposable
{
    private readonly Lab _lab = new();
    private static CancellationToken Ct => Lab.Ct;

    public void Dispose() => _lab.Dispose();

    private JsonElement[] Upserts => [.. _lab.Events.OfType(ReadersEventTypes.DocumentUpserted)];
    private JsonElement[] Removals => [.. _lab.Events.OfType(ReadersEventTypes.DocumentRemoved)];

    private async Task PublishAndExportAsync(int postId = 1)
    {
        _lab.Content.Publish(postId);
        await _lab.StateChangedAsync(postId, "Published");
        (await _lab.ExportAsync(postId)).ShouldBe(ExportOutcome.Published);
    }

    // ---- drafts never leave ----

    [Theory]
    [InlineData("Draft")]
    [InlineData("Submitted")]
    [InlineData("InReview")]
    [InlineData("Accepted")]
    [InlineData("Approved")]
    [InlineData("Scheduled")]
    [InlineData("Returned")]
    public async Task A_draft_in_any_state_is_never_exported(string state)
    {
        await _lab.SetUpSiteAsync();
        // A signed-in call can see the post (its filing); an anonymous reader cannot: it was never published.
        _lab.Content.Filings[1] = new PostFiling("pid1", "politics", ["politics"], null);

        await _lab.StateChangedAsync(1, state);
        await _lab.ExportAsync(1);

        _lab.Events.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_draft_queued_by_hand_is_looked_at_and_left()
    {
        await _lab.SetUpSiteAsync();
        _lab.Content.Filings[1] = new PostFiling("pid1", "politics", ["politics"], null);
        await _lab.StateChangedAsync(1, "Published"); // a wrong or very late event

        (await _lab.ExportAsync(1)).ShouldBe(ExportOutcome.NotPublic);

        _lab.Events.Sent.ShouldBeEmpty();
        (await _lab.RowAsync(1))!.Status.ShouldBe(ExportStatus.NotPublic);
    }

    [Fact]
    public async Task Changes_to_a_post_that_was_never_public_are_not_even_queued()
    {
        await _lab.SetUpSiteAsync();

        await _lab.DeliverAsync(ReadersSubscriptions.PostChanged, new { feedType = "post.changed", postId = 1, version = 3, postState = "Draft" });
        await _lab.DeliverAsync(ReadersSubscriptions.PostCategoriesChanged,
            new { postId = 1, publicId = "pid1", categories = new[] { "sport" } });

        (await _lab.RowAsync(1)).ShouldBeNull();
    }

    [Fact]
    public async Task While_a_new_version_waits_only_the_published_one_is_sent()
    {
        await _lab.SetUpSiteAsync();
        await PublishAndExportAsync();
        _lab.Events.Sent.Clear();

        // The desk edits the published post: Content keeps serving the published snapshot until it is approved again.
        await _lab.StateChangedAsync(1, "AwaitingDeskReapproval");
        await _lab.ExportAsync(1);

        Upserts.ShouldNotBeEmpty();
        Upserts.ShouldAllBe(u => u.GetProperty("title").GetString() == "The news");
    }

    [Fact]
    public async Task Nothing_leaves_before_the_site_is_set_up()
    {
        _lab.Content.Publish(1);
        await _lab.StateChangedAsync(1, "Published");

        (await _lab.ExportAsync(1)).ShouldBe(ExportOutcome.Off);

        _lab.Events.Sent.ShouldBeEmpty();
        (await _lab.RowAsync(1))!.Pending.ShouldBeTrue();
    }

    // ---- publish ----

    [Fact]
    public async Task A_published_post_is_sent_per_culture_it_has_text_in()
    {
        await _lab.SetUpSiteAsync("ar", "en", "fr");
        _lab.Content.Publish(1, "العنوان", translations: ("en", "The title"));
        await _lab.StateChangedAsync(1, "Published");

        await _lab.ExportAsync(1);

        Upserts.Select(u => (u.GetProperty("culture").GetString(), u.GetProperty("title").GetString()))
            .ShouldBe([("en", "The title"), ("ar", "العنوان")], ignoreOrder: true);
        _lab.Events.Sent.ShouldAllBe(e => e.Subject == "post:pid1");
        var ar = Upserts.Single(u => u.GetProperty("culture").GetString() == "ar");
        ar.GetProperty("publicId").GetString().ShouldBe("pid1");
        ar.GetProperty("postId").GetInt32().ShouldBe(1);
        ar.GetProperty("permalink").GetString().ShouldBe("/news/post-1");
        ar.GetProperty("slug").GetString().ShouldBe("post-1");
        ar.GetProperty("prefix").GetString().ShouldBe("news");
        ar.GetProperty("seo").GetProperty("canonical").GetString().ShouldBe("https://news.example.com/news/post-1");
        ar.GetProperty("languages").EnumerateArray().Select(l => l.GetString()).ShouldBe(["en", "ar"], ignoreOrder: true);
        ar.GetProperty("views").ValueKind.ShouldBe(JsonValueKind.Null);
        ar.GetProperty("redirectsFrom").GetArrayLength().ShouldBe(0);
        ar.GetProperty("categories")[0].GetProperty("name").GetString().ShouldBe("سياسة");
        ar.GetProperty("categories")[0].GetProperty("primary").GetBoolean().ShouldBeTrue();
        (await _lab.RowAsync(1))!.Status.ShouldBe(ExportStatus.Published);
    }

    [Fact]
    public async Task The_document_names_people_files_and_keywords_without_giving_anything_private_away()
    {
        await _lab.SetUpSiteAsync("en");
        var open = Guid.NewGuid();
        var hidden = Guid.NewGuid();
        var unit = Guid.NewGuid();
        _lab.Media.Public.Add(open);
        _lab.Content.Publish(1, content: $$"""
            { "headline": "H", "description": "Summed up.", "author": ["Salma Nabil", "writer@example.com", "{{Guid.NewGuid()}}"],
              "lead": "{{open}}", "gallery": ["{{hidden}}"], "tags": [40, "41"], "section": "7" }
            """);
        _lab.Content.Filings[1] = new PostFiling("pid1", "politics", ["politics", "sport"], unit);
        _lab.Views.Html = $$"""
            <html><head><script type="application/ld+json">{"@type":"NewsArticle","image":"http://localhost:5080/api/storage/items/{{open}}/content"}</script></head>
            <body><img src="/api/storage/items/{{open}}/content?inline=true"><img src="http://localhost:5080/api/storage/items/{{hidden}}/content"></body></html>
            """;
        await _lab.StateChangedAsync(1, "Published");

        await _lab.ExportAsync(1);

        var sent = Upserts.Single();
        sent.GetProperty("summary").GetString().ShouldBe("Summed up.");
        sent.GetProperty("authors").EnumerateArray().Select(a => a.GetProperty("name").GetString()).ShouldBe(["Salma Nabil"]);
        sent.GetProperty("keywords").EnumerateArray().Select(k => k.GetProperty("conceptId").GetInt32()).ShouldBe([40, 41]);
        sent.GetProperty("section").GetProperty("id").GetString().ShouldBe($"u-{unit:N}");
        sent.GetProperty("categories").EnumerateArray().Select(c => c.GetProperty("id").GetString()).ShouldBe(["c-politics", "c-sport"]);

        var media = sent.GetProperty("media").EnumerateArray().Single();
        media.GetProperty("role").GetString().ShouldBe("lead");
        media.GetProperty("id").GetString().ShouldBe($"f-{open}");
        media.GetProperty("url").GetString()!.ShouldContain($"/api/storage/public/acme/{open}/");

        var html = sent.GetProperty("views").GetProperty("html").GetString()!;
        html.ShouldNotContain("/api/storage/items/");
        html.ShouldNotContain("localhost");
        html.ShouldNotContain(hidden.ToString());
        sent.GetProperty("seo").GetProperty("jsonLd").GetProperty("image").GetString()!.ShouldContain("/api/storage/public/acme/");
        // "document" is Content's published JSON, as any anonymous reader gets it; the exporter adds nothing private to it.
        foreach (var property in sent.EnumerateObject().Where(p => p.Name != "document"))
            property.Value.GetRawText().ShouldNotContain("writer@example.com");
        _lab.Events.Everything.ShouldNotContain(Lab.Editor);
        (await _lab.RowAsync(1))!.Warnings!.ShouldContain(hidden.ToString());
    }

    [Fact]
    public async Task Names_the_service_may_not_read_are_left_out_with_a_warning()
    {
        await _lab.SetUpSiteAsync("en");
        _lab.Names.Denied = true;

        await PublishAndExportAsync();

        Upserts.Single().GetProperty("keywords").GetArrayLength().ShouldBe(0);
        (await _lab.RowAsync(1))!.Warnings!.ShouldContain("could not be read");
    }

    [Fact]
    public async Task Every_export_has_a_newer_version_and_updatedAt_moves_only_with_a_change()
    {
        await _lab.SetUpSiteAsync("en");
        await PublishAndExportAsync();
        await _lab.StateChangedAsync(1, "Published"); // the same event again, the clock standing still
        await _lab.ExportAsync(1);
        _lab.Clock.Advance(TimeSpan.FromHours(1));
        _lab.Content.Publish(1, "A newer title", at: _lab.Clock.Now);
        await _lab.StateChangedAsync(1, "Published");
        await _lab.ExportAsync(1);

        var versions = Upserts.Select(u => u.GetProperty("version").GetInt64()).ToList();
        versions.ShouldBe(versions.Distinct().Order());
        versions.Count.ShouldBe(3);
        var updated = Upserts.Select(u => u.GetProperty("updatedAt").GetDateTimeOffset()).ToList();
        updated[1].ShouldBe(updated[0]);
        updated[2].ShouldBe(_lab.Clock.Now);
    }

    [Fact]
    public async Task Without_ContentDesigner_the_post_goes_out_without_views_and_says_so()
    {
        await _lab.SetUpSiteAsync();
        _lab.Views.Missing = true;

        await PublishAndExportAsync();

        Upserts.ShouldAllBe(u => u.GetProperty("views").ValueKind == JsonValueKind.Null);
        (await _lab.RowAsync(1))!.Warnings!.ShouldContain("ContentDesigner");
    }

    // ---- unpublish and stale events ----

    [Fact]
    public async Task A_post_that_stops_being_public_is_removed_once()
    {
        await _lab.SetUpSiteAsync();
        await PublishAndExportAsync();
        var sentVersion = Upserts[^1].GetProperty("version").GetInt64();
        _lab.Content.Unpublish(1);

        await _lab.StateChangedAsync(1, "Draft");
        (await _lab.ExportAsync(1)).ShouldBe(ExportOutcome.Removed);
        await _lab.StateChangedAsync(1, "Draft");
        await _lab.ExportAsync(1);

        var removal = Removals.Single();
        removal.GetProperty("publicId").GetString().ShouldBe("pid1");
        removal.GetProperty("culture").ValueKind.ShouldBe(JsonValueKind.Null);
        removal.GetProperty("gone").GetBoolean().ShouldBeTrue();
        removal.GetProperty("reason").GetString().ShouldBe("unpublished");
        removal.GetProperty("version").GetInt64().ShouldBeGreaterThan(sentVersion);
    }

    [Fact]
    public async Task A_removal_does_not_wait_for_the_service_account()
    {
        await _lab.SetUpSiteAsync();
        await PublishAndExportAsync();
        _lab.Content.Unpublish(1);
        _lab.Content.FilingUnavailable = true;
        await _lab.StateChangedAsync(1, "Draft");

        (await _lab.ExportAsync(1)).ShouldBe(ExportOutcome.Removed);

        Removals.Length.ShouldBe(1);
    }

    [Fact]
    public async Task A_late_published_event_for_a_post_that_is_gone_removes_it()
    {
        await _lab.SetUpSiteAsync();
        await PublishAndExportAsync();
        _lab.Events.Sent.Clear();
        _lab.Content.Unpublish(1);

        await _lab.StateChangedAsync(1, "Published"); // stale
        await _lab.ExportAsync(1);

        Upserts.ShouldBeEmpty();
        Removals.Length.ShouldBe(1);
    }

    [Fact]
    public async Task A_post_that_leaves_while_it_is_exported_is_not_sent()
    {
        await _lab.SetUpSiteAsync("en");
        _lab.Content.Publish(1);
        await _lab.StateChangedAsync(1, "Published");
        _lab.Content.BeforePublicRead = reads =>
        {
            if (reads == 1) _lab.Content.Unpublish(1); // after the first read, before the last look
            return Task.CompletedTask;
        };

        await Should.ThrowAsync<SourceUnavailableException>(() => _lab.ExportAsync(1));

        _lab.Events.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_post_queued_again_while_it_is_exported_is_not_saved_as_sent()
    {
        await _lab.SetUpSiteAsync("en");
        _lab.Content.Publish(1);
        await _lab.StateChangedAsync(1, "Published");
        _lab.Content.BeforePublicRead = async reads =>
        {
            if (reads == 0) await _lab.StateChangedAsync(1, "Published");
        };

        // The save fails, and with it the outbox rows of the same transaction.
        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => _lab.ExportAsync(1));

        var row = (await _lab.RowAsync(1))!;
        row.Pending.ShouldBeTrue();
        row.Status.ShouldBe(ExportStatus.Waiting);
    }

    [Fact]
    public async Task An_unreachable_Content_never_looks_like_an_unpublished_post()
    {
        await _lab.SetUpSiteAsync();
        await PublishAndExportAsync();
        _lab.Events.Sent.Clear();
        _lab.Content.PublicUnavailable = true;
        await _lab.StateChangedAsync(1, "Published");

        await Should.ThrowAsync<SourceUnavailableException>(() => _lab.ExportAsync(1));

        _lab.Events.Sent.ShouldBeEmpty();
        (await _lab.RowAsync(1))!.Status.ShouldBe(ExportStatus.Published);
    }

    [Fact]
    public async Task A_translation_that_is_gone_is_removed_for_its_culture_alone()
    {
        await _lab.SetUpSiteAsync("ar", "en", "fr");
        _lab.Content.Publish(1, translations: [("en", "English"), ("fr", "Français")]);
        await _lab.StateChangedAsync(1, "Published");
        await _lab.ExportAsync(1);
        _lab.Events.Sent.Clear();

        _lab.Content.Publish(1, translations: ("en", "English"));
        await _lab.StateChangedAsync(1, "Published");
        await _lab.ExportAsync(1);

        Removals.Single().GetProperty("culture").GetString().ShouldBe("fr");
        Upserts.Select(u => u.GetProperty("culture").GetString()).ShouldBe(["en", "ar"], ignoreOrder: true);
    }

    [Fact]
    public async Task Each_culture_takes_its_title_and_lead_alt_from_its_translation()
    {
        // Content's snapshot keeps the post's own title in Title; only the document is translated.
        await _lab.SetUpSiteAsync("ar", "en");
        var lead = Guid.NewGuid();
        _lab.Media.Public.Add(lead);
        _lab.Content.Publish(1, "Electric ferries", translations: ("ar", "عبّارات كهربائية"));
        var ar = _lab.Content.Published[1].Translations["ar"];
        _lab.Content.Published[1].Translations["ar"] = ar with
        {
            Document = JsonSerializer.SerializeToElement(new
            {
                schemaId = "news", schemaVersion = 1,
                content = new { headline = "عبّارات كهربائية", description = "قصير", lead = lead.ToString() },
                style = new { }, children = Array.Empty<object>()
            })
        };
        await _lab.StateChangedAsync(1, "Published");

        await _lab.ExportAsync(1);

        var sent = Upserts.Single(u => u.GetProperty("culture").GetString() == "ar");
        sent.GetProperty("title").GetString().ShouldBe("عبّارات كهربائية");
        sent.GetProperty("media")[0].GetProperty("alt").GetString().ShouldBe("عبّارات كهربائية");
        Upserts.Single(u => u.GetProperty("culture").GetString() == "en").GetProperty("title").GetString().ShouldBe("Electric ferries");
    }

    [Fact]
    public async Task Without_a_unit_or_article_section_the_primary_category_is_the_section()
    {
        await _lab.SetUpSiteAsync("ar");
        _lab.Content.Publish(1, "العنوان", category: "sport");
        _lab.Content.Filings[1] = new PostFiling("pid1", "sport", ["sport", "politics"], null);
        await _lab.StateChangedAsync(1, "Published");

        await _lab.ExportAsync(1);

        var section = Upserts.Single().GetProperty("section");
        section.GetProperty("id").GetString().ShouldBe("c-sport");
        section.GetProperty("name").GetString().ShouldBe("رياضة");
    }

    // ---- events and sections ----

    [Fact]
    public async Task The_unit_of_the_event_is_kept_and_a_rename_of_it_is_sent()
    {
        await _lab.SetUpSiteAsync("en");
        var unit = Guid.NewGuid();
        _lab.Content.Publish(1);
        _lab.Content.Filings.Clear(); // the unit then comes from the event alone
        await _lab.StateChangedAsync(1, "Published", $"/{Guid.NewGuid():N}/{unit:N}/");
        await _lab.ExportAsync(1);

        await _lab.DeliverAsync(ReadersSubscriptions.UnitUpdated, new { unit = new { unitId = Guid.NewGuid(), nameEn = "Other", nameAr = "آخر" } });
        await _lab.DeliverAsync(ReadersSubscriptions.UnitUpdated, new { unit = new { unitId = unit, nameEn = "World", nameAr = "العالم" } });

        var renamed = _lab.Events.OfType(ReadersEventTypes.TaxonomyChanged).Single();
        renamed.GetProperty("kind").GetString().ShouldBe("section");
        renamed.GetProperty("id").GetString().ShouldBe($"u-{unit:N}");
        renamed.GetProperty("names").GetProperty("ar").GetString().ShouldBe("العالم");
    }
}
