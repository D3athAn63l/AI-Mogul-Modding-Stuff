namespace MarketAdvisor;

internal sealed record Snapshot(int Schema, long ProcessStart, string State, string Diagnostic,
    string? Session = null, string? Date = null, long? Tick = null, int? MonthTicks = null,
    string? PlayerId = null, string? PlayerName = null, Finance? Finance = null, Company[]? Companies = null,
    Model[]? Models = null, Plan[]? Plans = null, Contract[]? Contracts = null, Allocation[]? Allocations = null,
    PoolModel[]? PoolModels = null, double? RequirementScale = null, double? Awareness = null,
    double? EnterpriseAwareness = null, double? TokensPerAnswer = null, GpuRelease[]? GeneratedGpus = null,
    CalendarBuying? Buying = null);

internal sealed record CalendarBuying(string Token, string Acknowledged, string Message, CalendarTarget[] Targets,
    CalendarReceipt[]? Recent = null);
internal sealed record CalendarReceipt(string Key, string Message);
internal sealed record CalendarTarget(string Hardware, int Quantity, int Ordered, int Remaining, string Status, bool Active);

internal sealed record GpuRelease(string Id, string Name, string VendorId, DateOnly Date,
    double MemoryGb, double BandwidthGbPerSecond, double Fp16, double Fp8, double Fp4,
    double Int8, double Watts, bool InferenceOnly, int[]? ServerSizes = null, int RackSize = 0,
    DateOnly? RackDate = null, string? RackName = null);

internal sealed record Finance(double? Cash, double? MonthRevenue, double? MonthCost, double? LastMonthRevenue,
    double? LastMonthCost, double? CustomerRevenue, double? SubscriptionRevenue, double? ApiRevenue);
internal sealed record Company(string Id, string Name, double? LanguageUsers, double? LanguageShare);
internal sealed record Model(string CompanyId, string Id, string Name, int Kind, int Status, double? ParametersB,
    double? ActiveParametersB, double? MetricRuler, double? TaskGauge, double?[] Abilities,
    double? InstructionFollowing, int MaxContext, bool Reasoning, bool Multimodal, string[] Quants,
    Api? Api, double? PlanCostPerM, double? ApiCostPerM, double? QuotaMillionPerDollar);
internal sealed record Api(bool Enabled, bool PrivateEnabled, double? Price, double? MaxMPerTick, int ContractMonths,
    double? LicenseMonthly, double? SupportMonthly);
internal sealed record Plan(string CompanyId, string Id, string Name, string Billing, double? Price,
    double? Quota, bool Accepting, bool Closing, double? Users, double? Worth, bool HasPending,
    PlanItem[] Items, Allowance[] Allowances);
internal sealed record PlanItem(string ModelId, double? Quota);
internal sealed record Allowance(int Kind, double? Quota);
internal sealed record Contract(string Id, string ModelId, int Kind, double? Price, double? Share,
    long ExpiryTick, bool Private, double? ServiceRatio, double? LicenseMonthly, double? SupportMonthly,
    int ProfileIndex);
internal sealed record Allocation(string CompanyId, string ModelId, string? ServingPoolId, string HardwarePoolId,
    bool Api, int Nodes, int Bits, int ReasoningLevel, string Quant, double? Capacity, double? Requested,
    double? Served, double? Carry, double? TokensPerSecond, double? ResponseSeconds);
internal sealed record PoolModel(string PoolId, string PoolName, string ModelId, bool Plan, bool Api,
    bool PlanPriority, bool ApiPriority, int Bits, int ReasoningLevel, string Quant, int ReservedNodes);

internal static class Units
{
    internal static string Kind(int value) => value switch
    {
        0 => "Language", 1 => "Image", 2 => "Video", 3 => "Audio", _ => $"Unknown ({value})"
    };
    internal static string Status(int value) => value switch
    {
        0 => "Training", 1 => "Evaluating", 2 => "Ready", 3 => "Selling", 4 => "Sunset", 5 => "Retired",
        _ => $"Unknown ({value})"
    };
}
