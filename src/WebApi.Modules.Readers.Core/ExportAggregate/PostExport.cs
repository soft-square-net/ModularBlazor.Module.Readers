namespace soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;

/// <summary>What the cloud side was last told about a post.</summary>
public enum ExportStatus
{
    /// <summary>Nothing was looked at yet: the post waits for its first export.</summary>
    Waiting,
    /// <summary>The post was sent as published (one document per culture).</summary>
    Published,
    /// <summary>It was sent, then removed from the public side.</summary>
    Removed,
    /// <summary>It was looked at and has nothing published: nothing was ever sent.</summary>
    NotPublic
}

/// <summary>Why a post waits in the queue; a lower value is handled first.</summary>
public enum ExportPriority
{
    /// <summary>Something happened to the post, or someone asked for it.</summary>
    Event = 0,
    /// <summary>A resync of the whole tenant.</summary>
    Resync = 1
}

/// <summary>
/// The export state of one post (aggregate root), and its place in the export queue. Only published text is ever kept here.
/// <see cref="Token"/> is a concurrency token bumped by every change: a post that is queued again while it is being
/// exported makes that export's save fail, so nothing older than the newest request is ever sent after it.
/// </summary>
public sealed class PostExport : AggregateRoot<int>, ITenantOwned
{
    public const int PublicIdLength = 64;
    public const int TitleLength = 300;
    public const int PermalinkLength = 600;
    public const int TextLength = 1000;
    public const int ReasonLength = 16;

    private PostExport() { } // EF Core

    public PostExport(int postId, DateTimeOffset now)
    {
        if (postId <= 0) throw new DomainException("A post id is a positive number.");
        PostId = postId;
        RequestedAt = now;
        NextAttemptAt = now;
    }

    public string TenantId { get; set; } = "";
    public int PostId { get; private set; }
    public string? PublicId { get; private set; }
    public ExportStatus Status { get; private set; }
    /// <summary>The published title in the site's default culture (or the first exported one).</summary>
    public string? Title { get; private set; }
    public string? Permalink { get; private set; }
    /// <summary>The post's Organization unit, as its last event said; its section.</summary>
    public Guid? UnitId { get; private set; }
    /// <summary>The post's category ids, primary first, as last known; a JSON array.</summary>
    public string? CategoriesJson { get; private set; }
    /// <summary>The cultures last sent as published; JSON.</summary>
    public string? CulturesJson { get; private set; }
    /// <summary>The last <c>data.version</c> sent: strictly increasing per post.</summary>
    public long LastVersion { get; private set; }
    public DateTimeOffset? LastExportedAt { get; private set; }
    /// <summary>Content's post version of the newest publish or unpublish event taken in; older ones are dropped.</summary>
    public int AnnouncedVersion { get; private set; }
    /// <summary>The earlier addresses that redirect to the post, as Content last announced them; JSON.</summary>
    public string? RedirectsJson { get; private set; }
    /// <summary>Why Content last said the post left the public side; cleared when it is public again.</summary>
    public string? RemovalReason { get; private set; }
    /// <summary>The reason of the last removal of the whole post that was sent.</summary>
    public string? SentReason { get; private set; }

    public bool Pending { get; private set; }
    public ExportPriority Priority { get; private set; }
    public DateTimeOffset RequestedAt { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public int Attempts { get; private set; }
    /// <summary>Why the last attempt failed; cleared by a successful one.</summary>
    public string? LastError { get; private set; }
    /// <summary>What the last export had to leave out (a name it may not read, a file that is not public).</summary>
    public string? Warnings { get; private set; }
    public int Token { get; private set; }

    /// <summary>Puts the post in the queue (or moves it up: a waiting event is never demoted to a resync).</summary>
    public void Request(ExportPriority priority, DateTimeOffset now)
    {
        Priority = Pending && Priority < priority ? Priority : priority;
        Pending = true;
        RequestedAt = now;
        NextAttemptAt = now;
        Attempts = 0;
        Token++;
    }

    /// <summary>
    /// A person asked for the post again: a removal already sent is sent again too (the public side may have lost it).
    /// </summary>
    public void SendRemovalAgain()
    {
        SentReason = null;
        Token++;
    }

    /// <summary>
    /// Something was done with what the post has public (it was sent as breaking): of two such actions at once, one is
    /// refused.
    /// </summary>
    public void Touch() => Token++;

    /// <summary>How the post is filed, from its events or Content's answer. Null arguments keep what is known.</summary>
    public void File(string? publicId, string? categoriesJson)
    {
        if (publicId is { Length: > 0 and <= PublicIdLength }) PublicId = publicId;
        if (categoriesJson is not null) CategoriesJson = categoriesJson;
        Token++;
    }

    /// <summary>Content announced a live version. False: the announcement is older than one already taken in.</summary>
    public bool AnnounceLive(int postVersion, string redirectsJson)
    {
        if (postVersion < AnnouncedVersion) return false;
        AnnouncedVersion = postVersion;
        RedirectsJson = redirectsJson;
        RemovalReason = null;
        Token++;
        return true;
    }

    /// <summary>Content announced a removal. False: the announcement is older than one already taken in.</summary>
    public bool AnnounceRemoval(int postVersion, string reason)
    {
        if (postVersion < AnnouncedVersion) return false;
        AnnouncedVersion = postVersion;
        RemovalReason = Cut(reason, ReasonLength);
        Token++;
        return true;
    }

    /// <summary>The post's unit now (null: it is in none).</summary>
    public void MoveTo(Guid? unitId)
    {
        UnitId = unitId;
        Token++;
    }

    /// <summary>
    /// The version of an export that starts now: after every version sent before, and about the Unix time in
    /// milliseconds, so it stays ahead even if this module's data was lost. Take it before reading anything.
    /// </summary>
    public long NextVersion(DateTimeOffset now) => Math.Max(LastVersion + 1, now.ToUnixTimeMilliseconds());

    public void Exported(long version, string publicId, string culturesJson, string title, string permalink, string? warnings,
        DateTimeOffset now)
    {
        Sent(version, now);
        PublicId = publicId;
        CulturesJson = culturesJson;
        Title = Cut(title, TitleLength);
        Permalink = Cut(permalink, PermalinkLength);
        Status = ExportStatus.Published;
        RemovalReason = null;
        SentReason = null;
        Warnings = warnings is null ? null : Cut(warnings, TextLength);
        Done();
    }

    public void Removed(long version, string reason, DateTimeOffset now)
    {
        Sent(version, now);
        SentReason = Cut(reason, ReasonLength);
        CulturesJson = null;
        Status = ExportStatus.Removed;
        Warnings = null;
        Done();
    }

    /// <summary>Nothing to send: nothing of the post is public and nothing of it is on the public side.</summary>
    public void NothingToSend()
    {
        if (Status == ExportStatus.Waiting) Status = ExportStatus.NotPublic;
        Done();
    }

    /// <summary>A failed attempt: tried again later, after a delay that doubles up to a quarter of an hour.</summary>
    public void Failed(string error, DateTimeOffset now)
    {
        Attempts++;
        LastError = Cut(error, TextLength);
        var seconds = Math.Min(900, 5 * Math.Pow(2, Math.Min(Attempts - 1, 20)));
        NextAttemptAt = now.AddSeconds(seconds);
        Token++;
    }

    private void Sent(long version, DateTimeOffset now)
    {
        if (version <= LastVersion) throw new DomainException("An export's version must be newer than the last one sent.");
        LastVersion = version;
        LastExportedAt = now;
    }

    private void Done()
    {
        Pending = false;
        Attempts = 0;
        LastError = null;
        Token++;
    }

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];
}
