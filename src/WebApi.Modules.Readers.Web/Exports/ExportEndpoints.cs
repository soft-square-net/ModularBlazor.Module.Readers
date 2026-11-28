using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases.Breaking;
using soft.square.net.WebApi.Modules.Readers.UseCases.Exports;

namespace soft.square.net.WebApi.Modules.Readers.Web.Exports;

/// <summary>GET /status: the export at a glance, and what the caller may do.</summary>
public sealed class GetStatus : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/status", HandleAsync)
            .RequirePermission(ReadersPermissions.Read)
            .WithName("Readers_GetStatus")
            .WithSummary("The export at a glance, and what the caller may do.");

    private static async Task<Results<Ok<StatusDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetStatusQuery(), ct)).ToOkResult();
}

/// <summary>GET /posts?filter=&amp;page=&amp;pageSize=: the posts the export knows, the latest queued first.</summary>
public sealed class ListExports : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/posts", HandleAsync)
            .RequirePermission(ReadersPermissions.Read)
            .WithName("Readers_ListExports")
            .WithSummary("The posts the export knows (filter: All, Published, Removed, Pending, Failing), the latest queued first.");

    private static async Task<Results<Ok<ExportPageDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct,
        string? filter = null, int page = 1, int pageSize = 25) =>
        !Enum.TryParse<ExportFilter>(filter ?? nameof(ExportFilter.All), ignoreCase: true, out var chosen) || !Enum.IsDefined(chosen)
            ? TypedResults.Problem("The filter is one of: All, Published, Removed, Pending, Failing.",
                statusCode: StatusCodes.Status400BadRequest)
            : (await sender.Send(new ListExportsQuery(chosen, page, pageSize), ct)).ToOkResult();
}

/// <summary>GET /posts/{postId}: one post's export state and the breaking news sent of it.</summary>
public sealed class GetExport : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/posts/{postId:int}", HandleAsync)
            .RequirePermission(ReadersPermissions.Read)
            .WithName("Readers_GetExport")
            .WithSummary("One post's export state and the breaking news sent of it.");

    private static async Task<Results<Ok<ExportDetailDto>, ProblemHttpResult>> HandleAsync(int postId, ISender sender,
        CancellationToken ct) =>
        (await sender.Send(new GetExportQuery(postId), ct)).ToOkResult();
}

/// <summary>POST /posts/{postId}/export: queue one post again.</summary>
public sealed class ExportPost : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/posts/{postId:int}/export", HandleAsync)
            .RequirePermission(ReadersPermissions.Admin)
            .WithName("Readers_ExportPost")
            .WithSummary("Queue one post again. Only what Content serves as published is sent.");

    private static async Task<Results<Ok<ExportDto>, ProblemHttpResult>> HandleAsync(int postId, ISender sender, CancellationToken ct) =>
        (await sender.Send(new RequestExportCommand(postId), ct)).ToOkResult();
}

/// <summary>POST /posts/{postId}/breaking: send one published post to readers as breaking news.</summary>
public sealed class SendBreaking : IEndpoint
{
    /// <summary>The request body: which of the post's public languages.</summary>
    public sealed record BreakingRequest(string Culture);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/posts/{postId:int}/breaking", HandleAsync)
            .RequirePermission(ReadersPermissions.SendBreaking)
            .WithName("Readers_SendBreaking")
            .WithSummary("Send one published post to readers as breaking news. Only a person does this: nothing sends it by itself.");

    private static async Task<Results<Ok<BreakingDto>, ProblemHttpResult>> HandleAsync(int postId, BreakingRequest request,
        ISender sender, CancellationToken ct) =>
        (await sender.Send(new SendBreakingCommand(postId, request.Culture), ct)).ToOkResult();
}

/// <summary>POST /resync: send every published post again.</summary>
public sealed class StartResync : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPost("/resync", HandleAsync)
            .RequirePermission(ReadersPermissions.Admin)
            .WithName("Readers_StartResync")
            .WithSummary("Send every published post of the tenant again, a few at a time.");

    private static async Task<Results<Ok<ResyncDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new StartResyncCommand(), ct)).ToOkResult();
}
