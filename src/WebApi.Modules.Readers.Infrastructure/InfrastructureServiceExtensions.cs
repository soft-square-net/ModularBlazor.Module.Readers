using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Readers.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Readers.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Readers.Infrastructure.Worker;
using soft.square.net.WebApi.Modules.Readers.UseCases;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;

namespace soft.square.net.WebApi.Modules.Readers.Infrastructure;

public static class InfrastructureServiceExtensions
{
    /// <summary>
    /// The module's infrastructure, in the module's own container (it unloads with the module):
    /// <list type="bullet">
    /// <item>the tenant DbContext, the platform repositories over it, and the integration outbox and inbox;</item>
    /// <item>the HTTP clients of the modules the export reads, through the gateway;</item>
    /// <item>the export worker.</item>
    /// </list>
    /// </summary>
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services)
    {
        services.AddTenantDbContext<ReadersDbContext>();
        services.AddIntegrationEvents<ReadersDbContext>(o => o.Source = "readers");
        services.AddScoped<IReadersStore, ReadersStore>();

        services.AddSingleton<IMemoryCache>(_ => new MemoryCache(new MemoryCacheOptions { SizeLimit = 1000 }));
        services.AddSingleton<ModuleHttp>();
        services.AddSingleton(sp => new ServiceTokenSource(sp.GetRequiredService<ModuleHttp>().Client,
            sp.GetRequiredService<IOptions<ReadersOptions>>()));
        services.AddScoped(sp => new ModuleGateway(sp.GetRequiredService<ModuleHttp>().Client,
            sp.GetRequiredService<ServiceTokenSource>(), sp.GetRequiredService<ITenantContext>(),
            sp.GetRequiredService<IOptions<ReadersOptions>>()));
        services.AddScoped<ContentHttp>();
        services.AddScoped<IPublishedContent>(sp => sp.GetRequiredService<ContentHttp>());
        services.AddScoped<IPublicAuthors>(sp => sp.GetRequiredService<ContentHttp>());
        services.AddScoped<IContentRecords>(sp => sp.GetRequiredService<ContentHttp>());
        services.AddScoped<INameSources, NamesHttp>();
        services.AddScoped<IFormatSources, FormatsHttp>();
        services.AddScoped<IDesignViews, DesignViewsHttp>();
        services.AddScoped<IPublicMedia>(sp => new PublicMediaHttp(sp.GetRequiredService<ModuleHttp>().Client,
            sp.GetRequiredService<IOptions<ReadersOptions>>()));

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ExportTenants>();
        services.AddSingleton<ITenantInitializer>(sp => sp.GetRequiredService<ExportTenants>());
        services.AddSingleton<IExportLock, TenantDatabaseExportLock>();
        services.AddSingleton<ExportWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<ExportWorker>());
        return services;
    }
}
