using System.Text.Json;
using MarketAdvisor;

var game = Path.GetFullPath(args.FirstOrDefault() ?? ".");
var project = args.Length > 2 ? Path.GetFullPath(args[2]) : null;
var data = MarketData.Load(game, project);
var gpuCalendar = GpuCalendar.Load(game);
var gpuYears = gpuCalendar.Years([], null);
Check(gpuYears.SequenceEqual(Enumerable.Range(2016, 13)) &&
    gpuYears.Sum(year => gpuCalendar.Year(year, []).Length) == 64, "shipped GPU schedule and year coverage");
var launches = gpuCalendar.Year(2026, []);
var ruben = gpuCalendar.Layouts(launches.Single(r => r.Gpu.Name == "Ruben").Gpu);
Check(ruben.Where(s => !s.Rack).Select(s => s.Packages).SequenceEqual(new[] { 8, 4, 2, 1 }) &&
    ruben[0].Fill(1000) == (1000, 8000L, 0), "Ruben standard server layouts and whole-space capacity");
var rack = ruben.Single(s => s.Rack);
Check(rack.Opens == new DateOnly(2026, 7, 1) && rack.Packages == 72 && rack.Spaces == 5 &&
    rack.Fill(1000) == (200, 14400L, 0) && rack.Fill(1003) == (200, 14400L, 3) &&
    rack.Fill(4) == (0, 0L, 4), "Vira Ruben rack date, package count, ceiling, and leftover spaces");
Check(gpuCalendar.Layouts(gpuCalendar.Year(2018, []).Single(r => r.Gpu.Id == "h00").Gpu)[0]
    .Fill(1000) == (1000, 16000L, 0), "explicit 16-GPU standard servers still occupy one space");
Check(launches.Select(row => row.Gpu.Date).SequenceEqual(launches.Select(row => row.Gpu.Date).Order()) &&
    launches.Any(row => row.Gpu.Name == "Zenith 11D" && row.Gpu.Date == new DateOnly(2026, 10, 1)),
    "GPU launches stay chronological with exact days");
Check(launches.Where(row => row.Rank.HasValue).OrderBy(row => row.Rank).Select(row => row.Gpu.Id)
    .SequenceEqual(new[] { "h21", "h10", "h36" }) && gpuCalendar.Year(2017, []).Count(row => row.Rank.HasValue) == 2,
    "yearly GPU rankings highlight up to three releases");
var generatedGpu = new GpuRelease("test-generated", "Generated GPU", "NVIDIA", new DateOnly(2029, 2, 3),
    1024, 25000, 12000, 48000, 96000, 0, 1000, false);
var roundTrip = JsonSerializer.Deserialize<Snapshot>(JsonSerializer.Serialize(
    new Snapshot(1, 1, "Live", "", GeneratedGpus: [generatedGpu])))!;
var generatedRow = gpuCalendar.Year(2029, roundTrip.GeneratedGpus!).Single();
Check(generatedRow is { Generated: true, Rank: 1, Vendor: "Envidia" } && generatedRow.Gpu == generatedGpu &&
    gpuCalendar.Years(roundTrip.GeneratedGpus!, new DateOnly(2030, 1, 1)).Contains(2030) &&
    gpuCalendar.Year(2030, roundTrip.GeneratedGpus!).Length == 0,
    "generated releases round-trip and unknown years remain empty");
var model = new Model("player", "model", "Test language", 0, 3, 10, 10, 100, 90,
    Enumerable.Repeat<double?>(75_000, 9).ToArray(), .85, 32768, true, false, ["FP16"],
    new Api(true, false, 8, 100, 6, null, null), .45, .55, .125);
var rival = model with { CompanyId = "rival", Id = "rival-model", Api = model.Api! with { Price = 6 } };
var offer = new Plan("rival", "rival-plan", "Rival", "value", 12, 7, true, false,
    123, .1, false, [new("rival-model", null)], []);
var plan = new Plan("player", "player-plan", "Player", "value", 10, 5, true, false,
    5000, .2, false, [new("model", null)], []);
var contract = new Contract("agreement", "model", 0, 2, .2, 400, false, .9, null, null, 0);
var planAllocation = new Allocation("player", "model", "pool", "host", false, 10, 8, 1, "FP8", 25,
    .25, .25, 0, 85, 4);
var apiAllocation = planAllocation with { Api = true, Capacity = 50, Requested = 5, Served = 5 };
var snapshot = new Snapshot(1, 0, "Live", "", PlayerId: "player", MonthTicks: 360,
    Models: [model, rival], Plans: [offer, plan], Contracts: [contract],
    Allocations: [planAllocation, apiAllocation], PoolModels: [new("pool", "Pool", "model", true, true,
        false, false, 8, 1, "FP8", 20)], RequirementScale: 1, TokensPerAnswer: 500);
var settings = Planning.Preset(Strategy.BalancedGrowth);

Advice Subs(Snapshot world, Model offered, Planning p, string? replace = null) =>
    Advisor.Evaluate(world, offered, data, p, false, replace, CancellationToken.None);
Advice Api(Snapshot world, Model offered, Planning p) =>
    Advisor.Evaluate(world, offered, data, p, true, null, CancellationToken.None);
static void Check(bool condition, string label)
{
    if (!condition) throw new InvalidOperationException(label);
    Console.WriteLine($"PASS {label}");
}

