using soft.square.net.ModularBlazor.Abstractions;

// The Readers API client as a hidden client module (catalog id "WebApi.Modules.Readers.Client"): no pages, no menu
// entry; it is loaded when a module that lists it in Dependencies is, and those modules resolve its types from it.
[assembly: ClientModule(Name = "Readers API client", Hidden = true)]
