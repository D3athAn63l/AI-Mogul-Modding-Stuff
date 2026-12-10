using System.Globalization;
using System.Runtime.InteropServices;
using MCStartMod.Runtime;

namespace MarketAdvisor.Runtime;

// IL2CPP object offsets are from the fingerprinted build 27220342 type map.
// This reader is called only on Unity's published view, after GameBootstrap.Update.
internal sealed class MarketReader
{
    private delegate double PlanUsers(nint stats, nint id, nint method);
    private delegate int MonthTicks(nint sim, nint method);
    private delegate long CalendarDate(nint sim, nint method);
    private readonly nint date = Game.Method("DayText", 0, 0x3F2750).Info;
    private readonly (nint Info, nint Code) month = Game.Method("get_MonthTicks", 0, 0x3EE280);
    private readonly (nint Info, nint Code) calendar = Game.Method("get_Date", 0, 0x3EDED0);
    private readonly (nint Info, nint Code) users = Game.Method(
        Game.FindClass("AITycoon.Core", "AITycoon.Core", "ViewStats"), "PlanUsers", 1, 0x55ED80);
    private readonly double billable = ReadRule("billableRatio");
    private readonly double tickHours = ReadRule("tickHours");

    private static double ReadRule(string key)
    {
        using var file = File.OpenRead(Path.Combine(Doorstop.Entrypoint.Root, "AIMogul_Data", "StreamingAssets", "Data", "game.json"));
        using var data = System.Text.Json.JsonDocument.Parse(file);
        return data.RootElement.GetProperty("rules").GetProperty(key).GetDouble();
    }
    private static nint Ref(nint obj, int o) => Marshal.ReadIntPtr(obj, o);
    private static int Int(nint obj, int o) => Marshal.ReadInt32(obj, o);
    private static long Long(nint obj, int o) => Marshal.ReadInt64(obj, o);
    private static bool Flag(nint obj, int o) => Marshal.ReadByte(obj, o) != 0;
    private static string Str(nint obj, int o) => Game.Text(Ref(obj, o));
    private static double? Num(nint obj, int o)
    {
        var value = BitConverter.Int64BitsToDouble(Long(obj, o));
        return double.IsFinite(value) ? value : null;
    }
    private static string? Optional(string text) => text.Length == 0 ? null : text;

    private static int ArrayLength(nint array)
    {
        var length = array == 0 ? 0 : Long(array, 0x18);
        if (length is < 0 or > 100_000) throw new InvalidDataException("Unexpected IL2CPP array length.");
        return (int)length;
    }
    private static IEnumerable<nint> List(nint list)
    {
        if (list == 0) yield break;
        var array = Ref(list, 0x10);
        var count = Int(list, 0x18);
        if (count < 0 || count > ArrayLength(array)) throw new InvalidDataException("Unexpected IL2CPP list length.");
        for (var i = 0; i < count; i++)
        {
            var item = Ref(array, 0x20 + i * IntPtr.Size);
            if (item != 0) yield return item;
        }
    }
    private static double?[] Doubles(nint array) =>
        Enumerable.Range(0, ArrayLength(array)).Select(i => Num(array, 0x20 + i * sizeof(double))).ToArray();

    internal Snapshot Read(nint bootstrap, nint sim, nint player, long processStart, string session)
    {
        var state = Game.World(sim);
        var stats = Ref(bootstrap, 0x48);
        var tick = Long(state, 0x38);
        var ticks = Marshal.GetDelegateForFunctionPointer<MonthTicks>(month.Code)(sim, month.Info);
        var companyList = List(Ref(state, 0x90)).ToArray();
        var contracts = List(Ref(state, 0x108))
            .Where(contract => Int(contract, 0x24) == Int(player, 0x40) && Long(contract, 0x50) > tick)
            .Select(ReadContract).ToArray();
        var models = new List<Model>();
        var plans = new List<Plan>();
        var allocations = new List<Allocation>();
        var companies = companyList.Select(c => (Id: Game.CompanyId(c), Name: CompanyName(c), Users: Num(c, 0x1A8))).ToArray();
        var population = companies.Sum(c => c.Users.GetValueOrDefault());
        foreach (var company in companyList)
        {
            var id = Game.CompanyId(company);
            var owned = company == player;
            var visible = List(Ref(company, 0x388))
                .Where(m => owned || Int(m, 0xB0) is 3 or 4).ToArray();
            var ids = visible.Select(m => Str(m, 0x10)).ToHashSet(StringComparer.Ordinal);
            var deployed = List(Ref(company, 0x450)).Where(d => ids.Contains(Str(d, 0x18)))
                .Select(d => ReadAllocation(id, d, owned)).ToArray();
            allocations.AddRange(deployed);
            var byModel = deployed.ToLookup(d => d.ModelId);
            var rates = owned
                ? List(Ref(company, 0x410)).ToDictionary(p => Str(p, 0x10), p => Num(p, 0x50), StringComparer.Ordinal)
                : new Dictionary<string, double?>();
            foreach (var model in visible)
                models.Add(ReadModel(id, model, owned, byModel[Str(model, 0x10)], rates));
            foreach (var plan in List(Ref(company, 0x470)))
            {
                var terms = Ref(plan, 0x18);
                if (terms != 0 && (owned || Flag(terms, 0x38) || Flag(plan, 0x38)))
                    plans.Add(ReadPlan(id, owned ? stats : 0, plan, terms));
            }
        }
        return new(1, processStart, "Live", "AI Mogul 1.0.11 · Steam build 27220342", session,
            Game.Text(Game.Invoke(date, sim)), tick, ticks > 0 ? ticks : null, Game.CompanyId(player),
            CompanyName(player), ReadFinance(sim, player, tick), companies.Select(c => new Company(
                c.Id, c.Name, c.Users, population > 0 ? c.Users / population : null)).ToArray(),
            models.ToArray(), plans.ToArray(), contracts, allocations.ToArray(), ReadPools(player),
            Num(state, 0x1E0), stats == 0 ? null : Num(stats, 0x10),
            stats == 0 ? null : Num(stats, 0x18), TokensPerAnswer(state), ReadGeneratedGpus(state));
    }

