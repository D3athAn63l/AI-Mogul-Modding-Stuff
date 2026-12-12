using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using MCStartMod.Policy;
using static Doorstop.Entrypoint;

namespace MCStartMod.Runtime;

internal static class RuntimeAdapter
{
    [DllImport("MCStartMod.MinHook")] private static extern int MH_Initialize();
    [DllImport("MCStartMod.MinHook")] private static extern int MH_CreateHook(nint target, nint callback, out nint original);
    [DllImport("MCStartMod.MinHook")] private static extern int MH_EnableHook(nint target);
    [DllImport("MCStartMod.Economy")] private static extern int InstallEconomySites(nint module, Scalar callback, int group);
    [DllImport("kernel32.dll")] private static extern nint GetCommandLineW();
    private delegate double Scalar(nint sim, nint company, int operation, double value);
    private delegate double Pair(nint sim, nint first, nint second, nint info);
    private delegate double Amount(nint sim, nint company, nint info);
    private delegate nint Targets(nint sim, nint company, nint info);
    private delegate int Count(nint sim, nint company, nint role, nint info);
    private delegate void MonthlyFinanceCall(nint sim, nint info);
    private delegate void LedgerCall(nint sim, nint company, double amount, nint category, byte operating, nint info);
    private delegate int SiteDays(nint sim, int nodes, nint city, nint company, nint info);
    private delegate int GridDays(nint sim, nint city, double mw, nint company, nint info);
    private delegate int PlantDays(nint sim, nint type, double mw, nint city, nint company, nint info);
    private delegate nint RushQuote(nint sim, nint company, nint kind, nint id, double fraction, nint info);
    private static readonly Scalar NativeAdjustment = AdjustNative;
    private static readonly List<Delegate> Roots = new();
    private static readonly ConcurrentDictionary<string, byte> Samples = new();
    private static readonly string[] Roles = ["data","systems","data","research","business","data"];
    private static readonly string[] Calculations = ["DataStaffNeed","MeasureCoverage","TickMediaData","FinishResearchGrade","BusinessFactor","TrainingExecution"];
    private static AbilityOptions config = null!;
    private static bool trace, observe, skillReady, payrollReady, hiringReady;
    [ThreadStatic] private static bool planning;
    private static Count teamCount = null!;
    private static nint countInfo;
    private static Pair teamSkill = null!, talentShare = null!, signingFee = null!;
    private static Pair researchRate = null!;
    private static Amount trainingExecution = null!;
    private static SiteDays buildDays = null!, expansionDays = null!;
    private static GridDays powerQuotaDays = null!;
    private static PlantDays plantDays = null!;
    private static RushQuote quoteRush = null!;
    [ThreadStatic] private static (nint Sim, nint Company, nint Kind) rushScope;
    private static MonthlyFinanceCall monthlyFinance = null!;
    private static LedgerCall ledger = null!;
    private static nint ledgerInfo, investmentCategory;
    private static Amount payroll = null!;
    private static Targets targets = null!;
    private static Pair? projectedSkill;
    private static Amount? businessFactor;
    private static nint skillInfo, businessInfo;
    internal static volatile bool Enabled;

    internal static void InitializeHooks()
    {
        var result = MH_Initialize();
        if (result is not (0 or 1)) Check(result, "Initialize MinHook");
    }

