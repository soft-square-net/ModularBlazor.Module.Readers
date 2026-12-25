using System.Text.Json;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Readers.UseCases.Export;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Events;

/// <summary><c>content.author-changed.v1</c>: the author's public record is read and sent again, or withdrawn.</summary>
public sealed class AuthorChangedHandler(AuthorExporter authors) : IIntegrationEventHandler
{
    private sealed record Data(string? Slug, string? PreviousSlug);

    public async Task HandleAsync(IntegrationEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Data.Deserialize<Data>(JsonSerializerOptions.Web) is { Slug: { Length: > 0 } slug } data)
            await authors.SendAsync(slug, data.PreviousSlug, ct);
    }
}
