using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.Infrastructure.Http;

/// <summary>
/// The names the other modules own, over their HTTP APIs: DynamicFields (field versions, which never change once
/// published, so they are kept for a day), Keywords, Taxonomies and Organization.
/// </summary>
public sealed class NamesHttp(ModuleGateway gateway, IMemoryCache cache, ITenantContext tenant) : INameSources
{
    private static readonly string[] Kinds =
        ["Text", "RichText", "Integer", "Decimal", "Boolean", "Date", "DateTime", "Url", "Choice", "Asset", "Keyword", "Term", "Lookup"];

    private sealed record PropertyWire(string Key, JsonElement Kind, string? SchemaProperty);
    private sealed record SnapshotWire(string Key, int Version, List<PropertyWire>? Properties);
    private sealed record VersionWire(SnapshotWire? Field);

    public async Task<SourceAnswer<FieldShape>> FieldAsync(string key, int version, CancellationToken ct)
    {
        var cacheKey = (tenant.TenantId, key, version);
        if (cache.TryGetValue(cacheKey, out FieldShape? hit)) return SourceAnswer<FieldShape>.Ok(hit!);

        var answer = await gateway.GetAsync<VersionWire>("DynamicFields",
            $"/api/dynamicfields/fields/{Uri.EscapeDataString(key)}/versions/{version}", ct);
        if (answer.Value?.Field is not { } field)
            return new(answer.Status == SourceStatus.Ok ? SourceStatus.NotFound : answer.Status);

        var shape = new FieldShape(field.Key, field.Version,
            [.. (field.Properties ?? []).Select(p => new FieldValue(p.Key, Kind(p.Kind), p.SchemaProperty))]);
        cache.Set(cacheKey, shape, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(1), Size = 1 });
        return SourceAnswer<FieldShape>.Ok(shape);
    }

    /// <summary>A property kind, written as its name or its number.</summary>
    private static string Kind(JsonElement kind) => kind.ValueKind switch
    {
        JsonValueKind.String => Kinds.FirstOrDefault(k => k.Equals(kind.GetString(), StringComparison.OrdinalIgnoreCase)) ?? "Text",
        JsonValueKind.Number when kind.TryGetInt32(out var n) && n >= 0 && n < Kinds.Length => Kinds[n],
        _ => "Text"
    };

    private sealed record ConceptWire(int Id, string? Name);

    public async Task<SourceAnswer<IReadOnlyDictionary<int, string>>> KeywordLabelsAsync(IReadOnlyCollection<int> ids, string language,
        CancellationToken ct)
    {
        var answer = await gateway.GetAsync<List<ConceptWire>>("Keywords",
            $"/api/keywords/concepts/lookup?{Query(ids)}&language={Uri.EscapeDataString(language)}", ct);
        return answer.Value is { } list ? Names(list.Select(c => (c.Id, c.Name))) : new(answer.Status);
    }

    private sealed record TermWire(int Id, string? Name);

    public async Task<SourceAnswer<IReadOnlyDictionary<int, string>>> TermNamesAsync(IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        var answer = await gateway.GetAsync<List<TermWire>>("Taxonomies", $"/api/taxonomies/terms/lookup?{Query(ids)}", ct);
        return answer.Value is { } list ? Names(list.Select(t => (t.Id, t.Name))) : new(answer.Status);
    }

    private sealed record UnitWire(string? NameEn, string? NameAr);

    public async Task<SourceAnswer<LocalName>> UnitNameAsync(Guid unitId, CancellationToken ct)
    {
        var answer = await gateway.GetAsync<UnitWire>("Organization", $"/api/organization/local/units/{unitId:D}", ct);
        if (answer.Value is not { } unit) return new(answer.Status);
        var first = !string.IsNullOrWhiteSpace(unit.NameEn) ? unit.NameEn : unit.NameAr;
        return string.IsNullOrWhiteSpace(first)
            ? SourceAnswer<LocalName>.NotFound
            : SourceAnswer<LocalName>.Ok(new LocalName(first, unit.NameEn, unit.NameAr));
    }

    private sealed record LabelWire(string? Language, string? Text, JsonElement Kind);
    private sealed record RelatedWire(int Id);
    private sealed record FullConceptWire(int Id, JsonElement Status, List<LabelWire>? Labels, List<RelatedWire>? Related);

    /// <summary>Keywords' <c>GET /concepts/{id}</c> for each id (a post has few); one not found is left out.</summary>
    public async Task<SourceAnswer<IReadOnlyList<ConceptLabelsSource>>> ConceptsAsync(IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        var result = new List<ConceptLabelsSource>();
        foreach (var id in ids.Distinct())
        {
            var answer = await gateway.GetAsync<FullConceptWire>("Keywords", $"/api/keywords/concepts/{id}", ct);
            if (answer.Status == SourceStatus.Denied) return new(SourceStatus.Denied);
            if (answer.Value is not { } concept) continue;
            result.Add(new ConceptLabelsSource(concept.Id, Named(concept.Status, ["Active", "Retired"]) == "Retired",
                [.. (concept.Labels ?? []).Where(l => !string.IsNullOrWhiteSpace(l.Language) && !string.IsNullOrWhiteSpace(l.Text))
                    .Select(l => new ConceptLabelSource(l.Language!, l.Text!, Named(l.Kind, ["Preferred", "Alternate", "Hidden"])))],
                [.. (concept.Related ?? []).Select(r => r.Id)]));
        }
        return SourceAnswer<IReadOnlyList<ConceptLabelsSource>>.Ok(result);
    }

    /// <summary>An enum value written as its name or its number; the first name when unknown.</summary>
    private static string Named(JsonElement value, string[] names) => value.ValueKind switch
    {
        JsonValueKind.String => names.FirstOrDefault(n => n.Equals(value.GetString(), StringComparison.OrdinalIgnoreCase)) ?? names[0],
        JsonValueKind.Number when value.TryGetInt32(out var n) && n >= 0 && n < names.Length => names[n],
        _ => names[0]
    };

    private static string Query(IEnumerable<int> ids) => string.Join('&', ids.Select(id => $"ids={id}"));

    private static SourceAnswer<IReadOnlyDictionary<int, string>> Names(IEnumerable<(int Id, string? Name)> items) =>
        SourceAnswer<IReadOnlyDictionary<int, string>>.Ok(items.Where(i => !string.IsNullOrWhiteSpace(i.Name))
            .DistinctBy(i => i.Id).ToDictionary(i => i.Id, i => i.Name!));
}
