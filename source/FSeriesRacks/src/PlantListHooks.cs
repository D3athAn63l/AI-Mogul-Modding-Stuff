using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using static FSeriesRacks.RackHooks;

namespace FSeriesRacks;

internal static class PlantListHooks
{
    // Site details closure, UI snapshot, company, and PowerPlant layouts for build 27220342.
    private const int DetailCenterId = 0x10;
    private const int DetailUi = 0x18;
    private const int DetailPlantKey = 0x40;
    private const int DetailPlantBox = 0x48;
    private const int UiApp = 0x600;
    private const int AppSnapshot = 0x20;
    private const int SimulationState = 0x5D0;
    private const int WorldTick = 0x38;
    private const int CompanyPlants = 0x3D0;
    private const int PlantCenterId = 0x18;
    private const int PlantTypeId = 0x20;
    private const int PlantName = 0x28;
    private const int PlantCapacity = 0x30;
    private const int PlantReadyAt = 0x38;
    private const string GroupElementName = "fseries-plant-group";

    private delegate void Refresh(nint detail, nint method);
    private static readonly Refresh RefreshHook = OnRefresh;
    private static Refresh originalRefresh = null!;
    private static nint getCompany, getChildCount, elementAt, getText, setText, getName, setName;
    private static nint addElement, insertElement, indexOf, makeBox, makeToggle, getToggleValue, show, translate;
    private static Dictionary<string, DisplayName> plantTypes = null!;
    private static Dictionary<(string Type, string Equipment), Vendor> equipmentVendors = null!;
    private static bool needsRefresh;

    internal static void Invalidate() => needsRefresh = true;

    private readonly record struct DisplayName(string Chinese, string English);
    private readonly record struct Vendor(string Id, DisplayName Name);
    private readonly record struct PlantRow(nint Row, double Capacity);

    internal static void Install(string root)
    {
        var module = NativeLibrary.Load(Path.Combine(root, Native.Game));
        var ui = FindClass("AITycoon.Runtime", "AITycoon.Runtime", "TycoonUI");
        var lang = FindClass("AITycoon.Runtime", "AITycoon.Runtime", "Lang");
        var refresh = Method(NestedClass(ui, "<>c__DisplayClass159_0"), module,
            "<OpenCenterDetail>b__6", 0, 0x9AA0D0).Code;
        getCompany = Method(ui, module, "get_C", 0, 0x7FFAC0).Info;
        makeBox = Method(ui, module, "Box", 2, 0x803C10).Info;
        makeToggle = Method(ui, module, "Toggle", 3, 0x805720).Info;
        show = Method(ui, module, "Show", 2, 0x7E84A0).Info;
        translate = Method(lang, module, "Pick", 2, 0x89EB60).Info;

        var visual = FindClass("UnityEngine.UIElementsModule", "UnityEngine.UIElements", "VisualElement");
        var text = FindClass("UnityEngine.UIElementsModule", "UnityEngine.UIElements", "TextElement");
        var toggle = FindClass("UnityEngine.UIElementsModule", "UnityEngine.UIElements", "Toggle");
        getChildCount = FindMethod(visual, "get_childCount", 0);
        elementAt = FindMethod(visual, "get_Item", 1);
        addElement = FindMethod(visual, "Add", 1);
        insertElement = FindMethod(visual, "Insert", 2);
        indexOf = FindMethod(visual, "IndexOf", 1);
        getName = FindMethod(visual, "get_name", 0);
        setName = FindMethod(visual, "set_name", 1);
        getText = FindMethod(text, "get_text", 0);
        setText = FindMethod(text, "set_text", 1);
        getToggleValue = FindMethod(toggle, "get_value", 0);
        ReadCatalog(root);

        Create(refresh, RefreshHook, out originalRefresh);
        Check(Native.MH_QueueEnableHook(refresh), "queue on-site plant list refresh");
        Check(Native.MH_ApplyQueued(), "enable on-site plant grouping");
    }

