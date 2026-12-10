using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using MCStartMod.Procurement;

namespace MarketAdvisor;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        var project = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
        Application.Run(new AdvisorWindow(project));
    }
}

internal sealed record Preferences(int RefreshSeconds, bool AutoRefresh, Strategy Strategy, Dictionary<Strategy, Planning> Custom)
{
    internal static Preferences Load(string project)
    {
        foreach (var name in new[] { "desktop-preferences.json", "desktop-defaults.json" })
        {
            try
            {
                var settings = ProcurementFiles.Read<Preferences>(Path.Combine(project, "config", name));
                if (settings is { Custom: not null } && Enum.IsDefined(settings.Strategy))
                    return settings with { RefreshSeconds = Math.Clamp(settings.RefreshSeconds, 2, 60) };
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        }
        return new(5, true, Strategy.BalancedGrowth, new());
    }
}

internal sealed class AdvisorWindow : Form
{
    private sealed record ModelChoice(string Id, string Text) { public override string ToString() => Text; }
    private sealed class RecommendationTab
    {
        internal readonly DataGridView Table;
        internal readonly TextBox Explanation = Report();
        internal readonly Button Copy = new() { Text = "Copy settings", AutoSize = true, Enabled = false };
        internal RecommendationTab(bool api)
        {
            Table = api
                ? Grid(("Price $/M", 94, "0.000"), ("Fit weight", 82, "N1"), ("Scenario appeal", 82, "P0"),
                    ("Prospect M/mo", 110, "N1"), ("Served M/mo", 105, "N1"), ("Revenue $", 100, "N2"),
                    ("Physical M/mo", 110, "N1"), ("Cost $", 95, "N2"), ("Contribution $", 110, "N2"),
                    ("Peak util.", 82, "P0"), ("Risk", 170, ""), ("Confidence", 130, ""))
                : Grid(("Price $/mo", 92, "N2"), ("Quota $/mo", 90, "N2"), ("Answers", 84, "N0"),
                    ("Eligible", 116, "N0"), ("Scenario appeal", 82, "P0"), ("Interested", 100, "N0"),
                    ("Served users", 108, "N0"), ("Revenue $", 124, "N2"), ("Physical M/mo", 106, "N1"),
                    ("Cost $", 100, "N2"), ("Contribution $", 110, "N2"), ("Peak util.", 80, "P0"),
                    ("Risk", 170, ""), ("Confidence", 130, ""));
        }
    }

    private readonly string project;
    private readonly string game;
    private readonly System.Windows.Forms.Timer timer = new();
    private readonly ComboBox modality = Picker(104);
    private readonly ComboBox model = Picker(220);
    private readonly ComboBox strategy = Picker(175);
    private readonly ComboBox plan = Picker(195);
    private readonly Label connection = new() { AutoSize = true, Padding = new Padding(0, 5, 0, 0) };
    private readonly Label status = new() { Dock = DockStyle.Fill, AutoEllipsis = true, Padding = new Padding(0, 5, 0, 0) };
    private readonly NumericUpDown interval = Number(2, 60, 0, 1);
    private readonly CheckBox auto = new() { Text = "Auto refresh", AutoSize = true, Padding = new Padding(0, 4, 0, 0) };
    private readonly NumericUpDown target = Number(10, 100, 0, 5);
    private readonly NumericUpDown reach = Number(.000001m, 100, 6, .001m);
    private readonly NumericUpDown usage = Number(.001m, 100, 3, .005m);
    private readonly NumericUpDown peak = Number(1, 30, 2, .25m);
    private readonly NumericUpDown ratio = Number(.1m, 100, 2, .1m);
    private readonly NumericUpDown cost = Number(0, 100000, 4, .01m);
    private readonly CheckBox costKnown = new() { Text = "Use cost override", AutoSize = true };
    private readonly CheckBox unlimited = new() { Text = "Include unlimited stress cases", AutoSize = true };
    private readonly NumericUpDown enterprise = Number(.000001m, 100, 6, .001m);
    private readonly NumericUpDown growth = Number(0, 10, 2, .1m);
    private readonly NumericUpDown margin = Number(0, 10, 2, .1m);
    private readonly NumericUpDown premium = Number(0, 10, 2, .1m);

