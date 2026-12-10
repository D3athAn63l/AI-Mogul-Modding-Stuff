namespace MarketAdvisor;

internal enum Strategy { MarketDomination, CustomerAcquisition, BalancedGrowth, ProfitMaximisation, PremiumPositioning }

internal sealed record Planning(double Target, double Reach, double UsageM, double PeakMultiplier, double PhysicalRatio,
    double? CostOverride, double EnterpriseCapture, bool Unlimited, double GrowthWeight, double MarginWeight,
    double PremiumWeight)
{
    internal static Planning Preset(Strategy strategy) => strategy switch
    {
        Strategy.MarketDomination => Defaults with { Target = .90, GrowthWeight = 1, MarginWeight = .08, PremiumWeight = 0 },
        Strategy.CustomerAcquisition => Defaults with { GrowthWeight = 1, MarginWeight = .40, PremiumWeight = 0 },
        Strategy.ProfitMaximisation => Defaults with { Target = .78, GrowthWeight = .12, MarginWeight = 1.6, PremiumWeight = 0 },
        Strategy.PremiumPositioning => Defaults with { Target = .70, GrowthWeight = .35, MarginWeight = .65, PremiumWeight = 1 },
        _ => Defaults
    };

    private static Planning Defaults => new(.80, .0001, .025, 2, 1.25, null, .0001, true, .75, .75, .15);
}

internal sealed record Candidate(double Price, double? Quota, bool Unlimited, double? IncludedAnswers, double Eligible,
    double Attractiveness, double Interest, double? Served, double? Revenue, double Demand,
    double? Cost, double? Profit, double? PeakUtilisation, bool Sustainable, string Risk,
    string Confidence, double Rank, string Explain);

internal sealed record Advice(Candidate[] Rows, string[] Warnings, int Comparables);
internal sealed record Capacity(double? Available, double? Requested, double? Served, double? Carry,
    bool Configured, bool PeersSaturated, bool SharedApi, bool HeavyReasoning, bool Compatible)
{
    private static double? Sum(Allocation[] rows, Func<Allocation, double?> field) =>
        rows.All(r => field(r).HasValue) ? rows.Sum(r => field(r)!.Value) : null;
    internal static Capacity Read(Snapshot s, Model model, bool api)
    {
        var all = (s.Allocations ?? []).Where(a => a.CompanyId == model.CompanyId).ToArray();
        var rows = all.Where(a => a.ModelId == model.Id && a.Api == api).ToArray();
        var configured = (s.PoolModels ?? []).Where(p => p.ModelId == model.Id && (api ? p.Api : p.Plan)).ToArray();
        var pools = rows.Select(r => r.ServingPoolId).OfType<string>().Concat(configured.Select(p => p.PoolId)).ToHashSet();
        var peers = all.Where(a => a.ServingPoolId != null && pools.Contains(a.ServingPoolId)).ToArray();
        var saturated = peers.Any(a => a.Capacity > 0 && (a.Served >= a.Capacity * .995 || a.Requested > a.Capacity));
        return new(Sum(rows, a => a.Capacity), Sum(rows, a => a.Requested), Sum(rows, a => a.Served),
            Sum(rows, a => a.Carry), configured.Length > 0 || rows.Length > 0, saturated,
            peers.Any(a => a.Api && ((a.Requested ?? 0) > 0 || (a.Carry ?? 0) > 0)),
            configured.Any(p => p.ReasoningLevel >= 2) || rows.Any(p => p.ReasoningLevel >= 2),
            rows.Any(a => a.Nodes > 0 && a.Capacity > 0));
    }
}

internal static class Advisor
{
    private sealed record Segment(double Population, double Budget, double SpendReference, double Fit,
        double Propensity, double MonthlyM);
    private static double Unit(double value) => Math.Clamp(value, 0, 1);
    private static double Fit(double ability, double requirement, double scale) =>
        Unit((ability / Math.Max(1, requirement * scale) - .5) / .65);

