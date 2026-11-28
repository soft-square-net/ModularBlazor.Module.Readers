using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.ResyncAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Export;

/// <summary>Why a resync could not read Content's feed; the pages word it.</summary>
public static class ResyncProblems
{
    /// <summary>The service client may not read the feed (it needs <c>content.events</c> for the whole tenant).</summary>
    public const string Denied = "denied";

    /// <summary>Content did not answer; the scan goes on later.</summary>
    public const string Unavailable = "unavailable";
}

/// <summary>
/// One step of a running resync: one page of Content's event feed, queueing every post that was ever published. The queue
/// then exports them a few at a time, and each is checked like any other export.
/// </summary>
public sealed class ResyncScanner(IReadersStore store, IContentRecords records, IOptions<ReadersOptions> options, TimeProvider clock)
{
    public async Task StepAsync(CancellationToken ct)
    {
        if (await store.ResyncAsync(ct) is not { Scanning: true } run) return;

        SourceAnswer<FeedSlice> answer;
        try
        {
            answer = await records.ReadFeedAsync(run.Cursor, Math.Clamp(options.Value.ResyncFeedPageSize, 1, 500), ct);
        }
        catch (SourceUnavailableException)
        {
            if (run.Problem != ResyncProblems.Unavailable)
            {
                run.Fail(ResyncProblems.Unavailable, final: false, clock.GetUtcNow());
                await store.SaveAsync(ct);
            }
            return;
        }

        if (answer.Value is not { } slice)
        {
            run.Fail(ResyncProblems.Denied, final: true, clock.GetUtcNow());
            await store.SaveAsync(ct);
            return;
        }

        var published = slice.Events
            .Where(e => e.Type == "post.state-changed" && e.PostState == "Published" && e.PostId > 0)
            .Select(e => e.PostId!.Value)
            .Distinct();
        var queued = 0;
        foreach (var postId in published)
            if (await QueueAsync(store, run, postId, clock.GetUtcNow(), ct)) queued++;

        run.Add(queued);
        run.Advance(slice.Last, slice.More && slice.Last > run.Cursor, clock.GetUtcNow());
        await store.SaveAsync(ct);
    }

    /// <summary>Queues a post unless it was already queued (by this run or by an event) since the run started.</summary>
    private static async Task<bool> QueueAsync(IReadersStore store, ResyncRun run, int postId, DateTimeOffset now, CancellationToken ct)
    {
        var row = await store.FindExportAsync(postId, ct);
        if (row is null)
        {
            row = new PostExport(postId, now);
            store.Add(row);
        }
        else if (row.Pending || row.RequestedAt >= run.StartedAt) return false;
        row.Request(ExportPriority.Resync, now);
        return true;
    }
}
