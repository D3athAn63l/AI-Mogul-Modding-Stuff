#if MCStart
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;

namespace MogulToolkit.Plugins;

internal static class FabDesignBoost
{
    private static PropertyInfo designDays = null!;
    private static Func<int, int> scaleDays = null!;

    internal static void TryInstall(Type entrypoint, ManualLogSource log)
    {
        if (!AppDomain.CurrentDomain.GetAssemblies().Any(assembly => assembly.GetName().Name == "AIMogulMods.GpuFab"))
            return;

        try
        {
            var core = Assembly.Load("AIMogulMods.GpuFab.Core");
            var designCost = core.GetType("AIMogulMods.GpuFab.Core.DesignCost", throwOnError: true)!;
            var compute = AccessTools.DeclaredMethod(designCost, "Compute");
            var days = compute?.ReturnType.GetProperty("DesignDays");
            if (compute == null || days?.PropertyType != typeof(int) || !days.CanRead || !days.CanWrite)
                throw new MissingMemberException("GPU Fab's chip design estimate could not be resolved.");

            designDays = days;
            scaleDays = entrypoint.GetMethod("ScaleFabDesignDays")!.CreateDelegate<Func<int, int>>();
            new Harmony("aimogul.mogultoolkit.mcstart.gpufab")
                .Patch(compute, postfix: new HarmonyMethod(typeof(FabDesignBoost), nameof(ScaleEstimate)));
            log.LogInfo("Guiding Hands available for new GPU Fab chip designs.");
        }
        catch (Exception ex)
        {
            log.LogWarning($"Guiding Hands could not hook GPU Fab chip designs: {ex.Message}");
        }
    }

    // GPU Fab uses this estimate for the preview and to schedule the player's new design.
    private static void ScaleEstimate(object? __result)
    {
        if (__result == null)
            return;

        int original = (int)designDays.GetValue(__result)!;
        int adjusted = scaleDays(original);
        if (adjusted != original)
            designDays.SetValue(__result, adjusted);
    }
}
#endif
