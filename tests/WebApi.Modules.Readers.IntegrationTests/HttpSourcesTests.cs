using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Readers.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Readers.IntegrationTests.Data;
using soft.square.net.WebApi.Modules.Readers.UseCases;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.IntegrationTests;

/// <summary>How the other modules are asked: what is read anonymously, and what counts as "not there".</summary>
public sealed class HttpSourcesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(string Url, string? Authorization, string? Tenant)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add((request.RequestUri!.PathAndQuery, request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues("X-Tenant", out var tenant) ? tenant.Single() : null));
            return Task.FromResult(request.RequestUri.AbsolutePath == "/connect/token"
                ? Json(HttpStatusCode.OK, """{ "access_token": "service-token", "expires_in": 600 }""")
                : answer(request));
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static (ModuleGateway Gateway, Server Server) Gateway(Func<HttpRequestMessage, HttpResponseMessage> answer, bool service = true)
    {
        var server = new Server(answer);
        var options = Options.Create(new ReadersOptions
        {
            ApiBaseUrl = "http://gateway", ServiceAuthority = "http://identity",
            ServiceClientId = service ? "readers" : "", ServiceClientSecret = service ? "test-only" : ""
        });
        return (new ModuleGateway(new HttpClient(server, disposeHandler: false), new ServiceTokenSource(new HttpClient(server, disposeHandler: false), options),
            new ReadersDatabase.TestTenant("acme"), options), server);
    }

    private const string PublicPost = """
        { "id": 1, "publicId": "pid1", "postKind": "news", "categoryId": "politics", "title": "T",
          "publishedAt": "2026-11-20T08:00:00+00:00", "schemaId": "news", "schemaVersion": 1,
          "document": { "content": {} }, "languages": [], "servedLanguages": [], "canonicalPath": "/news/t" }
        """;

    [Fact]
    public async Task The_tenants_formats_are_its_kinds_published_full_displays()
    {
        var (gateway, server) = Gateway(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/content/kinds" => Json(HttpStatusCode.OK, """[{ "key": "post.news" }, { "key": "post.article" }, { "key": "post.news" }]"""),
            "/api/dynamicfields/fields/post.news/displays" => Json(HttpStatusCode.OK, """
                [{ "key": "full", "title": { "en": "Standard" }, "latestRevision": 2 },
                 { "key": "full-quick-read", "title": { "ar": "قراءة سريعة", "en": "Quick read" }, "latestRevision": 1 },
                 { "key": "full-draft-only", "title": { "en": "Draft" }, "latestRevision": 0 },
                 { "key": "card", "title": { "en": "Card" }, "latestRevision": 3 }]
                """),
            "/api/dynamicfields/fields/post.article/displays" => Json(HttpStatusCode.OK, """
                [{ "key": "full-quick-read", "title": { "en": "Quick" }, "latestRevision": 4 },
                 { "key": "full-skim", "title": {}, "latestRevision": 1 }]
                """),
            _ => Json(HttpStatusCode.NotFound, "")
        });

        var answer = await new FormatsHttp(gateway).FormatsAsync(Ct);

        answer.Status.ShouldBe(SourceStatus.Ok);
        answer.Value!.Select(f => (f.Key, string.Join(",", f.Kinds))).ShouldBe(
            [("full-quick-read", "post.news,post.article"), ("full-skim", "post.article")]);
        answer.Value![0].Title["ar"].ShouldBe("قراءة سريعة");
        server.Requests.Where(r => r.Url != "/connect/token").Select(r => r.Url).ShouldBe(
            ["/api/content/kinds", "/api/dynamicfields/fields/post.news/displays", "/api/dynamicfields/fields/post.article/displays"]);
        server.Requests.Where(r => r.Url != "/connect/token").ShouldAllBe(r => r.Authorization == "Bearer service-token");
    }

    [Fact]
    public async Task Formats_are_not_offered_when_the_service_client_may_not_read_them()
    {
        var (gateway, _) = Gateway(request => request.RequestUri!.AbsolutePath == "/api/content/kinds"
            ? Json(HttpStatusCode.OK, """[{ "key": "post.news" }]""")
            : Json(HttpStatusCode.Forbidden, ""));

        (await new FormatsHttp(gateway).FormatsAsync(Ct)).Status.ShouldBe(SourceStatus.Denied);
    }

    [Fact]
    public async Task The_published_post_is_read_as_an_anonymous_reader_reads_it()
    {
        var (gateway, server) = Gateway(_ => Json(HttpStatusCode.OK, PublicPost));

        var post = await new ContentHttp(gateway).GetAsync("pid1", "ar", Ct);

        post!.Title.ShouldBe("T");
        server.Requests.ShouldBe([("/api/content/public/pid1?ui-culture=en&culture=ar", null, "acme")]);
    }

    [Fact]
    public async Task Only_Contents_own_not_found_means_not_published()
    {
        var (gateway, _) = Gateway(_ => Json(HttpStatusCode.NotFound, """{ "detail": "Published Post was not found.", "status": 404 }"""));

        (await new ContentHttp(gateway).GetAsync("pid1", null, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task Not_published_is_understood_for_a_right_to_left_culture_too()
    {
        // As Content answers: in the language of ui-culture, else of culture.
        var (gateway, _) = Gateway(request => Json(HttpStatusCode.NotFound, request.RequestUri!.Query.Contains("ui-culture=en")
            ? """{ "detail": "Published Post was not found.", "status": 404 }"""
            : """{ "detail": "لم يُعثر على المنشور المنشور.", "status": 404 }"""));

        (await new ContentHttp(gateway).GetAsync("pid1", "ar", Ct)).ShouldBeNull();
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "")]
    [InlineData(HttpStatusCode.NotFound, """{ "title": "Not Found", "status": 404 }""")]
    [InlineData(HttpStatusCode.NotFound, """{ "detail": "No module is routed here." }""")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "")]
    [InlineData(HttpStatusCode.InternalServerError, "")]
    [InlineData(HttpStatusCode.OK, "<html>a proxy's page</html>")]
    [InlineData(HttpStatusCode.OK, "{}")]
    public async Task Anything_else_is_tried_again_and_removes_nothing(HttpStatusCode status, string body)
    {
        var (gateway, _) = Gateway(_ => Json(status, body));

        await Should.ThrowAsync<SourceUnavailableException>(() => new ContentHttp(gateway).GetAsync("pid1", null, Ct));
    }

    [Fact]
    public async Task The_filing_is_read_with_the_service_token_and_nothing_else_is_taken_from_it()
    {
        var (gateway, server) = Gateway(_ => Json(HttpStatusCode.OK, """
            { "id": 1, "publicId": "pid1", "categoryId": "politics", "categories": ["politics"], "title": "DRAFT TITLE",
              "document": { "content": { "headline": "DRAFT TEXT" } } }
            """));

        var filing = (await new ContentHttp(gateway).GetFilingAsync(1, Ct)).Value!;

        filing.ToString().ShouldNotContain("DRAFT");
        typeof(PostFiling).GetProperties().Select(p => p.Name).ShouldBe(["PublicId", "CategoryId", "Categories", "UnitId"], ignoreOrder: true);
        server.Requests[^1].ShouldBe(("/api/content/posts/1", "Bearer service-token", "acme"));
    }

    [Fact]
    public async Task Without_a_service_account_the_names_are_denied_and_no_call_is_made()
    {
        var (gateway, server) = Gateway(_ => Json(HttpStatusCode.OK, "[]"), service: false);

        (await new ContentHttp(gateway).CategoryNamesAsync(Ct)).Status.ShouldBe(SourceStatus.Denied);

        server.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, SourceStatus.NotFound)]
    [InlineData(HttpStatusCode.Unauthorized, SourceStatus.Denied)]
    public async Task A_missing_design_or_ContentDesigner_gives_no_view(HttpStatusCode status, SourceStatus expected)
    {
        var (gateway, server) = Gateway(_ => new HttpResponseMessage(status));

        var view = await new DesignViewsHttp(gateway).RenderAsync("pid1", "ar", amp: false, Ct);

        view.Status.ShouldBe(expected);
        view.Value.ShouldBeNull();
        server.Requests.Single().Authorization.ShouldBeNull();
    }

    private static HttpResponseMessage Page(string outputs, string html = "<html>page</html>")
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/html") };
        response.Headers.Add("X-Design-Outputs", outputs);
        return response;
    }

    [Fact]
    public async Task A_responsive_design_is_asked_without_a_view()
    {
        var (gateway, server) = Gateway(_ => Page("responsive"));

        var view = await new DesignViewsHttp(gateway).RenderAsync("pid1", "ar", amp: false, Ct);

        view.Value.ShouldBe("<html>page</html>");
        server.Requests.Where(r => r.Url.Contains("/render/")).Select(r => r.Url).ShouldBe(["/api/contentdesigner/render/pid1?culture=ar"]);
    }

    [Theory]
    [InlineData("mobile,desktop")]
    [InlineData("mobile,tablet,desktop")]
    public async Task A_design_with_a_page_per_view_is_asked_for_the_mobile_view(string outputs)
    {
        var (gateway, server) = Gateway(request => Page(outputs, request.RequestUri!.Query.Contains("view=mobile") ? "mobile page" : "first"));

        var view = await new DesignViewsHttp(gateway).RenderAsync("pid1", "ar", amp: false, Ct);

        view.Value.ShouldBe("mobile page");
        server.Requests.Where(r => r.Url.Contains("/render/")).Select(r => r.Url)
            .ShouldBe(["/api/contentdesigner/render/pid1?culture=ar", "/api/contentdesigner/render/pid1?culture=ar&view=mobile"]);
    }

    [Fact]
    public async Task The_AMP_page_is_never_asked_for_a_view()
    {
        var (gateway, server) = Gateway(_ => Page("mobile,desktop"));

        await new DesignViewsHttp(gateway).RenderAsync("pid1", "ar", amp: true, Ct);

        server.Requests.Where(r => r.Url.Contains("/render/")).Select(r => r.Url).ShouldBe(["/api/contentdesigner/render/pid1/amp?culture=ar"]);
    }

    [Fact]
    public async Task A_failing_ContentDesigner_fails_the_export()
    {
        var (gateway, _) = Gateway(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        await Should.ThrowAsync<SourceUnavailableException>(
            () => new DesignViewsHttp(gateway).RenderAsync("pid1", "ar", amp: false, Ct));
    }

    [Theory]
    [InlineData(HttpStatusCode.Redirect, true)]
    [InlineData(HttpStatusCode.NotFound, false)]
    [InlineData(HttpStatusCode.Unauthorized, false)] // Storage is not installed: the platform's answer to an unknown route
    public async Task A_file_has_a_public_address_only_when_Storage_serves_it_to_anyone(HttpStatusCode status, bool open)
    {
        var server = new Server(_ => new HttpResponseMessage(status));
        var media = new PublicMediaHttp(new HttpClient(server), Options.Create(new ReadersOptions
        {
            ApiBaseUrl = "http://gateway", MediaBaseUrl = "https://files.example.com/"
        }));
        var file = Guid.NewGuid();

        var url = await media.UrlAsync("acme", file, Ct);

        url.ShouldBe(open ? $"https://files.example.com/api/storage/public/acme/{file}/media" : null);
        server.Requests.Single().Authorization.ShouldBeNull();
    }

    [Fact]
    public async Task An_author_is_read_anonymously_and_only_Content_says_there_is_none()
    {
        var (gateway, server) = Gateway(request => Uri.UnescapeDataString(request.RequestUri!.AbsolutePath) switch
        {
            "/api/content/public/authors/ar/منى-علي" => Json(HttpStatusCode.OK,
                """[{ "slug": "منى-علي", "language": "ar", "name": "منى علي", "bio": null, "photoUrl": null, "links": [] }]""" /* a list, as Content answers */),
            "/api/content/public/authors/ar/nobody" => Json(HttpStatusCode.NotFound, """{ "detail": "No author has this address." }"""),
            _ => Json(HttpStatusCode.NotFound, "")
        });
        var content = new ContentHttp(gateway);

        Assert.Equal("منى علي", (await content.AuthorAsync("منى-علي", "ar", Ct))!.Name);
        Assert.Null(await content.AuthorAsync("nobody", "ar", Ct));
        await Assert.ThrowsAsync<SourceUnavailableException>(() => content.AuthorAsync("elsewhere", "ar", Ct));
        Assert.All(server.Requests, r => Assert.Null(r.Authorization));
    }
}
