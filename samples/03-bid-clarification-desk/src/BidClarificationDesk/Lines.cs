using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BidClarificationDesk;

/// <summary>
/// A pay item Lab 002 left with a person, and why. Quantity and unit price stay in this application; the agent receives
/// only the number, description, unit and review reason.
/// </summary>
public record ReviewLine(string Number, string Description, string Unit, decimal Quantity, decimal UnitPrice, string ReviewReason)
{
    public const int MaxNumber = 16, MaxDescription = 500, MaxUnit = 16, MaxReason = 600;
    // The same bounds as Lab 002's pay items, so the amount can never overflow a decimal.
    public const decimal MaxQuantity = 100_000_000, MaxUnitPrice = 100_000_000;

    public decimal Amount => Quantity * UnitPrice;

    public string? Validate() =>
        string.IsNullOrWhiteSpace(Number) || Number.Length > MaxNumber ? $"Each line needs a pay item number of at most {MaxNumber} characters."
        : string.IsNullOrWhiteSpace(Description) || Description.Length > MaxDescription ? $"Line {Number}: the description must have 1 to {MaxDescription} characters."
        : string.IsNullOrWhiteSpace(Unit) || Unit.Length > MaxUnit ? $"Line {Number}: the unit must have 1 to {MaxUnit} characters."
        : Quantity is < 0 or > MaxQuantity || UnitPrice is < 0 or > MaxUnitPrice ? $"Line {Number}: quantity and unit price must be between 0 and 100,000,000."
        : string.IsNullOrWhiteSpace(ReviewReason) || ReviewReason.Length > MaxReason ? $"Line {Number}: the review reason must have 1 to {MaxReason} characters."
        : null;

    /// <summary>The data the agent receives about this line, without quantity or price.</summary>
    public JsonObject ToState() => new()
    {
        ["pay_item"] = Number,
        ["description"] = Description,
        ["unit"] = Unit,
        ["review_reason"] = ReviewReason,
    };
}

public record Handoff(string Title, string Note, IReadOnlyList<ReviewLine> Lines, ReviewLine Challenge);

/// <summary>The lines read from a Lab 002 export, with the bid form title that export names.</summary>
public record ImportedLines(string BidForm, IReadOnlyList<ReviewLine> Lines);

/// <summary>The bundled lines from Lab 002 and the reader for a Lab 002 export.</summary>
static class Handoffs
{
    public const int MaxImportedLines = 50;
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Handoff Bundled { get; } = LoadBundled();

    static Handoff LoadBundled()
    {
        var handoff = JsonSerializer.Deserialize<Handoff>(Resources.Text("review-handoff.json"), Json)
            ?? throw new InvalidDataException("The bundled handoff is empty.");
        if (handoff.Lines.Append(handoff.Challenge).Select(l => l.Validate()).FirstOrDefault(p => p is not null) is { } problem)
            throw new InvalidDataException(problem);
        return handoff;
    }

    /// <summary>
    /// Reads the lines a person must review from a JSON file exported by Lab 002: lines whose route is <c>person</c>,
    /// with Lab 002's review reasons and model differences as the review reason. The file is untrusted input.
    /// </summary>
    public static ImportedLines FromLab002Export(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root || root["lines"] is not JsonArray lines)
                throw new InvalidDataException("This is not a Lab 002 export: it has no lines.");
            var title = Text(root["bidForm"]) is { Length: > 0 and <= MaxTitle } t ? t : "Lab 002 export without a bid form title";
            var result = new List<ReviewLine>();
            foreach (var node in lines.OfType<JsonObject>())
            {
                if (Text(node["route"]) != "person") continue;
                if (node["item"] is not JsonObject item) throw new InvalidDataException("A line left with a person has no pay item object.");
                var review = node["review"] switch
                {
                    null => null,
                    JsonObject r => r,
                    _ => throw new InvalidDataException("A line's review must be an object."),
                };
                var reasons = List(review?["reasons"], "A line's review reasons").Concat(List(node["differences"], "A line's differences"))
                    .Select(Text).OfType<string>().Where(r => r.Length > 0).ToList();
                var reason = reasons.Count == 0 ? "Left with a person by Lab 002." : string.Join(" ", reasons);
                var line = new ReviewLine(Text(item["number"]) ?? "", Text(item["description"]) ?? "", Text(item["unit"]) ?? "",
                    Number(item["quantity"]), Number(item["unitPrice"]), reason.Length > ReviewLine.MaxReason ? reason[..ReviewLine.MaxReason] : reason);
                if (line.Validate() is { } problem) throw new InvalidDataException(problem);
                result.Add(line);
            }
            if (result.Count == 0) throw new InvalidDataException("The export has no lines that Lab 002 left with a person.");
            if (result.Count > MaxImportedLines) throw new InvalidDataException($"The export has more than {MaxImportedLines} lines to review.");
            if (result.Select(l => l.Number).Distinct().Count() != result.Count) throw new InvalidDataException("The export repeats a pay item number.");
            return new(title, result);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The file is not valid JSON.", ex);
        }
        // The file is untrusted: any other shape it can take is a validation error, never a crash.
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or ArgumentException)
        {
            throw new InvalidDataException("This file does not have the shape of a Lab 002 export.", ex);
        }
    }

    const int MaxTitle = 200;

    static JsonArray List(JsonNode? node, string what) => node switch
    {
        null => [],
        JsonArray a => a,
        _ => throw new InvalidDataException($"{what} must be a list."),
    };

    static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : null;
    static decimal Number(JsonNode? node) => node is JsonValue v && v.TryGetValue<decimal>(out var d) ? d : -1;
}

/// <summary>Reads the files embedded in the application.</summary>
static class Resources
{
    public static string Text(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded file {name} is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static IEnumerable<string> Names(string prefix) =>
        Assembly.GetExecutingAssembly().GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal);
}
