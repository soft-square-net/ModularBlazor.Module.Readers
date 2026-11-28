using System.Text.Json;
using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases.Contract;
using soft.square.net.WebApi.Modules.Readers.UseCases.Events;
using soft.square.net.WebApi.Modules.Readers.UseCases.Export;

namespace soft.square.net.WebApi.Modules.Readers.IntegrationTests;

/// <summary>Content's events about what readers get: a live version, a changed one, a removal and its reason.</summary>
public sealed class NoticeTests : IDisposable
{
    private readonly Lab _lab = new();

    public void Dispose() => _lab.Dispose();

    private JsonElement[] Upserts => [.. _lab.Events.OfType(ReadersEventTypes.DocumentUpserted)];
    private JsonElement[] Removals => [.. _lab.Events.OfType(ReadersEventTypes.DocumentRemoved)];

    private Task LiveAsync(string type, int version, params object[] redirectsFrom) => _lab.DeliverAsync(type, new
    {
        postId = 1, publicId = "pid1", version, change = "published", categories = new[] { "politics" },
        ownerId = "user-secret-7", writerIds = new[] { "user-secret-8" }, redirectsFrom
    });

    private Task RemovedAsync(int version, string reason) =>
        _lab.DeliverAsync(ReadersSubscriptions.PostUnpublished, new { postId = 1, publicId = "pid1", version, reason });

    private static string[] Paths(JsonElement upsert) =>
        [.. upsert.GetProperty("redirectsFrom").EnumerateArray().Select(p => p.GetString()!)];

    private async Task GoLiveAsync(int version = 2, params object[] redirectsFrom)
    {
        _lab.Content.Publish(1, translations: ("en", "English"));
        await LiveAsync(ReadersSubscriptions.PostPublished, version, redirectsFrom);
        (await _lab.ExportAsync(1)).ShouldBe(ExportOutcome.Published);
    }

    [Fact]
    public async Task A_translation_change_sends_the_post_again()
    {
        await _lab.SetUpSiteAsync();
        await GoLiveAsync();
        _lab.Events.Sent.Clear();
        _lab.Content.Publish(1, translations: ("en", "Better English"));

        await LiveAsync(ReadersSubscriptions.PostUpdated, 2);
        await _lab.ExportAsync(1);

        Upserts.Single(u => u.GetProperty("culture").GetString() == "en").GetProperty("title").GetString().ShouldBe("Better English");
    }

    [Fact]
    public async Task Old_addresses_go_with_their_culture_and_the_events_people_stay_here()
    {
        await _lab.SetUpSiteAsync();

        await GoLiveAsync(2,
            new { culture = "ar", path = "/news/old-ar" }, new { culture = "en", path = "/news/old-en" },
            new { culture = (string?)null, path = "/news/old" }, new { culture = "fr", path = "/news/old-fr" },
            new { culture = "ar", path = "//elsewhere.example" }, new { culture = "ar", path = "/news/post-1" });

        Paths(Upserts.Single(u => u.GetProperty("culture").GetString() == "ar"))
            .ShouldBe(["/news/old-ar", "/news/old", "/news/old-fr"], ignoreOrder: true);
        Paths(Upserts.Single(u => u.GetProperty("culture").GetString() == "en"))
            .ShouldBe(["/news/old-en", "/news/old"], ignoreOrder: true);
        string.Concat(Upserts.Select(u => u.GetRawText())).ShouldNotContain("user-secret");
    }

    [Fact]
    public async Task A_takedown_says_so()
    {
        await _lab.SetUpSiteAsync();
        await GoLiveAsync();
        _lab.Content.Unpublish(1);

        await RemovedAsync(3, "takedown");
        (await _lab.ExportAsync(1)).ShouldBe(ExportOutcome.Removed);

        Removals.Single().GetProperty("reason").GetString().ShouldBe("takedown");
    }

    [Fact]
    public async Task A_reason_that_arrives_after_the_removal_is_sent_once_more()
    {
        await _lab.SetUpSiteAsync();
        await GoLiveAsync();
        _lab.Content.Unpublish(1);
        await _lab.StateChangedAsync(1, "AwaitingDeskReapproval");
        await _lab.ExportAsync(1);

        await RemovedAsync(3, "takedown");
        await _lab.ExportAsync(1);
        await RemovedAsync(3, "takedown");
        await _lab.ExportAsync(1);

        Removals.Select(r => r.GetProperty("reason").GetString()).ShouldBe(["unpublished", "takedown"]);
        Removals[1].GetProperty("version").GetInt64().ShouldBeGreaterThan(Removals[0].GetProperty("version").GetInt64());
    }

    [Fact]
    public async Task Export_again_repeats_a_removal_the_public_side_may_have_lost()
    {
        await _lab.SetUpSiteAsync();
        await GoLiveAsync();
        _lab.Content.Unpublish(1);
        await RemovedAsync(3, "takedown");
        await _lab.ExportAsync(1);

        await _lab.ScopeAsync(async (_, store) => await new UseCases.Exports.RequestExportHandler(store, _lab.Access, _lab.Clock)
            .Handle(new UseCases.Exports.RequestExportCommand(1), Lab.Ct));
        await _lab.ExportAsync(1);

        Removals.Select(r => r.GetProperty("reason").GetString()).ShouldBe(["takedown", "takedown"]);
    }

    [Fact]
    public async Task An_older_announcement_changes_nothing_that_is_kept()
    {
        await _lab.SetUpSiteAsync();
        await GoLiveAsync(5, new { culture = (string?)null, path = "/news/old" });
        _lab.Events.Sent.Clear();

        await RemovedAsync(3, "takedown"); // from before it went live again
        await LiveAsync(ReadersSubscriptions.PostUpdated, 4);
        await _lab.ExportAsync(1);

        var row = (await _lab.RowAsync(1))!;
        row.RemovalReason.ShouldBeNull();
        row.AnnouncedVersion.ShouldBe(5);
        Removals.ShouldBeEmpty();
        Upserts.ShouldAllBe(u => Paths(u).Contains("/news/old"));
    }

    [Fact]
    public async Task An_announcement_alone_never_makes_a_post_public()
    {
        await _lab.SetUpSiteAsync();
        _lab.Content.Filings[1] = new UseCases.Ports.PostFiling("pid1", "politics", ["politics"], null);

        await LiveAsync(ReadersSubscriptions.PostPublished, 2); // Content serves nothing of it
        (await _lab.ExportAsync(1)).ShouldBe(ExportOutcome.NotPublic);

        _lab.Events.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_removal_of_a_post_that_was_never_sent_queues_nothing()
    {
        await _lab.SetUpSiteAsync();

        await RemovedAsync(3, "takedown");

        (await _lab.RowAsync(1)).ShouldBeNull();
    }
}
