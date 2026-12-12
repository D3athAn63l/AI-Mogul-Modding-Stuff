using System.Reflection;
using System.Runtime.Loader;
using BepInEx;
using BepInEx.Unity.IL2CPP;

namespace MogulToolkit.Plugins;

#if MCStart
[BepInPlugin("aimogul.mogultoolkit.mcstart", "MC Start", "1.0.3")]
#elif AutoProcurement
[BepInPlugin("aimogul.mogultoolkit.autoprocurement", "Auto-Procurement", "1.0.3")]
#elif FSeriesRacks
[BepInPlugin("aimogul.mogultoolkit.fseriesracks", "F-Series Racks", "1.0.2")]
#elif MarketAdvisor
[BepInPlugin("aimogul.mogultoolkit.marketadvisor", "MarketAdvisor", "1.0.3")]
#endif
[BepInIncompatibility("aimogul.fseriesracks.combined")]
[BepInDependency(ManagerIntegration.Guid, BepInDependency.DependencyFlags.SoftDependency)]
#if MCStart
[BepInDependency("zicarius.aimogulmods.gpufab", BepInDependency.DependencyFlags.SoftDependency)]
#endif
public sealed class StandalonePlugin : BasePlugin
{
    private Action<bool>? changeState;
    private bool running;
    private IReadOnlyDictionary<string, object>? managedSettings;
    private static readonly string Feature = typeof(StandalonePlugin).Assembly.GetName().Name!.Split('.')[0];
    private static readonly string Folder = Path.GetDirectoryName(typeof(StandalonePlugin).Assembly.Location)!;

    public override void Load()
    {
        var metadata = typeof(StandalonePlugin).GetCustomAttribute<BepInPlugin>()!;
        if (!ManagerIntegration.TryRegister(metadata, SetEnabled, Log,
                Feature == "MCStart" ? DescribeMCStart : null,
                settings => managedSettings = settings))
            SetEnabled(true);
    }

    private void SetEnabled(bool enabled)
    {
        if (running == enabled) return;
        if (enabled && changeState == null)
            changeState = StartRuntime();
        changeState?.Invoke(enabled);
        running = enabled;
    }

    private static (string Key, string Label, object Default, double Min, double Max, string Hint)[] DescribeMCStart()
    {
        var describe = GetEntrypoint().GetMethod("DescribeMCStart")!
            .CreateDelegate<Func<string, (string, string, object, double, double, string)[]>>();
        return describe(Folder);
    }

    private static Type GetEntrypoint()
    {
        var runtime = Feature == "FSeriesRacks" ? "FSeriesRacks.dll" : "MogulToolkit.SharedRuntime.dll";
        var path = Path.Combine(Folder, "runtime", runtime);
        var identity = AssemblyName.GetAssemblyName(path);
        var assembly = AssemblyLoadContext.Default.Assemblies.FirstOrDefault(candidate => candidate.GetName().Name == identity.Name);
        if (assembly != null && assembly.GetName().Version != identity.Version)
            throw new InvalidOperationException("Install standalone mods with matching Toolkit runtime versions.");
        assembly ??= AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
        return assembly.GetType("Doorstop.Entrypoint", throwOnError: true)!;
    }

    private Action<bool> StartRuntime()
    {
        var entrypoint = GetEntrypoint();
        if (Feature == "FSeriesRacks")
        {
            entrypoint.GetMethod("Start", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);
            return entrypoint.GetMethod("SetEnabled")!.CreateDelegate<Action<bool>>();
        }

        entrypoint.GetMethod("StartFeature", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, new object?[] { Feature, Folder, managedSettings });
#if MCStart
        FabDesignBoost.TryInstall(entrypoint, Log);
#endif
        var update = entrypoint.GetMethod("SetFeatureEnabled")!.CreateDelegate<Action<string, bool>>();
        return enabled => update(Feature, enabled);
    }
}
