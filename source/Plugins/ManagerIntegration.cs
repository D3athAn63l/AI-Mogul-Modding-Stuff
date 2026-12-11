using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace MogulToolkit.Plugins;

internal static class ManagerIntegration
{
    internal const string Guid = "zicarius.aimogulmods.modmanager";
    private static string? registeredPlugin;

    internal static bool TryRegister(BepInPlugin metadata, Action<bool> setEnabled, ManualLogSource log,
        Func<(string Key, string Label, object Default, double Min, double Max, string Hint)[]>? describe,
        Action<IReadOnlyDictionary<string, object>> loadSettings)
    {
        if (!IL2CPPChainloader.Instance.Plugins.TryGetValue(Guid, out var plugin) || plugin.Instance == null)
            return false;

        object registry;
        MethodInfo register;
        object proxy;
        try
        {
            var instance = plugin.Instance;
            registry = instance.GetType().GetProperty("Registry")!.GetValue(instance)!;
            register = registry.GetType().GetMethod("Register")!;
            var contract = register.GetParameters().Single().ParameterType;
            var infoType = contract.GetProperty("Info")!.PropertyType;
            var constructor = infoType.GetConstructors().Single(item => item.GetParameters().Length == 6);
            var parameters = constructor.GetParameters();
            var create = typeof(DispatchProxy).GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Single(method => method.Name == nameof(DispatchProxy.Create) && method.IsGenericMethodDefinition);
            proxy = create.MakeGenericMethod(contract, typeof(ToggleProxy)).Invoke(null, null)!;
            var toggle = (ToggleProxy)proxy;
            toggle.SetEnabled = setEnabled;
            var specType = parameters[4].ParameterType.GetGenericArguments().Single();
            var rows = describe == null ? Array.CreateInstance(specType, 0) : CreateSettings(specType, describe());
            if (rows.Length > 0) loadSettings(ReadSavedSettings(instance, metadata.GUID, specType, rows));
            toggle.Info = constructor.Invoke(new object[] {
                metadata.GUID, metadata.Name, metadata.Version.ToString(), "Mogul Toolkit",
                rows,
                Array.CreateInstance(parameters[5].ParameterType.GetGenericArguments().Single(), 0),
            });
        }
        catch (Exception ex)
        {
            log.LogWarning($"Mod Manager API unavailable. Starting independently. {ex.GetBaseException().Message}");
            return false;
        }

        // Once registered, the manager is responsible for initial activation,
        // including saved settings, Disable all, and startup safe mode.
        register.Invoke(registry, new[] { proxy });
        registeredPlugin = metadata.GUID;
        HideDuplicateRow(plugin.Instance.GetType().Assembly, metadata.GUID, log);
        log.LogInfo("Registered its toggle with Mod Manager.");
        return true;
    }

    private static Array CreateSettings(Type specType,
        (string Key, string Label, object Default, double Min, double Max, string Hint)[] fields)
    {
        var toggle = specType.GetMethod("Toggle")!;
        var number = specType.GetMethod("Number")!;
        var rows = Array.CreateInstance(specType, fields.Length);
        for (var i = 0; i < fields.Length; i++)
        {
            var field = fields[i];
            var row = field.Default is bool value
                ? toggle.Invoke(null, new object[] { field.Key, field.Label, value, true, field.Hint })
                : number.Invoke(null, new object[] { field.Key, field.Label, field.Min, field.Max,
                    0.00000001d, field.Default, true, field.Hint });
            rows.SetValue(row, i);
        }
        return rows;
    }

    private static IReadOnlyDictionary<string, object> ReadSavedSettings(object manager, string id, Type specType, Array specs)
    {
        var settings = manager.GetType().GetProperty("Settings")!.GetValue(manager)!;
        var store = settings.GetType();
        var snapshot = (IReadOnlyDictionary<string, IReadOnlyDictionary<string, object>>)
            store.GetMethod("Snapshot")!.Invoke(settings, null)!;
        var overrides = new Dictionary<string, object>(StringComparer.Ordinal);
        if (!snapshot.TryGetValue(id, out var saved)) return overrides;

        var get = store.GetMethod("Get", new[] { typeof(string), specType })!;
        var keyProperty = specType.GetProperty("Key")!;
        foreach (var spec in specs)
        {
            var key = (string)keyProperty.GetValue(spec)!;
            if (saved.ContainsKey(key))
                overrides[key] = get.Invoke(settings, new[] { id, spec })!;
        }
        return overrides;
    }

    private static void HideDuplicateRow(Assembly manager, string id, ManualLogSource log)
    {
        try
        {
            // Manager 0.2.0's unmanaged list checks its ManagedMod base class
            // rather than Registry IDs. Leave its other rows and toggles alone.
            var predicate = manager.GetType("AIMogulMods.ModManager.Ui.ManageTab+<>c")
                ?.GetMethod("<Build>b__0_1", BindingFlags.Instance | BindingFlags.NonPublic,
                    null, new[] { typeof(PluginInfo) }, null);
            if (predicate?.ReturnType != typeof(bool))
            {
                log.LogWarning("Mod Manager may also show an unmanaged row for this plugin.");
                return;
            }
            var postfix = AccessTools.Method(typeof(ManagerIntegration), nameof(RemoveUnmanagedDuplicate));
            new Harmony(id + ".modmanager").Patch(predicate, postfix: new HarmonyMethod(postfix));
        }
        catch (Exception ex)
        {
            log.LogWarning($"Could not hide the duplicate Mod Manager row. {ex.GetBaseException().Message}");
        }
    }

    private static void RemoveUnmanagedDuplicate(PluginInfo __0, ref bool __result)
    {
        if (__0.Metadata.GUID == registeredPlugin) __result = false;
    }
}

public class ToggleProxy : DispatchProxy
{
    internal object Info { get; set; } = null!;
    internal Action<bool> SetEnabled { get; set; } = null!;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        switch (targetMethod?.Name)
        {
            case "get_Info":
                return Info;
            case "SetEnabled":
                SetEnabled((bool)args![0]!);
                return null;
            case "ApplySetting":
            case "OnButton":
            case "OnHotkey":
                return null;
            default:
                throw new NotSupportedException(targetMethod?.Name);
        }
    }
}