    internal static Advice Evaluate(Snapshot s, Model model, MarketData data, Planning p, bool api,
        string? replacePlan, CancellationToken cancellation)
    {
        if (model.Kind != 0) return new([], ["Pricing in this iteration is available for language only."], 0);
        if (model.Status is not (2 or 3)) return new([], ["Select a ready or selling language model."], 0);
        if (model.Abilities.Length == 0 || model.Abilities.All(a => a is null))
            return new([], ["The model has no available task capability evidence."], 0);
        var cap = Capacity.Read(s, model, api);
        var plans = s.Plans ?? [];
        var models = s.Models ?? [];
        var deployed = (s.Allocations ?? []).Where(a => a.CompanyId == model.CompanyId && a.ModelId == model.Id && a.Api == api).ToArray();
        var quality = s.RequirementScale is > 0 ? s.RequirementScale.Value : 1;
        var pace = deployed.Where(a => a.ResponseSeconds > 0).Select(a => a.ResponseSeconds!.Value).DefaultIfEmpty().Average();
        var service = pace > 0 ? Math.Clamp(1.25 / (1 + pace / 30), .45, 1) : .75;
        var clientPlans = plans.Where(x => x.CompanyId == model.CompanyId && x.Items.Any(i => i.ModelId == model.Id)).ToArray();
        var current = clientPlans.FirstOrDefault(x => x.Id == replacePlan && IsReplaceable(x, model.Id));
        var replacing = !api && current != null && clientPlans.Length == 1;
        var rivals = models.Where(m => m.CompanyId != model.CompanyId && m.Kind == 0).ToArray();
        var qualityPeers = model.MetricRuler is > 0 ? rivals.Where(m => m.MetricRuler >= model.MetricRuler * .5 &&
            m.MetricRuler <= model.MetricRuler * 2).ToArray() : [];
        var comparablePlans = plans.Where(x => x.CompanyId != model.CompanyId && x.Accepting && !x.Closing &&
            x.Price is > 0 && x.Items.Length == 1 && x.Billing == "value" &&
            rivals.Any(m => m.CompanyId == x.CompanyId && m.Id == x.Items[0].ModelId))
            .OrderBy(x => x.Price).ToArray();
        var peerPlans = comparablePlans.Where(x => qualityPeers.Any(m => m.CompanyId == x.CompanyId && m.Id == x.Items[0].ModelId)).ToArray();
        if (peerPlans.Length >= 3) comparablePlans = peerPlans;
        static double[] ApiQuotes(Model[] group) => group.Where(m => m.Api is { Enabled: true, Price: > 0 })
            .Select(m => m.Api!.Price!.Value).Order().ToArray();
        var apiPeers = ApiQuotes(qualityPeers);
        if (apiPeers.Length < 3) apiPeers = ApiQuotes(rivals);
        var comparables = api ? apiPeers : comparablePlans.Select(x => x.Price!.Value).ToArray();
        var defaultAnchor = api ? model.Api?.Price is > 0 ? model.Api.Price.Value : 1 :
            current?.Price is > 0 ? current.Price.Value : 20;
        var anchor = Median(comparables, defaultAnchor);
        if (api && model.Api?.Price is > 0 && comparables.Length > 0)
            anchor = Math.Sqrt(anchor) * Math.Sqrt(model.Api.Price.Value);
        var quotaAnchor = Median(comparablePlans.Where(x => x.Quota is > 0).Select(x => x.Quota!.Value).Order().ToArray(),
            current?.Quota is > 0 ? current.Quota.Value : anchor);
        var ticks = s.MonthTicks is > 0 ? s.MonthTicks.Value : 360;
        var costRate = p.CostOverride ?? (api ? model.ApiCostPerM : model.PlanCostPerM);
        var warnings = Warnings(s, model, cap, api, p).ToList();
        if (costRate == null) warnings.Add("Serving cost is unavailable. Enter a cost per million physical tokens to compare contribution.");
        if (!api && current != null && !replacing)
            warnings.Add("Other plans share this model. This scenario retains their observed load and adds the scenario on top.");
        if (!api && current == null && clientPlans.Length > 0)
            warnings.Add("The new-plan scenario keeps existing plans in place. Customer switching is unmodelled.");
        if (!api && model.QuotaMillionPerDollar is null)
            warnings.Add("A positive model API list price is needed to translate a USD allowance into tokens.");
        var segments = api ? [] : Segments(model, data, quality, p.UsageM, cancellation);
        var enterpriseBudget = api ? data.Enterprises.Sum(e => e.Ability >= 0 && e.Ability < model.Abilities.Length
            ? e.Weight * e.LogicalMPerTick * Fit(model.Abilities[e.Ability] ?? 0, e.Requirement, quality) : 0) *
            data.EnterpriseScale * ticks * p.EnterpriseCapture : 0;
        var existing = replacing ? 0 : cap.Requested;
        var limit = cap.Available;
        if (api && model.Api?.MaxMPerTick is > 0 && limit is double capacity)
            limit = Math.Min(capacity, model.Api.MaxMPerTick.Value);
        var usable = limit is double l && existing is double load ? Math.Max(0, p.Target * l - load) : (double?)null;
        var headcount = current?.Users is > 0 && replacing ? current.Users : null;
        var reference = headcount.HasValue && current?.Price is double rp
            ? ConsumerDemand(rp, current.Quota is > 0 ? current.Quota : null, model, segments, anchor, service, p.Reach, true)
            : default;
        var calibrated = headcount.HasValue && reference.Interested > 0;
        var calibration = calibrated ? headcount!.Value / reference.Interested : 1;
        if (headcount.HasValue && !calibrated)
            warnings.Add("Current subscribers could not be used to calibrate this scenario.");

        Candidate Calculate(double price, double? quota, bool unlimited)
        {
            cancellation.ThrowIfCancellationRequested();
            var eligible = 0d;
            var interest = 0d;
            var attractiveness = 0d;
            var logical = 0d;
            if (api)
            {
                eligible = data.Enterprises.Sum(e => e.Ability >= 0 && e.Ability < model.Abilities.Length &&
                    Fit(model.Abilities[e.Ability] ?? 0, e.Requirement, quality) >= .5 ? e.Weight : 0);
                attractiveness = Unit(1 / (1 + Math.Pow(price / anchor, 1.5)) * service);
                logical = enterpriseBudget * attractiveness;
                interest = logical;
            }
            else
            {
                var demand = ConsumerDemand(price, quota, model, segments, anchor, service, p.Reach, calibrated);
                (eligible, attractiveness, interest, logical) = demand;
                var scale = interest > 0 ? Math.Min(calibration, eligible / interest) : 1;
                interest *= scale;
                logical *= scale;
            }
            var physical = logical * p.PhysicalRatio;
            var peak = physical * p.PeakMultiplier / ticks;
            var fraction = usable is double available && peak > 0 ? Unit(available / peak) : (double?)null;
            if (usable.HasValue && peak == 0) fraction = 0;
            var serviceEnabled = !api || model.Api?.Enabled == true;
            var conversionKnown = api || unlimited || model.QuotaMillionPerDollar.HasValue;
            var supported = cap.Compatible && serviceEnabled && conversionKnown;
            if (usable.HasValue && (!cap.Compatible || !serviceEnabled)) fraction = 0;
            double? served = conversionKnown ? interest * fraction : null;
            double? revenue = served * price * (api ? data.Billable : 1);
            double? cost = conversionKnown ? physical * fraction * costRate : null;
            var profit = revenue - cost;
            double? utilisation = limit is > 0 && conversionKnown ? (existing + peak) / limit : null;
            var sustainable = supported && interest > 0 && usable is > 0 && peak <= usable &&
                !cap.PeersSaturated && cap.Carry is not > 0 && !unlimited;
            var risk = !serviceEnabled ? "API disabled" : !cap.Compatible ? "No effective compute" :
                !conversionKnown ? "Quota conversion unavailable" : unlimited ? "Unlimited stress case" :
                usable == null ? "Capacity unavailable" : peak > usable ? "Exceeds target" :
                cap.PeersSaturated || cap.Carry is > 0 ? "Pool pressure" :
                interest <= 0 ? "No estimated demand" : "Within target";
            var growth = Math.Log(1 + (served ?? 0));
            var margin = profit is double contribution ? Math.Sign(contribution) * Math.Log(1 + Math.Abs(contribution)) : 0;
            var revenueSignal = Math.Log(1 + (revenue ?? 0)) * .15;
            var premium = service * Math.Log(1 + price / anchor) * attractiveness * 4;
            var rank = p.GrowthWeight * growth + p.MarginWeight * margin + revenueSignal + p.PremiumWeight * premium;
            if (usable.HasValue && peak > usable) rank -= 3 * Math.Log(1 + peak / Math.Max(usable.Value, .001));
            if (unlimited) rank -= 2;
            double? answers = !api && !unlimited && s.TokensPerAnswer is > 0
                ? quota * model.QuotaMillionPerDollar * 1_000_000 / s.TokensPerAnswer : null;
            var confidence = supported && comparables.Length > 0 && costRate.HasValue && (api || calibrated)
                ? "Moderate scenario" : "Low scenario";
            var basis = api
                ? $"{eligible:N1} weighted enterprise profile units clear the fit threshold. Prospect volume excludes repricing existing contracts."
                : $"{eligible:N0} weighted consumers in the scenario affordability screen. " +
                  (calibrated ? $"Calibrated to {headcount:N0} live users on {current!.Name}." : "Uses the configured reach and task-fit screens.");
            var compare = comparables.Length > 0
                ? $"Comparable quotes range from ${comparables[0]:N2} to ${comparables[^1]:N2}. Price search anchor ${anchor:N2}."
                : $"No comparable live quote. Search centred on ${anchor:N2}.";
            var explanation = $"{basis} {compare} {risk}. " +
                (profit.HasValue ? $"Estimated monthly contribution ${profit:N2}." : "Monthly contribution unavailable.");
            if (calibrated && served.HasValue)
                explanation += $" The scenario can serve up to {Math.Min(headcount!.Value, served.Value):N0} current users. Individual renewals are unmodelled.";
            if (!api && cap.SharedApi && peak > usable && model.Api?.Price is > 0)
                explanation += $" Reallocating a comparable load from API could expose about ${(peak - usable) / p.PeakMultiplier * ticks / p.PhysicalRatio * model.Api.Price * data.Billable:N0} per month at this model's public API quote.";
            return new(price, quota, unlimited, answers, eligible, attractiveness, interest, served, revenue,
                physical, cost, profit, utilisation, sustainable, risk, confidence, rank, explanation);
        }

        var prices = new[] { .25, .50, .75, 1, 1.25, 1.5, 2, 3 }.Select(x => Round(anchor * x, api))
            .Append(Round(defaultAnchor, api)).Concat(api ? [] : new[] { 0d }).Distinct();
        var usageAnchor = model.QuotaMillionPerDollar is > 0 ? p.UsageM / model.QuotaMillionPerDollar.Value : quotaAnchor;
        var quotas = new[] { .25, .5, 1, 1.5, 2 }.Select(x => Math.Max(.01, Round(quotaAnchor * x, false)))
            .Concat(new[] { .25, .5, 1, 2, 4 }.Select(x => Math.Max(.01, Round(usageAnchor * x, false))))
            .Concat(current?.Quota is > 0 ? new[] { current.Quota.Value } : []).Distinct();
        var candidates = new Dictionary<(double, double?, bool), Candidate>();
        void Add(double price, double? quota, bool unlimited)
        {
            if (api && price <= 0) return;
            var key = (price, quota, unlimited);
            if (!candidates.ContainsKey(key)) candidates.Add(key, Calculate(price, quota, unlimited));
        }
        foreach (var price in prices)
        {
            if (api) { Add(price, null, false); continue; }
            foreach (var quota in quotas) Add(price, quota, false);
            if (p.Unlimited) Add(price, null, true);
        }
        foreach (var best in Ranked(candidates.Values).Take(3).ToArray())
        {
            foreach (var factor in new[] { .88, 1.12 })
            {
                Add(Round(best.Price * factor, api), best.Quota, best.Unlimited);
                if (best.Quota is double quota) Add(best.Price, Math.Max(.01, Round(quota * factor, false)), false);
            }
        }
        return new(Ranked(candidates.Values).ToArray(), warnings.ToArray(), comparables.Length);
    }

