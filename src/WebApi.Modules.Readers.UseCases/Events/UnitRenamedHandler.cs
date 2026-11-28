using System.Text.Json;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases.Contract;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Events;

/// <summary>
/// <c>org.unit-updated.v1</c>: a unit that is a section of something public is renamed on the public side. Other units'
/// names never leave the deployment.
/// </summary>
public sealed class UnitRenamedHandler(IReadersStore store, IReadRepository<PostExport> exports, IIntegrationEvents events)
    : IIntegrationEventHandler
{
    private sealed record Unit(Guid UnitId, string? NameEn, string? NameAr);

    private sealed record Data(Unit? Unit);

    public async Task HandleAsync(IntegrationEnvelope envelope, CancellationToken ct)
    {
        var unit = envelope.Data.Deserialize<Data>(JsonSerializerOptions.Web)?.Unit;
        if (unit is null || await store.SiteAsync(ct) is null) return;
        if (!await exports.AnyAsync(new ExportOfUnitSpec(unit.UnitId), ct)) return;

        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(unit.NameEn)) names["en"] = unit.NameEn;
        if (!string.IsNullOrWhiteSpace(unit.NameAr)) names["ar"] = unit.NameAr;
        if (names.Count == 0) return;

        var id = ReaderIds.Unit(unit.UnitId);
        events.Publish(ReadersEventTypes.TaxonomyChanged, new TaxonomyChanged(TaxonomyChanged.Section, id, names),
            ReadersEventTypes.SiteSubject);
    }
}
