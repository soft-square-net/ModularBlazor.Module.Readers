using soft.square.net.WebApi.Modules.Readers.Core.SiteAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.Infrastructure.Http;

/// <summary>
/// The tenant's formats over the other modules' APIs: Content's post kinds (<c>/api/content/kinds</c>), then each kind's
/// displays in DynamicFields (<c>/api/dynamicfields/fields/{kind}/displays</c>), keeping the published <c>full-*</c> ones.
/// </summary>
public sealed class FormatsHttp(ModuleGateway gateway) : IFormatSources
{
    /// <summary>At most this many kinds are asked, one call each.</summary>
    public const int MaxKinds = 50;

    private sealed record KindWire(string? Key);
    private sealed record DisplayWire(string? Key, Dictionary<string, string>? Title, int LatestRevision);

    public async Task<SourceAnswer<IReadOnlyList<FormatChoice>>> FormatsAsync(CancellationToken ct)
    {
        var kinds = await gateway.GetAsync<List<KindWire>>("Content", "/api/content/kinds", ct);
        if (kinds.Value is not { } list) return new(kinds.Status);

        var found = new List<(string Kind, string Key, IReadOnlyDictionary<string, string> Title)>();
        foreach (var kind in list.Select(k => k.Key).OfType<string>().Where(k => k.Length > 0).Distinct(StringComparer.Ordinal).Take(MaxKinds))
        {
            var displays = await gateway.GetAsync<List<DisplayWire>>("DynamicFields",
                $"/api/dynamicfields/fields/{Uri.EscapeDataString(kind)}/displays", ct);
            if (displays.Status == SourceStatus.Denied) return new(SourceStatus.Denied);
            foreach (var d in displays.Value ?? [])
                if (d.Key is { } key && key != "full" && FormatValues.IsKey(key) && d.LatestRevision > 0)
                    found.Add((kind, key, d.Title ?? new Dictionary<string, string>()));
        }
        return SourceAnswer<IReadOnlyList<FormatChoice>>.Ok(Merge(found));
    }

    /// <summary>One entry per key, in key order: the first title met, and every kind that has it.</summary>
    public static IReadOnlyList<FormatChoice> Merge(IEnumerable<(string Kind, string Key, IReadOnlyDictionary<string, string> Title)> found) =>
        [.. found.GroupBy(f => f.Key, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new FormatChoice(g.Key, g.FirstOrDefault(f => f.Title.Count > 0).Title ?? new Dictionary<string, string>(),
                [.. g.Select(f => f.Kind).Distinct(StringComparer.Ordinal)]))];
}
