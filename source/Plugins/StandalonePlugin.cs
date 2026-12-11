using System.Reflection;
using System.Runtime.Loader;
using BepInEx;
using BepInEx.Unity.IL2CPP;

namespace MogulToolkit.Plugins;

#if MCStart
[BepInPlugin("aimogul.mogultoolkit.mcstart", "MC Start", "1.0.1")]
#elif AutoProcurement
[BepInPlugin("aimogul.mogultoolkit.autoprocurement", "Auto-Procurement", "1.0.1")]
#elif FSeriesRacks
[BepInPlugin("aimogul.mogultoolkit.fseriesracks", "F-Series Racks", "1.0.1")]
#elif MarketAdvisor
[BepInPlugin("aimogul.mogultoolkit.marketadvisor", "MarketAdvisor", "1.0.1")]
#endif
[BepInIncompatibility("aimogul.fseriesracks.combined")]
[BepInDependency(ManagerIntegration.Guid, BepInDependency.DependencyFlags.SoftDependency)]
public sealed class StandalonePlugin : BasePlugin
{
    private Action<bool>? changeState;
    private bool running;

    public override void Load()
    {
        var metadata = typeof(StandalonePlugin).GetCustomAttribute<BepInPlugin>()!;
        if (!ManagerIntegration.TryRegister(metadata, SetEnabled, Log))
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

    private static Action<bool> StartRuntime()
    {
        var folder = Path.GetDirectoryName(typeof(StandalonePlugin).Assembly.Location)!;
        var feature = typeof(StandalonePlugin).Assembly.GetName().Name!.Split('.')[0];
        var runtime = feature == "FSeriesRacks" ? "FSeriesRacks.dll" : "MogulToolkit.SharedRuntime.dll";
        var path = Path.Combine(folder, "runtime", runtime);
        var identity = AssemblyName.GetAssemblyName(path);
        var assembly = AssemblyLoadContext.Default.Assemblies.FirstOrDefault(candidate => candidate.GetName().Name == identity.Name);
        if (assembly != null && assembly.GetName().Version != identity.Version)
            throw new InvalidOperationException("Install standalone mods with matching Toolkit runtime versions.");
        assembly ??= AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
        var entrypoint = assembly.GetType("Doorstop.Entrypoint", throwOnError: true)!;
        if (feature == "FSeriesRacks")
        {
            entrypoint.GetMethod("Start", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);
            return entrypoint.GetMethod("SetEnabled")!.CreateDelegate<Action<bool>>();
        }

        entrypoint.GetMethod("StartFeature", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, new object[] { feature, folder });
        var update = entrypoint.GetMethod("SetFeatureEnabled")!.CreateDelegate<Action<string, bool>>();
        return enabled => update(feature, enabled);
    }
}
