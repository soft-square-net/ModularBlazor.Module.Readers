using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Readers.Infrastructure;
using soft.square.net.WebApi.Modules.Readers.UseCases;
using soft.square.net.WebApi.Modules.Readers.UseCases.Events;
using soft.square.net.WebApi.Modules.Readers.UseCases.Export;

namespace soft.square.net.WebApi.Modules.Readers.Web.Configurations;

public static class ServiceConfigs
{
    /// <summary>
    /// Everything the module registers, in the module's own container (never the host's): settings, infrastructure, the
    /// export, the event handlers and the mediator with every handler.
    /// </summary>
    public static IServiceCollection AddServiceConfigs(this IServiceCollection services, IConfiguration settings)
    {
        services.Configure<ReadersOptions>(settings.GetSection("Readers"));
        services.AddInfrastructureServices();

        services.AddScoped<PostExporter>();
        services.AddScoped<ResyncScanner>();
        services.AddScoped<AuthorExporter>();

        // Integration event handlers, by event type; the same types are the manifest's Subscriptions.
        services.AddIntegrationHandler<PostEventHandler>(ReadersSubscriptions.PostChanged);
        services.AddIntegrationHandler<PostEventHandler>(ReadersSubscriptions.PostStateChanged);
        services.AddIntegrationHandler<PostFiledHandler>(ReadersSubscriptions.PostCategoriesChanged);
        services.AddIntegrationHandler<PostFiledHandler>(ReadersSubscriptions.PostUnitChanged);
        services.AddIntegrationHandler<PostLiveHandler>(ReadersSubscriptions.PostPublished);
        services.AddIntegrationHandler<PostLiveHandler>(ReadersSubscriptions.PostUpdated);
        services.AddIntegrationHandler<PostRemovedHandler>(ReadersSubscriptions.PostUnpublished);
        services.AddIntegrationHandler<DesignPublishedHandler>(ReadersSubscriptions.DesignPublished);
        services.AddIntegrationHandler<UnitRenamedHandler>(ReadersSubscriptions.UnitUpdated);
        services.AddIntegrationHandler<AuthorChangedHandler>(ReadersSubscriptions.AuthorChanged);

        services.AddMediatorSourceGen();
        return services;
    }
}