    private static string CompanyName(nint company) => Optional(Str(company, 0x30)) ?? Str(company, 0x28);

    private static GpuRelease[] ReadGeneratedGpus(nint world)
    {
        const int futureHardware = 0xA0;
        var releases = new List<GpuRelease>();
        foreach (var gpu in List(Ref(world, futureHardware)))
        {
            if (!DateOnly.TryParseExact(Str(gpu, 0x28), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var day)) continue;
            releases.Add(new(Str(gpu, 0x10), Str(gpu, 0x20), Str(gpu, 0x18), day, Num(gpu, 0xA8) ?? 0,
                Num(gpu, 0xB0) ?? 0, Num(gpu, 0xB8) ?? 0, Num(gpu, 0xC0) ?? 0, Num(gpu, 0xC8) ?? 0,
                Num(gpu, 0xD0) ?? 0, Num(gpu, 0xD8) ?? 0, Flag(gpu, 0xF9),
                ReadSizes(Ref(gpu, 0x58)), Int(gpu, 0x60),
                DateOnly.TryParseExact(Str(gpu, 0x68), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var rackDate) ? rackDate : null, Str(gpu, 0x70)));
        }
        return releases.ToArray();
    }

    private static int[] ReadSizes(nint array) =>
        Enumerable.Range(0, ArrayLength(array)).Select(i => Int(array, 0x20 + i * sizeof(int))).ToArray();

    private Finance ReadFinance(nint sim, nint company, long tick)
    {
        var rawDate = Marshal.GetDelegateForFunctionPointer<CalendarDate>(calendar.Code)(sim, calendar.Info);
        var now = new DateTime(rawDate & 0x3fff_ffff_ffff_ffff);
        var elapsed = (now - new DateTime(now.Year, now.Month, 1)).TotalHours;
        var monthStart = tick - (long)Math.Floor(elapsed / tickHours);
        var customer = Num(company, 0x1D0);
        double subscription = 0, api = 0;
        foreach (var row in List(Ref(company, 0x478)))
        {
            if (Long(row, 0x10) < monthStart) continue;
            var amount = Num(row, 0x20).GetValueOrDefault();
            switch (Str(row, 0x18))
            {
                case "subscription": subscription += amount; break;
                case "api":
                case "relay_api": api += amount; break;
            }
        }
        var reconciled = customer.HasValue && Math.Abs(subscription + api - customer.Value) <= Math.Max(.01, Math.Abs(customer.Value) * 1e-8);
        return new(Num(company, 0xB0), Num(company, 0x188), Num(company, 0x190), Num(company, 0x178),
            Num(company, 0x180), customer, reconciled ? subscription : null, reconciled ? api : null);
    }

