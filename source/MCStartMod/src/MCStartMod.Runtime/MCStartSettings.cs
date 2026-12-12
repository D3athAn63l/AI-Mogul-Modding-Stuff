using System.Reflection;
using MCStartMod.Policy;

namespace MCStartMod.Runtime;

internal static class MCStartSettings
{
    private sealed record Field(string Key, string Label, string Hint, double Min = 0, double Max = double.MaxValue)
    {
        internal PropertyInfo Property { get; } = typeof(AbilityOptions).GetProperty(Key)!;
    }

    private const string SolarHint = "Enter a multiplier of at least 1. Each higher tier must match or exceed the previous tier.";
    private static readonly Field[] Fields =
    [
        new(nameof(AbilityOptions.Enabled), "Inheritance of Tomorrow", "Apply the configured perks to your company."),
        new(nameof(AbilityOptions.EmployeeSkillEnabled), "Effective staff skill", "Multiply the contribution of staff and named talent."),
        new(nameof(AbilityOptions.EmployeeSkillMultiplier), "Staff skill multiplier", "5 gives five times the usual effective skill."),
        new(nameof(AbilityOptions.SalaryCostEnabled), "Payroll adjustment", "Scale recurring payroll expenses."),
        new(nameof(AbilityOptions.SalaryCostMultiplier), "Payroll multiplier", "0 waives payroll. 1 keeps the usual cost."),
        new(nameof(AbilityOptions.HiringCostEnabled), "Hiring fee adjustment", "Scale ordinary recruitment fees and named-talent signing fees."),
        new(nameof(AbilityOptions.HiringCostMultiplier), "Hiring fee multiplier", "0 waives hiring fees. 1 keeps the usual cost."),
        new(nameof(AbilityOptions.PersonalInvestmentEnabled), "Personal Investment", "Credit cash at the start of each in-game month."),
        new(nameof(AbilityOptions.PersonalInvestmentMonthlyIncome), "Monthly investment ($)", "Cash credited to your company each month."),
        new(nameof(AbilityOptions.GuidingHandsEnabled), "Guiding Hands research boost", "Increase research progress for your company."),
        new(nameof(AbilityOptions.GuidingHandsResearchMultiplier), "Research speed multiplier", "2.5 gives 2.5 times the usual research progress and speeds up new GPU Fab chip designs."),
        new(nameof(AbilityOptions.DataTrainingSpeedEnabled), "Model training boost", "Increase model training throughput."),
        new(nameof(AbilityOptions.DataTrainingSpeedMultiplier), "Training speed multiplier", "5 gives five times the usual training throughput."),
        new(nameof(AbilityOptions.ConstructionSpeedEnabled), "Construction speed boost", "Shorten site, floor, grid, and power plant construction."),
        new(nameof(AbilityOptions.ConstructionDurationMultiplier), "Construction duration multiplier", "0.1 uses 10% of the usual build time.", 0.00000001, 1),
        new(nameof(AbilityOptions.ConstructionRushDiscountEnabled), "Construction Rush discount", "Scale the surcharge for rushing a project."),
        new(nameof(AbilityOptions.ConstructionRushCostMultiplier), "Construction Rush cost multiplier", "0.5 halves the rush surcharge.", 0, 1),
        new(nameof(AbilityOptions.GreenPowerEnabled), "Green Power", "Adjust how completed solar and nuclear plants contribute usable power."),
        new(nameof(AbilityOptions.SolarFirmMultiplierAt10), "Solar multiplier at 1,000 MW", SolarHint, 1),
        new(nameof(AbilityOptions.SolarFirmMultiplierAt100), "Solar multiplier at 10,000 MW", SolarHint, 1),
        new(nameof(AbilityOptions.SolarFirmMultiplierAt1000), "Solar multiplier at 100,000 MW", SolarHint, 1),
    ];

    private static AbilityOptions LoadJson(string folder) =>
        AbilityOptions.Load(Path.Combine(folder, "config/inheritance-of-tomorrow.json"));

    internal static (string Key, string Label, object Default, double Min, double Max, string Hint)[] Describe(string folder)
    {
        var baseline = LoadJson(folder);
        return Fields.Select(field => (field.Key, field.Label, field.Property.GetValue(baseline)!,
            field.Min, field.Max, field.Hint)).ToArray();
    }

    internal static AbilityOptions Load(string folder, IReadOnlyDictionary<string, object>? overrides)
    {
        var baseline = LoadJson(folder);
        if (overrides is not { Count: > 0 }) return baseline;
        var options = baseline with { };
        foreach (var field in Fields)
        {
            if (overrides.TryGetValue(field.Key, out var value) && field.Property.PropertyType.IsInstanceOfType(value))
                field.Property.SetValue(options, value);
        }

        if (options.SolarFirmMultiplierAt10 > options.SolarFirmMultiplierAt100 ||
            options.SolarFirmMultiplierAt100 > options.SolarFirmMultiplierAt1000)
        {
            Doorstop.Entrypoint.Log("Mod Manager solar multipliers must increase or stay the same across tiers. Using the JSON solar values.");
            options = options with
            {
                SolarFirmMultiplierAt10 = baseline.SolarFirmMultiplierAt10,
                SolarFirmMultiplierAt100 = baseline.SolarFirmMultiplierAt100,
                SolarFirmMultiplierAt1000 = baseline.SolarFirmMultiplierAt1000,
            };
        }

        options.Validate();
        return options;
    }
}
