using System.Reflection;
using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;

namespace soft.square.net.WebApi.Modules.Readers.Infrastructure.Data;

/// <summary>
/// The module's tenant data: schema "readers" in each tenant's database (table prefix on engines without schemas): what was
/// exported and what waits, the site, the latest resync and the breaking news sent, beside the platform's integration
/// outbox and inbox. The mappings are in <c>Data/Config</c>; the migrations, one set per engine, in
/// <c>Data/Migrations/&lt;Provider&gt;</c>.
/// </summary>
public sealed class ReadersDbContext(DbContextOptions<ReadersDbContext> options, ITenantContext tenant) : TenantDbContext(options, tenant)
{
    protected override string Schema => "readers";

    protected override bool UsesIntegrationEvents => true;

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
}
