using System.Runtime.InteropServices;
using MarketAdvisor;
using MCStartMod.Procurement;

namespace MCStartMod.Runtime;

internal static partial class AutoProcurement
{
    private static string calendarAck = "", calendarMessage = "";
    private static readonly Queue<CalendarReceipt> calendarReceipts = new();

    internal static CalendarBuying? CalendarState(string session, nint bootstrap)
    {
        lock (Gate)
        {
            if (!enabled) return null;
            var host = Marshal.ReadIntPtr(bootstrap, 0x30);
            if (session != gameId || (displayedHost != 0 && host != displayedHost && simulation != 0 &&
                (host == IntPtr.Zero || Marshal.ReadIntPtr(host, 0x70) != simulation)))
                Reset(session);
            displayedHost = host;
            if (session.Length == 0 || host == IntPtr.Zero) return null;
            return new(token, calendarAck, calendarMessage, Targets.Values.Select(t =>
                new CalendarTarget(t.Id, t.Quantity, t.Ordered, t.Remaining, t.Status,
                    (!t.Cancelled && t.Remaining > 0) || t.AwaitingDelivery)).ToArray(), calendarReceipts.ToArray());
        }
    }

    private static bool TakeCalendarCommand(nint sim, nint player)
    {
        var advisor = Doorstop.Entrypoint.AdvisorProject;
        if (advisor == null) return false;
        var path = Path.Combine(advisor, "live", token + ".order");
        if (!File.Exists(path)) return false;
        ProcurementCommand? command;
        try { command = ProcurementFiles.Read<ProcurementCommand>(path); }
        catch (System.Text.Json.JsonException)
        {
            File.Delete(path);
            return false;
        }
        File.Delete(path);
        if (command == null || !Guid.TryParseExact(command.Key, "N", out _) ||
            calendarReceipts.Any(receipt => receipt.Key == command.Key)) return false;
        calendarAck = command.Key;
        if (command.Session != token || command.Action is not ("calendar-standard" or "calendar-rack" or "cancel"))
        {
            calendarMessage = "Order request expired.";
            return false;
        }
        var changed = ApplyCommand(sim, player, command);
        calendarMessage = message;
        calendarReceipts.Enqueue(new(command.Key, message));
        if (calendarReceipts.Count > 32) calendarReceipts.Dequeue();
        return changed;
    }
}
