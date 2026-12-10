using System.Runtime.InteropServices;

namespace FSeriesRacks;

internal static class Native
{
    internal const string Game = "GameAssembly.dll";
    internal const string MinHook = "FSeriesRacks.MinHook";

    [DllImport(Game)] internal static extern nint il2cpp_domain_get();
    [DllImport(Game)] internal static extern nint il2cpp_domain_assembly_open(nint domain, string name);
    [DllImport(Game)] internal static extern nint il2cpp_assembly_get_image(nint assembly);
    [DllImport(Game)] internal static extern nint il2cpp_class_from_name(nint image, string ns, string name);
    [DllImport(Game)] internal static extern nint il2cpp_class_get_nested_types(nint cls, ref nint iterator);
    [DllImport(Game)] internal static extern nint il2cpp_class_get_name(nint cls);
    [DllImport(Game)] internal static extern nint il2cpp_class_get_method_from_name(nint cls, string name, int arity);
    [DllImport(Game)] internal static extern nint il2cpp_runtime_invoke(nint method, nint obj, nint args, out nint exception);
    [DllImport(Game)] internal static extern nint il2cpp_object_unbox(nint obj);
    [DllImport(Game)] internal static extern nint il2cpp_string_new([MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [DllImport(Game)] internal static extern nint il2cpp_string_chars(nint value);
    [DllImport(Game)] internal static extern int il2cpp_string_length(nint value);
    [DllImport(Game)] internal static extern nint il2cpp_gchandle_new(nint value, byte pinned);
    [DllImport(Game)] internal static extern nint il2cpp_gchandle_get_target(nint handle);
    [DllImport(Game)] internal static extern void il2cpp_gchandle_free(nint handle);
    [DllImport(Game)] internal static extern void il2cpp_gc_wbarrier_set_field(nint obj, nint address, nint value);
    [DllImport(MinHook)] internal static extern int MH_Initialize();
    [DllImport(MinHook)] internal static extern int MH_CreateHook(nint target, nint callback, out nint original);
    [DllImport(MinHook)] internal static extern int MH_QueueEnableHook(nint target);
    [DllImport(MinHook)] internal static extern int MH_ApplyQueued();
}
