using MCStartMod.Procurement;
using static MCStartMod.Runtime.Game;

namespace MCStartMod.Runtime;

internal sealed partial class ProcurementGame
{
    private const int SimulationData = 0x5C8, DataRules = 0x50, MaximumOrderUnits = 0x54C;
    private const int DataPowerVendors = 0xF0, WorldPowerVendors = 0xB0, PowerVendorStock = 0x78;
    private const int CompanyPowerOrders = 0x3D8;

    private delegate int ShelfUnits(nint sim, nint id, nint info);
    private delegate double EquipmentCost(nint sim, nint id, int units, nint company, nint info);
    private delegate nint EquipmentPurchase(nint sim, nint company, nint id, int units, nint info);

    private readonly (Lookup Call, nint Info) powerDefinition = Bind<Lookup>("Equipment", 1, 0x383290);
    private readonly (HardwareTest Call, nint Info) powerReleased = Bind<HardwareTest>("EquipmentReleased", 1, 0x383420);
    private readonly (ShelfUnits Call, nint Info) powerShelf = Bind<ShelfUnits>("EquipmentShelfUnits", 1, 0x384AF0);
    private readonly (EquipmentCost Call, nint Info) powerCost = Bind<EquipmentCost>("EquipmentOrderCost", 3, 0x387AE0);
    private readonly (EquipmentPurchase Call, nint Info) powerBuy = Bind<EquipmentPurchase>("BuyPowerEquipment", 3, 0x387C70);

    private static Order[] PowerOrders(nint player) => Items(Ref(player, CompanyPowerOrders)).Select(order =>
        new Order(OrderId(order), Text(Ref(order, 0x18)), Int(order, 0x20), Int(order, 0x24))).ToArray();

    private IEnumerable<MarketRow> PowerMarket(nint sim, nint player)
    {
        var orders = PowerOrders(player).ToLookup(order => order.Hardware);
        foreach (var vendor in Items(Ref(World(sim), WorldPowerVendors)))
        {
            foreach (var item in Items(Ref(vendor, PowerVendorStock)))
            {
                if (Int(item, 0x18) <= 0) continue;
                var id = Ref(item, 0x10);
                if (id == 0) continue;
                foreach (var offer in PowerOffer(sim, player, id, orders[Text(id)])) yield return offer;
            }
        }
    }

    private MarketRow[] PowerOffer(nint sim, nint player, nint id, IEnumerable<Order> orders)
    {
        var def = powerDefinition.Call(sim, id, powerDefinition.Info);
        if (def == 0 || powerReleased.Call(sim, def, powerReleased.Info) == 0) return [];
        var units = powerShelf.Call(sim, id, powerShelf.Info);
        if (units <= 0) return [];
        var price = powerCost.Call(sim, id, 1, player, powerCost.Info);
        if (!double.IsFinite(price) || price <= 0) return [];

        var vendorId = Text(Ref(def, 0x18));
        var vendors = Items(Ref(Ref(sim, SimulationData), DataPowerVendors));
        var vendor = vendors.FirstOrDefault(item => Text(Ref(item, 0x10)) == vendorId);
        return [new(Text(id), Text(Ref(def, 0x28)), vendor == 0 ? vendorId : Text(Ref(vendor, 0x20)),
            false, units, price, 0, 0, 0, 0, 0, 0, Count(orders, order => order.Pending),
            Count(orders, order => order.Units - order.Pending), true, Double(def, 0x50))];
    }

    internal static int PowerBatchLimit(nint sim) => Int(Ref(Ref(sim, SimulationData), DataRules), MaximumOrderUnits);

    private (bool Success, string Code) BuyPower(nint sim, nint player, nint id, int quantity, double? maxPrice)
    {
        // This game command automatically backorders shortages. Recheck stock on the simulation thread.
        if (quantity > powerShelf.Call(sim, id, powerShelf.Info)) return (false, "stock changed");
        var total = powerCost.Call(sim, id, quantity, player, powerCost.Info);
        if (!double.IsFinite(total) || total <= 0 || (maxPrice.HasValue && total > maxPrice.Value * quantity))
            return (false, "quote changed");
        var result = Required(powerBuy.Call(sim, player, id, quantity, powerBuy.Info), "power purchase result");
        return (IntResult(result), Text(Ref(result, 0x18)));
    }

    private static bool IntResult(nint result) => System.Runtime.InteropServices.Marshal.ReadByte(result, 0x10) != 0;
}
