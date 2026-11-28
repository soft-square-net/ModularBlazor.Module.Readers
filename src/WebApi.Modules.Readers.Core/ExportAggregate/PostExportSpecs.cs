namespace soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;

public sealed class PostExportByPostIdSpec : SingleResultSpecification<PostExport>
{
    public PostExportByPostIdSpec(int postId) => Query.Where(e => e.PostId == postId);
}

/// <summary>The queue's next posts of one priority that are due, longest waiting first.</summary>
public sealed class DueExportsSpec : Specification<PostExport>
{
    public DueExportsSpec(ExportPriority priority, DateTimeOffset now, int take) => Query
        .Where(e => e.Pending && e.Priority == priority && e.NextAttemptAt <= now)
        .OrderBy(e => e.NextAttemptAt).ThenBy(e => e.Id)
        .Take(take)
        .AsNoTracking();
}

/// <summary>The posts last sent as published.</summary>
public sealed class PublishedExportsSpec : Specification<PostExport>
{
    public PublishedExportsSpec() => Query.Where(e => e.Status == ExportStatus.Published);
}

/// <summary>The posts a resync still has to send.</summary>
public sealed class ResyncWaitingSpec : Specification<PostExport>
{
    public ResyncWaitingSpec() => Query.Where(e => e.Pending && e.Priority == ExportPriority.Resync);
}

/// <summary>A published post of one section, if there is any.</summary>
public sealed class ExportOfUnitSpec : Specification<PostExport>
{
    public ExportOfUnitSpec(Guid unitId) => Query.Where(e => e.UnitId == unitId && e.Status == ExportStatus.Published).Take(1);
}

/// <summary>What the status page filters on.</summary>
public enum ExportFilter { All, Published, Removed, Pending, Failing }

public sealed class ExportListSpec : Specification<PostExport>
{
    public ExportListSpec(ExportFilter filter, int skip, int take)
    {
        Apply(Query, filter);
        Query.OrderByDescending(e => e.RequestedAt).ThenByDescending(e => e.Id).Skip(skip).Take(take).AsNoTracking();
    }

    internal static void Apply(ISpecificationBuilder<PostExport> query, ExportFilter filter)
    {
        if (filter == ExportFilter.Published) query.Where(e => e.Status == ExportStatus.Published);
        else if (filter == ExportFilter.Removed) query.Where(e => e.Status == ExportStatus.Removed);
        else if (filter == ExportFilter.Pending) query.Where(e => e.Pending);
        else if (filter == ExportFilter.Failing) query.Where(e => e.Pending && e.Attempts > 0);
    }
}

public sealed class ExportCountSpec : Specification<PostExport>
{
    public ExportCountSpec(ExportFilter filter) => ExportListSpec.Apply(Query, filter);
}
