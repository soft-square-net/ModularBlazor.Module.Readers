using soft.square.net.WebApi.Modules.Readers.Core.BreakingAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.ResyncAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.SiteAggregate;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

/// <summary>
/// The module's tenant data for the writes that must commit together with their integration events: nothing here saves
/// but <see cref="SaveAsync"/>. An event handler never calls it (the platform saves, with the inbox row).
/// </summary>
public interface IReadersStore
{
    /// <summary>The post's export row, tracked; also one added and not yet saved.</summary>
    Task<PostExport?> FindExportAsync(int postId, CancellationToken ct);

    /// <summary>Every post last sent as published, tracked.</summary>
    Task<IReadOnlyList<PostExport>> PublishedExportsAsync(CancellationToken ct);

    /// <summary>The tenant's site settings, tracked; null until they are first saved.</summary>
    Task<SiteSettings?> SiteAsync(CancellationToken ct);

    /// <summary>The tenant's latest resync, tracked; null when there was none.</summary>
    Task<ResyncRun?> ResyncAsync(CancellationToken ct);

    void Add(PostExport export);
    void Add(SiteSettings settings);
    void Add(ResyncRun run);
    void Add(BreakingSend send);

    /// <summary>Saves everything changed, with the outbox rows of the events published, in one transaction.</summary>
    Task SaveAsync(CancellationToken ct);
}
