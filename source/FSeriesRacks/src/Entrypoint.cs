using System.Security.Cryptography;
using System.Text.Json;
using FSeriesRacks;

namespace Doorstop;

public static class Entrypoint
{
    private static readonly string Root = Path.GetDirectoryName(Environment.ProcessPath)!;
    private static readonly string Runtime = Path.GetDirectoryName(typeof(Entrypoint).Assembly.Location)!;
    private static readonly object LogLock = new();
    internal static volatile bool Enabled;

    public static void SetEnabled(bool enabled)
    {
        Enabled = enabled;
        PlantListHooks.Invalidate();
    }

    public static void Start()
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess ||
            !string.Equals(Path.GetFileName(Environment.ProcessPath), "AIMogul.exe", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            ValidateBuild();
            RackHooks.Install(Root, Runtime);
            Log("Native rack hooks ready for AI Mogul 1.0.11 (27220342).");
        }
        catch (Exception ex)
        {
            Log($"Rack startup failed: {ex}");
            throw;
        }

        try
        {
            PlantListHooks.Install(Root);
            Log("On-site plant grouping ready.");
        }
        catch (Exception ex)
        {
            Log($"On-site plant grouping startup failed: {ex}");
        }
    }

    private static void ValidateBuild()
    {
        using var resource = typeof(Entrypoint).Assembly.GetManifestResourceStream("FSeriesRacks.SupportedBuild.json")!;
        using var hashes = JsonDocument.Parse(resource);
        using var sha256 = SHA256.Create();
        foreach (var file in hashes.RootElement.EnumerateObject())
        {
            using var stream = File.OpenRead(Path.Combine(Root, file.Name));
            if (!string.Equals(Convert.ToHexString(sha256.ComputeHash(stream)), file.Value.GetString(),
                StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Unsupported game file: {file.Name}");
        }
    }

    internal static void Log(string message)
    {
        try
        {
            lock (LogLock)
                File.AppendAllText(Path.Combine(Runtime, "..", "runtime.log"),
                    $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
