using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.ResyncAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases.Export;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Exports;

/// <summary>Queues one post again. Whether anything goes out is decided by the export, as always.</summary>
public sealed record RequestExportCommand(int PostId) : ICommand<Result<ExportDto>>;

public sealed class RequestExportHandler(IReadersStore store, IAccessScopes access, TimeProvider clock)
    : ICommandHandler<RequestExportCommand, Result<ExportDto>>
{
    public async ValueTask<Result<ExportDto>> Handle(RequestExportCommand command, CancellationToken ct)
    {
        if (!await access.IsTenantWideAsync(ReadersPermissions.Admin, ct))
            return Result<ExportDto>.Forbidden(AccessExtensions.TenantWideOnly);
        if (command.PostId <= 0) return Result<ExportDto>.Invalid(new ValidationError("A post id is a positive number."));
        if (await store.SiteAsync(ct) is null) return Result<ExportDto>.Conflict("Save the site settings first.");

        var row = await store.FindExportAsync(command.PostId, ct);
        if (row is null)
        {
            row = new PostExport(command.PostId, clock.GetUtcNow());
            store.Add(row);
        }
        row.SendRemovalAgain();
        row.Request(ExportPriority.Event, clock.GetUtcNow());
        await store.SaveAsync(ct);
        return row.ToDto();
    }
}

/// <summary>Sends every published post of the tenant again, a few at a time, and the published author records.</summary>
public sealed record StartResyncCommand : ICommand<Result<ResyncDto>>;

public sealed class StartResyncHandler(
    IReadersStore store, IReadRepository<PostExport> exports, AuthorExporter authors, IAccessScopes access, TimeProvider clock)
    : ICommandHandler<StartResyncCommand, Result<ResyncDto>>
{
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(1);

    public async ValueTask<Result<ResyncDto>> Handle(StartResyncCommand command, CancellationToken ct)
    {
        if (!await access.IsTenantWideAsync(ReadersPermissions.Admin, ct))
            return Result<ResyncDto>.Forbidden(AccessExtensions.TenantWideOnly);
        if (access.UserId is not { } user) return Result<ResyncDto>.Unauthorized();
        if (await store.SiteAsync(ct) is not { } site) return Result<ResyncDto>.Conflict("Save the site settings first.");

        var now = clock.GetUtcNow();
        var run = await store.ResyncAsync(ct);
        if (run is not null)
        {
            if (run.Scanning || await exports.AnyAsync(new ResyncWaitingSpec(), ct))
                return Result<ResyncDto>.Conflict("A resync is still running.");
            if (now - run.StartedAt < Pause)
                return Result<ResyncDto>.Conflict("A resync was just started; wait a minute.");
            run.Start(user, now);
        }
        else
        {
            run = new ResyncRun(user, now);
            store.Add(run);
        }

        // What is public now is queued at once; the feed scan then finds anything this module never saw.
        var published = await store.PublishedExportsAsync(ct);
        var queued = 0;
        foreach (var row in published.Where(r => !r.Pending))
        {
            row.Request(ExportPriority.Resync, now);
            queued++;
        }
        run.Add(queued);
        try
        {
            await authors.SendAllAsync(site.Values, ct);
        }
        catch (SourceUnavailableException)
        {
            // Content is away, or one without author records: the posts go anyway, with the names they carry.
        }
        await store.SaveAsync(ct);
        return await ResyncStatus.OfAsync(run, exports, ct);
    }
}
