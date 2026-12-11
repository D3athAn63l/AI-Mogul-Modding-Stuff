using System.Runtime.InteropServices;
using MCStartMod.Policy;

namespace MCStartMod.Runtime;

internal static class GreenPower
{
    private const int CompanyPlants = 0x3D0, WorldTick = 0x38;
    private const int PlantTypeId = 0x20, CapacityMW = 0x30, ReadyAt = 0x38;
    private const string Solar = "solar_storage", Nuclear = "smr";
    private delegate double FirmCapacity(nint sim, nint company, nint center, nint info);
    private static FirmCapacity original = null!;
    private static AbilityOptions options = null!;
    [ThreadStatic] private static double solarFactor;

    internal static void Start(AbilityOptions configured, nint target)
    {
        options = configured;
        RuntimeAdapter.Hook(target, "PlantFirmMW", (FirmCapacity)Calculate, trampoline => original = trampoline);
    }

    private static double Calculate(nint sim, nint company, nint center, nint info)
    {
        var previous = solarFactor;
        solarFactor = 0;
        try
        {
            if (RuntimeAdapter.Enabled && company != 0 && Marshal.ReadIntPtr(company, CompanyPlants) is var plants && plants != IntPtr.Zero &&
                Marshal.ReadInt32(plants, 0x18) > 0 && Game.Player(sim) == company)
            {
                var now = Marshal.ReadInt64(Game.World(sim), WorldTick);
                double solarMW = 0;
                foreach (var plant in Game.Items(plants))
                {
                    if (Marshal.ReadInt64(plant, ReadyAt) > now || Type(plant) != Solar) continue;
                    var capacity = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(plant, CapacityMW));
                    if (double.IsFinite(capacity) && capacity > 0) solarMW += capacity;
                }
                solarFactor = options.SolarFirmMultiplier(solarMW);
            }
            return original(sim, company, center, info);
        }
        finally { solarFactor = previous; }
    }

    private static string Type(nint plant) => Game.Text(Marshal.ReadIntPtr(plant, PlantTypeId));

    internal static double FirmFraction(nint plant, double vanilla) =>
        solarFactor == 0 || plant == 0 ? vanilla : Type(plant) switch
        {
            Solar => solarFactor,
            Nuclear => 1,
            _ => vanilla
        };
}
