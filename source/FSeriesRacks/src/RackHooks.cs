using System.Globalization;
using System.Runtime.InteropServices;
using static Doorstop.Entrypoint;

namespace FSeriesRacks;

internal static class RackHooks
{
    // Layouts from the IL2CPP metadata for Steam build 27220342.
    private const int DataHardware = 0x80;
    private const int StateFutureHardware = 0xA0;
    private const int SimulationData = 0x5C8;
    private const int SimulationState = 0x5D0;
    private const int HardwareId = 0x10;
    private const int HardwareVendor = 0x18;
    private const int HardwareName = 0x20;
    private const int HardwareRelease = 0x28;
    private const int RackSize = 0x60;
    private const int RackDate = 0x68;
    private const int RackName = 0x70;
    private const int FabricPower = 0x78;
    private const int FabricCost = 0x80;
    private const int HostCores = 0x88;
    private const int HostRam = 0x8C;
    private const int HostRamMHz = 0x90;
    private const int HostCache = 0x98;
    private const int DeliveryContext = 0x18;
    private const int DeliveryOrder = 0x10;
    private const int DeliverySimulation = 0x18;
    private const int OrderSpec = 0x20;
    private const int PoolSpec = 0x40;
    private const int SpecId = 0x10;
    private const int SpecName = 0x18;
    private const int SpecHardwareId = 0x20;
    private const string FutureIdMarker = "-future-";

    private delegate void Construct(nint sim, nint data, nint state, nint method);
    private delegate void Generate(nint sim, nint method);
    private delegate byte PoolMatch(nint closure, nint pool, nint method);
    private delegate byte ScaleUpCheck(nint sim, nint spec, nint method);
    private static readonly Construct LoadHook = OnConstruct;
    private static readonly Generate GenerationHook = OnGenerate;
    private static readonly PoolMatch DeliveryHook = MatchesInstalledPool;
    private static Construct originalConstruct = null!;
    private static Generate originalGenerate = null!;
    private static PoolMatch originalPoolMatch = null!;
    private static ScaleUpCheck isScaleUp = null!;
    private static nint isScaleUpMethod;

    internal static void Install(string root, string runtime)
    {
        var module = NativeLibrary.Load(Path.Combine(root, Native.Game));
        NativeLibrary.SetDllImportResolver(typeof(RackHooks).Assembly, (name, _, _) =>
            name == Native.MinHook ? NativeLibrary.Load(Path.Combine(runtime, "MinHook.x64.dll")) : IntPtr.Zero);
        var assembly = Required(Native.il2cpp_domain_assembly_open(Native.il2cpp_domain_get(), "AITycoon.Core"),
            "AITycoon.Core");
        var cls = Required(Native.il2cpp_class_from_name(Native.il2cpp_assembly_get_image(assembly),
            "AITycoon.Core", "Simulation"), "Simulation");
        var ctor = Method(cls, module, ".ctor", 2, 0x3EE4C0).Code;
        var generate = Method(cls, module, "GenerateFutureHardware", 0, 0x2FC8A0).Code;
        var delivery = Method(NestedClass(cls, "<>c__DisplayClass875_1"), module,
            "<ResolveInfrastructure>b__2", 1, 0x5100C0).Code;
        var rackCheck = Method(cls, module, "IsScaleUp", 1, 0x2B7CA0);
        isScaleUp = Marshal.GetDelegateForFunctionPointer<ScaleUpCheck>(rackCheck.Code);
        isScaleUpMethod = rackCheck.Info;

        var initialized = Native.MH_Initialize();
        if (initialized is not (0 or 1))
            Check(initialized, "initialize");
        Create(ctor, LoadHook, out originalConstruct);
        Create(generate, GenerationHook, out originalGenerate);
        Create(delivery, DeliveryHook, out originalPoolMatch);
        Check(Native.MH_QueueEnableHook(ctor), "queue simulation constructor");
        Check(Native.MH_QueueEnableHook(generate), "queue future hardware generation");
        Check(Native.MH_QueueEnableHook(delivery), "queue rack delivery pool matching");
        Check(Native.MH_ApplyQueued(), "enable rack hooks");
    }

