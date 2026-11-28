using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts;

namespace soft.square.net.WebApi.Modules.Readers.IntegrationTests;

/// <summary>
/// The module's build output loaded as the runtime loads it (its own assemblies in a collectible context, the host's shared
/// ones from the default), configured, and unloaded: nothing it registers keeps it alive. The running host's own check
/// (deactivating the module) covers what only a host has.
/// </summary>
public sealed class UnloadTests
{
    private sealed class ModuleContext(string entry) : AssemblyLoadContext("readers-test", isCollectible: true)
    {
        private readonly AssemblyDependencyResolver _resolver = new(entry);
        private readonly string _folder = Path.GetDirectoryName(entry)!;

        protected override Assembly? Load(AssemblyName name)
        {
            // What the module ships is what is in its output; everything else is the host's.
            var file = Path.Combine(_folder, name.Name + ".dll");
            if (!File.Exists(file)) return null;
            using var bytes = new MemoryStream(File.ReadAllBytes(_resolver.ResolveAssemblyToPath(name) ?? file));
            return LoadFromStream(bytes);
        }

        public Assembly LoadEntry() => Load(new AssemblyName(Path.GetFileNameWithoutExtension(entry)))!;
    }

    private static string Output()
    {
        var configuration = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}")
            ? "Release" : "Debug";
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (!File.Exists(Path.Combine(dir.FullName, "ModularBlazor.Module.Readers.slnx"))) continue;
            return Path.Combine(dir.FullName, "src", "WebApi.Modules.Readers.Web", "bin", configuration, "net10.0");
        }
        throw new InvalidOperationException("The repository root was not found.");
    }

    [Fact]
    public void The_module_ships_only_its_own_and_private_assemblies()
    {
        Directory.GetFiles(Output(), "*.dll").Select(Path.GetFileName).Order(StringComparer.Ordinal).ShouldBe(
        [
            "Ardalis.Result.dll", "Mediator.dll",
            "soft.square.net.WebApi.Modules.Readers.Core.dll", "soft.square.net.WebApi.Modules.Readers.Infrastructure.dll",
            "soft.square.net.WebApi.Modules.Readers.UseCases.dll", "soft.square.net.WebApi.Modules.Readers.Web.dll"
        ]);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadConfigureAndUnload()
    {
        var context = new ModuleContext(Path.Combine(Output(), "soft.square.net.WebApi.Modules.Readers.Web.dll"));
        var entry = context.LoadEntry();
        var module = (IRuntimeModule)Activator.CreateInstance(
            entry.GetTypes().Single(t => !t.IsAbstract && typeof(IRuntimeModule).IsAssignableFrom(t)))!;
        module.GetType().Assembly.ShouldNotBeSameAs(typeof(UnloadTests).Assembly);
        AssemblyLoadContext.GetLoadContext(module.GetType().Assembly).ShouldBe(context);

        module.Manifest.Id.ShouldBe("readers");
        module.Manifest.Permissions.Select(p => p.Name).ShouldBe(["readers.read", "readers.admin", "readers.breaking.send"]);
        module.Manifest.Subscriptions.ShouldContain("content.post-state-changed.v1");

        var services = new ServiceCollection();
        module.ConfigureServices(services, new ConfigurationBuilder().AddInMemoryCollection(module.Manifest.DefaultSettings).Build());
        services.Count.ShouldBeGreaterThan(10);
        using (services.BuildServiceProvider()) { }

        context.Unload();
        return new WeakReference(context);
    }

    [Fact]
    public void The_module_unloads()
    {
        var context = LoadConfigureAndUnload();

        for (var i = 0; i < 20 && context.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Thread.Sleep(50);
        }

        context.IsAlive.ShouldBeFalse();
    }
}