    internal static void Start(AbilityOptions options)
    {
        config = options;
        var flags = (Marshal.PtrToStringUni(GetCommandLineW()) ?? "").Split(' ');
        trace = flags.Contains("-mcstart-trace");
        observe = flags.Contains("-mcstart-observe");
        Log($"AI Mogul Steam build 27220342. Config enabled={config.Enabled} observe={observe}. Supplementary recruitment, retention and progression effects inactive.");
        if (!config.Enabled && !trace) { Log("Ability disabled. Vanilla calculations active."); return; }
        if (trace) Try("payroll observer", () =>
            Hook("Payroll",1,0x2E85C0,(Amount)ObservePayroll, d => payroll = d));
        skillReady = Try("employee effectiveness", () => {
            var count = Game.Method("TeamCount",2,0x4037F0);
            countInfo = count.Info;
            teamCount = Marshal.GetDelegateForFunctionPointer<Count>(count.Code);
            Game.PinRoles(Roles);
            if (trace) {
                var skill = Game.Method("TeamSkill",2,0x4038F0);
                var business = Game.Method("BusinessFactor",1,0x407010);
                projectedSkill = Marshal.GetDelegateForFunctionPointer<Pair>(skill.Code);
                businessFactor = Marshal.GetDelegateForFunctionPointer<Amount>(business.Code);
                skillInfo = skill.Info;
                businessInfo = business.Info;
            }
            Hook("StaffTargets",1,0x406240,(Targets)StaffTargets, d => targets = d);
            Hook("TeamSkill",2,0x4038F0,(Pair)TeamSkill, d => teamSkill = d);
            Hook("TalentShare",2,0x407890,(Pair)TalentShare, d => talentShare = d);
            Native(3);
        });
        payrollReady = Try("salary expenditure", () => {
            Game.Method("ExpensesOf",3,0x2EAFF0);
            Native(1);
        });
        hiringReady = Try("recruitment fees", () => {
            Game.Method("DailyHiring",0,0x3022F0);
            Hook("TalentSigningFee",2,0x407E90,(Pair)SigningFee, d => signingFee = d);
            Native(2);
        });
        var guidingHandsReady = (config.GuidingHandsEnabled || trace) && Try("Guiding Hands", () =>
            Hook("ResearchRate", 2, 0x3A8750, (Pair)ResearchRate, original => researchRate = original));
        var investmentReady = config.Enabled && config.PersonalInvestmentEnabled && !observe
            && config.PersonalInvestmentMonthlyIncome > 0 && Try("Personal Investment", () =>
            {
                var method = Game.Method("Ledger", 4, 0x3F6D90);
                ledgerInfo = method.Info;
                ledger = Marshal.GetDelegateForFunctionPointer<LedgerCall>(method.Code);
                investmentCategory = Game.KeepText("Personal Investment");
                Hook("MonthlyFinance", 0, 0x2ED560, (MonthlyFinanceCall)MonthlyFinance,
                    original => monthlyFinance = original);
            });
        var trainingSpeedReady = (config.DataTrainingSpeedEnabled || trace) && Try("Data Training Speed", () =>
            Hook("TrainingExecution", 1, 0x4491F0, (Amount)TrainingExecution,
                original => trainingExecution = original));
        var constructionEnabled = config.ConstructionSpeedEnabled || trace;
        var buildReady = constructionEnabled && Try("Data centre construction time", () =>
            Hook("DataCenterBuildDays", 3, 0x2F02B0, (SiteDays)BuildDays, original => buildDays = original));
        var expansionReady = constructionEnabled && Try("Data centre expansion time", () =>
            Hook("ExpansionDays", 3, 0x2F0980, (SiteDays)ExpansionDays, original => expansionDays = original));
        var gridReady = constructionEnabled && Try("Grid power upgrade time", () =>
            Hook("PowerQuotaDays", 3, 0x2F14D0, (GridDays)PowerQuotaDays, original => powerQuotaDays = original));
        var plantReady = constructionEnabled && Try("Power plant construction time", () =>
            Hook("PlantDays", 4, 0x2B5DB0, (PlantDays)PowerPlantDays, original => plantDays = original));
        var rushReady = (config.ConstructionRushDiscountEnabled || trace) && Try("Construction Rush discount", () =>
        {
            Native(4);
            Hook("QuoteRush", 4, 0x2B4150, (RushQuote)QuoteRush, original => quoteRush = original);
        });
        Log($"Construction hooks ready: site={buildReady}, expansion={expansionReady}, grid={gridReady}, plant={plantReady}, rush={rushReady}.");
        var greenReady = config.GreenPowerEnabled && !observe && Try("Green Power", () =>
        {
            var method = Game.Method("PlantFirmMW", 2, 0x2B6410);
            Native(5);
            GreenPower.Start(options, method.Code);
        });
        Log($"Green Power hook ready: {greenReady}.");
        Log($"Hooks ready: skill={skillReady}, payroll={payrollReady}, recruitment={hiringReady}, guidingHands={guidingHandsReady}, personalInvestment={investmentReady}, dataTrainingSpeed={trainingSpeedReady}. Configuration determines activation.");
    }

