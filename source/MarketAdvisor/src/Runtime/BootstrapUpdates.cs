using System.Runtime.InteropServices;
using MCStartMod.Runtime;

namespace MarketAdvisor.Runtime;

internal static class BootstrapUpdates
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void UpdateCall(nint bootstrap, nint method);

    private static UpdateCall original = null!;
    private static Action<nint>? observers;
    private static nint installed;

    internal static void Subscribe(nint target, Action<nint> observer)
    {
        if (installed == 0)
        {
            RuntimeAdapter.Hook(target, "Market and procurement snapshot", (UpdateCall)Update, call => original = call);
            installed = target;
        }
        if (installed != target) throw new InvalidOperationException("Unity update address changed.");
        observers += observer;
    }

    private static void Update(nint bootstrap, nint method)
    {
        original(bootstrap, method);
        observers?.Invoke(bootstrap);
    }
}
