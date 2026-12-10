using System.Runtime.InteropServices;
using MCStartMod.Procurement;
using static MCStartMod.Runtime.Game;

namespace MCStartMod.Runtime;

internal sealed partial class ProcurementGame
{
    private delegate nint Lookup(nint sim, nint id, nint info);
    private delegate nint NameLookup(nint sim, nint id, byte chinese, nint info);
    private delegate double Price(nint sim, nint id, nint info);
    private delegate double RegionalPrice(nint sim, nint id, nint city, nint info);
    private delegate byte HardwareTest(nint sim, nint hardware, nint info);
    private delegate byte RegionalTest(nint sim, nint city, nint hardware, nint info);

    private readonly (Lookup Call, nint Info) hardware = Bind<Lookup>("Hardware", 1, 0x3F2570);
    private readonly (Lookup Call, nint Info) stock = Bind<Lookup>("Stock", 1, 0x2EDB20);
    private readonly (NameLookup Call, nint Info) vendorName = Bind<NameLookup>("VendorName", 2, 0x2F3BA0);
    private readonly (Price Call, nint Info) spot = Bind<Price>("SpotPrice", 1, 0x414CA0);
    private readonly (RegionalPrice Call, nint Info) usedPrice = Bind<RegionalPrice>("UsedPriceAt", 2, 0x3D4320);
    private readonly (HardwareTest Call, nint Info) released = Bind<HardwareTest>("Released", 1, 0x3F26A0);
#if MARKET_ADVISOR
    private readonly (HardwareTest Call, nint Info) scaleUp = Bind<HardwareTest>("ScaleUpAvailable", 1, 0x2B7AD0);

    internal bool CalendarReleased(nint sim, nint id, bool rack)
    {
        var definition = hardware.Call(sim, id, hardware.Info);
        var test = rack ? scaleUp : released;
        return definition != 0 && test.Call(sim, definition, test.Info) != 0;
    }
#endif
    private readonly (HardwareTest Call, nint Info) discontinued = Bind<HardwareTest>("Discontinued", 1, 0x413C20);
    private readonly (RegionalTest Call, nint Info) restricted = Bind<RegionalTest>("RestrictedAt", 2, 0x3D3620);
    private readonly (RegionalTest Call, nint Info) usedBarred = Bind<RegionalTest>("UsedBarredAt", 2, 0x3D3720);
    private readonly nint dayText = Method("DayText", 0, 0x3F2750).Info;
    private readonly nint quote = Method("QuoteCart", 2, 0x3ED470).Info;
    private readonly nint checkout = Method("Checkout", 2, 0x3ED930).Info;
    private readonly nint cartClass = CoreClass("PurchaseCart");
    private readonly nint lineClass = CoreClass("PurchaseLine");
    private readonly nint cartCtor;
    private readonly nint lineCtor;

    internal ProcurementGame()
    {
        cartCtor = Method(cartClass, ".ctor", 0, 0x528820).Info;
        lineCtor = Method(lineClass, ".ctor", 0, 0x528810).Info;
    }

    private static (T, nint) Bind<T>(string name, int arity, int rva) where T : Delegate
    {
        var method = Method(name, arity, rva);
        return (Marshal.GetDelegateForFunctionPointer<T>(method.Code), method.Info);
    }

    private static nint CoreClass(string name) => FindClass("AITycoon.Core", "AITycoon.Core", name);

    // Layouts are from build-27220342-types.json. Entrypoint checks the exact game build before use.
    private const int WorldTick = 0x38, WorldVendors = 0xA8, VendorStock = 0x70;
    private const int CompanyCity = 0x38, CompanyCash = 0xB0, CompanyOrders = 0x418;
    private const int StockHardware = 0x10, NewStock = 0x18, UsedStock = 0x1C;

    private static nint Ref(nint obj, int offset) => Marshal.ReadIntPtr(obj, offset);
    private static int Int(nint obj, int offset) => Marshal.ReadInt32(obj, offset);
    private static double Double(nint obj, int offset) => BitConverter.Int64BitsToDouble(Marshal.ReadInt64(obj, offset));

    internal static long Tick(nint sim) => Marshal.ReadInt64(World(sim), WorldTick);
    internal string Date(nint sim) => Text(Invoke(dayText, sim));
    internal static string City(nint company) => Text(Ref(company, CompanyCity));
    internal static double Cash(nint company) => Double(company, CompanyCash);
    internal static string OrderId(nint order) => Text(Ref(order, 0x10));

    internal sealed record Order(string Id, string Hardware, int Units, int Pending);

    internal static Order[] Orders(nint player, bool powerEquipment = false)
    {
        if (powerEquipment) return PowerOrders(player);
        var orders = new List<Order>();
        foreach (var order in Items(Ref(player, CompanyOrders)))
        {
            var spec = Ref(order, 0x20);
            if (spec == 0) continue;
            var id = Text(Ref(spec, 0x20));
            var nodes = Math.Max(0, Int(order, 0x28));
            var pending = Math.Max(0, Int(order, 0x40));
            var units = (int)Math.Min(int.MaxValue, (long)nodes * Math.Max(0, Int(spec, 0x28)));
            orders.Add(new(OrderId(order), id, Math.Max(units, pending), pending));
        }
        return orders.ToArray();
    }