    private static bool Try(string name, Action action)
    {
        try { action(); return true; }
        catch (Exception ex) { Log($"{name} unavailable; vanilla behaviour: {ex.Message}"); return false; }
    }
    private static void Check(int result, string operation)
    {
        if (result != 0) throw new InvalidOperationException($"{operation}: MinHook {result}");
    }
    private static void Native(int group)
    {
        if (InstallEconomySites(Game.Module, NativeAdjustment, group) != 1)
            throw new InvalidOperationException($"Unavailable native calculation group {group}");
    }
    private static void Hook<T>(string name, int arity, int rva, T callback, Action<T> setOriginal) where T : Delegate
        => Hook(Game.Method(name, arity, rva).Code, name, callback, setOriginal);

    internal static void Hook<T>(nint target, string name, T callback, Action<T> setOriginal) where T : Delegate
    {
        Roots.Add(callback);
        Check(MH_CreateHook(target, Marshal.GetFunctionPointerForDelegate(callback), out var original), name);
        setOriginal(Marshal.GetDelegateForFunctionPointer<T>(original));
        Check(MH_EnableHook(target), name);
    }

    private static nint StaffTargets(nint sim, nint company, nint info)
    {
        var previous = planning;
        planning = true;
        try { return targets(sim, company, info); }
        finally { planning = previous; }
    }
    private static double TeamSkill(nint sim, nint company, nint role, nint info)
    {
        var value = teamSkill(sim, company, role, info);
        return planning ? value : Apply(sim, company, "TeamSkill", value, skillReady && config.EmployeeSkillEnabled, config.EmployeeSkillMultiplier, role, true);
    }
    private static double TalentShare(nint sim, nint company, nint direction, nint info) =>
        Apply(sim, company, "TalentShare", talentShare(sim,company,direction,info), skillReady && config.EmployeeSkillEnabled, config.EmployeeSkillMultiplier, direction);
    private static double SigningFee(nint sim, nint talent, nint company, nint info) =>
        Apply(sim, company, "TalentSigningFee", signingFee(sim,talent,company,info), hiringReady && config.HiringCostEnabled, config.HiringCostMultiplier);

    private static double ResearchRate(nint sim, nint company, nint job, nint info) =>
        Apply(sim, company, "Guiding Hands", researchRate(sim, company, job, info),
            config.GuidingHandsEnabled, config.GuidingHandsResearchMultiplier);

    internal static int ScaleFabDesignDays(int days)
    {
        if (!Enabled || observe || !config.Enabled || !config.GuidingHandsEnabled ||
            config.GuidingHandsResearchMultiplier <= 1 || days <= 1)
            return days;

        return (int)Math.Ceiling(days / config.GuidingHandsResearchMultiplier);
    }

    private static double TrainingExecution(nint sim, nint company, nint info) =>
        Apply(sim, company, "Data Training Speed", trainingExecution(sim, company, info),
            config.DataTrainingSpeedEnabled, config.DataTrainingSpeedMultiplier);

    private static void MonthlyFinance(nint sim, nint info)
    {
        if (!Enabled)
        {
            monthlyFinance(sim, info);
            return;
        }
        try
        {
            var player = Game.Player(sim);
            if (player != 0)
            {
                // Use the game's cash and ledger booking path for non-operating funds.
                ledger(sim, player, config.PersonalInvestmentMonthlyIncome,
                    Game.il2cpp_gchandle_get_target(investmentCategory), 0, ledgerInfo);
            }
        }
        catch (Exception ex)
        {
            if (Samples.TryAdd("error/Personal Investment", 0)) Log($"Personal Investment unavailable: {ex.Message}");
        }
        monthlyFinance(sim, info);
    }