    private static IEnumerable<Candidate> Ranked(IEnumerable<Candidate> candidates) =>
        candidates.OrderByDescending(r => r.Sustainable).ThenByDescending(r => r.Rank);
    private static double Round(double value, bool api) => Math.Round(value, api ? 3 : 2);

    internal static bool IsReplaceable(Plan plan, string modelId) => plan.Accepting && !plan.Closing &&
        plan.Billing == "value" && plan.Allowances.Length == 0 && plan.Items.Length == 1 &&
        plan.Items[0].ModelId == modelId && plan.Items[0].Quota is not > 0;

    private static Segment[] Segments(Model model, MarketData data, double scale, double usage, CancellationToken token)
    {
        var total = data.Consumers.Sum(x => x.Weight);
        var meanUsage = data.Consumers.Sum(x => x.Weight * x.Usage) / total;
        var meanNeed = data.Consumers.Sum(x => x.Weight * x.Need) / total;
        return data.Consumers.Select(x =>
        {
            token.ThrowIfCancellationRequested();
            var fit = x.Activity.Select((a, i) => a * Fit(i < model.Abilities.Length ? model.Abilities[i] ?? 0 : 0,
                x.Requirements[i], scale)).Sum() / Math.Max(1e-8, x.Usage);
            var spend = x.Budget * data.SpendShare * (meanNeed > 0 ? x.Need / meanNeed : 1);
            return new Segment(x.Weight * data.Population / total, x.Budget, spend, fit, x.Awareness * x.Adoption,
                Math.Clamp(x.Usage / Math.Max(1e-8, meanUsage), .1, 6) * usage);
        }).ToArray();
    }

