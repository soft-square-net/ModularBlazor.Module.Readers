using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Export;

/// <summary>What one export has read so far (a name is asked once for all cultures) and what it had to leave out.</summary>
internal sealed class ExportContext(string tenantId, string publicId)
{
    private readonly SortedSet<string> _warnings = new(StringComparer.Ordinal);

    public string TenantId { get; } = tenantId;
    public string PublicId { get; } = publicId;

    public Dictionary<(string Key, int Version), FieldShape?> Fields { get; } = [];
    public Dictionary<Guid, string?> PublicUrls { get; } = [];
    public Dictionary<Guid, IReadOnlyList<Contract.ImageSize>?> Sizes { get; } = [];

    public IReadOnlyDictionary<string, LocalName>? CategoryNames { get; set; }
    public bool UnitRead { get; set; }
    public LocalName? UnitName { get; set; }

    public void Warn(string warning) => _warnings.Add(warning);

    public string? Warnings => _warnings.Count == 0 ? null : string.Join(" ", _warnings);
}