    private static double ObservePayroll(nint sim, nint company, nint info)
    {
        var original = payroll(sim,company,info);
        if (Enabled && trace && skillReady && projectedSkill != null && businessFactor != null && company != 0) {
            try {
                var id = Game.CompanyId(company);
                if ((id == "player" || id == "c1") && Samples.TryAdd($"sample/{Game.SessionId(sim)}/{id}",0)) {
                    // These calls sample the same public calculations as gameplay on the current snapshot.
                    // The fixture labels below do not participate in the ownership predicate.
                    foreach (var role in Roles.Distinct()) {
                        var key = Game.Role(role);
                        var nominal = teamSkill(sim, company, key, skillInfo);
                        var effective = projectedSkill(sim, company, key, skillInfo);
                        Log($"Live role sample company={id} role={role} baseline={nominal:R} effective={effective:R}");
                    }
                    Log($"Live business factor company={id} result={businessFactor(sim,company,businessInfo):R}");
                }
            } catch (Exception ex) { if (Samples.TryAdd("sample-error",0)) Log($"Live sample unavailable: {ex.Message}"); }
        }
        return Apply(sim, company, "NominalPayroll", original, false, 1);
    }

    private static int BuildDays(nint sim, int nodes, nint city, nint company, nint info) =>
        ScaleDays(sim, company, "DataCenterBuildDays", buildDays(sim, nodes, city, company, info));

    private static int ExpansionDays(nint sim, int nodes, nint city, nint company, nint info) =>
        ScaleDays(sim, company, "ExpansionDays", expansionDays(sim, nodes, city, company, info));

    private static int PowerQuotaDays(nint sim, nint city, double mw, nint company, nint info) =>
        ScaleDays(sim, company, "PowerQuotaDays", powerQuotaDays(sim, city, mw, company, info));

    private static int PowerPlantDays(nint sim, nint type, double mw, nint city, nint company, nint info) =>
        ScaleDays(sim, company, "PlantDays", plantDays(sim, type, mw, city, company, info));

    private static int ScaleDays(nint sim, nint company, string operation, int days)
    {
        if (days <= 0) return days;
        return Math.Max(1, (int)Math.Ceiling(Apply(sim, company, operation, days,
            config.ConstructionSpeedEnabled, config.ConstructionDurationMultiplier)));
    }

    private static nint QuoteRush(nint sim, nint company, nint kind, nint id, double fraction, nint info)
    {
        var previous = rushScope;
        rushScope = (sim, company, kind);
        try { return quoteRush(sim, company, kind, id, fraction, info); }
        finally { rushScope = previous; }
    }

    private static double AdjustNative(nint sim, nint company, int operation, double value)
    {
        if (!Enabled) return value;
        if (operation == 1) return Apply(sim,company,"PayrollExpense",value,payrollReady && config.SalaryCostEnabled,config.SalaryCostMultiplier);
        if (operation == 2) return Apply(sim,company,"OrdinaryHiringFee",value,hiringReady && config.HiringCostEnabled,config.HiringCostMultiplier);
        if (operation == 3) return Apply(rushScope.Sim, rushScope.Company, "ConstructionRushCost", value,
            config.ConstructionRushDiscountEnabled, config.ConstructionRushCostMultiplier, rushScope.Kind);
        if (operation == 4) return GreenPower.FirmFraction(company, value);
        var i = operation - 10;
        if ((uint)i >= Roles.Length || !skillReady || planning) return value;
        return Apply(sim,company,Calculations[i],value,config.EmployeeSkillEnabled,config.EmployeeSkillMultiplier,Game.Role(Roles[i]),true);
    }

    private static double Apply(nint sim, nint company, string operation, double value, bool enabled, double factor, nint label=0, bool requireStaff=false)
    {
        if (!Enabled || (!trace && (!enabled || !config.Enabled || observe)) ||
            company == 0 || !double.IsFinite(value) || value < 0) return value;
        try {
            var player = Game.Player(sim);
            if (player == 0) return value;
            var result = value;
            if (player == company && enabled && config.Enabled && !observe &&
                (!requireStaff || (label != 0 && teamCount(sim,company,label,countInfo) > 0))) {
                var scaled = value * factor;
                if (double.IsFinite(scaled)) result = scaled;
            }
            if (trace && Samples.Count < 512) {
                var scope = $"{Game.SessionId(sim)} {Game.CompanyId(company)} player={player == company} {operation} {Game.Text(label)}";
                if (Samples.TryAdd(scope + (value == 0 ? " zero" : " nonzero"),0))
                    Log($"{scope} vanilla={value:R} effective={result:R}");
            }
            return result;
        }
        catch (Exception ex) {
            if (Samples.TryAdd("error/" + operation,0)) Log($"{operation}: {ex.Message}. Using vanilla value.");
            return value;
        }
    }
}
