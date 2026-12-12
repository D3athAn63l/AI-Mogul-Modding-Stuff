using System.Text.Json;

namespace MCStartMod.Procurement;

internal sealed record MarketRow(string Id, string Name, string Vendor, bool Used, int Stock, double Price,
    double Memory, double Power, double Fp16, double Fp8, double Fp4, double Int8, int VendorBackorder, int Incoming,
    bool PowerEquipment = false, double CapacityMW = 0);

internal sealed record BuyTarget(string Id, string Name, int Quantity, double? MaxPrice, bool AllowUsed,
    int ExistingOrders, int Ordered, int Delivered, long Unreceived, int Remaining, string Status,
    bool PowerEquipment = false, int MinimumOrder = 1);

internal sealed record ProcurementCommand(string Key, string Session, string Action, string Hardware,
    int Quantity = 0, double MaxPrice = 0, bool AllowUsed = false, bool IgnorePriceCap = false,
    bool PowerEquipment = false, int MinimumOrder = 1);

internal sealed record MarketSnapshot(string Session, string Date, string City, double Cash,
    MarketRow[] Market, BuyTarget[] Targets, string Message, string Acknowledged);

internal static class ProcurementFiles
{
    internal const string Snapshot = "market.json";
    internal const string Command = "request.json";

    internal static T? Read<T>(string path) where T : class
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return JsonSerializer.Deserialize<T>(stream);
        }
        catch (FileNotFoundException) { return null; }
    }

    internal static void Write<T>(string path, T value, JsonSerializerOptions? options = null)
    {
        var temp = path + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, options));
        File.Move(temp, path, overwrite: true);
    }
}
