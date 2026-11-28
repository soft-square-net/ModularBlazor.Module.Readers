namespace soft.square.net.WebApi.Modules.Readers.Core.ResyncAggregate;

/// <summary>
/// The tenant's latest resync (one row per tenant, aggregate root). Its start queues every post the module has sent as
/// published; then Content's event feed is read from the beginning to queue every post that was ever published. Each
/// queued post is checked again when it is exported, so one that is no longer public is not sent.
/// </summary>
public sealed class ResyncRun : AggregateRoot<int>, ITenantOwned
{
    private const int ProblemLength = 1000;

    private ResyncRun() { } // EF Core

    public ResyncRun(string by, DateTimeOffset now) => Start(by, now);

    public string TenantId { get; set; } = "";
    public string StartedBy { get; private set; } = "";
    public DateTimeOffset StartedAt { get; private set; }
    /// <summary>The last feed event read.</summary>
    public long Cursor { get; private set; }
    /// <summary>How many posts were queued.</summary>
    public int Queued { get; private set; }
    public bool Scanning { get; private set; }
    public DateTimeOffset? ScanFinishedAt { get; private set; }
    /// <summary>Why Content's feed could not be read; null when it could.</summary>
    public string? Problem { get; private set; }
    public int Token { get; private set; }

    public void Start(string by, DateTimeOffset now)
    {
        if (Scanning) throw new DomainException("A resync is already running.");
        StartedBy = by;
        StartedAt = now;
        Cursor = 0;
        Queued = 0;
        Scanning = true;
        ScanFinishedAt = null;
        Problem = null;
        Token++;
    }

    public void Add(int queued)
    {
        Queued += queued;
        Token++;
    }

    public void Advance(long cursor, bool more, DateTimeOffset now)
    {
        Cursor = cursor;
        Problem = null;
        Token++;
        if (!more) Finish(now);
    }

    /// <summary>The feed could not be read; <paramref name="final"/> ends the scan (it never will be allowed to).</summary>
    public void Fail(string problem, bool final, DateTimeOffset now)
    {
        Problem = problem.Length <= ProblemLength ? problem : problem[..ProblemLength];
        Token++;
        if (final) Finish(now);
    }

    private void Finish(DateTimeOffset now)
    {
        Scanning = false;
        ScanFinishedAt = now;
    }
}