    private readonly DataGridView comparison = Grid(("Company", 160, ""), ("Model", 180, ""), ("Modality", 90, ""),
        ("Status", 82, ""), ("Parameters B", 105, "N2"), ("MetricRuler", 100, "N2"), ("Task Gauge", 100, "N2"),
        ("Plan $/mo", 92, "N2"), ("API price", 90, "N3"), ("Deployed", 85, ""), ("Tokens/s", 93, "N2"),
        ("Response s", 95, "N2"), ("Company language users", 127, "N0"), ("Language share", 102, "P1"));
    private readonly DataGridView offers = Grid(("Company", 155, ""), ("Plan", 165, ""), ("Price $/mo", 93, "N2"),
        ("Top-level quota", 114, "N2"), ("Billing", 95, ""), ("Subscribers", 103, "N0"), ("Worth it", 80, "P0"),
        ("State", 130, ""), ("Models / per-kind allowances", 390, ""));
    private readonly DataGridView capacity = Grid(("Pool", 140, ""), ("Model", 150, ""), ("Service", 88, ""),
        ("Nodes", 62, "N0"), ("Precision", 98, ""), ("Reasoning", 83, "N0"), ("Capacity M/t", 108, "N3"),
        ("Requested M/t", 115, "N3"), ("Served M/t", 97, "N3"), ("Carry M", 90, "N3"), ("Utilisation", 90, "P0"),
        ("Unfulfilled M/t", 113, "N3"));
    private readonly DataGridView contracts = Grid(("Model", 150, ""), ("Contract", 130, ""), ("Type", 75, ""),
        ("Recorded price", 115, "N3"), ("Service ratio", 110, "P0"), ("Expiry tick", 100, "N0"),
        ("License $/mo", 110, "N2"), ("Support $/mo", 110, "N2"), ("Share", 80, "P0"));
    private readonly TextBox overview = Report();
    private readonly TextBox modelDetail = Report();
    private readonly TextBox capacityDetail = Report();
    private readonly TextBox diagnostics = Report();
    private readonly RecommendationTab subscriptions = new(false);
    private readonly RecommendationTab applications = new(true);
    private readonly CalendarPanel calendar;
    private readonly Preferences prefs;
    private Task<MarketData>? marketTask;
    private CancellationTokenSource? analysis;
    private Snapshot? snapshot;
    private string? payload;
    private bool binding;
    private bool polling;