    private static (double Eligible, double Attractiveness, double Interested, double Logical)
        ConsumerDemand(double price, double? quota, Model model, Segment[] segments, double anchor, double service,
            double reach, bool liveBaseline)
    {
        var eligible = 0d; var eligibleAppeal = 0d; var interest = 0d; var logical = 0d;
        double? limit = quota * model.QuotaMillionPerDollar;
        foreach (var segment in segments)
        {
            if (segment.Budget < price || (!liveBaseline && segment.Fit < .35)) continue;
            var monthly = limit.HasValue ? Math.Min(limit.Value, segment.MonthlyM) : segment.MonthlyM;
            var coverage = monthly / segment.MonthlyM;
            var relativePrice = 1 / (1 + .7 * Math.Pow(price / anchor, 1.35));
            var affordability = price == 0 ? 1 : .15 + .85 * segment.SpendReference / (segment.SpendReference + price);
            // Established plans have measured users even when the standalone task screen finds no fit.
            var fit = liveBaseline ? Math.Max(.10, segment.Fit) : segment.Fit;
            var appeal = Unit(fit * (.22 + .78 * coverage) * relativePrice * affordability * service);
            var prospective = segment.Population * appeal * segment.Propensity * reach;
            eligible += segment.Population;
            eligibleAppeal += segment.Population * appeal;
            interest += prospective;
            logical += monthly * prospective;
        }
        return (eligible, eligible > 0 ? eligibleAppeal / eligible : 0, interest, logical);
    }

