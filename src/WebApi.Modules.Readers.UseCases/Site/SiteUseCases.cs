using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Readers.Core.SiteAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases.Contract;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.UseCases.Site;

/// <summary>
/// The tenant's site. <see cref="Configured"/> false: never saved, so nothing is exported yet. <see cref="Version"/> goes
/// with a save, so two people's changes do not overwrite each other.
/// </summary>
public sealed record SiteDto(bool Configured, IReadOnlyDictionary<string, string> Name, IReadOnlyList<string> Hosts,
    string DefaultCulture, IReadOnlyList<string> Cultures, string CdnPurgeKind, int Version, DateTimeOffset? UpdatedAt,
    string? LogoUrl, string? PrimaryColor, string? AccentColor, IReadOnlyList<SiteNavValue> Navigation, FormatsDto Formats)
{
    public static SiteDto Of(SiteSettings? site)
    {
        if (site is null)
            return new SiteDto(false, new Dictionary<string, string>(), [], "ar", ["ar", "en"], "none", 0, null, null, null, null, [], FormatsDto.Of(FormatValues.Default));
        var v = site.Values;
        return new SiteDto(true, v.Name, v.Hosts, v.DefaultCulture, v.Cultures, v.CdnPurgeKind, site.Version, site.UpdatedAt,
            v.Branding?.LogoUrl, v.Branding?.PrimaryColor, v.Branding?.AccentColor, v.Navigation ?? [], FormatsDto.Of(v.Formats!));
    }
}

/// <summary>How readers get a post's format: see <see cref="FormatValues"/>.</summary>
public sealed record FormatsDto(string Consent, int Exploration, IReadOnlyList<string> Allowed)
{
    public static FormatsDto Of(FormatValues f) => new(f.Consent, f.Exploration, f.Allowed);

    public FormatValues ToValues() => new(Consent, Exploration, Allowed);
}

public sealed record GetSiteQuery : IQuery<Result<SiteDto>>;

public sealed class GetSiteHandler(IReadersStore store, IAccessScopes access) : IQueryHandler<GetSiteQuery, Result<SiteDto>>
{
    public async ValueTask<Result<SiteDto>> Handle(GetSiteQuery query, CancellationToken ct) =>
        await access.IsTenantWideAsync(ReadersPermissions.Admin, ct)
            ? SiteDto.Of(await store.SiteAsync(ct))
            : Result<SiteDto>.Forbidden(AccessExtensions.TenantWideOnly);
}

/// <summary>
/// The formats the tenant has, for the settings page to offer: <see cref="Formats"/> are the published <c>full-*</c> page
/// displays of its post kinds. <see cref="Read"/> false: Content or DynamicFields could not be asked (the page then offers
/// the starter formats only).
/// </summary>
public sealed record SiteFormatChoicesDto(bool Read, IReadOnlyList<FormatChoice> Formats);

public sealed record ListSiteFormatsQuery : IQuery<Result<SiteFormatChoicesDto>>;

public sealed class ListSiteFormatsHandler(IFormatSources sources, IAccessScopes access)
    : IQueryHandler<ListSiteFormatsQuery, Result<SiteFormatChoicesDto>>
{
    public async ValueTask<Result<SiteFormatChoicesDto>> Handle(ListSiteFormatsQuery query, CancellationToken ct)
    {
        if (!await access.IsTenantWideAsync(ReadersPermissions.Admin, ct))
            return Result<SiteFormatChoicesDto>.Forbidden(AccessExtensions.TenantWideOnly);
        try
        {
            var answer = await sources.FormatsAsync(ct);
            return answer.Value is { } formats ? new SiteFormatChoicesDto(true, formats) : new SiteFormatChoicesDto(false, []);
        }
        catch (SourceUnavailableException)
        {
            return new SiteFormatChoicesDto(false, []);
        }
    }
}

/// <summary>Saves the site and tells the public side. The first save switches the export on.</summary>
public sealed record SaveSiteCommand(SiteValues Values, int Version) : ICommand<Result<SiteDto>>;

public sealed class SaveSiteHandler(IReadersStore store, IIntegrationEvents events, IAccessScopes access, TimeProvider clock)
    : ICommandHandler<SaveSiteCommand, Result<SiteDto>>
{
    public async ValueTask<Result<SiteDto>> Handle(SaveSiteCommand command, CancellationToken ct)
    {
        if (!await access.IsTenantWideAsync(ReadersPermissions.Admin, ct))
            return Result<SiteDto>.Forbidden(AccessExtensions.TenantWideOnly);
        if (access.UserId is not { } user) return Result<SiteDto>.Unauthorized();

        var site = await store.SiteAsync(ct);
        if ((site?.Version ?? 0) != command.Version)
            return Result<SiteDto>.Conflict("Someone else changed the site settings; reload them and try again.");
        try
        {
            // A caller that sends no formats keeps the ones saved (or the default).
            var values = command.Values.Formats is null && site is not null
                ? command.Values with { Formats = site.Values.Formats }
                : command.Values;
            if (site is null)
            {
                site = new SiteSettings(values, user, clock.GetUtcNow());
                store.Add(site);
            }
            else site.Set(values, user, clock.GetUtcNow());
        }
        catch (DomainException e)
        {
            return Result<SiteDto>.Invalid(new ValidationError(e.Message));
        }

        var v = site.Values;
        events.Publish(ReadersEventTypes.SiteSettingsChanged,
            new SiteSettingsChanged(v.Hosts, v.DefaultCulture, v.Cultures, v.Name, new CdnSettings(v.CdnPurgeKind),
                v.Branding is { } b ? new SiteBranding(b.LogoUrl, b.PrimaryColor, b.AccentColor) : null,
                v.Navigation?.Select(n => new SiteNavItem(n.Kind, n.Id, n.Names)).ToList(),
                new FormatSettings(v.Formats!.Consent, v.Formats.Exploration, v.Formats.Allowed)),
            ReadersEventTypes.SiteSubject);
        await store.SaveAsync(ct);
        return SiteDto.Of(site);
    }
}
