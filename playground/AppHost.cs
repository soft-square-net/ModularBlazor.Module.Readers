// Readers playground: a small platform with this repo's module in it, for local development. Two loops:
//
//   dev (default, launch profile "dev"): the WebApi loads the module, and its client parts, straight from their build
//     output (Modules:Local and ClientModules:Local, Development only). Change code, rebuild, restart the "webapi" resource in the dashboard (or F5 again): the new
//     build is installed and active, with no packing or uploading.
//   install (launch profile "install"): the platform starts without the module, as in production. Every build zips
//     the module to playground/out/readers.zip and copies its client parts to playground/out/client; upload the zip on
//     the client's Host Modules page (http://localhost:5070, sign in as the dev platform admin) and activate it, then
//     the two dlls on the Client Modules page (the API client first). This runs the real install path before a release.
//
//   postgres ─► identity (5090)    tenant store + tenant databases + identity database, one server
//            └► webapi (5080)  ◄── blzwebclient (5070)
//   broker (RabbitMQ): the integration events; bind a queue to "integration" with "readers.#" to see what leaves
//
// To export posts, Content and DynamicFields must run here too: set Playground:Content and Playground:DynamicFields to
// their checkouts, each with a Debug build. The export's service client (names and filing) comes from the app host's
// user-secrets (Playground:ServiceClientSecret); grant its subject its permissions in each tenant (see README.md).
//
// The platform's projects build from the ModularBlazor.Platform checkout next to this repo (Readers.Playground.csproj).
// It uses the same ports as the platform's Hybird lab (the client and identity are registered for them), so stop the
// lab, and any other module's playground, first. Data stays in the Docker volume "readers-playground-data" and in
// playground/.data (the module catalogs).

using System.Reflection;

var builder = DistributedApplication.CreateBuilder(args);

var mode = (builder.Configuration["Playground:Mode"] ?? "dev").Trim().ToLowerInvariant();
if (mode is not ("dev" or "install"))
    throw new InvalidOperationException($"Playground:Mode '{mode}' is not supported: use dev or install.");

// Fixed by the platform: the identity service registers the client's callbacks on 5070 and the client calls the API on
// 5080 (the Hybird gateway's port; here the one WebApi answers on it directly).
const int IdentityPort = 5090;
const int WebApiPort = 5080;
const int ClientPort = 5070;
const string Issuer = "http://localhost:5090/";
const string ClientOrigin = "http://localhost:5070";

// One PostgreSQL server, named like the lab's ("tenant-data"): the tenant store, the identity database and the tenants'
// databases. In Development the platform seeds the tenants acme and globex on it.
var tenantData = builder.AddPostgres("tenant-data")
    .WithDataVolume("readers-playground-data")
    .WithPgAdmin();
var tenantStore = tenantData.AddDatabase("TenantStore", databaseName: "PlaygroundTenants");
var identityDb = tenantData.AddDatabase("identity-db", databaseName: "identity");

// Development settings of the identity service: dev accounts (admin@modular.local, ...) and the dev client secrets.
// The export's own service client. No secret is kept in this repository:
//   dotnet user-secrets set Playground:ServiceClientSecret <a value you make up> --project playground
const string ServiceClientId = "readers-exporter";
var serviceSecret = string.IsNullOrEmpty(builder.Configuration["Playground:ServiceClientSecret"])
    ? null
    : builder.AddParameter("readers-client-secret", builder.Configuration["Playground:ServiceClientSecret"]!, secret: true);

var broker = builder.AddRabbitMQ("broker").WithManagementPlugin();

var identity = builder.AddProject<Projects.WebApi_Identity_Server>("identity", launchProfileName: null)
    .WithHttpEndpoint(port: IdentityPort)
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
    .WithEnvironment("Identity__Issuer", Issuer)
    .WithReference(identityDb, connectionName: "identity").WaitFor(identityDb)
    .WithHttpHealthCheck("/health");
// The platform's identity service registers one configurable service client; the playground uses it for the export.
if (serviceSecret is not null)
    identity.WithEnvironment("Identity__ElsaClient__ClientId", ServiceClientId)
        .WithEnvironment("Identity__ElsaClient__ClientSecret", serviceSecret);

