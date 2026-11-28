namespace soft.square.net.WebApi.Modules.Readers.Core.BreakingAggregate;

/// <summary>One "Send as breaking": who sent which published post in which culture (aggregate root; kept as the record).</summary>
public sealed class BreakingSend : AggregateRoot<int>, ITenantOwned
{
    private BreakingSend() { } // EF Core

    public BreakingSend(Guid sendId, int postId, string publicId, string culture, string title, string url, string sentById,
        string sentBy, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(sentById)) throw new DomainException("A breaking send needs its sender.");
        SendId = sendId;
        PostId = postId;
        PublicId = publicId;
        Culture = culture;
        Title = title;
        Url = url;
        SentById = sentById;
        SentBy = sentBy;
        SentAt = now;
    }

    public string TenantId { get; set; } = "";
    /// <summary>The id the event carries.</summary>
    public Guid SendId { get; private set; }
    public int PostId { get; private set; }
    public string PublicId { get; private set; } = "";
    public string Culture { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string Url { get; private set; } = "";
    /// <summary>The sender's user id; it never leaves the deployment.</summary>
    public string SentById { get; private set; } = "";
    /// <summary>The sender's display name, which the event carries.</summary>
    public string SentBy { get; private set; } = "";
    public DateTimeOffset SentAt { get; private set; }
}

/// <summary>The sends of one post, newest first.</summary>
public sealed class BreakingSendsOfPostSpec : Specification<BreakingSend>
{
    public BreakingSendsOfPostSpec(int postId) => Query.Where(s => s.PostId == postId).OrderByDescending(s => s.Id).Take(20).AsNoTracking();
}
