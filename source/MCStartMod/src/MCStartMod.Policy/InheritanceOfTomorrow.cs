using System.Text.Json;
#if NET8_0_OR_GREATER
using System.Text.Json.Serialization;
#endif

namespace MCStartMod.Policy;

public sealed record DevelopmentOptions
{
    // Reserved settings: this build has no verified employee progression mechanic.
    public bool ExperienceGainEnabled { get; init; } = true;
    public double ExperienceGainMultiplier { get; init; } = 5;
    public bool SkillDevelopmentEnabled { get; init; } = true;
    public double SkillDevelopmentSpeedMultiplier { get; init; } = 5;
    public bool TrainingDurationEnabled { get; init; } = true;
    public double TrainingDurationMultiplier { get; init; } = .2;
}

public sealed record EmployerOptions
{
    public bool RecruitmentAttractivenessEnabled { get; init; } = true;
    public double RecruitmentAttractivenessMultiplier { get; init; } = 5;
    public bool VoluntaryResignationEnabled { get; init; } = true;
    public double VoluntaryResignationProbabilityMultiplier { get; init; } = .1;
    public bool PoachingResistanceEnabled { get; init; } = true;
    // Design choice: 90% resistance. No numerical poaching target was specified.
    public double CompetitorPoachingProbabilityMultiplier { get; init; } = .1;
}

public sealed record AbilityOptions
{
    public const string Id = "mc_inheritance_of_tomorrow";
    public string AbilityId { get; init; } = Id;
    public bool Enabled { get; init; } = true;
    public bool PlayerOnly { get; init; } = true;
    public bool EmployeeSkillEnabled { get; init; } = true;
    public double EmployeeSkillMultiplier { get; init; } = 5;
    public bool SalaryCostEnabled { get; init; } = true;
    public double SalaryCostMultiplier { get; init; }
    public bool HiringCostEnabled { get; init; } = true;
    public double HiringCostMultiplier { get; init; }
    public bool PersonalInvestmentEnabled { get; init; } = true;
    public double PersonalInvestmentMonthlyIncome { get; init; } = 250_000;
    public bool GuidingHandsEnabled { get; init; } = true;
    public double GuidingHandsResearchMultiplier { get; init; } = 2.5;
    public bool DataTrainingSpeedEnabled { get; init; } = true;
    public double DataTrainingSpeedMultiplier { get; init; } = 5;
    public bool ConstructionSpeedEnabled { get; init; } = true;
    public double ConstructionDurationMultiplier { get; init; } = 0.1;
    public bool ConstructionRushDiscountEnabled { get; init; } = true;
    public double ConstructionRushCostMultiplier { get; init; } = 0.5;
    public bool GreenPowerEnabled { get; init; } = true;
    public double SolarFirmMultiplierAt10 { get; init; } = 1.10;
    public double SolarFirmMultiplierAt100 { get; init; } = 1.25;
    public double SolarFirmMultiplierAt1000 { get; init; } = 1.50;
    public bool AutoProcurementEnabled { get; init; } = true;
    public DevelopmentOptions EmployeeDevelopment { get; init; } = new();
    public EmployerOptions ExceptionalEmployer { get; init; } = new();

    public static AbilityOptions Load(string path)
    {
        var json = File.ReadAllText(path);
#if NET8_0_OR_GREATER
        var result = JsonSerializer.Deserialize<AbilityOptions>(json,
            new JsonSerializerOptions { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow })
#else
        using var document = JsonDocument.Parse(json);
        CheckPropertyNames(document.RootElement, typeof(AbilityOptions));
        var result = document.RootElement.Deserialize<AbilityOptions>()
#endif
            ?? throw new InvalidDataException("Empty ability configuration.");
        result.Validate();
        return result;
    }

#if !NET8_0_OR_GREATER
    private static void CheckPropertyNames(JsonElement value, Type type)
    {
        if (value.ValueKind != JsonValueKind.Object) return;
        foreach (var member in value.EnumerateObject())
        {
            var property = type.GetProperty(member.Name)
                ?? throw new JsonException($"Unrecognized {type.Name} setting: {member.Name}.");
            CheckPropertyNames(member.Value, property.PropertyType);
        }
    }
#endif

    public void Validate()
    {
        if (AbilityId != Id || !PlayerOnly)
            throw new InvalidDataException("Inheritance of Tomorrow must retain its ID and player-only scope.");
        if (EmployeeDevelopment is null || ExceptionalEmployer is null)
            throw new InvalidDataException("Missing ability settings.");
        Check(EmployeeSkillMultiplier, 0, double.MaxValue);
        Check(SalaryCostMultiplier, 0, double.MaxValue);
        Check(HiringCostMultiplier, 0, double.MaxValue);
        Check(PersonalInvestmentMonthlyIncome, 0, double.MaxValue);
        Check(GuidingHandsResearchMultiplier, 0, double.MaxValue);
        Check(DataTrainingSpeedMultiplier, 0, double.MaxValue);
        Check(ConstructionDurationMultiplier, double.Epsilon, 1);
        Check(ConstructionRushCostMultiplier, 0, 1);
        Check(SolarFirmMultiplierAt10, 1, double.MaxValue);
        Check(SolarFirmMultiplierAt100, SolarFirmMultiplierAt10, double.MaxValue);
        Check(SolarFirmMultiplierAt1000, SolarFirmMultiplierAt100, double.MaxValue);
        Check(EmployeeDevelopment.ExperienceGainMultiplier, 0, double.MaxValue);
        Check(EmployeeDevelopment.SkillDevelopmentSpeedMultiplier, 0, double.MaxValue);
        Check(EmployeeDevelopment.TrainingDurationMultiplier, double.Epsilon, 1);
        Check(ExceptionalEmployer.RecruitmentAttractivenessMultiplier, 0, double.MaxValue);
        Check(ExceptionalEmployer.VoluntaryResignationProbabilityMultiplier, 0, 1);
        Check(ExceptionalEmployer.CompetitorPoachingProbabilityMultiplier, 0, 1);
    }