    internal static IEnumerable<string> Warnings(Snapshot s, Model model, Capacity cap, bool api, Planning p)
    {
        var channel = api ? "API" : "Subscriptions";
        if (!cap.Configured) yield return $"{channel} have no serving deployment for {model.Name}.";
        else if (!cap.Compatible)
            yield return $"{channel} are configured for {model.Name} with zero effective compute. Check assigned nodes, hardware fit and service priority.";
        if (cap.PeersSaturated) yield return "A related serving allocation is saturated or has demand above capacity.";
        if (!api && cap.SharedApi && cap.Available is 0)
            yield return "API demand is present in this shared pool while subscription allocation is zero.";
        if (cap.Carry > 0) yield return $"{channel} have a backlog of {cap.Carry:N2} million physical units.";
        if (cap.Available > 0 && cap.Requested / cap.Available > p.Target)
            yield return $"{channel} are already above your {p.Target:P0} peak planning target.";
        if (cap.HeavyReasoning) yield return "A high reasoning setting can reduce throughput. Compare its measured allocation and response times.";
        if (api && model.Api?.Enabled != true) yield return "The public API is disabled for this model.";
        var contracts = (s.Contracts ?? []).Where(c => c.ModelId == model.Id && c.Kind == model.Kind).ToArray();
        if (api && contracts.Length > 0)
            yield return $"{contracts.Length} active contracts are outside the new-price estimate. Their recorded terms and expiry ticks are shown separately.";
        if (!api && p.Unlimited) yield return "Unlimited is a stress case. Heavy usage above this scenario can raise costs or saturate capacity.";
    }

    private static double Median(double[] values, double fallback) => values.Length switch
    {
        0 => fallback,
        _ when values.Length % 2 == 0 => (values[values.Length / 2 - 1] + values[values.Length / 2]) / 2,
        _ => values[values.Length / 2]
    };
}
