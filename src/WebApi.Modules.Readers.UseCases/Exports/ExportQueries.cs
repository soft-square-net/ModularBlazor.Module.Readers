using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Readers.Core.BreakingAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.ResyncAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.SiteAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases.Export;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Exports;

internal static class ExportMapping
{
    public static ExportDto ToDto(this PostExport e) => new(
        e.PostId, e.PublicId, e.Status.ToString(), e.Title, e.Permalink, [.. CultureStates.Read(e.CulturesJson).Keys.Order()],
        e.LastExportedAt, e.Pending, e.Pending && e.Priority == ExportPriority.Resync, e.Attempts,
        e.Pending ? e.NextAttemptAt : null, e.LastError, e.Warnings);

    public static BreakingDto ToDto(this BreakingSend s) =>
        new(s.SendId.ToString("N"), s.Culture, s.Title, s.Url, s.SentAt, s.SentBy);
}

public sealed record GetStatusQuery : IQuery<Result<StatusDto>>;

public sealed class GetStatusHandler(
    IReadersStore store, IReadRepository<PostExport> exports, IReadRepository<SiteSettings> sites, IAccessScopes access)
    : IQueryHandler<GetStatusQuery, Result<StatusDto>>
{
    public async ValueTask<Result<StatusDto>> Handle(GetStatusQuery query, CancellationToken ct)
    {
        Task<int> CountAsync(ExportFilter filter) => exports.CountAsync(new ExportCountSpec(filter), ct);

        var configured = await sites.AnyAsync(ct);
        var published = await CountAsync(ExportFilter.Published);
        var removed = await CountAsync(ExportFilter.Removed);
        var pending = await CountAsync(ExportFilter.Pending);
        var failing = await CountAsync(ExportFilter.Failing);
        var run = await store.ResyncAsync(ct);
        return new StatusDto(configured, published, removed, pending, failing,
            run is null ? null : await ResyncStatus.OfAsync(run, exports, ct),
            await access.IsTenantWideAsync(ReadersPermissions.Admin, ct),
            await access.IsTenantWideAsync(ReadersPermissions.SendBreaking, ct));
    }
}

internal static class ResyncStatus
{
    public static async Task<ResyncDto> OfAsync(ResyncRun run, IReadRepository<PostExport> exports, CancellationToken ct) =>
        new(run.StartedAt, run.Scanning, run.ScanFinishedAt, run.Queued,
            await exports.CountAsync(new ResyncWaitingSpec(), ct), run.Problem);
}

public sealed record ListExportsQuery(ExportFilter Filter, int Page, int PageSize) : IQuery<Result<ExportPageDto>>;

public sealed class ListExportsHandler(IReadRepository<PostExport> exports, IOptions<ReadersOptions> options)
    : IQueryHandler<ListExportsQuery, Result<ExportPageDto>>
{
    public async ValueTask<Result<ExportPageDto>> Handle(ListExportsQuery query, CancellationToken ct)
    {
        var size = Math.Clamp(query.PageSize <= 0 ? 25 : query.PageSize, 1, Math.Max(1, options.Value.MaxPageSize));
        var page = Math.Clamp(query.Page, 1, 1_000_000);
        var items = await exports.ListAsync(new ExportListSpec(query.Filter, (page - 1) * size, size), ct);
        var total = await exports.CountAsync(new ExportCountSpec(query.Filter), ct);
        return new ExportPageDto([.. items.Select(e => e.ToDto())], total, page, size);
    }
}

public sealed record GetExportQuery(int PostId) : IQuery<Result<ExportDetailDto>>;

public sealed class GetExportHandler(IReadRepository<PostExport> exports, IReadRepository<BreakingSend> sends)
    : IQueryHandler<GetExportQuery, Result<ExportDetailDto>>
{
    public async ValueTask<Result<ExportDetailDto>> Handle(GetExportQuery query, CancellationToken ct)
    {
        if (await exports.FirstOrDefaultAsync(new PostExportByPostIdSpec(query.PostId), ct) is not { } row)
            return Result<ExportDetailDto>.NotFound("This post has not been exported.");
        var breaking = await sends.ListAsync(new BreakingSendsOfPostSpec(query.PostId), ct);
        return new ExportDetailDto(row.ToDto(), [.. breaking.Select(s => s.ToDto())]);
    }
}
