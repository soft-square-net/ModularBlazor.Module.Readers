using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts;
using soft.square.net.WebApi.Modules.Readers.UseCases.Events;
using soft.square.net.WebApi.Modules.Readers.Web.Configurations;

namespace soft.square.net.WebApi.Modules.Readers.Web;

/// <summary>
/// The module: its manifest (id, name, version, route prefix, default settings, permissions) and its services.
/// This is the composition root: the runtime creates it, reads the manifest and calls <see cref="ConfigureServices"/> on
/// the module's own container; the endpoints are in <see cref="ReadersRoutes"/>, mapped under <c>/api/readers</c>.
/// Tenant data, schema "readers".
/// </summary>
public sealed class ReadersModule : IRuntimeModule
{
    public ModuleManifest Manifest { get; } = new("readers", "Readers", "0.1.0", "readers")
    {
        Description = "Sends published posts, one way, to the public Readers service. Drafts never leave.",
        DefaultSettings = new Dictionary<string, string?>
        {
            ["Readers:ApiBaseUrl"] = "http://localhost:5080",
            ["Readers:MediaBaseUrl"] = "",
            ["Readers:ServiceAuthority"] = "",
            ["Readers:ServiceClientId"] = "",
            ["Readers:ServiceClientSecret"] = "",
            ["Readers:ExportInterval"] = "00:00:02",
            ["Readers:ExportBatchSize"] = "10",
            ["Readers:ResyncBatchSize"] = "5",
            ["Readers:ResyncFeedPageSize"] = "500",
            ["Readers:BreakingRepeatDelay"] = "00:01:00",
            ["Readers:MaxPageSize"] = "100"
        },
        Permissions = ReadersPermissions.All,
        // Integration event patterns this module handles: the host binds the module's queue to them at install.
        Subscriptions = ReadersSubscriptions.All
    };

    public void ConfigureServices(IServiceCollection services, IConfiguration settings) => services.AddServiceConfigs(settings);
}
