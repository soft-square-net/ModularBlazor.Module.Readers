using Carter;
using soft.square.net.WebApi.Modules.Readers.Web.Exports;
using soft.square.net.WebApi.Modules.Readers.Web.Site;

namespace soft.square.net.WebApi.Modules.Readers.Web;

/// <summary>
/// The module's route table, and its only Carter module (the runtime maps the Carter modules of the entry assembly,
/// under <c>/api/readers</c>). Every endpoint is listed here once, in the order of the OpenAPI document. A new
/// endpoint: add it under its resource folder, then one line here.
/// </summary>
public sealed class ReadersRoutes : ICarterModule
{
    public void AddRoutes(IEndpointRouteBuilder app)
    {
        // Problem details for domain rules and lost races, on the module's own group (module code, unloads with it).
        var readers = app.MapGroup("").WithTags("Readers").AddEndpointFilter<ReadersProblemsFilter>();

        GetStatus.Map(readers);
        ListExports.Map(readers);
        GetExport.Map(readers);
        ExportPost.Map(readers);
        SendBreaking.Map(readers);
        StartResync.Map(readers);
        GetSite.Map(readers);
        ListSiteFormats.Map(readers);
        SaveSite.Map(readers);
    }
}