    internal static nint NestedClass(nint cls, string name)
    {
        nint iterator = 0;
        nint nested;
        while ((nested = Native.il2cpp_class_get_nested_types(cls, ref iterator)) != 0)
        {
            if (Marshal.PtrToStringAnsi(Native.il2cpp_class_get_name(nested)) == name)
                return nested;
        }
        throw new InvalidDataException($"Missing nested type {name}.");
    }

    internal static (nint Info, nint Code) Method(nint cls, nint module, string name, int arity, int rva)
    {
        var method = Required(Native.il2cpp_class_get_method_from_name(cls, name, arity), name);
        var code = Marshal.ReadIntPtr(method);
        if (code != module + rva)
            throw new InvalidDataException($"Unexpected native method address for {name}.");
        return (method, code);
    }

    internal static void Create<T>(nint address, T callback, out T original) where T : Delegate
    {
        Check(Native.MH_CreateHook(address, Marshal.GetFunctionPointerForDelegate(callback), out var trampoline),
            "create hook");
        original = Marshal.GetDelegateForFunctionPointer<T>(trampoline);
    }

    private static void OnConstruct(nint sim, nint data, nint state, nint method)
    {
        // Change the deserialized definitions before the game builds its hardware index.
        if (Enabled) TryApply(data, state, 0, "load");
        originalConstruct(sim, data, state, method);
    }

    private static void OnGenerate(nint sim, nint method)
    {
        if (!Enabled)
        {
            originalGenerate(sim, method);
            return;
        }
        var state = ReadRef(sim, SimulationState);
        var previousCount = ListCount(ReadRef(state, StateFutureHardware));
        originalGenerate(sim, method);
        if (Enabled && ListCount(ReadRef(state, StateFutureHardware)) > previousCount)
            TryApply(ReadRef(sim, SimulationData), state, previousCount, "generation");
    }

    private static byte MatchesInstalledPool(nint closure, nint pool, nint method)
    {
        var matches = originalPoolMatch(closure, pool, method);
        if (!Enabled || matches == 0) return matches;

        // Keep the native destination and hardware checks. A different named preset
        // must create its own pool when the delivered spec is a generated rack.
        var context = ReadRef(closure, DeliveryContext);
        var incoming = ReadRef(ReadRef(context, DeliveryOrder), OrderSpec);
        var existing = ReadRef(pool, PoolSpec);
        if (ReadRef(incoming, SpecName) == ReadRef(existing, SpecName) ||
            !ReadText(incoming, SpecId).StartsWith("spec-", StringComparison.Ordinal))
            return matches;

        var hardwareId = ReadText(incoming, SpecHardwareId);
        var marker = hardwareId.LastIndexOf(FutureIdMarker, StringComparison.Ordinal);
        if (marker <= 0 || hardwareId.Length - marker - FutureIdMarker.Length != 4 ||
            !int.TryParse(hardwareId.AsSpan(marker + FutureIdMarker.Length), NumberStyles.None,
                CultureInfo.InvariantCulture, out var year) ||
            year < 2029 || ReadText(incoming, SpecName) == ReadText(existing, SpecName))
            return matches;

        var sim = ReadRef(context, DeliverySimulation);
        return sim != 0 && isScaleUp(sim, incoming, isScaleUpMethod) != 0 ? (byte)0 : matches;
    }

    private static void TryApply(nint data, nint state, int start, string phase)
    {
        try
        {
            var list = ReadRef(state, StateFutureHardware);
            var count = ListCount(list);
            if (start >= count) return;

            var templates = FindRackTemplates(ReadRef(data, DataHardware));
            for (var i = start; i < count; i++)
            {
                var gpu = ListItem(list, i);
                if (gpu == 0 || Marshal.ReadInt32(gpu, RackSize) != 0 ||
                    ReadText(gpu, RackName).Length != 0 || ReadText(gpu, RackDate).Length != 0)
                    continue;
                var id = ReadText(gpu, HardwareId);
                var vendor = ReadText(gpu, HardwareVendor);
                if (!templates.TryGetValue(vendor, out var template) || !TryReadRelease(gpu, out var release) ||
                    release.Year is < 2029 or >= 9999 ||
                    id != FormattableString.Invariant($"{vendor}-future-{release.Year}"))
                    continue;

                var opens = release.AddMonths(6).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var size = Marshal.ReadInt32(template.Definition, RackSize);
                var label = FormattableString.Invariant($"{ReadText(gpu, HardwareName)} rack ({size:N0} packages)");
                ApplyLayout(gpu, template.Definition, opens, label);
                Log($"{phase}: {id} gained a {size}-package rack from {ReadText(template.Definition, HardwareId)} opening {opens}.");
            }
        }
        catch (Exception ex)
        {
            Log($"{phase}: {ex}");
        }
    }