    private static void OnRefresh(nint detail, nint method)
    {
        var previousKey = ReadRef(detail, DetailPlantKey);
        if (needsRefresh)
        {
            needsRefresh = false;
            if (previousKey != 0)
            {
                Native.il2cpp_gc_wbarrier_set_field(detail, detail + DetailPlantKey, 0);
                previousKey = 0;
            }
        }
        originalRefresh(detail, method);
        if (!Doorstop.Entrypoint.Enabled) return;
        try
        {
            // The native callback replaces the key only when it rebuilds the plant rows.
            if (ReadRef(detail, DetailPlantKey) != previousKey)
                GroupRows(detail);
            else
                UpdateVisibility(ReadRef(detail, DetailPlantBox));
        }
        catch (Exception ex) { Doorstop.Entrypoint.Log($"On-site plant grouping: {ex}"); }
    }

    private static void GroupRows(nint detail)
    {
        var box = ReadRef(detail, DetailPlantBox);
        if (box == 0) return;
        var rowCount = ChildCount(box) - 1; // The first child is the section heading.
        if (rowCount < 1) return;

        var ui = ReadRef(detail, DetailUi);
        var company = Invoke(getCompany, ui);
        var snapshot = ReadRef(ReadRef(ui, UiApp), AppSnapshot);
        var state = ReadRef(snapshot, SimulationState);
        if (company == 0 || state == 0) return;

        var center = ReadText(detail, DetailCenterId);
        var list = ReadRef(company, CompanyPlants);
        // The native renderer filters this same list by site, retaining list order.
        var plants = Enumerable.Range(0, ListCount(list)).Select(i => ListItem(list, i))
            .Where(p => p != 0 && ReadText(p, PlantCenterId) == center).ToArray();
        if (plants.Length != rowCount) return;

        var tick = Marshal.ReadInt64(state, WorldTick);
        var groups = new Dictionary<(string Type, Vendor Vendor), List<PlantRow>>();
        for (var i = 0; i < plants.Length; i++)
        {
            var plant = plants[i];
            if (Marshal.ReadInt64(plant, PlantReadyAt) > tick) continue;
            var type = ReadText(plant, PlantTypeId);
            if (!TryGetVendor(type, ReadText(plant, PlantName), out var vendor)) continue;
            var row = Child(box, i + 1);
            if (row == 0 || ChildCount(row) != 2) return;
            var key = (type, vendor);
            if (!groups.TryGetValue(key, out var members))
                groups.Add(key, members = []);
            members.Add(new(row, Marshal.PtrToStructure<double>(plant + PlantCapacity)));
        }

        foreach (var ((type, vendor), members) in groups)
        {
            var vendorName = Localize(vendor.Name);
            if (members.Count == 1)
            {
                var label = Child(members[0].Row, 0);
                Invoke(setText, label, NewString($"{vendorName} · {ReadString(Invoke(getText, label))}"));
                continue;
            }

            var typeName = Localize(plantTypes[type]);
            var total = members.Sum(member => member.Capacity).ToString("#,0.##", CultureInfo.InvariantCulture);
            var caption = $"×{members.Count} · {typeName} · {vendorName} · {total} MW";
            AddGroup(ui, box, caption, members);
        }
    }

    private static unsafe void AddGroup(nint ui, nint box, string caption, List<PlantRow> members)
    {
        var index = Marshal.ReadInt32(Unbox(Invoke(indexOf, box, members[0].Row)));
        if (index < 0) throw new InvalidOperationException("The plant row is missing from the site list.");
        var group = Required(Invoke(makeBox, ui, box, NewString("")), "plant group");
        Invoke(setName, group, NewString(GroupElementName));
        byte off = 0;
        Invoke(makeToggle, ui, group, NewString(caption), (nint)(&off));
        var rows = Required(Invoke(makeBox, ui, group, NewString("")), "plant group details");
        Invoke(show, 0, rows, (nint)(&off));
        Invoke(insertElement, box, (nint)(&index), group);
        // Reparent the real rows so each button keeps the game's original plant ID.
        foreach (var member in members)
            Invoke(addElement, rows, member.Row);
    }