var data = Metadata("PlaygroundData");
var catalog = Path.Combine(data, mode == "dev" ? "modules" : "modules-install");
// The client-modules core module keeps its catalog in a folder relative to the WebApi, i.e. inside the platform
// checkout; keep the playground's in playground/.data instead (a host override, Modules:Settings:{id}:{key}).
var clientCatalog = Path.Combine(data, mode == "dev" ? "client-modules" : "client-modules-install");
var webApi = builder.AddProject<Projects.WebApi>("webapi", launchProfileName: null)
    .WithHttpEndpoint(port: WebApiPort)
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
    .WithEnvironment("Modules__Pool", "playground")
    .WithEnvironment("Modules__Role", "Api")
    // Every module the platform ships plus this one; the catalog lives in this repo, not in the platform checkout.
    .WithEnvironment("Modules__Path", catalog)
    .WithEnvironment("Modules__Settings__client-modules__ClientModules__Path", clientCatalog)
    .WithReference(tenantStore).WaitFor(tenantStore)
    .WithEnvironment("DatabaseServers__TenantStore__Provider", "PostgreSql")
    .WithReference(tenantData)
    .WithEnvironment("DatabaseServers__tenant-data__Provider", "PostgreSql")
    .WithReference(broker).WaitFor(broker)
    .WithEnvironment("Modules__Settings__readers__Readers__ApiBaseUrl", "http://localhost:5080")
    .WithEnvironment("Auth__Authority", Issuer)
    .WithEnvironment("Auth__Audience", "modular-webapi")
    .WithEnvironment("Cors__AllowedOrigins__0", ClientOrigin)
    // Development only (Access:DevGrants): the module's permissions for the dev accounts of tenant acme, written as
    // ordinary grants (source "dev") the first time each one calls the API there.
    .WithEnvironment("Access__DevGrants__0__Tenant", "acme")
    .WithEnvironment("Access__DevGrants__0__Email", "acme-admin@modular.local")
    .WithEnvironment("Access__DevGrants__0__Permissions__0", "readers.*")
    .WithEnvironment("Access__DevGrants__0__Permissions__1", "content.*")
    .WithEnvironment("Access__DevGrants__0__Permissions__2", "dynamicfields.*")
    .WithEnvironment("Access__DevGrants__0__Permissions__3", "access.grants.manage")
    .WithEnvironment("Access__DevGrants__1__Tenant", "acme")
    .WithEnvironment("Access__DevGrants__1__Email", "editor@modular.local")
    .WithEnvironment("Access__DevGrants__1__Permissions__0", "readers.read")
    .WaitFor(identity)
    .WithHttpHealthCheck("/health");
if (serviceSecret is not null)
{
    const string Readers = "Modules__Settings__readers__Readers__";
    webApi.WithEnvironment(Readers + "ServiceAuthority", Issuer)
        .WithEnvironment(Readers + "ServiceClientId", ServiceClientId)
        .WithEnvironment(Readers + "ServiceClientSecret", serviceSecret);
}

// The modules whose posts are exported, from their own checkouts' Debug builds (optional).
foreach (var (name, id) in new[] { ("Content", "content"), ("DynamicFields", "dynamicfields") })
{
    if (builder.Configuration[$"Playground:{name}"] is not { Length: > 0 } checkout) continue;
    string Build(string project) => Path.Combine(Path.GetFullPath(checkout), "src", project, "bin", "Debug", "net10.0");
    var web = Build($"WebApi.Modules.{name}.Web");
    if (!File.Exists(Path.Combine(web, $"soft.square.net.WebApi.Modules.{name}.Web.dll")))
        throw new InvalidOperationException($"{name}: there is no Debug build in {checkout}. Run dotnet build there.");
    webApi.WithEnvironment($"Modules__Local__{id}", web + Path.DirectorySeparatorChar);
    if (id == "content")
        webApi.WithEnvironment("Modules__Settings__content__Content__ApiBaseUrl", "http://localhost:5080");
    foreach (var part in new[] { $"WebApi.Modules.{name}.Client", $"Module.{name}" })
        webApi.WithEnvironment($"Modules__Settings__client-modules__ClientModules__Local__{part}",
            Path.Combine(Build(part), $"soft.square.net.{part}.dll"));
}

if (mode == "dev")
{
    // The server part from its build output (Modules:Local), and the client parts too (the client-modules module's
    // ClientModules:Local, set through a host override): every start installs what changed, the API client first.
    // Sign in on http://localhost:5070 as acme-admin@modular.local and open Readers (/readers).
    const string ClientLocal = "Modules__Settings__client-modules__ClientModules__Local__";
    webApi.WithEnvironment("Modules__Local__readers", Metadata("ModuleOutput"))
        .WithEnvironment(ClientLocal + "WebApi.Modules.Readers.Client", Metadata("ApiClientOutput"))
        .WithEnvironment(ClientLocal + "Module.Readers", Metadata("UiOutput"));
}

builder.AddProject<Projects.ModularBlazor_BlzWebClient>("blzwebclient", launchProfileName: null)
    .WithHttpEndpoint(port: ClientPort)
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
    .WaitFor(identity)
    .WaitFor(webApi);

if (mode == "install")
    Console.WriteLine($"Install loop: upload {Metadata("ModulePackage")} on {ClientOrigin}/host-modules and activate it, then the client parts (out/client, API client first) on {ClientOrigin}/client-modules.");

builder.Build().Run();

// Paths the project file computes (AssemblyMetadata in Readers.Playground.csproj).
static string Metadata(string key) =>
    Assembly.GetEntryAssembly()!.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == key).Value!;
