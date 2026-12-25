using System.Text.Json;
using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases.Contract;
using soft.square.net.WebApi.Modules.Readers.UseCases.Events;
using soft.square.net.WebApi.Modules.Readers.UseCases.Exports;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;
using soft.square.net.WebApi.Data;

namespace soft.square.net.WebApi.Modules.Readers.IntegrationTests;

/// <summary>Content's published author records go to the public side, and leave it, as an anonymous reader gets them.</summary>
public sealed class AuthorTests : IDisposable
{
    private readonly Lab _lab = new();

    public void Dispose() => _lab.Dispose();

    private static PublicAuthor Mona(string language, string name, string? bio = null) =>
        new("mona-ali", language, name, bio, "/api/storage/public/acme/1/mona.jpg", [new PublicAuthorLink("Site", "https://mona.example.com")]);

    private Task ChangedAsync(string slug, string? previousSlug = null) =>
        _lab.DeliverAsync(ReadersSubscriptions.AuthorChanged, new { slug, previousSlug, published = true });

    private JsonElement Sent() => _lab.Events.OfType(ReadersEventTypes.AuthorChanged).ShouldHaveSingleItem();

    [Fact]
    public async Task A_published_record_is_sent_with_the_ids_the_posts_name_the_author_by()
    {
        await _lab.SetUpSiteAsync();
        _lab.Options.MediaBaseUrl = "https://media.example.com/";
        _lab.Authors.Publish("mona-ali", Mona("ar", "منى علي", "تكتب عن المدن."), Mona("en", "Mona Ali"));

        await ChangedAsync("mona-ali");

        var data = Sent();
        data.GetProperty("ids").EnumerateArray().Select(i => i.GetString()).ShouldBe([ReaderIds.Author("منى علي"), ReaderIds.Author("Mona Ali")]);
        data.GetProperty("names").GetProperty("en").GetString().ShouldBe("Mona Ali");
        data.GetProperty("bios").GetProperty("ar").GetString().ShouldBe("تكتب عن المدن.");
        data.GetProperty("bios").TryGetProperty("en", out _).ShouldBeFalse();
        data.GetProperty("photoUrl").GetString().ShouldBe("https://media.example.com/api/storage/public/acme/1/mona.jpg");
        data.GetProperty("slug").GetString().ShouldBe("mona-ali");
        data.GetProperty("removed").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task A_biography_in_another_language_is_not_sent_as_this_ones()
    {
        await _lab.SetUpSiteAsync();
        _lab.Authors.Publish("mona-ali", Mona("ar", "منى علي", "تكتب عن المدن."));

        await ChangedAsync("mona-ali");

        Sent().GetProperty("names").GetProperty("en").GetString().ShouldBe("منى علي");
        Sent().GetProperty("bios").TryGetProperty("en", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task A_record_that_is_not_public_is_withdrawn_and_so_is_an_address_it_left()
    {
        await _lab.SetUpSiteAsync();
        await ChangedAsync("mona-ali");
        Sent().GetProperty("removed").GetBoolean().ShouldBeTrue();
        Sent().GetProperty("key").GetString().ShouldBe(ReaderIds.Author("mona-ali"));

        _lab.Events.Sent.Clear();
        _lab.Authors.Publish("mona-ali", Mona("en", "Mona Ali"));
        await ChangedAsync("mona-ali", previousSlug: "mona");

        var sent = _lab.Events.OfType(ReadersEventTypes.AuthorChanged).ToList();
        sent.Select(d => (d.GetProperty("key").GetString(), d.GetProperty("removed").GetBoolean()))
            .ShouldBe([(ReaderIds.Author("mona"), true), (ReaderIds.Author("mona-ali"), false)]);
    }

    [Fact]
    public async Task Nothing_leaves_without_a_site_or_when_Content_does_not_answer()
    {
        _lab.Authors.Publish("mona-ali", Mona("en", "Mona Ali"));
        await ChangedAsync("mona-ali");
        _lab.Events.Sent.ShouldBeEmpty();

        await _lab.SetUpSiteAsync();
        _lab.Authors.Unavailable = true;
        // Thrown, so the platform delivers the event again; never read as "withdrawn".
        await Should.ThrowAsync<SourceUnavailableException>(() => ChangedAsync("mona-ali"));
        _lab.Events.Sent.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task A_resync_sends_every_record_and_goes_on_without_them(bool unavailable, int sent)
    {
        await _lab.SetUpSiteAsync();
        _lab.Authors.Publish("mona-ali", Mona("ar", "منى علي"), Mona("en", "Mona Ali"));
        _lab.Authors.Unavailable = unavailable;

        var result = await _lab.ScopeAsync(async (context, store) =>
            await new StartResyncHandler(store, new EfRepository<PostExport>(context), _lab.AuthorExporter(store), _lab.Access, _lab.Clock)
                .Handle(new StartResyncCommand(), Lab.Ct));

        result.IsSuccess.ShouldBeTrue();
        _lab.Events.OfType(ReadersEventTypes.AuthorChanged).Count().ShouldBe(sent);
    }
}