    public double SolarFirmMultiplier(double completedSolarMW) => completedSolarMW switch
    {
        >= 100_000 => SolarFirmMultiplierAt1000,
        >= 10_000 => SolarFirmMultiplierAt100,
        >= 1_000 => SolarFirmMultiplierAt10,
        _ => 1
    };

    private static void Check(double value, double min, double max)
    {
        if (!double.IsFinite(value) || value < min || value > max)
            throw new InvalidDataException($"Modifier {value} must be finite and between {min} and {max}.");
    }
}

// A future adapter must derive these from live game objects on every call.
// Unknown company identity, ability state, or gameplay mode must produce false.
public readonly record struct CompanyContext(bool IsPlayerCompany, bool HasInheritanceOfTomorrow,
    bool IsVerifiedOfflineSinglePlayer);

// No supported gameplay adapter is shipped. All capabilities default to false.
// A host may enable one only after validating that specific hook and game build.
public readonly record struct VerifiedHooks(bool RecruitmentAttractiveness = false,
    bool VoluntaryResignation = false, bool CompetitorPoaching = false);

public sealed class InheritanceOfTomorrow
{
    private readonly AbilityOptions options;
    private readonly VerifiedHooks hooks;

    public InheritanceOfTomorrow(AbilityOptions options, VerifiedHooks hooks = default)
    {
        options.Validate();
        this.options = options;
        this.hooks = hooks;
    }

    private bool Active(CompanyContext company) => options.Enabled && company.IsPlayerCompany
        && company.HasInheritanceOfTomorrow && company.IsVerifiedOfflineSinglePlayer;

    // Consume the unmodified result of Simulation.HiringPull exactly once.
    // Never modify HiringDaily, pool sizes, candidate grades, or vacancy limits.
    public double RecruitmentPull(CompanyContext company, double vanillaPull) =>
        Active(company) && hooks.RecruitmentAttractiveness
        && options.ExceptionalEmployer.RecruitmentAttractivenessEnabled
            ? Scale(vanillaPull, options.ExceptionalEmployer.RecruitmentAttractivenessMultiplier)
            : vanillaPull;

    // Vanilla MonthlyQuits uses Chance(headcount * rate * pay-level shortfall).
    // This scales that expectation BEFORE stochastic rounding, never rounded exits.
    // Do not call this for layoffs, insolvency, or named-talent poaching.
    public double ExpectedVoluntaryExits(CompanyContext employer, double vanillaExpectation) =>
        Active(employer) && hooks.VoluntaryResignation
        && options.ExceptionalEmployer.VoluntaryResignationEnabled
            ? Scale(vanillaExpectation, options.ExceptionalEmployer.VoluntaryResignationProbabilityMultiplier)
            : vanillaExpectation;

    // Context is the current employer/defender, never the recruiting company.
    // A future adapter must intercept the probability BEFORE the transfer, fees,
    // ledger entries and news. Blocking LeaveTalent alone is not safe.
    public double CompetitorPoachProbability(CompanyContext employer, double vanillaProbability) =>
        Active(employer) && hooks.CompetitorPoaching
        && options.ExceptionalEmployer.PoachingResistanceEnabled
            ? Scale(vanillaProbability, options.ExceptionalEmployer.CompetitorPoachingProbabilityMultiplier)
            : vanillaProbability;

    private static double Scale(double value, double factor)
    {
        // Fail closed on invalid game inputs or overflow; preserve vanilla value.
        if (!double.IsFinite(value) || value < 0) return value;
        var result = value * factor;
        return double.IsFinite(result) ? result : value;
    }

    public IEnumerable<string> Diagnostics()
    {
        yield return "MC Start policy library only: no game hooks are installed by this assembly.";
        yield return "Employee XP, employee skill development, employee training and promotion: no supporting mechanic found in AI Mogul 1.0.2; development settings are reserved and inactive.";
        if (!hooks.RecruitmentAttractiveness) yield return "Recruitment attractiveness: inactive; verified runtime adapter required.";
        if (!hooks.VoluntaryResignation) yield return "Voluntary resignation: inactive; verified per-company probability hook required.";
        if (!hooks.CompetitorPoaching) yield return "Poaching resistance: inactive; verified defender-specific pre-transfer hook required.";
    }
}
