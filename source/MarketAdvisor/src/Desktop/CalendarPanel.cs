using System.Globalization;
using System.Text.Json;
using MCStartMod.Procurement;

namespace MarketAdvisor;

internal sealed class CalendarPanel : UserControl
{
    internal static readonly Color Surface = Color.FromArgb(17, 22, 28);
    private static readonly Color Panel = Color.FromArgb(27, 34, 42);
    private static readonly Color Border = Color.FromArgb(48, 60, 72);
    private static readonly Color TextColor = Color.FromArgb(231, 237, 243);
    private static readonly Color Muted = Color.FromArgb(166, 183, 199);
    private static readonly Color Green = Color.FromArgb(140, 238, 174);
    private static readonly Color GreenPanel = Color.FromArgb(22, 52, 38);
    private static readonly Color GreenSelection = Color.FromArgb(30, 80, 54);

    private readonly GpuCalendar? calendar;
    private readonly Label source = Caption("Shipped schedule · offline", Muted);
    private readonly Label count = Caption("", Muted);
    private readonly ComboBox year = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
        BackColor = Panel, ForeColor = TextColor, Width = 84, AccessibleName = "Release year"
    };
    private readonly Button previous = Button("‹", "Previous release year");
    private readonly Button next = Button("›", "Next release year");
    private readonly Button gameYear = Button("Game year", "Follow current in-game year");
    private readonly DataGridView grid = CreateGrid();
    private readonly Label[] cards = new Label[3];
    private readonly string liveDirectory;
    private readonly ComboBox server = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 310,
        FlatStyle = FlatStyle.Flat, BackColor = Panel, ForeColor = TextColor, AccessibleName = "Server layout" };
    private readonly NumericUpDown spaces = new() { Minimum = 0, Maximum = 10_000_000, Value = 1000,
        ThousandsSeparator = true, Width = 105, BackColor = Panel, ForeColor = TextColor, AccessibleName = "Free server spaces" };
    private readonly Label capacity = Caption("", TextColor);
    private readonly Label orderStatus = Caption("", Muted);
    private readonly Button buy = Button("Pre-order", "Order the calculated GPU quantity");
    private readonly Button cancel = Button("Cancel target", "Cancel future purchases of this GPU");
    private CalendarBuying? buying;
    private string? pending;
    private string? feedback;
    private bool rendering;
    private DateOnly? gameDay;
    private GpuRelease[] generated = [];
    private int[] years = [];
    private bool followGameYear = true;
    private bool updatingYears;

    internal CalendarPanel(string game, string project)
    {
        liveDirectory = Path.Combine(project, "live");
        Dock = DockStyle.Fill;
        BackColor = Surface;
        ForeColor = TextColor;
        var layout = new TableLayoutPanel
        {
            ColumnCount = 1, RowCount = 8, Dock = DockStyle.Fill, Padding = new Padding(14),
            BackColor = Surface
        };
        layout.RowStyles.Add(new(SizeType.Absolute, 59));
        layout.RowStyles.Add(new(SizeType.Absolute, 43));
        layout.RowStyles.Add(new(SizeType.Absolute, 62));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 27));
        layout.RowStyles.Add(new(SizeType.Absolute, 37));
        layout.RowStyles.Add(new(SizeType.Absolute, 27));
        layout.RowStyles.Add(new(SizeType.Absolute, 29));
        Controls.Add(layout);

        var heading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        heading.RowStyles.Add(new(SizeType.Absolute, 33));
        heading.RowStyles.Add(new(SizeType.Percent, 100));
        var title = Caption("GPU release schedule", TextColor);
        title.Font = new Font("Segoe UI", 16, FontStyle.Bold);
        heading.Controls.Add(title, 0, 0);
        heading.Controls.Add(source, 0, 1);
        layout.Controls.Add(heading, 0, 0);

        var nav = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        count.Margin = new Padding(12, 5, 0, 0);
        nav.Controls.AddRange([previous, year, next, gameYear, count]);
        layout.Controls.Add(nav, 0, 1);

        var top = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = cards.Length, RowCount = 1, Margin = Padding.Empty };
        for (var i = 0; i < cards.Length; i++)
        {
            top.ColumnStyles.Add(new(SizeType.Percent, 100f / cards.Length));
            var card = new Label
            {
                TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill, AutoEllipsis = true,
                BackColor = GreenPanel, ForeColor = Green, Padding = new Padding(12, 0, 8, 0),
                Margin = new Padding(0, 0, i == cards.Length - 1 ? 0 : 8, 8)
            };
            top.Controls.Add(card, i, 0);
            cards[i] = card;
        }
        layout.Controls.Add(top, 0, 2);
        layout.Controls.Add(grid, 0, 3);
        var explanation = Caption(GpuCalendar.Ranking, Muted);
        explanation.Margin = new Padding(0, 6, 0, 0);
        layout.Controls.Add(explanation, 0, 4);
        var planner = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        var spaceLabel = Caption("Free spaces", Muted);
        var serverLabel = Caption("Server layout", Muted);
        spaceLabel.Margin = serverLabel.Margin = new Padding(0, 6, 4, 0);
        planner.Controls.AddRange([spaceLabel, spaces, serverLabel, server, buy, cancel]);
        layout.Controls.Add(planner, 0, 5);
        layout.Controls.Add(capacity, 0, 6);
        layout.Controls.Add(orderStatus, 0, 7);
        grid.CurrentCellChanged += (_, _) => { if (!rendering) SelectGpu(null); };
        server.SelectedIndexChanged += (_, _) => UpdatePlanner();
        spaces.ValueChanged += (_, _) => UpdatePlanner();
        buy.Click += (_, _) => Submit(false);
        cancel.Click += (_, _) => Submit(true);

        previous.Click += (_, _) => year.SelectedIndex--;
        next.Click += (_, _) => year.SelectedIndex++;
        gameYear.Click += (_, _) =>
        {
            followGameYear = true;
            UpdateYears();
            Render();
        };
        year.SelectedIndexChanged += (_, _) =>
        {
            if (updatingYears) return;
            followGameYear = false;
            Render();
        };
        try
        {
            calendar = GpuCalendar.Load(game);
            UpdateYears();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException
            or FormatException or InvalidOperationException or ArgumentException or KeyNotFoundException)
        {
            source.Text = $"Release schedule unavailable · {ex.Message}";
        }
        Render();
    }

    internal void ShowWorld(Snapshot? snapshot)
    {
        if (calendar == null) return;
        if (buying?.Token != snapshot?.Buying?.Token) { pending = null; feedback = null; }
        buying = snapshot?.Buying;
        if (pending != null && buying != null)
        {
            var receipt = buying.Recent?.FirstOrDefault(item => item.Key == pending)?.Message ??
                (buying.Acknowledged == pending ? buying.Message : null);
            if (receipt != null) { pending = null; feedback = receipt; }
        }
        UpdatePlanner();
        DateOnly? now = DateOnly.TryParseExact(snapshot?.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var day) ? day : null;
        var nextGenerated = snapshot?.GeneratedGpus ?? [];
        if (now == gameDay && generated.Length == nextGenerated.Length && generated.Zip(nextGenerated)
            .All(pair => pair.First with { ServerSizes = pair.Second.ServerSizes } == pair.Second &&
                (pair.First.ServerSizes ?? []).SequenceEqual(pair.Second.ServerSizes ?? []))) return;
        gameDay = now;
        generated = nextGenerated;
        UpdateYears();
        Render();
    }

    private void UpdateYears()
    {
        var available = calendar!.Years(generated, gameDay);
        var preferred = followGameYear && gameDay is { } day ? day.Year : year.SelectedItem as int?;
        updatingYears = true;
        if (!years.SequenceEqual(available))
        {
            year.Items.Clear();
            year.Items.AddRange(available.Cast<object>().ToArray());
            years = available;
        }
        year.SelectedItem = preferred.HasValue && years.Contains(preferred.Value) ? preferred.Value
            : years.Contains(2018) ? 2018 : years.FirstOrDefault();
        updatingYears = false;
    }

    private void Render()
    {
        var selectedId = SelectedGpu?.Id;
        var previousLayout = server.SelectedItem as ServerLayout;
        rendering = true;
        previous.Enabled = year.SelectedIndex > 0;
        next.Enabled = year.SelectedIndex >= 0 && year.SelectedIndex < year.Items.Count - 1;
        gameYear.Enabled = gameDay.HasValue;
        year.Enabled = years.Length > 0;
        foreach (var card in cards) card.Visible = false;
        grid.Rows.Clear();
        if (calendar == null || year.SelectedItem is not int selectedYear)
        {
            rendering = false;
            SelectGpu(null);
            return;
        }

        source.Text = gameDay is { } day
            ? $"In-game date   {day:ddd, dd MMM yyyy}    ·    Shipped and known generated releases"
            : "Offline    ·    Shipped schedule from game.json";
        var releases = calendar.Year(selectedYear, generated);
        var upcoming = gameDay is { } today ? releases.Count(row => row.Gpu.Date > today) : (int?)null;
        count.Text = releases.Length == 0 ? "No GPU releases scheduled this year"
            : $"{releases.Length} GPU {(releases.Length == 1 ? "release" : "releases")}" +
                (upcoming.HasValue ? $"   ·   {upcoming} upcoming" : "");
        foreach (var row in releases)
        {
            var gpu = row.Gpu;
            var phase = gameDay is { } now
                ? gpu.Date > now ? "Upcoming" : gpu.Date == now ? "Release day" : "Released"
                : "—";
            var index = grid.Rows.Add(gpu.Date.ToString("ddd, dd MMM yyyy", CultureInfo.InvariantCulture),
                row.Rank is int rank ? $"#{rank}" : "", gpu.Name, row.Vendor, phase, gpu.MemoryGb,
                gpu.Fp16, gpu.Fp8, gpu.Fp4, gpu.Int8, gpu.BandwidthGbPerSecond, gpu.Watts);
            var gridRow = grid.Rows[index];
            gridRow.Tag = gpu;
            gridRow.Cells[2].ToolTipText = $"{(row.Generated ? "Generated in this world" : "Shipped schedule")}" +
                (gpu.InferenceOnly ? " · Inference-only GPU" : "");
            if (row.Rank is not int place) continue;
            gridRow.DefaultCellStyle.BackColor = GreenPanel;
            gridRow.DefaultCellStyle.ForeColor = Green;
            gridRow.DefaultCellStyle.SelectionBackColor = GreenSelection;
            gridRow.DefaultCellStyle.SelectionForeColor = Green;
            cards[place - 1].Text = $"#{place}   {gpu.Name}{Environment.NewLine}{gpu.Date:dd MMM yyyy}   ·   {row.Vendor}";
            cards[place - 1].Visible = true;
        }
        if (grid.Rows.Count > 0)
        {
            var row = grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => ((GpuRelease)r.Tag!).Id == selectedId)
                ?? grid.Rows[0];
            grid.CurrentCell = row.Cells[2];
            row.Selected = true;
        }
        rendering = false;
        SelectGpu(SelectedGpu?.Id == selectedId ? previousLayout : null);
    }

    private GpuRelease? SelectedGpu => grid.CurrentRow?.Tag as GpuRelease;

    private void SelectGpu(ServerLayout? previousLayout)
    {
        server.Items.Clear();
        if (SelectedGpu is { } gpu && calendar != null)
        {
            var choices = calendar.Layouts(gpu);
            server.Items.AddRange(choices);
            if (choices.Length > 0) server.SelectedItem = choices.FirstOrDefault(item => item == previousLayout) ?? choices[0];
        }
        UpdatePlanner();
    }

    private void UpdatePlanner()
    {
        var gpu = SelectedGpu;
        var layout = server.SelectedItem as ServerLayout;
        var fill = layout?.Fill((int)spaces.Value);
        capacity.Text = fill is { } f && layout != null
            ? $"{gpu!.Name}   ·   {layout.Packages:N0} GPUs per server   ·   {layout.Spaces:N0} {(layout.Spaces == 1 ? "space" : "spaces")} each   ·   {f.Servers:N0} servers   ·   {f.Gpus:N0} GPUs needed   ·   {f.Unused:N0} spaces left"
            : "Select a GPU to calculate capacity.";
        var target = buying?.Targets.FirstOrDefault(t => t.Hardware == gpu?.Id);
        buy.Text = layout != null && gameDay >= layout.Opens ? "Buy GPUs" : "Pre-order";
        buy.Enabled = buying != null && pending == null && fill is { Gpus: > 0 and <= int.MaxValue } && target?.Active != true;
        cancel.Enabled = buying != null && pending == null && target is { Active: true, Remaining: > 0 } && target.Status != "Cancelled";
        orderStatus.Text = pending != null ? "Request sent · Advance game time to process it."
            : buying == null ? "Load a company with Auto-Procurement enabled to place an order."
            : target != null ? $"{gpu!.Name} · {target.Status} · {target.Ordered:N0} purchased · {target.Remaining:N0} outstanding" +
                (feedback == null ? "" : $"   |   {feedback}")
            : feedback ?? "Pre-orders run in the background for this loaded session. F8 shows all targets.";
    }

    private void Submit(bool cancelling)
    {
        if (buying == null || pending != null || SelectedGpu is not { } gpu || server.SelectedItem is not ServerLayout layout) return;
        var quantity = checked((int)layout.Fill((int)spaces.Value).Gpus);
        var token = buying.Token;
        if (!Guid.TryParseExact(token, "N", out _)) return;
        var question = cancelling ? $"Cancel future purchases of {gpu.Name}? Placed orders will still arrive."
            : $"Buy up to {quantity:N0} new {gpu.Name} GPUs at the available market price, starting {layout.Opens:dd MMM yyyy}?\n\n" +
                $"Layout: {layout.Name}. Open orders for this GPU count toward the target. Purchases use available cash as stock arrives.\n\n" +
                "The target runs while this game session is loaded. You can close the calendar and manage the target with F8.";
        if (MessageBox.Show(this, question, cancelling ? "Cancel GPU target" : "Confirm GPU purchase",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes ||
            token != buying?.Token) return;
        var key = Guid.NewGuid().ToString("N");
        var command = new ProcurementCommand(key, token, cancelling ? "cancel" : layout.Rack ? "calendar-rack" : "calendar-standard",
            gpu.Id, quantity, IgnorePriceCap: true);
        var path = Path.Combine(liveDirectory, token + ".order");
        var temp = Path.Combine(liveDirectory, key + ".tmp");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(command));
            File.Move(temp, path);
            pending = key;
            feedback = null;
        }
        catch (IOException ex) { feedback = File.Exists(path) ? "Another request is pending. Advance game time and retry." : ex.Message; }
        catch (UnauthorizedAccessException ex) { feedback = ex.Message; }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        UpdatePlanner();
    }

    private static Label Caption(string text, Color color) => new()
    {
        Text = text, ForeColor = color, AutoSize = true, Margin = Padding.Empty
    };

    private static Button Button(string text, string accessibleName) => new()
    {
        Text = text, AccessibleName = accessibleName, AutoSize = true, Height = 28,
        FlatStyle = FlatStyle.Flat, BackColor = Panel, ForeColor = TextColor,
        FlatAppearance = { BorderColor = Border, MouseOverBackColor = Border }
    };

    private static DataGridView CreateGrid()
    {
        var result = new DataGridView
        {
            AccessibleName = "Chronological GPU releases", Dock = DockStyle.Fill, ReadOnly = true,
            BackColor = Surface, BackgroundColor = Surface, ForeColor = TextColor, GridColor = Border,
            BorderStyle = BorderStyle.FixedSingle, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single, RowHeadersVisible = false,
            EnableHeadersVisualStyles = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
            ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText, Margin = Padding.Empty,
            ColumnHeadersHeight = 30, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
        };
        result.ColumnHeadersDefaultCellStyle = new() { BackColor = Panel, ForeColor = Muted, SelectionBackColor = Panel };
        result.DefaultCellStyle = new()
        {
            BackColor = Surface, ForeColor = TextColor, SelectionBackColor = Border, SelectionForeColor = TextColor,
            FormatProvider = CultureInfo.InvariantCulture
        };
        result.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(23, 29, 36);
        result.RowTemplate.Height = 29;
        void Add(string name, int width, bool number = false)
        {
            var column = new DataGridViewTextBoxColumn
            {
                Name = name, HeaderText = name, Width = width, MinimumWidth = width,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
            if (number)
            {
                column.ValueType = typeof(double);
                column.DefaultCellStyle.Format = "#,##0.#;-#,##0.#;—";
                column.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            }
            result.Columns.Add(column);
        }
        Add("In-game date", 168); Add("Rank", 60); Add("GPU", 156); Add("Vendor", 92); Add("Release", 111);
        Add("VRAM GB", 81, true); Add("FP16 TF", 76, true); Add("FP8 TF", 76, true); Add("FP4 TF", 76, true);
        Add("INT8 TOPS", 91, true); Add("BW GB/s", 88, true); Add("Watts", 65, true);
        result.Columns["GPU"]!.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        return result;
    }
}
