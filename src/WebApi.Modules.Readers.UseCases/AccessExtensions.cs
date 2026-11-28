namespace soft.square.net.WebApi.Modules.Readers.UseCases;

public static class AccessExtensions
{
    /// <summary>
    /// Whether the caller holds the permission for the whole tenant. What the module does is about the whole site (its
    /// settings, a resync, news sent to every reader), so a grant for one section or unit is not enough.
    /// </summary>
    public static async Task<bool> IsTenantWideAsync(this IAccessScopes access, string permission, CancellationToken ct) =>
        (await access.ScopesAsync(permission, ct)).Contains(AccessScope.Tenant);

    public const string TenantWideOnly = "This needs the permission for the whole tenant.";
}
