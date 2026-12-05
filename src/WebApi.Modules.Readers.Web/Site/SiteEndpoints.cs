using soft.square.net.WebApi.Modules.Readers.Core.SiteAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases.Site;

namespace soft.square.net.WebApi.Modules.Readers.Web.Site;

/// <summary>GET /settings: the site.</summary>
public sealed class GetSite : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/settings", HandleAsync)
            .RequirePermission(ReadersPermissions.Admin)
            .WithName("Readers_GetSite")
            .WithSummary("The site's settings; configured is false until they are first saved.");

    private static async Task<Results<Ok<SiteDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetSiteQuery(), ct)).ToOkResult();
}

/// <summary>GET /settings/formats: the tenant's own formats (its post kinds' published <c>full-*</c> page displays).</summary>
public sealed class ListSiteFormats : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/settings/formats", HandleAsync)
            .RequirePermission(ReadersPermissions.Admin)
            .WithName("Readers_ListSiteFormats")
            .WithSummary("The formats the tenant has: its post kinds' published full-* page displays, with their titles. read is false when Content or DynamicFields could not be asked.");

    private static async Task<Results<Ok<SiteFormatChoicesDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListSiteFormatsQuery(), ct)).ToOkResult();
}

/// <summary>PUT /settings: save the site and tell the public side.</summary>
public sealed class SaveSite : IEndpoint
{
    /// <summary>
    /// The request body; <c>version</c> is the one that was read (0: not saved yet). <c>formats</c> may be left out: the
    /// saved ones (or the default, contextual) are kept.
    /// </summary>
    public sealed record SiteRequest(Dictionary<string, string> Name, List<string> Hosts, string DefaultCulture, List<string> Cultures,
        string CdnPurgeKind, int Version, string? LogoUrl = null, string? PrimaryColor = null, string? AccentColor = null,
        List<SiteNavValue>? Navigation = null, FormatsDto? Formats = null);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPut("/settings", HandleAsync)
            .RequirePermission(ReadersPermissions.Admin)
            .WithName("Readers_SaveSite")
            .WithSummary("Save the site's settings and send them to the public side. The first save switches the export on.");

    private static async Task<Results<Ok<SiteDto>, ProblemHttpResult>> HandleAsync(SiteRequest request, ISender sender,
        CancellationToken ct) =>
        (await sender.Send(new SaveSiteCommand(
            new SiteValues(request.Name ?? [], request.Hosts ?? [], request.DefaultCulture, request.Cultures ?? [],
                request.CdnPurgeKind, new SiteBrandingValues(request.LogoUrl, request.PrimaryColor, request.AccentColor),
                request.Navigation, request.Formats?.ToValues()),
            request.Version), ct)).ToOkResult();
}
