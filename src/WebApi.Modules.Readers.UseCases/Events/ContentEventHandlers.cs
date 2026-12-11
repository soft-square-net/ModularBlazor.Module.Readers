using System.Text.Json;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases.Contract;
using soft.square.net.WebApi.Modules.Readers.UseCases.Export;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Events;

// These only queue the post (they never export, and never save: the platform saves their changes with the inbox row).
// An event may be late or repeated, so what it says never decides what is sent; the exporter asks Content again.

/// <summary><c>content.post-state-changed.v1</c> and <c>content.post-changed.v1</c>.</summary>
public sealed class PostEventHandler(IReadersStore store, TimeProvider clock) : IIntegrationEventHandler
{
    private sealed record Data(int? PostId, string? PostState);

    // States a post can be in while an earlier version of it is public.
    private static readonly string[] MayBePublic = ["AwaitingDeskReapproval", "Approved", "Scheduled", "Returned"];

    public async Task HandleAsync(IntegrationEnvelope envelope, CancellationToken ct)
    {
        var data = envelope.Data.Deserialize<Data>(JsonSerializerOptions.Web);
        if (data?.PostId is not { } postId || postId <= 0) return;

        var row = await store.FindExportAsync(postId, ct);
        var wanted = data.PostState == "Published"
            || (row is null
                // A post this module has not seen, which may have been published before it was installed.
                ? MayBePublic.Contains(data.PostState)
                : row.Status == ExportStatus.Published || row.Pending);

        if (row is null)
        {
            if (!wanted) return;
            row = new PostExport(postId, clock.GetUtcNow());
            store.Add(row);
        }
        row.MoveTo(UnitOf(envelope.UnitPath));
        if (wanted) row.Request(ExportPriority.Event, clock.GetUtcNow());
    }

    /// <summary>The unit a unit path ends in.</summary>
    public static Guid? UnitOf(string? unitPath) =>
        Guid.TryParse(unitPath?.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault(), out var id) ? id : null;
}

/// <summary><c>content.post-categories-changed.v1</c> and <c>content.post-unit-changed.v1</c>: how a post is filed.</summary>
public sealed class PostFiledHandler(IReadersStore store, TimeProvider clock) : IIntegrationEventHandler
{
    private sealed record Data(int PostId, string? PublicId, IReadOnlyList<string>? Categories, Guid? UnitId);

    public async Task HandleAsync(IntegrationEnvelope envelope, CancellationToken ct)
    {
        var data = envelope.Data.Deserialize<Data>(JsonSerializerOptions.Web);
        if (data is null || await store.FindExportAsync(data.PostId, ct) is not { } row) return;

        row.File(data.PublicId, data.Categories is null ? null : CategoryIds.Write(data.Categories));
        row.MoveTo(data.UnitId);
        if (row.Status == ExportStatus.Published || row.Pending) row.Request(ExportPriority.Event, clock.GetUtcNow());
    }
}

/// <summary>
/// <c>content.post-published.v1</c> and <c>content.post-updated.v1</c>: a post went live, or what readers get of it changed
/// (also a translation). Of the event only the filing and the old addresses are kept; its user ids are not read.
/// </summary>
public sealed class PostLiveHandler(IReadersStore store, TimeProvider clock) : IIntegrationEventHandler
{
    private sealed record Data(int PostId, string? PublicId, int Version, IReadOnlyList<string>? Categories, Guid? UnitId,
        IReadOnlyList<OldAddress>? RedirectsFrom);

    public async Task HandleAsync(IntegrationEnvelope envelope, CancellationToken ct)
    {
        var data = envelope.Data.Deserialize<Data>(JsonSerializerOptions.Web);
        if (data is null || data.PostId <= 0) return;

        var row = await store.FindExportAsync(data.PostId, ct);
        if (row is null)
        {
            row = new PostExport(data.PostId, clock.GetUtcNow());
            store.Add(row);
        }
        if (row.AnnounceLive(data.Version, Redirects.Write(data.RedirectsFrom ?? [])))
        {
            row.File(data.PublicId, data.Categories is null ? null : CategoryIds.Write(data.Categories));
            row.MoveTo(data.UnitId);
        }
        // Even an old announcement is a reason to look: the export asks Content what is public now.
        row.Request(ExportPriority.Event, clock.GetUtcNow());
    }
}

/// <summary><c>content.post-unpublished.v1</c>: why a post left the public side.</summary>
public sealed class PostRemovedHandler(IReadersStore store, TimeProvider clock) : IIntegrationEventHandler
{
    private sealed record Data(int PostId, int Version, string? Reason);

    private static readonly string[] Reasons = [DocumentRemoved.Unpublished, DocumentRemoved.Takedown, DocumentRemoved.Deleted];

    public async Task HandleAsync(IntegrationEnvelope envelope, CancellationToken ct)
    {
        var data = envelope.Data.Deserialize<Data>(JsonSerializerOptions.Web);
        // A post this module never saw has nothing on the public side.
        if (data is null || await store.FindExportAsync(data.PostId, ct) is not { } row) return;

        if (!row.AnnounceRemoval(data.Version, Reasons.Contains(data.Reason) ? data.Reason! : DocumentRemoved.Unpublished)) return;
        if (row.Status is ExportStatus.Published or ExportStatus.Removed || row.Pending)
            row.Request(ExportPriority.Event, clock.GetUtcNow());
    }
}

/// <summary>
/// <c>contentdesigner.design-published.v1</c>: the rendered pages of a post changed. The export is what this module keeps of
/// them (the Mobile page, whatever <c>outputs</c> says), so a post that is public is exported again; the event's data is not
/// trusted, the export asks ContentDesigner again (a design may be published before the post is, or outlive it).
/// </summary>
public sealed class DesignPublishedHandler(IReadersStore store, TimeProvider clock) : IIntegrationEventHandler
{
    // outputs is read by no one here: a design with a page per view and a responsive one both change the same stored page.
    private sealed record Data(int PostId, string? PublicId, IReadOnlyList<string>? Outputs);

    public async Task HandleAsync(IntegrationEnvelope envelope, CancellationToken ct)
    {
        var data = envelope.Data.Deserialize<Data>(JsonSerializerOptions.Web);
        if (data is null || data.PostId <= 0 || await store.FindExportAsync(data.PostId, ct) is not { } row) return;
        if (row.Status is ExportStatus.Published || row.Pending) row.Request(ExportPriority.Event, clock.GetUtcNow());
    }
}
