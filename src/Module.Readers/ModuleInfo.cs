using soft.square.net.ModularBlazor.Abstractions;

// Default settings of this client module: read by the WebApi's client-modules core module when the file is uploaded.
// Open to every signed-in user: what each one may do is decided by the API (readers.* permissions in the user's
// tenant), and the page shows its answer. The API is tenant-bound, so sign in to a tenant to use it.
[assembly: ClientModule(Name = "Readers", Layout = "default", RoutePrefixes = new[] { "readers" },
    Dependencies = new[] { "WebApi.Modules.Readers.Client" }, Styles = new[] { "readers.css" },
    NavTitle = "Readers", NavHref = "readers/export", NavOrder = 55)]

// The menu (it replaces the NavTitle entry). The links have addresses of their own: the menu marks a link by prefix.
[assembly: MenuGroup("readers", "Readers", Icon = "public", Order = 55)]
[assembly: MenuLink("export", "Public export", "readers/export", Parent = "readers", Icon = "cloud_upload", Order = 10,
    Permissions = new[] { "readers.read" })]
[assembly: MenuLink("settings", "Site settings", "readers/settings", Parent = "readers", Icon = "settings", Order = 20,
    Permissions = new[] { "readers.admin" })]
