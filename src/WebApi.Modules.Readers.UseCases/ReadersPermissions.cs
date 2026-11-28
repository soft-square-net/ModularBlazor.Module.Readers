namespace soft.square.net.WebApi.Modules.Readers.UseCases;

/// <summary>
/// The module's permissions, named <c>&lt;module&gt;.&lt;action&gt;</c> (the manifest lists <see cref="All"/>). Admins
/// grant them per tenant. Sending breaking news is a permission of its own: no other one includes it.
/// </summary>
public static class ReadersPermissions
{
    public const string Read = "readers.read";
    public const string Admin = "readers.admin";
    public const string SendBreaking = "readers.breaking.send";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(Read, "See what was exported to the public side."),
        new(Admin, "Change the site settings, export a post again and resync the whole site."),
        new(SendBreaking, "Send a published post to readers as breaking news.")
    ];
}