    private static unsafe void UpdateVisibility(nint box)
    {
        if (box == 0) return;
        var count = ChildCount(box);
        for (var i = 1; i < count; i++)
        {
            var group = Child(box, i);
            if (ReadString(Invoke(getName, group)) != GroupElementName) continue;
            var toggle = Child(group, 0);
            var rows = Child(group, 1);
            var selected = Marshal.ReadByte(Unbox(Invoke(getToggleValue, toggle)));
            Invoke(show, 0, rows, (nint)(&selected));
        }
    }

    private static void ReadCatalog(string root)
    {
        using var file = File.OpenRead(Path.Combine(root, "AIMogul_Data/StreamingAssets/Data/game.json"));
        using var document = JsonDocument.Parse(file);
        var data = document.RootElement;
        static string Text(JsonElement item, string field) => item.GetProperty(field).GetString()!;
        static DisplayName Name(JsonElement item) => new(Text(item, "nameZh"), Text(item, "nameEn"));

        plantTypes = data.GetProperty("plantTypes").EnumerateArray().ToDictionary(item => Text(item, "id"), Name);
        var vendors = data.GetProperty("powerVendors").EnumerateArray()
            .Select(item => new Vendor(Text(item, "id"), Name(item))).ToDictionary(vendor => vendor.Id);
        equipmentVendors = new();
        foreach (var item in data.GetProperty("powerEquipment").EnumerateArray())
        {
            var vendor = vendors[Text(item, "vendorId")];
            var type = Text(item, "plantTypeId");
            var name = Name(item);
            equipmentVendors.Add((type, name.English), vendor);
            equipmentVendors.TryAdd((type, name.Chinese), vendor);
        }
    }

    private static bool TryGetVendor(string type, string plantName, out Vendor vendor)
    {
        // Equipment-built plants save "site · equipment name × units". The catalog
        // supplies the vendor ID, even when products or amounts differ.
        vendor = default;
        var quantity = plantName.LastIndexOf(" × ", StringComparison.Ordinal);
        if (quantity < 0) return false;
        var separator = plantName.LastIndexOf(" · ", quantity, StringComparison.Ordinal);
        return separator >= 0 && separator + 3 < quantity &&
            equipmentVendors.TryGetValue((type, plantName[(separator + 3)..quantity]), out vendor);
    }

    private static string Localize(DisplayName name)
    {
        var chinese = NewString(name.Chinese);
        var handle = Required(Native.il2cpp_gchandle_new(chinese, 0), "plant name handle");
        try
        {
            var english = NewString(name.English);
            return ReadString(Invoke(translate, 0, Native.il2cpp_gchandle_get_target(handle), english));
        }
        finally { Native.il2cpp_gchandle_free(handle); }
    }

    private static nint FindClass(string assembly, string ns, string name)
    {
        var domain = Required(Native.il2cpp_domain_get(), "IL2CPP domain");
        var image = Native.il2cpp_assembly_get_image(Required(Native.il2cpp_domain_assembly_open(domain, assembly), assembly));
        return Required(Native.il2cpp_class_from_name(image, ns, name), name);
    }

    private static nint FindMethod(nint cls, string name, int arity) =>
        Required(Native.il2cpp_class_get_method_from_name(cls, name, arity), name);

    private static unsafe nint Invoke(nint method, nint instance, params nint[] arguments)
    {
        fixed (nint* args = arguments)
        {
            var result = Native.il2cpp_runtime_invoke(method, instance, (nint)args, out var exception);
            if (exception != 0) throw new InvalidOperationException("The game rejected a plant list UI call.");
            return result;
        }
    }

    private static nint Unbox(nint value) =>
        Required(Native.il2cpp_object_unbox(Required(value, "UI value")), "unboxed UI value");
    private static int ChildCount(nint element) => Marshal.ReadInt32(Unbox(Invoke(getChildCount, element)));
    private static unsafe nint Child(nint element, int index) => Invoke(elementAt, element, (nint)(&index));
    private static nint NewString(string value) => Required(Native.il2cpp_string_new(value), "plant row text");
}
