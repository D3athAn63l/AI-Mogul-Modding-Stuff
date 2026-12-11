using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using MCStartMod.Procurement;
using static Doorstop.Entrypoint;
using static MCStartMod.Runtime.ProcurementGame;

namespace MCStartMod.Runtime;

internal static partial class AutoProcurement
{
    private delegate void AdvanceCall(nint sim, int ticks, nint info);
    private delegate void InstanceCall(nint instance, nint info);
    private delegate byte ReceiveUsedCall(nint sim, nint company, nint order, nint info);
    private delegate nint MessageHook(int code, nint remove, nint message);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWindowsHookExW(int hook, MessageHook callback, nint module, uint thread);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint remove, nint message);

    private sealed class Target(string id, string name, int quantity, double? maxPrice, bool allowUsed,
        Order[] existing, bool powerEquipment, int minimumOrder)
    {
        internal string Id { get; } = id;
        internal string Name { get; } = name;
        internal int Quantity { get; } = quantity;
        internal int ExistingOrders { get; } = Count(existing, order => order.Units);
        internal int Remaining => Math.Max(0, Quantity - ExistingOrders - Ordered);
        internal double? MaxPrice { get; } = maxPrice;
        internal bool AllowUsed { get; } = allowUsed;
        internal bool PowerEquipment { get; } = powerEquipment;
        internal int MinimumOrder { get; } = minimumOrder;
        internal bool Paused;
        internal bool Cancelled;
#if MARKET_ADVISOR
        internal bool? CalendarRack;
#endif
        internal int Ordered;
        internal int Delivered;
        internal long Unreceived;
        internal long ExistingDelivered;
        internal bool AwaitingDelivery => Shipments.Count > 0 || ExistingShipments.Count > 0;
        internal string Status = "Waiting for stock";
        internal readonly Dictionary<string, int> Shipments = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, int> ExistingShipments =
            existing.ToDictionary(order => order.Id, order => order.Units, StringComparer.Ordinal);

        internal BuyTarget View() => new(Id, Name, Quantity, MaxPrice, AllowUsed, ExistingOrders, Ordered,
            Delivered, Unreceived, Remaining, Status, PowerEquipment, MinimumOrder);
    }

    private static readonly object Gate = new();
    private static readonly Dictionary<(bool Power, string Id), Target> Targets = new();
    private static AdvanceCall advance = null!;
    private static InstanceCall resolve = null!;
    private static InstanceCall dailyPower = null!;
#if !MARKET_ADVISOR
    private static InstanceCall update = null!;
