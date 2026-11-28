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
    public async Task The_published_post_is_read_as_an_anonymous_reader_reads_it()
    {
        var (gateway, server) = Gateway(_ => Json(HttpStatusCode.OK, PublicPost));

        var post = await new ContentHttp(gateway).GetAsync("pid1", "ar", Ct);

        post!.Title.ShouldBe("T");
        server.Requests.ShouldBe([("/api/content/public/pid1?culture=ar", null, "acme")]);
    }

    [Fact]
    public async Task Only_Contents_own_not_found_means_not_published()
    {
        var (gateway, _) = Gateway(_ => Json(HttpStatusCode.NotFound, """{ "detail": "Published Post was not found.", "status": 404 }"""));

        (await new ContentHttp(gateway).GetAsync("pid1", null, Ct)).ShouldBeNull();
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
}
