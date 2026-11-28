using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Readers.Core.BreakingAggregate;
using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases.Contract;
using soft.square.net.WebApi.Modules.Readers.UseCases.Export;
using soft.square.net.WebApi.Modules.Readers.UseCases.Exports;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Breaking;

/// <summary>
/// "Send as breaking": a person sends one published post, in one culture, to readers. Nothing else ever sends it: no event
/// and no publish step calls this.
/// </summary>
public sealed record SendBreakingCommand(int PostId, string Culture) : ICommand<Result<BreakingDto>>;

public sealed class SendBreakingHandler(
    IReadersStore store, IReadRepository<BreakingSend> sends, IPublishedContent published, IIntegrationEvents events,
    IAccessScopes access, IUserNames userNames, IOptions<ReadersOptions> options, TimeProvider clock)
    : ICommandHandler<SendBreakingCommand, Result<BreakingDto>>
{
    /// <summary>The sender's name when none can be had; never their address or id.</summary>
    public const string Unnamed = "Editor";

    public async ValueTask<Result<BreakingDto>> Handle(SendBreakingCommand command, CancellationToken ct)
    {
        if (!await access.IsTenantWideAsync(ReadersPermissions.SendBreaking, ct))
            return Result<BreakingDto>.Forbidden(AccessExtensions.TenantWideOnly);
        if (access.UserId is not { } user) return Result<BreakingDto>.Unauthorized();
        if (await store.SiteAsync(ct) is not { } site) return Result<BreakingDto>.Conflict("Save the site settings first.");

        if (await store.FindExportAsync(command.PostId, ct) is not { Status: ExportStatus.Published, PublicId: { } publicId } row)
            return Result<BreakingDto>.Conflict("Only a post that is on the public side can be sent as breaking news.");
        var culture = CultureStates.Read(row.CulturesJson).Keys
            .FirstOrDefault(c => string.Equals(c, command.Culture?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (culture is null) return Result<BreakingDto>.Conflict("The post is not public in that language.");

        PublishedPost? post;
        try
        {
            post = await published.GetAsync(publicId, culture, ct);
        }
        catch (SourceUnavailableException)
        {
            return Result<BreakingDto>.Unavailable("Content could not be asked whether the post is still published; try again.");
        }
        if (post is null || post.Id != command.PostId)
            return Result<BreakingDto>.Conflict("The post is not published now.");

        var now = clock.GetUtcNow();
        var recent = await sends.ListAsync(new BreakingSendsOfPostSpec(command.PostId), ct);
        if (recent.Any(s => s.Culture == culture && now - s.SentAt < options.Value.BreakingRepeatDelay))
            return Result<BreakingDto>.Conflict("This post was just sent as breaking news in that language.");

        var path = string.IsNullOrWhiteSpace(post.CanonicalPath) ? $"/p/{publicId}" : "/" + post.CanonicalPath.TrimStart('/');
        var send = new BreakingSend(Guid.CreateVersion7(), command.PostId, publicId, culture, post.Title,
            $"https://{site.Values.Hosts[0]}{path}", user, await NameAsync(user, ct), now);
        store.Add(send);
        row.Touch();
        var id = send.SendId.ToString("N");
        events.Publish(ReadersEventTypes.Breaking,
            new BreakingNews(id, publicId, culture, send.Title, send.Url, send.SentAt, send.SentBy),
            ReadersEventTypes.BreakingSubject(id));
        await store.SaveAsync(ct);
        return send.ToDto();
    }

    private async Task<string> NameAsync(string user, CancellationToken ct)
    {
        try
        {
            var name = (await userNames.ResolveAsync([user], ct)).FirstOrDefault(n => n.UserId == user)?.DisplayName?.Trim();
            return string.IsNullOrEmpty(name) || name == user || name.Contains('@') ? Unnamed : name;
        }
        catch (Exception e) when (e is UserNamesUnavailableException or UnauthorizedAccessException)
        {
            return Unnamed;
        }
    }
}