#endif
    private static ReceiveUsedCall receiveUsed = null!;
    private static ProcurementGame market = null!;
    private static Process? panel;
    private static string directory = "", token = "", gameId = "", acknowledged = "";
    private static string message = "";
    private static nint simulation, world, displayedHost;
    private static readonly MessageHook KeyboardMessages = ReadKeyboardMessage;
    private static nint keyboardHook;
    private static int openRequested;
    private static long lastTick = -1, nextCheck, nextPublish;
    private static bool testWindow;
    private static volatile bool enabled;
    private static string? lastError;
    [ThreadStatic] private static HashSet<string>? rejected;

    internal static void Start()
    {
        market = new ProcurementGame();
        var bootstrap = Game.FindClass("AITycoon.Runtime", "AITycoon.Runtime", "GameBootstrap");
        var bootstrapUpdate = Game.Method(bootstrap, "Update", 0, 0x87F180).Code;
        var simulationAdvance = Game.Method("Advance", 1, 0x3F86D0).Code;
        var infrastructure = Game.Method("ResolveInfrastructure", 0, 0x2F6EE0).Code;
        var powerDeliveries = Game.Method("DailyPowerEquipment", 0, 0x389160).Code;
        var usedDelivery = Game.Method("ReceiveUsed", 2, 0x3D66F0).Code;
        directory = Path.Combine(ProcurementProject, "runtime", "procurement", $"{Environment.ProcessId}-{Guid.NewGuid():N}");
        testWindow = Environment.GetCommandLineArgs().Contains("-mcstart-procurement-test");
#if MARKET_ADVISOR
        MarketAdvisor.Runtime.BootstrapUpdates.Subscribe(bootstrapUpdate, AfterUpdate);
#else
        RuntimeAdapter.Hook(bootstrapUpdate, "Procurement panel", (InstanceCall)Update, original => update = original);
#endif
        RuntimeAdapter.Hook(infrastructure, "Procurement deliveries", (InstanceCall)Resolve, original => resolve = original);
        RuntimeAdapter.Hook(powerDeliveries, "Power equipment deliveries", (InstanceCall)ResolvePower,
            original => dailyPower = original);
        RuntimeAdapter.Hook(usedDelivery, "Used GPU deliveries", (ReceiveUsedCall)ReceiveUsed, original => receiveUsed = original);
        RuntimeAdapter.Hook(simulationAdvance, "Procurement simulation step", (AdvanceCall)Advance, original => advance = original);
        LogTo(ProcurementProject, $"Auto Procurement ready. F8 opens the panel. State folder: {directory}");
    }

    internal static void SetEnabled(bool active)
    {
        lock (Gate)
        {
            enabled = active;
            nextPublish = 0;
            if (active) return;
            Reset("");
            displayedHost = 0;
            acknowledged = "";
            Interlocked.Exchange(ref openRequested, 0);
            if (!Directory.Exists(directory)) return;
            try
            {
                ProcurementFiles.Write(Path.Combine(directory, ProcurementFiles.Snapshot),
                    new MarketSnapshot("", "", "", 0, [], [], "Auto-Procurement is disabled.", ""));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Report(ex); }
        }
    }

#if !MARKET_ADVISOR
    private static void Update(nint bootstrap, nint info)
    {
        update(bootstrap, info);
        AfterUpdate(bootstrap);
    }
