using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using MCStartMod.Procurement;

namespace MCStartMod.ProcurementPanel;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length != 2 || !int.TryParse(args[1], out var gamePid) || !Directory.Exists(args[0])) return;
        try
        {
            using var game = Process.GetProcessById(gamePid);
            if (game.ProcessName != "AIMogul") return;
            ApplicationConfiguration.Initialize();
            using var panel = new PanelWindow(args[0], game);
            Application.Run(panel);
        }
        catch (ArgumentException) { }
    }
}

internal sealed class PanelWindow : Form
{
    private readonly string folder;
    private readonly Process game;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 700 };
    private readonly Label world = Caption("Waiting for the game…");
    private readonly Label status = new() { Dock = DockStyle.Fill, AutoEllipsis = true };
    private readonly Label selected = new() { Width = 175, AutoEllipsis = true, Text = "Select an item" };
    private readonly TextBox search = new() { Width = 250, PlaceholderText = "Filter by item or vendor" };
    private readonly ComboBox category = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 155, AccessibleName = "Equipment category" };
    private readonly DataGridView stock = Grid();
    private readonly DataGridView orders = Grid();
    private readonly NumericUpDown quantity = new() { Width = 90, Minimum = 1, Maximum = int.MaxValue, Value = 1, ThousandsSeparator = true };
    private readonly NumericUpDown minimumOrder = new() { Width = 90, Minimum = 1, Maximum = int.MaxValue, Value = 1, ThousandsSeparator = true };
    private readonly Label minimumCaption = Caption("Minimum order");
    private readonly NumericUpDown limit = new() { Width = 125, Minimum = .01m, Maximum = decimal.MaxValue, Value = .01m, ThousandsSeparator = true, DecimalPlaces = 2 };
    private readonly CheckBox ignorePriceCap = new() { AutoSize = true, Text = "Ignore price cap", Margin = new Padding(9, 6, 9, 0) };
    private readonly CheckBox allowUsed = new() { AutoSize = true, Text = "Allow used", Margin = new Padding(9, 6, 9, 0) };
    private readonly Button start = new() { AutoSize = true, Text = "Start target" };
    private readonly Button pause = new() { AutoSize = true, Text = "Pause" };
    private readonly Button resume = new() { AutoSize = true, Text = "Resume" };
    private readonly Button cancel = new() { AutoSize = true, Text = "Cancel target" };
    private readonly Button delete = new() { AutoSize = true, Text = "Delete target" };
    private MarketSnapshot? latest;
    private string pending = "";
    private string selectedOffer = "";
    private bool refreshing;

    internal PanelWindow(string folder, Process game)
    {
        this.folder = folder;
        this.game = game;
        Text = "AI Mogul · Auto Procurement";
        MinimumSize = new Size(950, 580);
        Size = new Size(1320, 760);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 10);
        BackColor = Color.FromArgb(246, 248, 251);

        Column(stock, "Item", 205);
        Column(stock, "Vendor", 126);
        Column(stock, "Condition", 86);
        Column(stock, "In stock", 75, "N0");
        Column(stock, "Price / unit", 108, "C2");
        Column(stock, "VRAM GB", 76, "N1");
        Column(stock, "FP16 TF", 77, "N1");
        Column(stock, "FP8 TF", 77, "N1");
        Column(stock, "FP4 TF", 77, "N1");
        Column(stock, "INT8 TOPS", 87, "N1");
        Column(stock, "Watts", 65, "N0");
        Column(stock, "MW / unit", 90, "N1");
        Column(stock, "Backorder", 94, "N0");
        Column(stock, "Incoming", 81, "N0");
        Column(orders, "Item", 205);
        Column(orders, "Target", 65, "N0");
        Column(orders, "Existing orders", 112, "N0");
        Column(orders, "Auto-ordered", 102, "N0");
        Column(orders, "Delivered", 80, "N0");
        Column(orders, "Unreceived", 89, "N0");
        Column(orders, "Still needed", 93, "N0");
        Column(orders, "Minimum order", 100, "N0");
        Column(orders, "Max price / unit", 121, "C2");
        Column(orders, "Status", 240);
        stock.Columns["Price / unit"]!.DefaultCellStyle.FormatProvider = CultureInfo.GetCultureInfo("en-US");
        orders.Columns["Max price / unit"]!.DefaultCellStyle.FormatProvider = CultureInfo.GetCultureInfo("en-US");
        orders.Columns["Max price / unit"]!.DefaultCellStyle.NullValue = "No cap";

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1, RowCount = 8 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        Controls.Add(layout);
        category.Items.AddRange(["GPUs", "Power equipment"]);
        category.SelectedIndex = 0;
        layout.Controls.Add(Row(category, search, world), 0, 0);
        layout.Controls.Add(stock, 0, 1);
        var entry = Row(selected, Caption("Quantity"), quantity, minimumCaption, minimumOrder, Caption("Max $ / unit"),
            limit, ignorePriceCap, allowUsed, start);
        entry.WrapContents = true;
        layout.Controls.Add(entry, 0, 2);
        layout.Controls.Add(new Label { Text = "Buy targets", Dock = DockStyle.Fill, Font = new Font(Font, FontStyle.Bold) }, 0, 3);
        layout.Controls.Add(orders, 0, 4);
        layout.Controls.Add(Row(pause, resume, cancel, delete), 0, 5);
        layout.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "Completed targets clear after delivery. Cancel and Delete leave placed orders with the vendor." }, 0, 6);
        layout.Controls.Add(status, 0, 7);

        search.TextChanged += (_, _) => ShowRows();
        category.SelectedIndexChanged += (_, _) => ChangeCategory();
        stock.SelectionChanged += (_, _) => SelectionChanged();
        orders.SelectionChanged += (_, _) => UpdateButtons();
        ignorePriceCap.CheckedChanged += (_, _) => limit.Enabled = !ignorePriceCap.Checked;
        start.Click += (_, _) => Send("start");
        pause.Click += (_, _) => Send("pause");
        resume.Click += (_, _) => Send("resume");
        cancel.Click += (_, _) => Send("cancel");
        delete.Click += (_, _) => Send("delete");
        timer.Tick += (_, _) => RefreshSnapshot();
        try
        {
            pending = ProcurementFiles.Read<ProcurementCommand>(Path.Combine(folder, ProcurementFiles.Command))?.Key ?? "";
        }
        catch (IOException) { }
        catch (System.Text.Json.JsonException) { }
        timer.Start();
        ChangeCategory();
        RefreshSnapshot();
    }

    private bool IsPowerCategory => category.SelectedIndex == 1;

    private void ChangeCategory()
    {
        var power = IsPowerCategory;
        if (stock.SortedColumn is { } sorted)
            sorted.HeaderCell.SortGlyphDirection = SortOrder.None;
        foreach (var name in new[] { "Condition", "VRAM GB", "FP16 TF", "FP8 TF", "FP4 TF", "INT8 TOPS", "Watts" })
            stock.Columns[name]!.Visible = !power;
        stock.Columns["MW / unit"]!.Visible = power;
        minimumOrder.Visible = minimumCaption.Visible = power;
        allowUsed.Visible = !power;
        ShowRows();
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        row.Controls.AddRange(controls);
        return row;
    }

    private static Label Caption(string text) => new() { AutoSize = true, Text = text, Margin = new Padding(9, 6, 3, 0) };

    private static DataGridView Grid() => new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        AllowUserToOrderColumns = true, AllowUserToResizeRows = false, MultiSelect = false,
        AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None, RowHeadersVisible = false,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
        ColumnHeadersHeight = 38,
        ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { WrapMode = DataGridViewTriState.True },
        RowTemplate = { Height = 26 }, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        BackgroundColor = Color.White, BorderStyle = BorderStyle.FixedSingle,
        AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle { BackColor = Color.FromArgb(241, 246, 253) }
    };

    private static void Column(DataGridView grid, string label, int width, string format = "")
    {
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = label, HeaderText = label, Width = width, SortMode = DataGridViewColumnSortMode.Automatic,
            DefaultCellStyle = new DataGridViewCellStyle { Format = format }
        });
    }

    private void RefreshSnapshot()
    {
        if (game.HasExited) { Close(); return; }
        try
        {
            var snapshot = ProcurementFiles.Read<MarketSnapshot>(Path.Combine(folder, ProcurementFiles.Snapshot));
            if (snapshot != null)
            {
                if (pending.Length > 0 &&
                    (snapshot.Acknowledged == pending || latest != null && latest.Session != snapshot.Session))
                    pending = "";
                var changed = latest == null || latest.Session != snapshot.Session ||
                    !latest.Market.SequenceEqual(snapshot.Market) || !latest.Targets.SequenceEqual(snapshot.Targets);
                latest = snapshot;
                world.Text = snapshot.Session.Length == 0 ? "Load a game" :
                    $"{snapshot.Date}  ·  HQ {snapshot.City.ToUpperInvariant()}  ·  {snapshot.Cash.ToString("C0", CultureInfo.GetCultureInfo("en-US"))}";
                status.Text = pending.Length > 0 ? "Request queued. Advance in-game time to apply it." : snapshot.Message;
                if (changed) ShowRows();
            }
        }
        catch (IOException) { }
        catch (System.Text.Json.JsonException) { }
        UpdateButtons();
    }

    private void ShowRows()
    {
        if (latest == null) return;
        refreshing = true;
        try
        {
            var filter = search.Text.Trim();
            ReplaceRows(stock, row => row.Tag is MarketRow item ? $"{item.PowerEquipment}/{item.Id}/{item.Used}" : "",
                latest.Market.Where(r => r.PowerEquipment == IsPowerCategory && (filter.Length == 0 ||
                    r.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                    || r.Vendor.Contains(filter, StringComparison.CurrentCultureIgnoreCase))),
                (grid, r) => grid.Rows.Add(r.Name, r.Vendor, r.Used ? "Used" : "New", r.Stock, r.Price,
                    r.Memory, r.Fp16, r.Fp8, r.Fp4, r.Int8, r.Power, r.CapacityMW, r.VendorBackorder, r.Incoming));
            ReplaceRows(orders, row => row.Tag is BuyTarget target ? $"{target.PowerEquipment}/{target.Id}" : "", latest.Targets,
                (grid, t) => grid.Rows.Add(t.Name, t.Quantity, t.ExistingOrders, t.Ordered, t.Delivered,
                    t.Unreceived, t.Remaining, t.PowerEquipment ? t.MinimumOrder : null, t.MaxPrice, t.Status));
        }
        finally { refreshing = false; }
        SelectionChanged();
    }

    private static void ReplaceRows<T>(DataGridView grid, Func<DataGridViewRow, string> key, IEnumerable<T> source,
        Func<DataGridView, T, int> add)
    {
        var picked = grid.CurrentRow is { } row ? key(row) : "";
        var first = grid.FirstDisplayedScrollingRowIndex;
        var sort = grid.SortedColumn;
        var direction = grid.SortOrder;
        grid.SuspendLayout();
        try
        {
            grid.Rows.Clear();
            foreach (var value in source) grid.Rows[add(grid, value)].Tag = value;
            if (sort is { Visible: true })
                grid.Sort(sort, direction == SortOrder.Descending ? ListSortDirection.Descending : ListSortDirection.Ascending);
            foreach (DataGridViewRow candidate in grid.Rows)
            {
                if (key(candidate) != picked) continue;
                grid.CurrentCell = candidate.Cells[0];
                break;
            }
            if (first >= 0 && first < grid.Rows.Count) grid.FirstDisplayedScrollingRowIndex = first;
        }
        finally { grid.ResumeLayout(); }
    }

    private void SelectionChanged()
    {
        if (refreshing) return;
        var row = stock.CurrentRow?.Tag as MarketRow;
        selected.Text = row?.Name ?? "Select an item";
        var offer = row == null ? "" : $"{row.PowerEquipment}/{row.Id}/{row.Used}";
        if (offer != selectedOffer)
        {
            selectedOffer = offer;
            if (row != null)
            {
                limit.Value = Math.Clamp(decimal.Ceiling((decimal)Math.Min(row.Price, 1e24) * 100) / 100,
                    limit.Minimum, limit.Maximum);
                allowUsed.Checked = row.Used;
            }
        }
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        if (refreshing) return;
        var connected = latest is { Session.Length: > 0 } && pending.Length == 0;
        var target = orders.CurrentRow?.Tag as BuyTarget;
        var canStop = connected && target is { Remaining: > 0 } && target.Status != "Cancelled";
        start.Enabled = connected && stock.CurrentRow?.Tag is MarketRow;
        pause.Enabled = canStop && target?.Status != "Paused";
        resume.Enabled = canStop && (target?.Status.StartsWith("Paused", StringComparison.Ordinal) == true ||
                                    target?.Status == "Check the game order before resuming");
        cancel.Enabled = canStop;
        delete.Enabled = connected && target != null;
    }

    private void Send(string action)
    {
        if (latest is not { Session.Length: > 0 } || pending.Length != 0) return;
        var marketRow = stock.CurrentRow?.Tag as MarketRow;
        var target = orders.CurrentRow?.Tag as BuyTarget;
        var id = action == "start" ? marketRow?.Id : target?.Id;
        if (id == null) return;
        try
        {
            var command = new ProcurementCommand(Guid.NewGuid().ToString("N"), latest.Session, action, id,
                (int)quantity.Value, (double)limit.Value, allowUsed.Checked, ignorePriceCap.Checked,
                action == "start" ? marketRow!.PowerEquipment : target!.PowerEquipment, (int)minimumOrder.Value);
            ProcurementFiles.Write(Path.Combine(folder, ProcurementFiles.Command), command);
            pending = command.Key;
            if (action == "start") ignorePriceCap.Checked = false;
            status.Text = "Request queued. Advance in-game time to apply it.";
            UpdateButtons();
        }
        catch (IOException ex) { status.Text = ex.Message; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}