    internal AdvisorWindow(string projectFolder)
    {
        project = projectFolder;
        var directory = new DirectoryInfo(project);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "AIMogul.exe")))
            directory = directory.Parent;
        game = directory?.FullName ?? throw new DirectoryNotFoundException("Could not locate AIMogul.exe above MarketAdvisor.");
        prefs = Preferences.Load(project);
        calendar = new CalendarPanel(game, project);
        Text = "AI Mogul · Market Intelligence & Pricing Advisor";
        MinimumSize = new(1050, 640);
        Size = new(1440, 825);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new("Segoe UI", 10);
        BackColor = Color.FromArgb(246, 248, 251);
        var refresh = new Button { Text = "Refresh", AutoSize = true };
        var save = new Button { Text = "Save preferences", AutoSize = true };
        var applyPreset = new Button { Text = "Reset strategy", AutoSize = true };
        var tabs = new TabControl { Dock = DockStyle.Fill };
        Tab(tabs, "Market Overview", Split(overview, offers, 166));
        Tab(tabs, "Model Comparison", Split(modelDetail, comparison, 160));
        var cancelSub = new Button { Text = "Cancel analysis", AutoSize = true };
        var cancelApi = new Button { Text = "Cancel analysis", AutoSize = true };
        Tab(tabs, "Subscription Advisor", Stack(Row(Caption("Compare"), plan, subscriptions.Copy, cancelSub),
            Split(subscriptions.Explanation, subscriptions.Table, 170), 42));
        Tab(tabs, "API Advisor", Stack(Row(applications.Copy, cancelApi),
            Split(applications.Explanation, applications.Table, 164), 42));
        var calendarTab = new TabPage("In-Game Calendar") { BackColor = CalendarPanel.Surface };
        calendarTab.Controls.Add(calendar);
        tabs.TabPages.Add(calendarTab);
        Tab(tabs, "Capacity Warnings", Split(capacityDetail, Split(capacity, contracts, 220), 120));
        Tab(tabs, "Settings & Diagnostics", Split(Settings(save, applyPreset), diagnostics, 300));
        var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(12) };
        content.RowStyles.Add(new(SizeType.Absolute, 38));
        content.RowStyles.Add(new(SizeType.Absolute, 45));
        content.RowStyles.Add(new(SizeType.Percent, 100));
        content.RowStyles.Add(new(SizeType.Absolute, 32));
        content.Controls.Add(Row(refresh, auto, Caption("Seconds"), interval, connection), 0, 0);
        var modelControls = Row(Caption("Modality"), modality, Caption("Player model"), model, Caption("Strategy"), strategy);
        content.Controls.Add(modelControls, 0, 1);
        content.Controls.Add(tabs, 0, 2);
        content.Controls.Add(status, 0, 3);
        Controls.Add(content);
        tabs.SelectedIndexChanged += (_, _) =>
        {
            var showingCalendar = tabs.SelectedTab == calendarTab;
            modelControls.Visible = !showingCalendar;
            content.RowStyles[1].Height = showingCalendar ? 0 : 45;
            status.Visible = !showingCalendar;
            content.RowStyles[3].Height = showingCalendar ? 0 : 32;
        };

        modality.Items.AddRange(["All", "Language", "Image", "Video", "Audio"]);
        modality.SelectedIndex = 0;
        strategy.Items.AddRange(["Market Domination", "Customer Acquisition", "Balanced Growth", "Profit Maximisation", "Premium Positioning"]);
        strategy.SelectedIndex = (int)prefs.Strategy;
        interval.Value = prefs.RefreshSeconds;
        auto.Checked = prefs.AutoRefresh;
        LoadPreset();
        refresh.Click += async (_, _) => await RefreshLive(forceAnalysis: true);
        timer.Tick += async (_, _) => await RefreshLive();
        cancelSub.Click += (_, _) => CancelAnalysis();
        cancelApi.Click += (_, _) => CancelAnalysis();
        auto.CheckedChanged += (_, _) => ConfigureTimer();
        interval.ValueChanged += (_, _) => ConfigureTimer();
        strategy.SelectedIndexChanged += (_, _) => { LoadPreset(); Recalculate(); };
        modality.SelectedIndexChanged += (_, _) => { RefreshModels(); DisplayMarket(); Recalculate(); };
        model.SelectedIndexChanged += (_, _) =>
        {
            if (binding) return;
            RefreshPlans();
            DisplayDetail();
            Recalculate();
        };
        plan.SelectedIndexChanged += (_, _) => { if (!binding) Recalculate(); };
        save.Click += (_, _) => SavePreferences();
        applyPreset.Click += (_, _) =>
        {
            prefs.Custom.Remove(SelectedStrategy());
            LoadPreset();
            Recalculate();
        };
        foreach (var input in new[] { target, reach, usage, peak, ratio, cost, enterprise, growth, margin, premium })
            input.ValueChanged += (_, _) => { if (!binding) Recalculate(); };
        costKnown.CheckedChanged += (_, _) => { cost.Enabled = costKnown.Checked; if (!binding) Recalculate(); };
        unlimited.CheckedChanged += (_, _) => { if (!binding) Recalculate(); };
        subscriptions.Table.SelectionChanged += (_, _) => ExplainRow(subscriptions);
        applications.Table.SelectionChanged += (_, _) => ExplainRow(applications);
        subscriptions.Copy.Click += (_, _) => CopyRow(subscriptions, false);
        applications.Copy.Click += (_, _) => CopyRow(applications, true);
        FormClosed += (_, _) => { timer.Dispose(); analysis?.Cancel(); };
        Shown += async (_, _) => { ConfigureTimer(); await RefreshLive(); };
    }

    private Control Settings(Button save, Button reset)
    {
        var fields = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, AutoScroll = true,
            Padding = new Padding(12) };
        fields.ColumnStyles.Add(new(SizeType.Absolute, 230));
        fields.ColumnStyles.Add(new(SizeType.Absolute, 145));
        fields.ColumnStyles.Add(new(SizeType.Absolute, 235));
        fields.ColumnStyles.Add(new(SizeType.Percent, 100));
        void Pair(int row, string l1, Control c1, string l2, Control c2)
        {
            fields.RowStyles.Add(new(SizeType.Absolute, 36));
            fields.Controls.Add(Caption(l1), 0, row); fields.Controls.Add(c1, 1, row);
            fields.Controls.Add(Caption(l2), 2, row); fields.Controls.Add(c2, 3, row);
        }
        Pair(0, "Peak utilisation target %", target, "Consumer reach %", reach);
        Pair(1, "Logical M / subscriber / month", usage, "Peak-to-average load multiplier", peak);
        Pair(2, "Physical / logical token multiplier", ratio, "Enterprise capture %", enterprise);
        Pair(3, "Cost $ / M physical tokens", cost, "", costKnown);
        Pair(4, "Growth weight", growth, "Contribution weight", margin);
        Pair(5, "Premium positioning weight", premium, "", unlimited);
        Pair(6, "", save, "", reset);
        return fields;
    }

    private async Task RefreshLive(bool forceAnalysis = false)
    {
        if (polling) return;
        polling = true;
        try
        {
            var data = await Task.Run(ReadLive);
            if (IsDisposed) return;
            connection.Text = data.Message;
            if (data.Payload == payload && data.Snapshot?.State == "Live")
            {
                if (forceAnalysis) Recalculate();
                return;
            }
            payload = data.Payload;
            snapshot = data.Snapshot?.State == "Live" ? data.Snapshot : null;
            calendar.ShowWorld(snapshot);
            var info = data.Snapshot?.Diagnostic ?? data.Message;
            LineReport(diagnostics, info, "Snapshot schema 1. Local JSON published by the shared UnityDoorstop runtime.",
                "Dimensioned model: monthly pricing, logical versus physical token volume, peak load and observed allocations.",
                "Live fields and scenario estimates appear in separate views. — indicates unavailable data.",
                "Cost overrides represent incremental serving cost per million physical tokens. Lease proxies assume fully used allocated compute.",
                "Consumer reach and enterprise capture are scenario assumptions. Save preferences to retain a strategy's settings.");
            RefreshModels();
            DisplayMarket();
            Recalculate();
        }
        finally { polling = false; }
    }

    private (Snapshot? Snapshot, string? Payload, string Message) ReadLive()
    {
        var processes = Process.GetProcessesByName("AIMogul");
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    var path = Path.Combine(project, "live", $"{process.Id}.json");
                    var freshness = DateTime.UtcNow - File.GetLastWriteTimeUtc(path);
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    using var reader = new StreamReader(stream);
                    var source = reader.ReadToEnd();
                    var data = JsonSerializer.Deserialize<Snapshot>(source);
                    if (data?.Schema != 1 || data.ProcessStart != process.StartTime.ToUniversalTime().Ticks) continue;
                    if (data.State != "Unavailable" && freshness.TotalSeconds > 18) continue;
                    return (data, source, data.State == "Live"
                        ? $"Live  ·  {data.Date}  ·  {data.PlayerName}" : $"{data.State}  ·  {data.Diagnostic}");
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or JsonException or System.ComponentModel.Win32Exception) { }
            }
            return (null, null, processes.Length == 0 ? "Disconnected  ·  Launch AI Mogul"
                : "Waiting for a fresh advisor snapshot  ·  Check installation and loader diagnostics");
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    private void RefreshModels()
    {
        var old = (model.SelectedItem as ModelChoice)?.Id;
        binding = true;
        model.Items.Clear();
        foreach (var m in (snapshot?.Models ?? []).Where(m => m.CompanyId == snapshot!.PlayerId && MatchesModality(m))
            .OrderBy(m => m.Kind).ThenByDescending(m => m.Status == 3).ThenByDescending(m => m.MetricRuler))
            model.Items.Add(new ModelChoice(m.Id, $"{m.Name} · {Units.Kind(m.Kind)}"));
        model.SelectedIndex = model.Items.Count == 0 ? -1 :
            Math.Max(0, model.Items.Cast<ModelChoice>().ToList().FindIndex(x => x.Id == old));
        binding = false;
        RefreshPlans();
        DisplayDetail();
    }

    private bool MatchesModality(Model m) => modality.SelectedIndex == 0 || m.Kind == modality.SelectedIndex - 1;
    private Model? SelectedModel() => model.SelectedItem is ModelChoice choice
        ? snapshot?.Models?.FirstOrDefault(m => m.CompanyId == snapshot.PlayerId && m.Id == choice.Id) : null;

    private void RefreshPlans()
    {
        var old = (plan.SelectedItem as ModelChoice)?.Id;
        var selected = SelectedModel();
        binding = true;
        plan.Items.Clear();
        plan.Items.Add(new ModelChoice("", "New single-model plan"));
        if (selected != null)
        {
            foreach (var p in (snapshot?.Plans ?? []).Where(p => p.CompanyId == selected.CompanyId &&
                Advisor.IsReplaceable(p, selected.Id)))
                plan.Items.Add(new ModelChoice(p.Id, $"Replace {p.Name}"));
        }
        var index = plan.Items.Cast<ModelChoice>().ToList().FindIndex(x => x.Id == old);
        plan.SelectedIndex = index >= 0 ? index : plan.Items.Count > 1 ? 1 : 0;
        binding = false;
    }

    private void DisplayMarket()
    {
        var s = snapshot;
        comparison.Rows.Clear();
        offers.Rows.Clear();
        if (s == null) { LineReport(overview, "Waiting for a live company."); return; }
        var companies = (s.Companies ?? []).ToDictionary(c => c.Id);
        string CompanyName(string id) => companies.GetValueOrDefault(id)?.Name ?? id;
        var models = s.Models ?? [];
        var plans = s.Plans ?? [];
        foreach (var m in models.Where(MatchesModality))
        {
            var serving = (s.Allocations ?? []).Where(a => a.CompanyId == m.CompanyId && a.ModelId == m.Id && a.Capacity > 0).ToArray();
            var quote = plans.Where(p => p.CompanyId == m.CompanyId && p.Accepting && !p.Closing &&
                p.Items.Any(i => i.ModelId == m.Id)).Select(p => p.Price).Min();
            comparison.Rows.Add(CompanyName(m.CompanyId), m.Name, Units.Kind(m.Kind), Units.Status(m.Status), m.ParametersB,
                m.MetricRuler, m.TaskGauge, quote, m.Api?.Enabled == true ? m.Api.Price : null,
                serving.Length > 0 ? "Yes" : "No", serving.Select(a => a.TokensPerSecond).Max(),
                serving.Where(a => a.ResponseSeconds > 0).Select(a => a.ResponseSeconds).Min(),
                companies.GetValueOrDefault(m.CompanyId)?.LanguageUsers, companies.GetValueOrDefault(m.CompanyId)?.LanguageShare);
        }
        foreach (var p in plans.Where(p => modality.SelectedIndex == 0 || p.Items.Any(i =>
            models.Any(m => m.CompanyId == p.CompanyId && m.Id == i.ModelId && MatchesModality(m)))))
        {
            var names = p.Items.Select(i => models.FirstOrDefault(m => m.CompanyId == p.CompanyId && m.Id == i.ModelId)?.Name ?? i.ModelId);
            var allowances = p.Allowances.Select(a => $"{Units.Kind(a.Kind)} {Quota(a.Quota)}");
            offers.Rows.Add(CompanyName(p.CompanyId), p.Name, p.Price, Quota(p.Quota), p.Billing, p.Users, p.Worth,
                p.Closing ? "Closing" : p.HasPending ? "Pending terms" : p.Accepting ? "Accepting" : "Closed",
                string.Join(" · ", names.Concat(allowances)));
        }
        var player = companies.GetValueOrDefault(s.PlayerId ?? "");
        var f = s.Finance;
        var rivals = companies.Values.Where(c => c.Id != s.PlayerId && c.LanguageUsers > 0)
            .OrderByDescending(c => c.LanguageUsers).Take(4)
            .Select(c => $"{c.Name} {Fmt(c.LanguageUsers, "N0")} ({Fmt(c.LanguageShare, "P1")})");
        var portfolio = Portfolio(s, models, plans);
        LineReport(overview, $"Cash {Money(f?.Cash)}    Month to date revenue {Money(f?.MonthRevenue)}    Expenditure {Money(f?.MonthCost)}",
            $"Last month revenue {Money(f?.LastMonthRevenue)}    Expenditure {Money(f?.LastMonthCost)}",
            $"Customer revenue this month {Money(f?.CustomerRevenue)}    Subscription {Money(f?.SubscriptionRevenue)}    API {Money(f?.ApiRevenue)}",
            $"Language users {Fmt(player?.LanguageUsers, "N0")}    Language market share {Fmt(player?.LanguageShare, "P1")}    Awareness {Fmt(s.Awareness, "P1")}    Enterprise awareness {Fmt(s.EnterpriseAwareness, "P1")}",
            $"Language rivals by active users   {string.Join("   ·   ", rivals.DefaultIfEmpty("—"))}", portfolio);
    }

    private static string Portfolio(Snapshot s, Model[] models, Plan[] all)
    {
        var plans = all.Where(p => p.CompanyId == s.PlayerId && p.Accepting && !p.Closing).ToArray();
        var notes = new List<string>();
        foreach (var plan in plans)
        {
            if (plan.Price is 0 && plan.Quota is <= 0) notes.Add($"{plan.Name} offers unlimited free usage");
            if (plan.Items.Length != 1 || plan.Allowances.Length > 1 || plan.Billing != "value" ||
                !models.Any(m => m.CompanyId == plan.CompanyId && m.Id == plan.Items[0].ModelId && m.Kind == 0)) continue;
            var cheaper = plans.FirstOrDefault(p => p.Items.SequenceEqual(plan.Items) && p.Allowances.SequenceEqual(plan.Allowances) &&
                p.Billing == plan.Billing && p.Price < plan.Price &&
                (p.Quota is <= 0 || (plan.Quota > 0 && p.Quota >= plan.Quota)));
            if (cheaper != null) notes.Add($"{cheaper.Name} costs less than {plan.Name} for the same model and at least as much allowance");
        }
        return notes.Count == 0 ? "" : $"Portfolio flags   {string.Join("   ·   ", notes)}";
    }

    private void DisplayDetail()
    {
        var s = snapshot;
        var m = SelectedModel();
        if (s == null)
        {
            LineReport(modelDetail, "Waiting for a live company.");
            LineReport(capacityDetail, "Waiting for a live company.");
            capacity.Rows.Clear(); contracts.Rows.Clear();
            return;
        }
        if (m == null) LineReport(modelDetail, "Choose a player model to inspect its capabilities.");
        else
        {
            var labels = marketTask is { IsCompletedSuccessfully: true } ? marketTask.Result.Abilities :
                ["Math", "Code", "Science", "Medicine", "Law", "Business", "Language", "Vision", "Agents"];
            var caps = m.Abilities.Select((a, i) => $"{(i < labels.Length ? labels[i] : $"Task {i + 1}")} {Fmt(a, "N0")}");
            LineReport(modelDetail, $"{m.Name}  ·  {m.Id}  ·  {Units.Kind(m.Kind)}  ·  {Units.Status(m.Status)}",
                $"Parameters {Fmt(m.ParametersB, "N2")}B  ·  Active {Fmt(m.ActiveParametersB, "N2")}B  ·  Context {m.MaxContext:N0}  ·  Instruction following {Fmt(m.InstructionFollowing, "N3")}",
                $"MetricRuler {Fmt(m.MetricRuler, "N2")}  ·  Task Gauge {Fmt(m.TaskGauge, "N2")}  ·  Reasoning {(m.Reasoning ? "yes" : "no")}  ·  Multimodal {(m.Multimodal ? "yes" : "no")}",
                $"Quantisation   {string.Join("   ·   ", m.Quants.DefaultIfEmpty("—"))}", string.Join("   ·   ", caps));
        }
        var playerModels = (s.Models ?? []).Where(x => x.CompanyId == s.PlayerId).ToDictionary(x => x.Id);
        var all = (s.Allocations ?? []).Where(a => a.CompanyId == s.PlayerId).ToArray();
        var pools = (s.PoolModels ?? []).GroupBy(p => p.PoolId).ToDictionary(p => p.Key, p => p.First().PoolName);
        capacity.Rows.Clear();
        contracts.Rows.Clear();
        foreach (var a in all)
            capacity.Rows.Add(a.ServingPoolId is { } pool ? pools.GetValueOrDefault(pool, pool) : a.HardwarePoolId,
                playerModels.GetValueOrDefault(a.ModelId)?.Name ?? a.ModelId, a.Api ? "API" : "Plan", a.Nodes,
                $"{a.Bits}-bit {a.Quant}".Trim(), a.ReasoningLevel, a.Capacity, a.Requested, a.Served, a.Carry,
                a.Capacity > 0 ? a.Served / a.Capacity : null,
                a.Requested.HasValue && a.Served.HasValue ? Math.Max(0, a.Requested.Value - a.Served.Value) : null);
        foreach (var p in s.PoolModels ?? [])
        {
            var name = playerModels.GetValueOrDefault(p.ModelId)?.Name ?? p.ModelId;
            foreach (var api in new[] { false, true })
                if ((api ? p.Api : p.Plan) && !all.Any(a => a.ServingPoolId == p.PoolId && a.ModelId == p.ModelId &&
                    a.Api == api && a.Capacity > 0))
                    capacity.Rows.Add(p.PoolName, name, api ? "API · zero" : "Plan · zero", 0,
                        $"{p.Bits}-bit {p.Quant}".Trim(), p.ReasoningLevel, 0d);
        }
        foreach (var c in s.Contracts ?? [])
            contracts.Rows.Add(playerModels.GetValueOrDefault(c.ModelId)?.Name ?? c.ModelId, c.Id,
                c.Private ? "Private" : "Public", c.Price, c.ServiceRatio, c.ExpiryTick, c.LicenseMonthly, c.SupportMonthly, c.Share);
        var warnings = m == null ? [] : Advisor.Warnings(s, m, Capacity.Read(s, m, false), false, CurrentPlanning())
            .Concat(Advisor.Warnings(s, m, Capacity.Read(s, m, true), true, CurrentPlanning())).Distinct().ToArray();
        LineReport(capacityDetail, $"Published allocation by service   ·   Active contracts {(s.Contracts ?? []).Length}",
            $"Current planning target {CurrentPlanning().Target:P0}. Capacity and demand use each allocation's native units.",
            string.Join(Environment.NewLine, warnings));
    }

    private async void Recalculate()
    {
        analysis?.Cancel();
        if (IsDisposed) return;
        var s = snapshot;
        var selected = SelectedModel();
        DisplayDetail();
        var empty = s == null ? "Connect to a loaded game." : "Choose a player language model.";
        if (s == null || selected == null)
        {
            Render(subscriptions, new([], [empty], 0), false, null, null);
            Render(applications, new([], [empty], 0), true, null, null);
            status.Text = empty;
            return;
        }
        using var work = new CancellationTokenSource();
        analysis = work;
        var token = work.Token;
        var chosen = SelectedStrategy();
        var settings = CurrentPlanning();
        var presets = new Dictionary<Strategy, Planning>(prefs.Custom);
        var replace = (plan.SelectedItem as ModelChoice)?.Id;
        var pending = new Advice([], ["Calculating pricing scenarios…"], 0);
        Render(subscriptions, pending, false, selected, null);
        Render(applications, pending, true, selected, null);
        status.Text = $"Calculating {selected.Name} pricing scenarios…";
        try
        {
            await Task.Delay(220, token);
            marketTask ??= Task.Run(() => MarketData.Load(game, project));
            var data = await marketTask.WaitAsync(token);
            var result = await Task.Run(() =>
            {
                var subs = Advisor.Evaluate(s, selected, data, settings, false, replace, token);
                var api = Advisor.Evaluate(s, selected, data, settings, true, null, token);
                var alternatives = Enum.GetValues<Strategy>().Where(x => x != chosen).Select(x =>
                {
                    var p = presets.GetValueOrDefault(x) ?? Planning.Preset(x);
                    var sub = Advisor.Evaluate(s, selected, data, p, false, replace, token).Rows.FirstOrDefault(r => r.Sustainable);
                    var quote = Advisor.Evaluate(s, selected, data, p, true, null, token).Rows.FirstOrDefault(r => r.Sustainable);
                    return (x, sub, quote);
                }).ToArray();
                return (subs, api, alternatives);
            }, token);
            if (token.IsCancellationRequested || IsDisposed) return;
            Render(subscriptions, result.subs, false, selected, string.Join("   ·   ", result.alternatives.Select(a => $"{Title(a.x)} {Offer(a.sub, false)}")));
            Render(applications, result.api, true, selected, string.Join("   ·   ", result.alternatives.Select(a => $"{Title(a.x)} {Offer(a.quote, true)}")));
            status.Text = $"{selected.Name}  ·  {Title(chosen)}  ·  {result.subs.Rows.Length} subscription scenarios  ·  {result.api.Rows.Length} API scenarios";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            var failed = new Advice([], [ex.Message], 0);
            Render(subscriptions, failed, false, selected, null);
            Render(applications, failed, true, selected, null);
            status.Text = $"Analysis unavailable · {ex.Message}";
        }
        finally { if (ReferenceEquals(analysis, work)) analysis = null; }
    }

    private void CancelAnalysis()
    {
        analysis?.Cancel();
        status.Text = "Analysis cancelled. Use Refresh or change a setting to recalculate.";
    }

    private static void Render(RecommendationTab tab, Advice advice, bool api, Model? model, string? alternatives)
    {
        tab.Table.Rows.Clear();
        foreach (var row in advice.Rows)
        {
            object?[] columns = api
                ? [row.Price, row.Eligible, row.Attractiveness, row.Interest, row.Served, row.Revenue, row.Demand,
                    row.Cost, row.Profit, row.PeakUtilisation, row.Risk, row.Confidence]
                : [row.Price, row.Quota, row.IncludedAnswers, row.Eligible, row.Attractiveness, row.Interest,
                    row.Served, row.Revenue, row.Demand, row.Cost, row.Profit, row.PeakUtilisation, row.Risk, row.Confidence];
            var index = tab.Table.Rows.Add(columns);
            tab.Table.Rows[index].Tag = row;
            if (row.Unlimited) tab.Table.Rows[index].Cells[1].Style.NullValue = "Unlimited";
        }
        var recommendation = advice.Rows.FirstOrDefault(r => r.Sustainable);
        var active = api ? $"Current public quote {Money(model?.Api?.Price)} / M. " : "";
        var heading = advice.Rows.Length == 0 ? "" : recommendation != null
            ? $"{active}{(recommendation.Profit.HasValue ? "Recommended scenario" : "Capacity-feasible scenario")}   {Offer(recommendation, api)}   ·   {recommendation.Confidence}"
            : $"{active}No scenario fits the current serving constraints. Compare the cases below.";
        tab.Explanation.Tag = string.Join(Environment.NewLine,
            new[] { heading, alternatives == null || advice.Rows.Length == 0 ? "" : $"Other strategies   {alternatives}" }
                .Concat(advice.Warnings).Where(x => x.Length > 0));
        if (tab.Table.Rows.Count > 0)
        {
            tab.Table.CurrentCell = tab.Table.Rows[0].Cells[0];
            tab.Table.Rows[0].Selected = true;
        }
        ExplainRow(tab);
    }

    private static void ExplainRow(RecommendationTab tab)
    {
        var candidate = tab.Table.CurrentRow?.Tag as Candidate;
        tab.Copy.Enabled = candidate is { Sustainable: true };
        LineReport(tab.Explanation, tab.Explanation.Tag?.ToString() ?? "", candidate?.Explain ?? "");
    }

    private void CopyRow(RecommendationTab tab, bool api)
    {
        if (tab.Table.CurrentRow?.Tag is not Candidate { Sustainable: true } candidate) return;
        try
        {
            Clipboard.SetText($"{SelectedModel()?.Name}{Environment.NewLine}{Offer(candidate, api)}");
            status.Text = "Copied pricing settings.";
        }
        catch (System.Runtime.InteropServices.ExternalException) { status.Text = "Clipboard is busy. Try again."; }
    }

    private Strategy SelectedStrategy() => (Strategy)Math.Max(0, strategy.SelectedIndex);
    private static string Title(Strategy s) => s switch
    {
        Strategy.MarketDomination => "Market Domination", Strategy.CustomerAcquisition => "Customer Acquisition",
        Strategy.ProfitMaximisation => "Profit Maximisation", Strategy.PremiumPositioning => "Premium Positioning",
        _ => "Balanced Growth"
    };
    private Planning CurrentPlanning() => new((double)target.Value / 100, (double)reach.Value / 100, (double)usage.Value,
        (double)peak.Value, (double)ratio.Value, costKnown.Checked ? (double)cost.Value : null,
        (double)enterprise.Value / 100, unlimited.Checked, (double)growth.Value, (double)margin.Value, (double)premium.Value);

    private void LoadPreset()
    {
        var selected = SelectedStrategy();
        var p = prefs.Custom.GetValueOrDefault(selected) ?? Planning.Preset(selected);
        binding = true;
        void Set(NumericUpDown n, double value) => n.Value = double.IsFinite(value)
            ? Math.Clamp((decimal)Math.Clamp(value, (double)n.Minimum, (double)n.Maximum), n.Minimum, n.Maximum) : n.Minimum;
        Set(target, p.Target * 100); Set(reach, p.Reach * 100); Set(usage, p.UsageM); Set(peak, p.PeakMultiplier);
        Set(ratio, p.PhysicalRatio); Set(cost, p.CostOverride ?? 0); Set(enterprise, p.EnterpriseCapture * 100);
        Set(growth, p.GrowthWeight); Set(margin, p.MarginWeight); Set(premium, p.PremiumWeight);
        unlimited.Checked = p.Unlimited; costKnown.Checked = p.CostOverride.HasValue; cost.Enabled = costKnown.Checked;
        binding = false;
    }

    private void SavePreferences()
    {
        var selected = SelectedStrategy();
        prefs.Custom[selected] = CurrentPlanning();
        try
        {
            ProcurementFiles.Write(Path.Combine(project, "config", "desktop-preferences.json"),
                prefs with { Strategy = selected, RefreshSeconds = (int)interval.Value, AutoRefresh = auto.Checked });
            status.Text = $"Saved {Title(selected)} and refresh preferences.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { status.Text = ex.Message; }
    }

    private void ConfigureTimer() { timer.Interval = (int)interval.Value * 1000; timer.Enabled = auto.Checked; }
    private static string Money(double? x) => x.HasValue ? x.Value.ToString("C2", CultureInfo.GetCultureInfo("en-US")) : "—";
    private static string Fmt(double? x, string f) => x?.ToString(f, CultureInfo.InvariantCulture) ?? "—";
    private static string Quota(double? x) => x is <= 0 ? "Unlimited" : Fmt(x, "N2");
    private static string Offer(Candidate? c, bool api) => c == null ? "—" : api
        ? $"\u0024{c.Price.ToString("0.000", CultureInfo.InvariantCulture)} / M tokens"
        : $"{Money(c.Price)} / month · {(c.Unlimited ? "Unlimited" : $"{Money(c.Quota)} monthly allowance")}";

    private static void Tab(TabControl tabs, string title, Control control)
    {
        var page = new TabPage(title) { Padding = new Padding(8), BackColor = Color.FromArgb(246, 248, 251) };
        page.Controls.Add(control);
        tabs.TabPages.Add(page);
    }
    private static Control Stack(Control top, Control bottom, int height)
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        panel.RowStyles.Add(new(SizeType.Absolute, height)); panel.RowStyles.Add(new(SizeType.Percent, 100));
        panel.Controls.Add(top, 0, 0); panel.Controls.Add(bottom, 0, 1);
        return panel;
    }
    private static Control Split(Control top, Control bottom, int height) => Stack(top, bottom, height);
    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Padding = new Padding(0, 5, 0, 0) };
    private static ComboBox Picker(int width) => new() { Width = width, DropDownStyle = ComboBoxStyle.DropDownList };
    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        panel.Controls.AddRange(controls);
        return panel;
    }
    private static NumericUpDown Number(decimal min, decimal max, int digits, decimal step)
        => new() { Minimum = min, Maximum = max, DecimalPlaces = digits, Increment = step, Width = 115 };
    private static TextBox Report() => new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
        ScrollBars = ScrollBars.Vertical, BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
    private static void LineReport(TextBox report, params string[] lines) =>
        report.Text = string.Join(Environment.NewLine, lines.Where(x => x.Length > 0));

    private static DataGridView Grid(params (string Name, int Width, string Format)[] columns)
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, RowHeadersVisible = false, MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, AllowUserToAddRows = false,
            AllowUserToDeleteRows = false, AllowUserToOrderColumns = true, BackgroundColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle, ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText,
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None, ColumnHeadersHeight = 38,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
        };
        grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(241, 246, 251);
        foreach (var (name, width, format) in columns)
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = name, HeaderText = name, Width = width, SortMode = DataGridViewColumnSortMode.Automatic,
                ValueType = format.Length == 0 ? typeof(string) : typeof(double),
                DefaultCellStyle = new() { Format = format, NullValue = "—", FormatProvider = CultureInfo.InvariantCulture }
            });
        return grid;
    }
}