#endif

    private static void AfterUpdate(nint bootstrap)
    {
        if (!enabled) return;
        try
        {
            if (keyboardHook == 0)
            {
                var thread = GetWindowThreadProcessId(GetForegroundWindow(), out var process);
                if (thread != 0 && process == Environment.ProcessId)
                {
                    keyboardHook = SetWindowsHookExW(3, KeyboardMessages, 0, thread); // WH_GETMESSAGE
                    if (keyboardHook == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
                }
            }
            if (Interlocked.Exchange(ref openRequested, 0) != 0) OpenPanel();
            if (!testWindow && panel is not { HasExited: false }) return;
            var now = Environment.TickCount64;
            if (now < nextPublish) return;
            nextPublish = now + 750;

            // GameBootstrap.Sim is the UI's published snapshot. Purchases only run on Advance's live simulation.
            var snapshot = Marshal.ReadIntPtr(bootstrap, 0x20);
            var host = Marshal.ReadIntPtr(bootstrap, 0x30);
            var player = snapshot == IntPtr.Zero ? 0 : Game.Player(snapshot);
            lock (Gate)
            {
                if (!enabled) return;
                var session = player == 0 ? "" : Game.SessionId(snapshot);
                if (session != gameId || (displayedHost != 0 && host != displayedHost && simulation != 0 &&
                    (host == IntPtr.Zero || Marshal.ReadIntPtr(host, 0x70) != simulation)))
                    Reset(session);
                displayedHost = host;
                var canDisplay = session.Length != 0 && player != 0;
                var data = new MarketSnapshot(canDisplay ? token : "", canDisplay ? market.Date(snapshot) : "",
                    canDisplay ? City(player) : "", canDisplay ? Cash(player) : 0,
                    canDisplay ? market.Market(snapshot, player) : [],
                    Targets.Values.Select(target => target.View()).ToArray(), message, acknowledged);
                Directory.CreateDirectory(directory);
                ProcurementFiles.Write(Path.Combine(directory, ProcurementFiles.Snapshot), data);
            }
        }
        catch (Exception ex) { Report(ex); }
    }

    private static nint ReadKeyboardMessage(int code, nint remove, nint message)
    {
        // Process only the original key-down message removed from the game's own Windows queue.
        const int keyDown = 0x100, f8 = 0x77;
        if (enabled && code >= 0 && remove == 1 && message != 0 && Marshal.ReadInt32(message, 8) == keyDown
            && Marshal.ReadIntPtr(message, 16) == (nint)f8 && (Marshal.ReadInt64(message, 24) & (1L << 30)) == 0)
            Interlocked.Exchange(ref openRequested, 1);
        return CallNextHookEx(0, code, remove, message);
    }

    private static void OpenPanel()
    {
        if (panel is { HasExited: false })
        {
            panel.Refresh();
            if (panel.MainWindowHandle != IntPtr.Zero) SetForegroundWindow(panel.MainWindowHandle);
            return;
        }
        panel?.Dispose();
        var app = Path.Combine(ProcurementProject, "runtime", "panel", "MCStartMod.ProcurementPanel.exe");
        if (!File.Exists(app)) throw new FileNotFoundException("Auto Procurement panel is missing.", app);
        Directory.CreateDirectory(directory);
        var start = new ProcessStartInfo(app) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(app)! };
        start.ArgumentList.Add(directory);
        start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        panel = Process.Start(start);
        nextPublish = 0;
    }

    private static void Reset(string session)
    {
        gameId = session;
        token = session.Length == 0 ? "" : Guid.NewGuid().ToString("N");
        simulation = 0;
        world = 0;
        lastTick = -1;
        nextCheck = 0;
        Targets.Clear();
#if MARKET_ADVISOR
        calendarReceipts.Clear();
        calendarAck = calendarMessage = "";
#endif
        message = session.Length == 0 ? "Load a company to browse the market." : "Select an item to set a buy target.";
    }

    private static void Advance(nint sim, int ticks, nint info)
    {
        advance(sim, ticks, info);
        if (!enabled || ticks <= 0) return;
        try
        {
            var player = Game.Player(sim);
            if (player == 0) return;
            lock (Gate)
            {
                if (!enabled) return;
                var session = Game.SessionId(sim);
                if (session.Length == 0) return;
                var tick = Tick(sim);
                var state = Game.World(sim);
                if (gameId != session || (simulation != 0 && (simulation != sim || world != state || tick < lastTick)))
                    Reset(session);
                simulation = sim;
                world = state;
                lastTick = tick;

                var checkNow = TakeCommand(sim, player);
#if MARKET_ADVISOR
                checkNow |= TakeCalendarCommand(sim, player);
#endif
                if (!checkNow && tick < nextCheck) return;
                if (!Targets.Values.Any(target => !target.Paused && !target.Cancelled && target.Remaining > 0)) return;
                nextCheck = tick + 12;
#if MARKET_ADVISOR
                if (Targets.Values.Any(t => t.CalendarRack.HasValue && !t.Cancelled && !t.Paused && t.Remaining > 0))
                    nextCheck -= tick % 12; // Calendar targets also check on the first step of each new day.
#endif
                foreach (var target in Targets.Values)
                    if (!target.Paused && !target.Cancelled && target.Remaining > 0) TryBuy(sim, player, target);
            }
        }
        catch (Exception ex)
        {
            lock (Gate)
            {
                foreach (var target in Targets.Values.Where(t => !t.Cancelled && t.Remaining > 0))
                {
                    target.Paused = true;
                    target.Status = "Paused after a game error";
                }
                message = ex.Message;
            }
            Report(ex);
        }
    }

    private static bool TakeCommand(nint sim, nint player)
    {
        var path = Path.Combine(directory, ProcurementFiles.Command);
        if (!File.Exists(path)) return false;
        ProcurementCommand? command;
        try { command = ProcurementFiles.Read<ProcurementCommand>(path); }
        catch (System.Text.Json.JsonException)
        {
            File.Delete(path);
            message = "The order request could not be read.";
            return false;
        }
        File.Delete(path);
        if (command == null || string.IsNullOrEmpty(command.Key) || command.Key == acknowledged) return false;
        acknowledged = command.Key;
        return ApplyCommand(sim, player, command);
    }

    private static bool ApplyCommand(nint sim, nint player, ProcurementCommand command)
    {
        if (command.Session != token || string.IsNullOrEmpty(command.Hardware))
        {
            message = "This request belongs to a previous game session.";
            return false;
        }

        var key = (command.PowerEquipment, command.Hardware);
        Targets.TryGetValue(key, out var target);
        switch (command.Action)
        {
#if MARKET_ADVISOR
            case "calendar-standard":
            case "calendar-rack":
#endif
            case "start":
                if (target != null && ((!target.Cancelled && target.Remaining > 0) || target.AwaitingDelivery))
                {
                    message = "A target or shipment is already active for that item.";
                    return false;
                }
                if (command.Quantity <= 0)
                {
                    message = "Enter a positive quantity.";
                    return false;
                }
                var minimum = command.PowerEquipment ? command.MinimumOrder : 1;
                if (minimum < 1 || minimum > command.Quantity ||
                    (command.PowerEquipment && minimum > PowerBatchLimit(sim)))
                {
                    message = "Minimum order must fit within the target and the game's per-order limit.";
                    return false;
                }
                if (!command.IgnorePriceCap && (!double.IsFinite(command.MaxPrice) || command.MaxPrice <= 0
                    || !double.IsFinite(command.MaxPrice * command.Quantity)))
                {
                    message = "Enter a valid price limit or select Ignore price cap.";
                    return false;
                }
                var name = market.Name(sim, Game.il2cpp_string_new(command.Hardware), command.PowerEquipment);
                if (name.Length == 0)
                {
                    message = "The selected item is unavailable in this game.";
                    return false;
                }
                var committed = Orders(player, command.PowerEquipment)
                    .Where(order => order.Hardware == command.Hardware && order.Units > 0).ToArray();
                Targets[key] = target = new(command.Hardware, name, command.Quantity, command.IgnorePriceCap ? null : command.MaxPrice,
                    !command.PowerEquipment && command.AllowUsed, committed, command.PowerEquipment, minimum);
#if MARKET_ADVISOR
                target.CalendarRack = command.Action == "start" ? null : command.Action == "calendar-rack";
#endif
                target.Status = target.Remaining == 0 ? "Awaiting existing deliveries" : "Waiting for eligible stock";
                message = $"Target set for {name}.";
                return true;
            case "pause" when target is { Cancelled: false, Remaining: > 0 }:
                target.Paused = true;
                target.Status = "Paused";
                message = "Future purchases paused.";
                break;
            case "resume" when target is { Paused: true, Cancelled: false, Remaining: > 0 }:
                target.Paused = false;
                target.Status = "Waiting for eligible stock";
                message = "Future purchases resumed.";
                return true;
            case "cancel" when target is { Cancelled: false, Remaining: > 0 }:
                target.Cancelled = true;
                target.Status = "Cancelled";
                message = "Future purchases cancelled. Placed orders remain with the vendor.";
                break;
            case "delete" when target != null:
                Targets.Remove(key);
                message = $"{target.Name} target deleted. Any placed orders remain with the vendor.";
                break;
            default:
                message = "That action is unavailable for the selected target.";
                break;
        }
        return false;
    }

    private static void TryBuy(nint sim, nint player, Target target)
    {
        var existing = Orders(player, target.PowerEquipment).Where(order => order.Hardware == target.Id).ToArray();
        // Manual orders placed after arming also reserve space while they remain open.
        var additional = Count(existing.Where(order => !target.Shipments.ContainsKey(order.Id)
            && !target.ExistingShipments.ContainsKey(order.Id)), order => order.Units);
        var remaining = Math.Max(0, target.Remaining - additional);
        if (remaining == 0)
        {
            target.Status = "Waiting on other orders";
            return;
        }
        if (remaining < target.MinimumOrder)
        {
            target.Status = "Remaining quantity below minimum order";
            return;
        }

        var handle = Game.KeepText(target.Id);
        try
        {
            var id = Game.il2cpp_gchandle_get_target(handle);
#if MARKET_ADVISOR
            if (target.CalendarRack is bool rack && !market.CalendarReleased(sim, id, rack))
            {
                target.Status = rack ? "Waiting for rack release" : "Waiting for GPU release";
                return;
            }
#endif
            var offers = market.Offers(sim, player, id, existing, target.PowerEquipment)
                .Where(offer => !offer.Used || target.AllowUsed).OrderBy(offer => offer.Price).ThenBy(offer => offer.Used);
            var waiting = "Waiting for eligible stock";
            foreach (var offer in offers)
            {
                if (target.MaxPrice is double maxPrice && offer.Price > maxPrice)
                {
                    waiting = "Waiting for a lower price";
                    break;
                }
                var cash = Cash(player);
                var quantity = (int)Math.Min(Math.Min(remaining, offer.Stock), Math.Max(0, Math.Floor(cash / offer.Price)));
                if (quantity <= 0) { waiting = "Waiting for funds"; break; }
                if (target.PowerEquipment) quantity = Math.Min(quantity, PowerBatchLimit(sim));
                // Keep a complete minimum-sized batch available for a later purchase.
                if (quantity < remaining && remaining - quantity < target.MinimumOrder)
                    quantity = remaining - target.MinimumOrder;
                if (quantity < target.MinimumOrder)
                {
                    waiting = $"Waiting to buy at least {target.MinimumOrder:N0} units";
                    continue;
                }

                var before = Orders(player, target.PowerEquipment).Select(order => order.Id).ToHashSet(StringComparer.Ordinal);
                var purchase = market.Buy(sim, player, id, quantity, target.MaxPrice, offer.Used, target.PowerEquipment);
                if (!purchase.Success)
                {
                    waiting = $"Checkout declined ({purchase.Code})";
                    continue;
                }

                target.Ordered += quantity;
                remaining -= quantity;
                var placed = Orders(player, target.PowerEquipment)
                    .Where(order => order.Hardware == target.Id && !before.Contains(order.Id)).ToArray();
                foreach (var order in placed) target.Shipments.Add(order.Id, order.Units);
                if (Count(placed, order => order.Units) != quantity || placed.Any(order => order.Pending != 0))
                {
                    target.Paused = true;
                    target.Status = "Check the game order before resuming";
                    LogTo(ProcurementProject, $"Auto Procurement could not reconcile {quantity} × {target.Id} after checkout.");
                    return;
                }
                LogTo(ProcurementProject, $"Auto Procurement ordered {quantity} × {target.Id} ({(offer.Used ? "used" : "new")}) at {offer.Price:R} per unit.");
                waiting = "Waiting for more stock";
                if (remaining == 0) break;
            }
            target.Status = target.Remaining == 0 ? "Ordered, awaiting delivery" : waiting;
        }
        finally { Game.il2cpp_gchandle_free(handle); }
    }

    private static void Resolve(nint sim, nint info) => ResolveOrders(sim, info, resolve, false);

    private static void ResolvePower(nint sim, nint info) => ResolveOrders(sim, info, dailyPower, true);

    private static void ResolveOrders(nint sim, nint info, InstanceCall original, bool powerEquipment)
    {
        if (!enabled || simulation != sim)
        {
            original(sim, info);
            return;
        }
        lock (Gate)
        {
            var tracked = Targets.Values.Where(target => target.PowerEquipment == powerEquipment && target.AwaitingDelivery).ToArray();
            if (tracked.Length == 0)
            {
                original(sim, info);
                return;
            }
            nint player = 0;
            Order[]? before = null;
            try
            {
                player = Game.Player(sim);
                if (player != 0) before = Orders(player, powerEquipment);
            }
            catch (Exception ex) { Report(ex); }

            var prior = rejected;
            rejected = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                original(sim, info);
                if (before == null) return;
                var after = Orders(player, powerEquipment);
                var beforeIds = before.Select(order => order.Id).ToHashSet(StringComparer.Ordinal);
                if (powerEquipment) TrackPowerBackorderSplits(tracked, before, after, beforeIds);
                ReconcileDeliveries(tracked, beforeIds, after.Select(order => order.Id).ToHashSet(StringComparer.Ordinal), rejected);
            }
            catch (Exception ex) { Report(ex); }
            finally { rejected = prior; }
        }
    }

    private static void TrackPowerBackorderSplits(Target[] tracked, Order[] before, Order[] after, HashSet<string> beforeIds)
    {
        // The power market fulfils manual backorders by creating separate shipment IDs.
        var remainingById = after.ToDictionary(order => order.Id, order => order.Pending, StringComparer.Ordinal);
        foreach (var target in tracked)
        {
            var converted = 0L;
            foreach (var order in before)
            {
                if (order.Pending <= 0 || !target.ExistingShipments.TryGetValue(order.Id, out var trackedUnits)) continue;
                var remaining = Math.Min(trackedUnits, remainingById.GetValueOrDefault(order.Id));
                converted += trackedUnits - remaining;
                if (remaining > 0) target.ExistingShipments[order.Id] = remaining;
                else target.ExistingShipments.Remove(order.Id);
            }
            foreach (var order in after)
            {
                if (converted <= 0) break;
                if (order.Hardware != target.Id || order.Pending > 0 || beforeIds.Contains(order.Id)) continue;
                var units = (int)Math.Min(converted, order.Units);
                target.ExistingShipments.Add(order.Id, units);
                converted -= units;
            }
            target.Unreceived += converted;
        }
    }

    private static void ReconcileDeliveries(Target[] tracked, HashSet<string> before, HashSet<string> after,
        HashSet<string> rejectedOrders)
    {
        foreach (var target in tracked)
        {
            foreach (var (order, units) in target.Shipments.ToArray())
            {
                if (after.Contains(order)) continue;
                target.Shipments.Remove(order);
                if (before.Contains(order) && !rejectedOrders.Contains(order)) target.Delivered += units;
                else target.Unreceived += units;
            }
            foreach (var (order, units) in target.ExistingShipments.ToArray())
            {
                if (after.Contains(order)) continue;
                target.ExistingShipments.Remove(order);
                if (before.Contains(order) && !rejectedOrders.Contains(order)) target.ExistingDelivered += units;
                else target.Unreceived += units;
            }
            if (target.Cancelled || target.Remaining > 0 || target.AwaitingDelivery) continue;
            if (target.ExistingDelivered + target.Delivered < target.Quantity)
            {
                target.Status = "Finished with unreceived units";
                continue;
            }
            Targets.Remove((target.PowerEquipment, target.Id));
            message = $"{target.Name} target complete. Delivery received.";
        }
    }

    private static byte ReceiveUsed(nint sim, nint company, nint order, nint info)
    {
        var result = receiveUsed(sim, company, order, info);
        if (result == 0 && rejected != null)
        {
            try { rejected.Add(OrderId(order)); }
            catch (Exception ex) { Report(ex); }
        }
        return result;
    }

    private static void Report(Exception ex)
    {
        if (lastError == ex.Message) return;
        lastError = ex.Message;
        LogTo(ProcurementProject, $"Auto Procurement: {ex}");
    }
}
