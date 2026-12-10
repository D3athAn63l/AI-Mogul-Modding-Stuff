using System.Globalization;
using System.Text.Json;

namespace MarketAdvisor;

internal sealed record GpuCalendarRow(GpuRelease Gpu, string Vendor, bool Generated, int? Rank);

internal sealed record ServerLayout(string Name, int Packages, int Spaces, DateOnly Opens, bool Rack)
{
    internal (int Servers, long Gpus, int Unused) Fill(int spaces) =>
        (spaces / Spaces, (long)(spaces / Spaces) * Packages, spaces % Spaces);
    public override string ToString() => Name;
}

internal sealed class GpuCalendar(GpuRelease[] stock, IReadOnlyDictionary<string, string> vendors, int rackDensity)
{
    internal const string Ranking = "Top 3 by specs   ·   40% FP16   ·   25% VRAM   ·   20% bandwidth   ·   15% FP8 / FP4 / INT8";

    internal static GpuCalendar Load(string game)
    {
        using var source = File.OpenRead(Path.Combine(game, "AIMogul_Data", "StreamingAssets", "Data", "game.json"));
        using var document = JsonDocument.Parse(source);
        var root = document.RootElement;
        var releases = root.GetProperty("hardware").EnumerateArray().Select(gpu =>
        {
            string Text(string key) => gpu.GetProperty(key).GetString() ?? throw new InvalidDataException($"Missing GPU {key}.");
            double Number(string key) => gpu.TryGetProperty(key, out var value) ? value.GetDouble() : 0;
            return new GpuRelease(Text("id"), Text("name"), Text("vendorId"),
                DateOnly.ParseExact(Text("releaseDate"), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                Number("memoryGB"), Number("bandwidthGBs"), Number("fp16TF"), Number("fp8TF"),
                Number("fp4TF"), Number("int8TF"), Number("powerW"),
                gpu.TryGetProperty("inferenceOnly", out var inference) && inference.GetBoolean(),
                gpu.GetProperty("serverSizes").EnumerateArray().Select(size => size.GetInt32()).ToArray(),
                gpu.GetProperty("scaleUpSize").GetInt32(),
                DateOnly.TryParseExact(Text("scaleUpDate"), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var rackDay) ? rackDay : null, Text("scaleUpName"));
        }).ToArray();
        var names = root.GetProperty("vendors").EnumerateArray().ToDictionary(
            vendor => vendor.GetProperty("id").GetString()!,
            vendor => vendor.GetProperty("nameEn").GetString()!, StringComparer.Ordinal);
        return new(releases, names, Math.Max(1, root.GetProperty("rules").GetProperty("rackAcceleratorsPerPosition").GetInt32()));
    }

    internal ServerLayout[] Layouts(GpuRelease gpu)
    {
        int[] sizes = gpu.ServerSizes is { Length: > 0 } ? gpu.ServerSizes : [1, 2, 4, 8];
        var layouts = sizes.Where(size => size > 0).Distinct().OrderDescending().Select(size =>
            new ServerLayout($"Standard · {size:N0} GPUs", size, 1, gpu.Date, false)).ToList();
        if (gpu.RackSize > 0 && !sizes.Contains(gpu.RackSize))
        {
            var opens = gpu.RackDate is { } day && day > gpu.Date ? day : gpu.Date;
            layouts.Add(new($"{gpu.RackName} · {opens:dd MMM yyyy}", gpu.RackSize,
                1 + (gpu.RackSize - 1) / rackDensity, opens, true));
        }
        return layouts.ToArray();
    }

    internal int[] Years(GpuRelease[] generated, DateOnly? gameDay) => stock.Concat(generated)
        .Select(gpu => gpu.Date.Year).Concat(gameDay is { } day ? [day.Year] : [])
        .Distinct().Order().ToArray();

    internal GpuCalendarRow[] Year(int year, GpuRelease[] generated)
    {
        var releases = stock.Select(gpu => (Gpu: gpu, Generated: false))
            .Concat(generated.Select(gpu => (Gpu: gpu, Generated: true)))
            .Where(item => item.Gpu.Date.Year == year).DistinctBy(item => item.Gpu.Id).ToArray();
        if (releases.Length == 0) return [];

        // Each component is compared only with the same spec on other releases in this year.
        var gpus = releases.Select(item => item.Gpu).ToArray();
        var fp16 = gpus.Max(gpu => gpu.Fp16);
        var memory = gpus.Max(gpu => gpu.MemoryGb);
        var bandwidth = gpus.Max(gpu => gpu.BandwidthGbPerSecond);
        var fp8 = gpus.Max(gpu => gpu.Fp8);
        var fp4 = gpus.Max(gpu => gpu.Fp4);
        var int8 = gpus.Max(gpu => gpu.Int8);
        var precisions = new[] { fp8, fp4, int8 }.Count(value => value > 0);
        static double Share(double value, double maximum) => maximum > 0 ? value / maximum : 0;
        double Score(GpuRelease gpu) => .40 * Share(gpu.Fp16, fp16) + .25 * Share(gpu.MemoryGb, memory) +
            .20 * Share(gpu.BandwidthGbPerSecond, bandwidth) +
            .15 * (Share(gpu.Fp8, fp8) + Share(gpu.Fp4, fp4) + Share(gpu.Int8, int8)) / Math.Max(1, precisions);

        var ranks = gpus.OrderByDescending(Score).ThenByDescending(gpu => gpu.Fp16)
            .ThenByDescending(gpu => gpu.MemoryGb).ThenBy(gpu => gpu.Id, StringComparer.Ordinal)
            .Take(3).Select((gpu, index) => (gpu.Id, Rank: (int?)index + 1))
            .ToDictionary(item => item.Id, item => item.Rank, StringComparer.Ordinal);
        return releases.OrderBy(item => item.Gpu.Date).ThenBy(item => ranks.GetValueOrDefault(item.Gpu.Id) ?? int.MaxValue)
            .ThenBy(item => item.Gpu.Name, StringComparer.Ordinal)
            .Select(item => new GpuCalendarRow(item.Gpu, vendors.GetValueOrDefault(item.Gpu.VendorId) ?? item.Gpu.VendorId,
                item.Generated, ranks.GetValueOrDefault(item.Gpu.Id))).ToArray();
    }
}
