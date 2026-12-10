using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;

namespace MarketAdvisor;

internal sealed record Consumer(double Weight, double Budget, double Awareness, double Adoption,
    double[] Requirements, double[] Activity, double Usage, double Need);
internal sealed record Enterprise(double Weight, int Ability, double Requirement, double LogicalMPerTick);

internal sealed record MarketData(double Population, double Billable, double TickHours, double EnterpriseScale,
    double SpendShare, string[] Abilities, Consumer[] Consumers, Enterprise[] Enterprises)
{
    private static readonly string[] Tasks = ["math", "code", "science", "medicine", "law", "business",
        "language", "vision", "agent"];

    internal static MarketData Load(string game, string? project = null)
    {
        var folder = Path.Combine(game, "AIMogul_Data", "StreamingAssets", "Data");
        project ??= Path.Combine(game, "MarketAdvisor");
        using var fingerprint = JsonDocument.Parse(File.ReadAllText(Path.Combine(project, "config", "supported-build.json")));
        foreach (var name in new[] { "game.json", "consumers.csv", "enterprises.csv" })
        {
            var expected = fingerprint.RootElement.GetProperty("sha256").GetProperty($"AIMogul_Data/StreamingAssets/Data/{name}").GetString();
            using var file = File.OpenRead(Path.Combine(folder, name));
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(file)), expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Game market data changed: {name}.");
        }
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "game.json")));
        var root = document.RootElement;
        var rules = root.GetProperty("rules");
        var abilities = root.GetProperty("abilityNamesEn").EnumerateArray().Select(x => x.GetString()!).ToArray();
        var consumers = Parse(Path.Combine(folder, "consumers.csv"), value =>
        {
            var activity = Tasks.Select(t => value($"dailyM_{t}")).ToArray();
            return new Consumer(value("weight"), value("monthlyBudget"), value("awarenessProbability"),
                value("adoptionProbability"), Tasks.Select(t => value($"require_{t}")).ToArray(), activity,
                activity.Sum(), Tasks.Sum(t => value($"demand_{t}")));
        });
        var enterprises = Parse(Path.Combine(folder, "enterprises.csv"), value => new Enterprise(
            value("weight"), (int)value("abilityIndex"), value("requiredScore"), value("logicalMPerTick")));
        return new(rules.GetProperty("population").GetDouble(), rules.GetProperty("billableRatio").GetDouble(),
            rules.GetProperty("tickHours").GetDouble(), rules.GetProperty("enterpriseScale").GetDouble(),
            rules.GetProperty("consumerAiSpendShare").GetDouble(), abilities, consumers, enterprises);
    }

    private static T[] Parse<T>(string path, Func<Func<string, double>, T> make)
    {
        using var csv = new TextFieldParser(path) { TextFieldType = FieldType.Delimited, Delimiters = [","] };
        var columns = csv.ReadFields()!.Select((name, index) => (name, index))
            .ToDictionary(c => c.name, c => c.index, StringComparer.Ordinal);
        var rows = new List<T>();
        while (!csv.EndOfData)
        {
            var fields = csv.ReadFields()!;
            rows.Add(make(name => double.Parse(fields[columns[name]], CultureInfo.InvariantCulture)));
        }
        return rows.ToArray();
    }
}