    private Model ReadModel(string company, nint model, bool owned, IEnumerable<Allocation> deployed,
        Dictionary<string, double?> hourlyRates)
    {
        var evaluations = List(Ref(model, 0x188)).Where(e => Flag(e, 0x30)).ToArray();
        double? Score(string key)
        {
            var e = evaluations.Where(row => Str(row, 0x10) == key)
                .OrderByDescending(row => Long(row, 0x28)).FirstOrDefault();
            return e == 0 ? null : Num(e, 0x38);
        }
        double? Cost(bool api)
        {
            var rows = deployed.Where(d => d.Api == api && d.Capacity > 0).ToArray();
            if (rows.Length == 0 || rows.Any(d => hourlyRates.GetValueOrDefault(d.HardwarePoolId) is not > 0))
                return null;
            return rows.Sum(d => hourlyRates[d.HardwarePoolId]!.Value * d.Nodes * tickHours) / rows.Sum(d => d.Capacity!.Value);
        }
        var a = Ref(model, 0x138);
        var api = a == 0 || (!owned && !Flag(a, 0x10)) ? null : new Api(Flag(a, 0x10), owned && Flag(a, 0x11),
            Num(a, 0x18), owned ? Num(a, 0x20) : null, Int(a, 0x30),
            owned ? Num(a, 0x40) : null, owned ? Num(a, 0x48) : null);
        var valueRate = a == 0 ? null : Num(a, 0x18);
        var kind = Int(model, 0x178);
        return new(company, Str(model, 0x10), Str(model, 0x18), kind, Int(model, 0xB0),
            Num(model, 0x40), Num(model, 0x48), Score("liangchi"), Score("taskgauge"),
            owned ? Doubles(Ref(model, 0x88)) : [], owned ? Num(model, 0x78) : null, Int(model, 0xA0),
            Flag(model, 0xA4), Flag(model, 0xA5), owned ? List(Ref(model, 0x98))
                .Select(q => $"{Str(q, 0x18)} {Int(q, 0x20)}-bit".Trim()).Distinct().ToArray() : [],
            api, owned ? Cost(false) : null, owned ? Cost(true) : null,
            kind == 0 && valueRate > 0 && billable > 0 ? 1 / (valueRate * billable) : null);
    }

    private Plan ReadPlan(string company, nint stats, nint plan, nint terms)
    {
        var id = Ref(plan, 0x10);
        var count = stats == 0 || id == 0 || Ref(stats, 0x98) == 0 ? (double?)null :
            Marshal.GetDelegateForFunctionPointer<PlanUsers>(users.Code)(stats, id, users.Info);
        var worth = Num(plan, 0x80);
        return new(company, Game.Text(id), Str(terms, 0x10), Str(terms, 0x18), Num(terms, 0x20),
            Num(terms, 0x28), Flag(terms, 0x38), Flag(plan, 0x38),
            count.HasValue && double.IsFinite(count.Value) ? count : null, worth is >= 0 and <= 1 ? worth : null,
            Flag(plan, 0x20), List(Ref(terms, 0x30)).Select(p => new PlanItem(Str(p, 0x10), Num(p, 0x18))).ToArray(),
            List(Ref(terms, 0x40)).Select(a => new Allowance(Int(a, 0x10), Num(a, 0x18))).ToArray());
    }

    private static Contract ReadContract(nint c) => new(Str(c, 0x10), Str(c, 0x18), Int(c, 0x68),
        Num(c, 0x30), Num(c, 0x28), Long(c, 0x50), Flag(c, 0x48), Num(c, 0x60),
        Num(c, 0x38), Num(c, 0x40), Int(c, 0x20));

    private static Allocation ReadAllocation(string company, nint d, bool owned) => new(company, Str(d, 0x18),
        owned ? Optional(Str(d, 0x90)) : null, owned ? Str(d, 0x20) : "", Flag(d, 0x88), Int(d, 0x28),
        Int(d, 0x2C), Int(d, 0x30), Str(d, 0x68), Num(d, 0x38), owned ? Num(d, 0x40) : null,
        owned ? Num(d, 0x48) : null, owned ? Num(d, 0x58) : null, Num(d, 0x98), Num(d, 0xA0));

    private static PoolModel[] ReadPools(nint player)
    {
        return List(Ref(player, 0x458)).SelectMany(pool =>
        {
            var reserved = List(Ref(pool, 0x20)).Sum(row => Math.Max(0, Int(row, 0x18)));
            return List(Ref(pool, 0x28)).Select(m => new PoolModel(Str(pool, 0x10), Str(pool, 0x18),
                Str(m, 0x10), Flag(m, 0x35), Flag(m, 0x34), Flag(m, 0x37), Flag(m, 0x36),
                Int(m, 0x28), Int(m, 0x2C), Str(m, 0x20), reserved));
        }).ToArray();
    }

    private static double? TokensPerAnswer(nint world)
    {
        var analytics = Ref(world, 0x140);
        if (analytics == 0) return null;
        var week = List(Ref(analytics, 0x10)).LastOrDefault(w => Int(w, 0x18) == 0 && Num(w, 0x38) > 0);
        return week == 0 ? null : Num(week, 0x40) / Num(week, 0x38);
    }
}
