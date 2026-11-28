namespace soft.square.net.WebApi.Modules.Readers.UseCases.Exports;

/// <summary>The latest resync. <see cref="Problem"/>: <c>denied</c> or <c>unavailable</c>, or null.</summary>
public sealed record ResyncDto(DateTimeOffset StartedAt, bool Scanning, DateTimeOffset? ScanFinishedAt, int Queued, int Waiting, string? Problem);

/// <summary>
/// The export at a glance, with what the caller may do. <see cref="SiteConfigured"/> false: nothing is exported yet.
/// </summary>
public sealed record StatusDto(bool SiteConfigured, int Published, int Removed, int Pending, int Failing, ResyncDto? Resync,
    bool CanAdminister, bool CanSendBreaking);

/// <summary>One post's export state. Titles and addresses are those of the published post.</summary>
public sealed record ExportDto(int PostId, string? PublicId, string Status, string? Title, string? Permalink,
    IReadOnlyList<string> Cultures, DateTimeOffset? LastExportedAt, bool Pending, bool Resync, int Attempts,
    DateTimeOffset? NextAttemptAt, string? LastError, string? Warnings);

public sealed record ExportPageDto(IReadOnlyList<ExportDto> Items, int Total, int Page, int PageSize);

public sealed record BreakingDto(string Id, string Culture, string Title, string Url, DateTimeOffset SentAt, string SentBy);

public sealed record ExportDetailDto(ExportDto Export, IReadOnlyList<BreakingDto> Breaking);
