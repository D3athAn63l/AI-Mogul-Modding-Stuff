using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using MarketAdvisor.Runtime;
using MCStartMod.Runtime;

namespace Doorstop;

public static class Entrypoint
{
    internal static readonly string Root = Path.GetDirectoryName(Environment.ProcessPath!)!;
    private static readonly object LogLock = new();
    private static string? hookLibrary;
    private static string? mcStartFolder;
    private static bool initialized;

    internal static string ProcurementProject { get; private set; } = null!;
    internal static string? AdvisorProject { get; private set; }

    // BepInEx gives all copies of this assembly the same load context. A single
    // instance owns the shared Unity update hook and the optional calendar link.
    public static (string Key, string Label, object Default, double Min, double Max, string Hint)[] DescribeMCStart(string folder)
        => MCStartSettings.Describe(folder);

    public static int ScaleFabDesignDays(int days) => RuntimeAdapter.ScaleFabDesignDays(days);

    public static void StartFeature(string feature, string folder, IReadOnlyDictionary<string, object>? overrides)
    {
        switch (feature)
        {
            case "MCStart":
                mcStartFolder = folder;
                var options = MCStartSettings.Load(folder, overrides);
                Initialize(folder);
                RuntimeAdapter.Start(options);
                break;
            case "AutoProcurement":
                ProcurementProject = folder;
                Initialize(folder);
                AutoProcurement.Start();
                break;
            case "MarketAdvisor":
                AdvisorProject = folder;
                try
                {
                    Initialize(folder);
                    LiveFeed.Start();
                }
                catch (Exception ex)
                {
                    LiveFeed.ReportStartupFailure(ex.Message);
                    throw;
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(feature), feature, "Unknown Mogul Toolkit feature.");
        }
    }

    public static void SetFeatureEnabled(string feature, bool enabled)
    {
        switch (feature)
        {
            case "MCStart":
                RuntimeAdapter.Enabled = enabled;
                break;
            case "AutoProcurement":
                AutoProcurement.SetEnabled(enabled);
                break;
            case "MarketAdvisor":
                LiveFeed.SetEnabled(enabled);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(feature), feature, "Unknown Mogul Toolkit feature.");
        }
    }

    private static void Initialize(string folder)
    {
        if (initialized) return;
        using var fingerprint = typeof(Entrypoint).Assembly.GetManifestResourceStream("SupportedBuild")!;
        using var build = JsonDocument.Parse(fingerprint);
        using var sha256 = SHA256.Create();
        foreach (var property in build.RootElement.GetProperty("sha256").EnumerateObject())
        {
            using var file = File.OpenRead(Path.Combine(Root, property.Name));
            if (!Convert.ToHexString(sha256.ComputeHash(file)).Equals(property.Value.GetString(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Unsupported game file: {property.Name}.");
        }

        if (hookLibrary == null)
        {
            var library = Path.Combine(folder, "runtime/MinHook.x64.dll");
            NativeLibrary.SetDllImportResolver(typeof(Entrypoint).Assembly, (name, _, _) => name switch
            {
                "MCStartMod.MinHook" => NativeLibrary.Load(library),
                "MCStartMod.Economy" => NativeLibrary.Load(Path.Combine(mcStartFolder!, "runtime/MCStartMod.Economy.dll")),
                _ => IntPtr.Zero,
            });
            hookLibrary = library;
        }
        Game.Resolve();
        RuntimeAdapter.InitializeHooks();
        initialized = true;
    }

    internal static void Log(string message) => LogTo(mcStartFolder, message);

    internal static void LogTo(string? folder, string message)
    {
        if (folder == null) return;
        try
        {
            lock (LogLock)
                File.AppendAllText(Path.Combine(folder, "runtime.log"), $"{DateTimeOffset.Now:O} {message}\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
