using System.Runtime.InteropServices;

namespace MCStartMod.Runtime;

internal static class Game
{
    private const string Dll = "GameAssembly.dll";
    [DllImport(Dll)] internal static extern nint il2cpp_domain_get();
    [DllImport(Dll)] internal static extern nint il2cpp_domain_assembly_open(nint domain, string name);
    [DllImport(Dll)] internal static extern nint il2cpp_assembly_get_image(nint assembly);
    [DllImport(Dll)] internal static extern nint il2cpp_class_from_name(nint image, string ns, string name);
    [DllImport(Dll)] internal static extern nint il2cpp_class_get_method_from_name(nint cls, string name, int arity);
    [DllImport(Dll)] private static extern nint il2cpp_class_get_field_from_name(nint cls, string name);
    [DllImport(Dll)] private static extern void il2cpp_field_get_value(nint obj, nint field, out nint value);
    [DllImport(Dll)] private static extern nint il2cpp_runtime_invoke(nint method, nint obj, nint args, out nint exception);
    [DllImport(Dll)] internal static extern nint il2cpp_object_new(nint cls);
    [DllImport(Dll)] internal static extern nint il2cpp_object_get_class(nint obj);
    [DllImport(Dll)] internal static extern void il2cpp_gc_wbarrier_set_field(nint obj, nint fieldAddress, nint value);
    [DllImport(Dll)] internal static extern void il2cpp_gchandle_free(nint handle);
    [DllImport(Dll)] private static extern int il2cpp_string_length(nint value);
    [DllImport(Dll)] private static extern nint il2cpp_string_chars(nint value);
    private static nint simulation, playerGetter, id, state, gameId, module;

    internal static void Resolve()
    {
        module = NativeLibrary.Load(Path.Combine(Doorstop.Entrypoint.Root, Dll));
        nint Class(string name) => FindClass("AITycoon.Core", "AITycoon.Core", name);
        simulation = Class("Simulation");
        playerGetter = Method("get_Player", 0, 0x3EDFA0).Info;
        id = Field(Class("Company"), "id");
        state = Field(simulation, "State");
        gameId = Field(Class("WorldState"), "gameId");
        Doorstop.Entrypoint.Log("IL2CPP domain ready; resolved AITycoon.Core.Simulation.get_Player and company/session fields");
    }

    internal static nint Required(nint value, string name) =>
        value != 0 ? value : throw new InvalidOperationException($"Unavailable: {name}");
    private static nint Field(nint cls, string name) => Required(il2cpp_class_get_field_from_name(cls, name), name);
    internal static nint FindClass(string assemblyName, string ns, string name)
    {
        var domain = Required(il2cpp_domain_get(), "IL2CPP domain");
        var assembly = Required(il2cpp_domain_assembly_open(domain, assemblyName), assemblyName);
        var image = Required(il2cpp_assembly_get_image(assembly), assemblyName + " image");
        return Required(il2cpp_class_from_name(image, ns, name), name);
    }

    internal static (nint Info, nint Code) Method(string name, int arity, int rva) =>
        Method(simulation, name, arity, rva);

    internal static (nint Info, nint Code) Method(nint cls, string name, int arity, int rva)
    {
        var info = Required(il2cpp_class_get_method_from_name(cls, name, arity), name);
        var code = Marshal.ReadIntPtr(info);
        if (code != module + rva)
            throw new InvalidDataException($"{name} pointer disagrees with the installed metadata: expected RVA {rva:X}, got {code-module:X}");
        return (info, code);
    }

    internal static unsafe nint Invoke(nint method, nint obj, params nint[] arguments)
    {
        fixed (nint* args = arguments)
        {
            var result = il2cpp_runtime_invoke(method, obj, (nint)args, out var exception);
            if (exception != 0) throw new InvalidOperationException("The game rejected an interop call.");
            return result;
        }
    }

    internal static string Text(nint value) => value == 0 ? "" :
        Marshal.PtrToStringUni(il2cpp_string_chars(value), il2cpp_string_length(value)) ?? "";

    private static nint Read(nint obj, nint field)
    {
        if (obj == 0) return 0;
        il2cpp_field_get_value(obj, field, out var value);
        return value;
    }

    internal static nint Player(nint sim)
    {
        if (sim == 0 || Read(sim, state) == 0) return 0;
        var player = il2cpp_runtime_invoke(playerGetter, sim, 0, out var exception);
        return exception == 0 ? player : 0;
    }

    internal static nint World(nint sim) => Read(sim, state);
    internal static IEnumerable<nint> Items(nint list)
    {
        if (list == 0) yield break;
        var items = Marshal.ReadIntPtr(list, 0x10);
        var count = Marshal.ReadInt32(list, 0x18);
        for (var i = 0; i < count; i++)
        {
            var item = Marshal.ReadIntPtr(items, 0x20 + i * IntPtr.Size);
            if (item != IntPtr.Zero) yield return item;
        }
    }
    internal static string SessionId(nint sim) => Text(Read(World(sim), gameId));
    internal static string CompanyId(nint company) => Text(Read(company, id));
    internal static nint Module => module;
    [DllImport(Dll)] internal static extern nint il2cpp_string_new(string value);
    [DllImport(Dll)] internal static extern nint il2cpp_gchandle_new(nint obj, byte pinned);
    [DllImport(Dll)] internal static extern nint il2cpp_gchandle_get_target(nint handle);
    internal static nint KeepText(string value) =>
        Required(il2cpp_gchandle_new(Required(il2cpp_string_new(value), value), 0), value);

    private static readonly Dictionary<string,nint> roles = new();
    internal static void PinRoles(IEnumerable<string> values)
    {
        foreach (var value in values.Distinct())
            roles[value] = KeepText(value);
    }
    internal static nint Role(string value) => il2cpp_gchandle_get_target(roles[value]);
}