    internal MarketRow[] Market(nint sim, nint player)
    {
        var rows = new List<MarketRow>();
        var existing = Orders(player).ToLookup(order => order.Hardware);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var vendor in Items(Ref(World(sim), WorldVendors)))
        {
            foreach (var item in Items(Ref(vendor, VendorStock)))
            {
                if (Int(item, NewStock) <= 0 && Int(item, UsedStock) <= 0) continue;
                var id = Ref(item, StockHardware);
                var key = Text(id);
                if (key.Length == 0 || !visited.Add(key)) continue;
                rows.AddRange(Offers(sim, player, id, existing[key]));
            }
        }
        rows.AddRange(PowerMarket(sim, player));
        return rows.OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(row => row.Used).ToArray();
    }

    internal MarketRow[] Offers(nint sim, nint player, nint id, IEnumerable<Order> orders, bool powerEquipment = false)
    {
        if (powerEquipment) return PowerOffer(sim, player, id, orders);
        var def = hardware.Call(sim, id, hardware.Info);
        var item = stock.Call(sim, id, stock.Info);
        var city = Ref(player, CompanyCity);
        if (def == 0 || item == 0 || city == 0 || released.Call(sim, def, released.Info) == 0) return [];

        var name = Text(Ref(def, 0x20));
        var key = Text(id);
        var vendor = Text(vendorName.Call(sim, Ref(def, 0x18), 0, vendorName.Info));
        var pending = Count(orders, o => o.Pending);
        var incoming = Count(orders, o => o.Units - o.Pending);
        MarketRow Row(bool used, int count, double price) => new(key, name, vendor, used, count, price,
            Double(def, 0xA8), Double(def, 0xD8), Double(def, 0xB8), Double(def, 0xC0),
            Double(def, 0xC8), Double(def, 0xD0), pending, incoming);

        var result = new List<MarketRow>(2);
        var availableNew = Int(item, NewStock);
        if (availableNew > 0 && discontinued.Call(sim, def, discontinued.Info) == 0 &&
            restricted.Call(sim, city, def, restricted.Info) == 0)
        {
            var price = spot.Call(sim, id, spot.Info);
            if (double.IsFinite(price) && price > 0) result.Add(Row(false, availableNew, price));
        }
        var availableUsed = Int(item, UsedStock);
        if (availableUsed > 0 && usedBarred.Call(sim, city, def, usedBarred.Info) == 0)
        {
            var price = usedPrice.Call(sim, id, city, usedPrice.Info);
            if (double.IsFinite(price) && price > 0) result.Add(Row(true, availableUsed, price));
        }
        return result.ToArray();
    }

    internal static int Count(IEnumerable<Order> orders, Func<Order, int> quantity) =>
        (int)Math.Min(int.MaxValue, orders.Sum(order => (long)quantity(order)));

    internal string Name(nint sim, nint id, bool powerEquipment = false)
    {
        if (powerEquipment)
        {
            var equipment = powerDefinition.Call(sim, id, powerDefinition.Info);
            return equipment == 0 ? "" : Text(Ref(equipment, 0x28));
        }
        var def = hardware.Call(sim, id, hardware.Info);
        return def == 0 ? "" : Text(Ref(def, 0x20));
    }

    internal (bool Success, string Code) Buy(nint sim, nint player, nint id, int quantity, double? maxPrice, bool used,
        bool powerEquipment = false)
    {
        if (powerEquipment) return BuyPower(sim, player, id, quantity, maxPrice);
        var cart = Required(il2cpp_object_new(cartClass), "purchase cart");
        var cartHandle = Required(il2cpp_gchandle_new(cart, 0), "purchase cart handle");
        try
        {
            Invoke(cartCtor, cart);
            var line = Required(il2cpp_object_new(lineClass), "purchase line");
            var lineHandle = Required(il2cpp_gchandle_new(line, 0), "purchase line handle");
            try
            {
                Invoke(lineCtor, line);
                il2cpp_gc_wbarrier_set_field(line, line + 0x28, id);
                Marshal.WriteInt32(line, 0x30, quantity);
                Marshal.WriteByte(line, 0x34, used ? (byte)1 : (byte)0);
                Marshal.WriteByte(line, 0x35, 0); // Stock only. The vendor queue is never requested.
                var list = Required(Ref(cart, 0x10), "purchase lines");
                var add = Required(il2cpp_class_get_method_from_name(il2cpp_object_get_class(list), "Add", 1),
                    "purchase line Add");
                Invoke(add, list, line);
                var ceiling = maxPrice * quantity;
                // The game's cart constructor defaults to -1 for an uncapped checkout.
                if (ceiling is double cap) Marshal.WriteInt64(cart, 0x18, BitConverter.DoubleToInt64Bits(cap));
                var quoted = Required(Invoke(quote, sim, player, cart), "purchase quote");
                var code = Text(Ref(quoted, 0x10));
                var total = Double(quoted, 0x18);
                if (code.Length != 0 && code != "ok") return (false, code);
                if (!double.IsFinite(total) || total <= 0 || (ceiling.HasValue && total > ceiling.Value))
                    return (false, "quote changed");
                var result = Required(Invoke(checkout, sim, player, cart), "checkout result");
                return (Marshal.ReadByte(result, 0x10) != 0, Text(Ref(result, 0x18)));
            }
            finally { il2cpp_gchandle_free(lineHandle); }
        }
        finally { il2cpp_gchandle_free(cartHandle); }
    }
}