    private static Dictionary<string, (DateOnly Release, nint Definition)> FindRackTemplates(nint shipped)
    {
        var templates = new Dictionary<string, (DateOnly Release, nint Definition)>(StringComparer.Ordinal);
        var count = ListCount(shipped);
        for (var i = 0; i < count; i++)
        {
            var gpu = ListItem(shipped, i);
            if (gpu == 0 || Marshal.ReadInt32(gpu, RackSize) <= 0 || !TryReadRelease(gpu, out var release))
                continue;

            var vendor = ReadText(gpu, HardwareVendor);
            if (vendor.Length != 0 && (!templates.TryGetValue(vendor, out var previous) || release > previous.Release))
                templates[vendor] = (release, gpu);
        }
        return templates;
    }

    private static bool TryReadRelease(nint gpu, out DateOnly release) =>
        DateOnly.TryParseExact(ReadText(gpu, HardwareRelease), "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out release);

    private static void ApplyLayout(nint gpu, nint template, string opens, string label)
    {
        var date = Required(Native.il2cpp_string_new(opens), "rack release date");
        var dateHandle = Required(Native.il2cpp_gchandle_new(date, 0), "rack date handle");
        try
        {
            var name = Required(Native.il2cpp_string_new(label), "rack name");
            Native.il2cpp_gc_wbarrier_set_field(gpu, gpu + RackName, name);
            Native.il2cpp_gc_wbarrier_set_field(gpu, gpu + RackDate, Native.il2cpp_gchandle_get_target(dateHandle));
            Marshal.WriteInt64(gpu, FabricPower, Marshal.ReadInt64(template, FabricPower));
            Marshal.WriteInt64(gpu, FabricCost, Marshal.ReadInt64(template, FabricCost));
            Marshal.WriteInt32(gpu, HostCores, Marshal.ReadInt32(template, HostCores));
            Marshal.WriteInt32(gpu, HostRam, Marshal.ReadInt32(template, HostRam));
            Marshal.WriteInt32(gpu, HostRamMHz, Marshal.ReadInt32(template, HostRamMHz));
            Marshal.WriteInt64(gpu, HostCache, Marshal.ReadInt64(template, HostCache));
            Marshal.WriteInt32(gpu, RackSize, Marshal.ReadInt32(template, RackSize));
        }
        finally { Native.il2cpp_gchandle_free(dateHandle); }
    }

    internal static nint ReadRef(nint obj, int offset) => obj == 0 ? 0 : Marshal.ReadIntPtr(obj, offset);
    internal static int ListCount(nint list) => list == 0 ? 0 : Marshal.ReadInt32(list, 0x18);
    internal static nint ListItem(nint list, int index) =>
        ReadRef(ReadRef(list, 0x10), 0x20 + index * IntPtr.Size);
    internal static string ReadText(nint obj, int offset) => ReadString(ReadRef(obj, offset));
    internal static string ReadString(nint value) =>
        value == 0 ? "" : Marshal.PtrToStringUni(Native.il2cpp_string_chars(value),
            Native.il2cpp_string_length(value)) ?? "";

    internal static nint Required(nint value, string name) =>
        value == 0 ? throw new InvalidOperationException($"Unavailable: {name}.") : value;
    internal static void Check(int status, string operation)
    {
        if (status != 0) throw new InvalidOperationException($"MinHook could not {operation} ({status}).");
    }
}
