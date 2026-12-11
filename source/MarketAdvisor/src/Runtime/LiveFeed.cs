using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using MCStartMod.Procurement;
using MCStartMod.Runtime;

namespace MarketAdvisor.Runtime;

internal static class LiveFeed
{
    private static string Folder => Path.Combine(Doorstop.Entrypoint.AdvisorProject!, "live");
    private static string Pathname => Path.Combine(Folder, $"{Environment.ProcessId}.json");
    private static readonly long ProcessStart = Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks;
    private static long nextCapture;
    private static long lastSequence = long.MinValue;
    private static string lastSession = "";
    private static Snapshot? lastGood;
    private static int writing;
    private static string? lastError;
    private static MarketReader reader = null!;
    private static readonly object WriteGate = new();
    private static bool enabled;
    private static int revision;

    internal static void Start()
    {
        ValidateProfiles();
        reader = new();
        Directory.CreateDirectory(Folder);
        var bootstrap = Game.FindClass("AITycoon.Runtime", "AITycoon.Runtime", "GameBootstrap");
        var update = Game.Method(bootstrap, "Update", 0, 0x87F180);
        BootstrapUpdates.Subscribe(update.Code, Capture);
        Doorstop.Entrypoint.LogTo(Doorstop.Entrypoint.AdvisorProject, "Market Intelligence read-only snapshot publisher ready.");
    }

    private static void ValidateProfiles()
    {
        using var resource = typeof(LiveFeed).Assembly.GetManifestResourceStream("AdvisorBuild")!;
        using var build = JsonDocument.Parse(resource);
        using var sha256 = SHA256.Create();
        foreach (var file in build.RootElement.GetProperty("sha256").EnumerateObject()
            .Where(f => f.Name.EndsWith(".csv", StringComparison.Ordinal)))
        {
            using var stream = File.OpenRead(Path.Combine(Doorstop.Entrypoint.Root, file.Name));
            if (!string.Equals(Convert.ToHexString(sha256.ComputeHash(stream)), file.Value.GetString(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Unsupported advisor market profile data: {file.Name}.");
        }
    }

    internal static void ReportStartupFailure(string message)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            ProcurementFiles.Write(Pathname, new Snapshot(1, ProcessStart, "Unavailable", message));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Doorstop.Entrypoint.LogTo(Doorstop.Entrypoint.AdvisorProject, $"Market Intelligence diagnostic unavailable: {ex.Message}");
        }
    }

    internal static void SetEnabled(bool active)
    {
        lock (WriteGate)
        {
            enabled = active;
            revision++;
            lastGood = null;
            nextCapture = 0;
            if (!active) ReportStartupFailure("MarketAdvisor is disabled.");
        }
    }

    private static void Capture(nint bootstrap)
    {
        var now = Environment.TickCount64;
        if (!enabled || now < nextCapture || Volatile.Read(ref writing) != 0) return;
        nextCapture = now + 2500;
        try
        {
            var sim = Marshal.ReadIntPtr(bootstrap, 0x20);
            var player = Game.Player(sim);
            var session = player == 0 ? "" : Game.SessionId(sim);
            if (session.Length == 0 || Marshal.ReadByte(bootstrap, 0x100) != 0)
            {
                AutoProcurement.CalendarState("", bootstrap);
                lastGood = null;
                Publish(new(1, ProcessStart, "Waiting", "Load a company in AI Mogul."));
                return;
            }
            var frame = Marshal.ReadIntPtr(bootstrap, 0x40);
            var sequence = frame == IntPtr.Zero ? long.MinValue : Marshal.ReadInt64(frame, 0x10);
            if (lastGood == null || lastSession != session || lastSequence != sequence || frame == IntPtr.Zero)
            {
                lastGood = reader.Read(bootstrap, sim, player, ProcessStart, session);
                lastSequence = sequence;
                lastSession = session;
            }
            Publish(lastGood with { Buying = AutoProcurement.CalendarState(session, bootstrap) });
        }
        catch (Exception ex)
        {
            lastGood = null;
            LogError(ex);
            Publish(new(1, ProcessStart, "Unavailable", ex.Message));
        }
    }

    private static void Publish(Snapshot snapshot)
    {
        var publishRevision = revision;
        Volatile.Write(ref writing, 1);
        _ = Task.Run(() =>
        {
            try
            {
                lock (WriteGate)
                {
                    if (enabled && publishRevision == revision)
                        ProcurementFiles.Write(Pathname, snapshot);
                }
            }
            catch (Exception ex) { LogError(ex); }
            finally { Volatile.Write(ref writing, 0); }
        });
    }

    private static void LogError(Exception error)
    {
        if (Interlocked.Exchange(ref lastError, error.Message) != error.Message)
            Doorstop.Entrypoint.LogTo(Doorstop.Entrypoint.AdvisorProject, $"Market Intelligence: {error}");
    }
}
