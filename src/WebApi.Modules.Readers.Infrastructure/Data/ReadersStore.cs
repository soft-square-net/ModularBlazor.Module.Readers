using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.Readers.Core.BreakingAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.ResyncAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.SiteAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.Infrastructure.Data;

/// <summary><see cref="IReadersStore"/> over the scope's DbContext, which the integration outbox writes to as well.</summary>
public sealed class ReadersStore(ReadersDbContext db) : IReadersStore
{
    public async Task<PostExport?> FindExportAsync(int postId, CancellationToken ct) =>
        db.Set<PostExport>().Local.FirstOrDefault(e => e.PostId == postId)
        ?? await db.Set<PostExport>().FirstOrDefaultAsync(e => e.PostId == postId, ct);

    public async Task<IReadOnlyList<PostExport>> PublishedExportsAsync(CancellationToken ct) =>
        await db.Set<PostExport>().Where(e => e.Status == ExportStatus.Published).ToListAsync(ct);

    public async Task<SiteSettings?> SiteAsync(CancellationToken ct) =>
        db.Set<SiteSettings>().Local.FirstOrDefault() ?? await db.Set<SiteSettings>().FirstOrDefaultAsync(ct);

    public async Task<ResyncRun?> ResyncAsync(CancellationToken ct) =>
        db.Set<ResyncRun>().Local.FirstOrDefault() ?? await db.Set<ResyncRun>().FirstOrDefaultAsync(ct);

    public void Add(PostExport export) => db.Add(export);
    public void Add(SiteSettings settings) => db.Add(settings);
    public void Add(ResyncRun run) => db.Add(run);
    public void Add(BreakingSend send) => db.Add(send);

    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
