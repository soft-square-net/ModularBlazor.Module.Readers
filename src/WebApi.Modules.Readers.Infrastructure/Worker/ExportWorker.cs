using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Readers.Core.ExportAggregate;
using soft.square.net.WebApi.Modules.Readers.UseCases;
using soft.square.net.WebApi.Modules.Readers.UseCases.Export;
using soft.square.net.WebApi.Modules.Readers.UseCases.Ports;
using soft.square.net.WebApi.SharedKernel;

namespace soft.square.net.WebApi.Modules.Readers.Infrastructure.Worker;

/// <summary>One tick of a tenant at a time across every replica: a replica that does not get the lock skips the tenant.</summary>
public interface IExportLock
{
    /// <summary>The lock, held until disposed; null when another replica holds it.</summary>
    Task<IAsyncDisposable?> TryAcquireAsync(TenantInfo tenant, CancellationToken ct);
}

/// <summary>The platform's advisory lock in the tenant's own database, without waiting.</summary>
public sealed class TenantDatabaseExportLock(TenantDatabases databases) : IExportLock
{
    public Task<IAsyncDisposable?> TryAcquireAsync(TenantInfo tenant, CancellationToken ct)
    {
        var server = databases.ServerOf(tenant);
        var connection = server.Adapter.LockConnectionString(server.ConnectionString, databases.ConnectionString(tenant));
        return server.Adapter.TryLockAsync(connection, $"{tenant.DatabaseName}:readers:export", ct);
    }
}

/// <summary>The tenants whose database is migrated, so the worker never queries one that is not.</summary>
public sealed class ExportTenants : ITenantInitializer
{
    private readonly ConcurrentDictionary<string, bool> _ready = new(StringComparer.OrdinalIgnoreCase);

    public Task InitializeAsync(TenantInfo tenant, CancellationToken ct)
    {
        _ready[tenant.Id] = true;
        return Task.CompletedTask;
    }

    public bool IsReady(string tenantId) => _ready.ContainsKey(tenantId);
}

/// <summary>
/// The export queue (a hosted service of the module's container, stopped on unload). Every
/// <see cref="ReadersOptions.ExportInterval"/>, for each tenant with a site: one step of a running resync, then the posts
/// that are due, those with events first, and a few of a resync's (its rate limit). Each post is exported in a scope of its
/// own; one that fails is tried again later and holds up no other.
/// </summary>
public sealed class ExportWorker(
    IServiceProvider services, ITenantDirectory tenants, ExportTenants ready, IExportLock locks,
    IOptions<ReadersOptions> options, TimeProvider clock, ILoggerFactory loggers) : BackgroundService
{
    // From the factory: an ILogger<T> of a module type could be cached by the host and keep the module from unloading.
    private readonly ILogger _log = loggers.CreateLogger("soft.square.net.WebApi.Modules.Readers.Export");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = options.Value.ExportInterval > TimeSpan.Zero ? options.Value.ExportInterval : TimeSpan.FromSeconds(2);
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                foreach (var tenant in tenants.All.Where(t => t.IsActive && ready.IsReady(t.Id)))
                    await TickAsync(tenant, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The module is unloading.
        }
    }

    /// <summary>One tenant's tick, when this replica gets the tenant's lock. Never throws but on cancellation.</summary>
    public async Task TickAsync(TenantInfo tenant, CancellationToken ct)
    {
        try
        {
            if (!await HasSiteAsync(tenant, ct)) return;
            await using var held = await locks.TryAcquireAsync(tenant, ct);
            if (held is null) return;

            await using (var scope = services.CreateTenantScope(tenant))
                await scope.ServiceProvider.GetRequiredService<ResyncScanner>().StepAsync(ct);

            foreach (var post in await DueAsync(tenant, ct))
                await ExportAsync(tenant, post, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _log.LogWarning(e, "The export could not run for tenant {Tenant}; it tries again at the next tick.", tenant.Id);
        }
    }

    private async Task<bool> HasSiteAsync(TenantInfo tenant, CancellationToken ct)
    {
        await using var scope = services.CreateTenantScope(tenant);
        return await scope.ServiceProvider.GetRequiredService<IReadersStore>().SiteAsync(ct) is not null;
    }

    private async Task<IReadOnlyList<PostExport>> DueAsync(TenantInfo tenant, CancellationToken ct)
    {
        await using var scope = services.CreateTenantScope(tenant);
        var exports = scope.ServiceProvider.GetRequiredService<IReadRepository<PostExport>>();
        var now = clock.GetUtcNow();
        var events = await exports.ListAsync(new DueExportsSpec(ExportPriority.Event, now, Math.Max(1, options.Value.ExportBatchSize)), ct);
        var resync = await exports.ListAsync(new DueExportsSpec(ExportPriority.Resync, now, Math.Max(1, options.Value.ResyncBatchSize)), ct);
        return [.. events, .. resync];
    }

    private async Task ExportAsync(TenantInfo tenant, PostExport post, CancellationToken ct)
    {
        try
        {
            await using var scope = services.CreateTenantScope(tenant);
            await scope.ServiceProvider.GetRequiredService<PostExporter>().ExportAsync(post.PostId, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The post was queued again while it was exported: nothing was sent, and it is exported anew.
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _log.LogWarning(e, "Post {Post} of tenant {Tenant} could not be exported; it is tried again later.", post.PostId, tenant.Id);
            var reason = e is SourceUnavailableException ? e.Message : $"The export failed ({e.GetType().Name}); see the server's log.";
            await FailedAsync(tenant, post, reason, ct);
        }
    }

    private async Task FailedAsync(TenantInfo tenant, PostExport post, string reason, CancellationToken ct)
    {
        try
        {
            await using var scope = services.CreateTenantScope(tenant);
            var store = scope.ServiceProvider.GetRequiredService<IReadersStore>();
            // Queued again since: that request is tried at once, not after this failure's delay.
            if (await store.FindExportAsync(post.PostId, ct) is not { Pending: true } row || row.Token != post.Token) return;
            row.Failed(reason, clock.GetUtcNow());
            await store.SaveAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Queued again just now.
        }
    }
}