Check(data.Consumers.Length == 13053 && data.Enterprises.Length == 377, "pinned weighted profile data");
var subs = Subs(snapshot, model, settings, plan.Id);
var quote = Api(snapshot, model, settings);
Check(subs.Comparables == 1 && quote.Comparables == 1, "language competitor anchors");
Check(subs.Rows[0].Sustainable && quote.Rows[0].Sustainable, "viable language subscription and API cases");
Check(subs.Rows.Any(r => r.Unlimited && !r.Sustainable) && subs.Rows.Any(r => r.Price == 0), "unlimited risk and free limited options");
var samePrice = subs.Rows.Where(r => r.Price == 12 && r.Quota.HasValue).OrderBy(r => r.Quota).ToArray();
Check(samePrice.Length >= 2 && samePrice[^1].Demand > samePrice[0].Demand &&
    samePrice[^1].IncludedAnswers > samePrice[0].IncludedAnswers, "usage and included answers respond to quotas");
var rankedPrice = subs.Rows.Where(r => r.Quota == 7).OrderBy(r => r.Price).ToArray();
Check(rankedPrice[0].Interest > rankedPrice[^1].Interest, "subscription demand responds to price");
var lessCapable = model with { Abilities = Enumerable.Repeat<double?>(7500, 9).ToArray(), MetricRuler = 1000, TaskGauge = 1000 };
Check(Subs(snapshot, lessCapable, settings).Rows.Max(r => r.Eligible) <
    Subs(snapshot, model, settings).Rows.Max(r => r.Eligible), "task-fit evidence takes precedence over headline scores");
Check(quote.Rows.MinBy(r => r.Price)!.Interest > quote.Rows.MaxBy(r => r.Price)!.Interest, "API demand responds to quote");
Check(quote.Warnings.Any(w => w.StartsWith("1 active contracts")) &&
    quote.Rows.Select(r => r.Revenue).SequenceEqual(Api(snapshot with { Contracts = [] }, model, settings).Rows.Select(r => r.Revenue)),
    "active contracts remain outside incremental API revenue");
var crowded = snapshot with { Allocations = [apiAllocation with { Requested = 60, Served = 50, Carry = 7 }] };
var noPlan = Subs(crowded, model, settings);
Check(!noPlan.Rows.Any(r => r.Sustainable) && noPlan.Warnings.Any(w => w.Contains("API demand")) &&
    noPlan.Warnings.Any(w => w.Contains("zero effective compute")), "API competition and zero allocation");
var busy = Api(crowded, model, settings);
Check(!busy.Rows.Any(r => r.Sustainable) && busy.Warnings.Any(w => w.Contains("backlog")), "saturation and queue warnings");
Check(!Api(snapshot, model with { Api = model.Api! with { Enabled = false } }, settings).Rows.Any(r => r.Sustainable),
    "disabled API cannot recommend a case");
Check(Subs(snapshot, model with { PlanCostPerM = null }, settings).Rows.All(r => r.Profit == null),
    "unknown incremental cost remains unavailable");
Check(Subs(snapshot, model with { PlanCostPerM = null }, settings with { CostOverride = 0 })
    .Rows.Any(r => r.Profit.HasValue), "known zero cost is distinct from unavailable");
Check(Subs(snapshot, model with { Kind = 2 }, settings).Rows.Length == 0, "unverified modality forecasts disabled");
var alternatives = Enum.GetValues<Strategy>().Select(strategy => Subs(snapshot, model, Planning.Preset(strategy), plan.Id).Rows[0]).ToArray();
Check(alternatives.Select(r => (r.Price, r.Quota)).Distinct().Count() > 1, "strategies choose different offers");
using var cancel = new CancellationTokenSource();
cancel.Cancel();
try
{
    Advisor.Evaluate(snapshot, model, data, settings, false, null, cancel.Token);
    throw new InvalidOperationException("analysis ignored cancellation");
}
catch (OperationCanceledException) { Console.WriteLine("PASS cancelled analysis"); }
if (args.Length > 1 && args[1].Length > 0)
{
    var captured = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(args[1]))!;
    Check(captured is { State: "Live", MonthTicks: > 0, PlayerName.Length: > 0 }, "live schema and date");
    var active = captured.Models!.Where(m => m.CompanyId == captured.PlayerId && m.Kind == 0 && m.Status is 2 or 3).ToArray();
    Check(active.Length > 0, "live selling or ready language models");
    var playerModels = captured.Models!.Where(m => m.CompanyId == captured.PlayerId).ToArray();
    Check(playerModels.Any(m => m.MetricRuler.HasValue) && playerModels.Any(m => m.TaskGauge.HasValue), "live published benchmarks");
    var liveSubs = active.Select(m => Subs(captured, m, settings)).ToArray();
    var liveApi = active.Select(m => Api(captured, m, settings)).ToArray();
    Check(liveSubs.Any(a => a.Rows.Any(r => r.Sustainable)), "sustainable subscription proposal from live state");
    Check(liveApi.Any(a => a.Rows.Any(r => r.Sustainable)), "sustainable API proposal from live state");
    Console.WriteLine($"Live language models {active.Length}; sustainable subscription cases {liveSubs.Sum(a => a.Rows.Count(r => r.Sustainable))}; sustainable API cases {liveApi.Sum(a => a.Rows.Count(r => r.Sustainable))}.");
}
