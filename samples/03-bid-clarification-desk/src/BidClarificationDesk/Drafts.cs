using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BidClarificationDesk;

public record DraftSource(string Document, string Quote);

/// <summary>The agent's draft, in the shape of <c>Agent/draft.schema.json</c>.</summary>
public record Draft(string PayItem, bool RfiNeeded, string Subject, string Question, string WhyItMatters,
    IReadOnlyList<DraftSource> Sources, IReadOnlyList<string> NotFound);

/// <summary>Reads a draft exactly as the output schema defines it: every field, the right types, nothing else.</summary>
static class DraftContract
{
    static readonly string[] Fields = ["payItem", "rfiNeeded", "subject", "question", "whyItMatters", "sources", "notFound"];
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static Draft Parse(string text)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(text); }
        catch (JsonException) { throw new InvalidDataException("The draft is not valid JSON."); }
        if (node is not JsonObject body) throw new InvalidDataException("The draft is not a JSON object.");
        if (body.Select(p => p.Key).FirstOrDefault(k => !Fields.Contains(k)) is { } extra)
            throw new InvalidDataException($"The draft has a field the schema does not define: '{extra}'.");
        var sources = ReadList(body, "sources").Select((s, i) => s is JsonObject source && source.Count == 2
            ? new DraftSource(ReadString(source, "document", $"sources[{i}]"), ReadString(source, "quote", $"sources[{i}]"))
            : throw new InvalidDataException($"sources[{i}] must have exactly a document and a quote.")).ToList();
        var notFound = ReadList(body, "notFound").Select((n, i) => n is JsonValue v && v.TryGetValue<string>(out var s)
            ? s : throw new InvalidDataException($"notFound[{i}] is not a string.")).ToList();
        return new Draft(ReadString(body, "payItem"), ReadBool(body, "rfiNeeded"), ReadString(body, "subject"), ReadString(body, "question"),
            ReadString(body, "whyItMatters"), sources, notFound);
    }

    public static string Serialize(Draft draft) => JsonSerializer.Serialize(draft, Json);

    static string ReadString(JsonObject o, string name, string at = "the draft") =>
        o[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : throw new InvalidDataException($"In {at}, '{name}' is missing or not a string.");

    static bool ReadBool(JsonObject o, string name) =>
        o[name] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : throw new InvalidDataException($"'{name}' is missing or not true or false.");

    static JsonArray ReadList(JsonObject o, string name) =>
        o[name] as JsonArray ?? throw new InvalidDataException($"'{name}' is missing or not a list.");
}

/// <summary>A reviewer's edited draft for one line, or null to return to the agent's original draft.</summary>
public record DraftEdit(string Number, Draft? Draft);

public record CheckResult(string Name, bool Passed, string Detail);

/// <summary>Whether one quoted source was found where the draft says it is.</summary>
public record SourceCheck(DraftSource Source, bool KnownDocument, bool Found);

/// <summary>
/// The application's checks on a draft, run on the agent's original draft and again on every edited version. Approval
/// requires every check to pass on the current text. Passing checks proves structure and quotes, not correctness.
/// </summary>
static partial class DraftChecks
{
    public const int MaxSubject = 120, MaxQuestion = 700, MaxWhy = 400, MinQuote = 20, MaxQuote = 400, MaxSources = 5, MaxNotFound = 5, MaxNotFoundText = 200;

    public static IReadOnlyList<SourceCheck> Sources(Draft draft, BidDocuments documents) =>
        draft.Sources.Select(s => new SourceCheck(s, documents.Knows(s.Document),
            QuoteLengthOk(s.Quote) && documents.Contains(s.Document, s.Quote))).ToList();

    /// <summary>
    /// The minimum applies after the normalization used for matching, so whitespace padding cannot turn a fragment
    /// such as "Item 13" into evidence; the maximum applies to the text as written.
    /// </summary>
    public static bool QuoteLengthOk(string quote) => quote.Length <= MaxQuote && BidDocuments.Normalize(quote).Length >= MinQuote;

    public static IReadOnlyList<CheckResult> Run(ReviewLine line, Draft draft, BidDocuments documents)
    {
        var sources = Sources(draft, documents);
        var badSources = sources.Select((s, i) => (s, i)).Where(x => !x.s.Found).Select(x => x.s.KnownDocument
            ? $"quote {x.i + 1} is not in {x.s.Source.Document}"
            : $"source {x.i + 1} names a document that is not one of the bid documents").ToList();
        var verified = sources.Count(s => s.Found);
        var question = draft.Question.Trim();
        var contact = new[] { draft.Subject, draft.Question, draft.WhyItMatters }.Concat(draft.NotFound).Any(t => Email().IsMatch(t) || Link().IsMatch(t));
        var lengths = new List<string>();
        if (draft.Subject.Trim().Length is 0 or > MaxSubject) lengths.Add($"subject 1 to {MaxSubject} characters");
        if (question.Length > MaxQuestion) lengths.Add($"question at most {MaxQuestion} characters");
        if (draft.WhyItMatters.Trim().Length is 0 or > MaxWhy) lengths.Add($"why it matters 1 to {MaxWhy} characters");
        if (draft.Sources.Count > MaxSources) lengths.Add($"at most {MaxSources} sources");
        if (draft.Sources.Any(s => !QuoteLengthOk(s.Quote))) lengths.Add($"quotes of {MinQuote} to {MaxQuote} characters");
        if (draft.NotFound.Count > MaxNotFound || draft.NotFound.Any(n => n.Trim().Length is 0 or > MaxNotFoundText)) lengths.Add($"at most {MaxNotFound} not-found entries of 1 to {MaxNotFoundText} characters");

        return
        [
            new("Pay item", draft.PayItem.Trim() == line.Number,
                draft.PayItem.Trim() == line.Number ? $"The draft is about pay item {line.Number}." : $"The draft is about pay item '{draft.PayItem}', not {line.Number}."),
            new("Quotes", badSources.Count == 0,
                draft.Sources.Count == 0 ? "No quotes to verify."
                : badSources.Count == 0 ? draft.Sources.Count switch
                {
                    1 => "The quote appears word for word in the cited document.",
                    2 => "Both quotes appear word for word in the cited documents.",
                    var n => $"All {n} quotes appear word for word in the cited documents.",
                }
                : $"Not verified: {string.Join("; ", badSources)}."),
            draft.RfiNeeded
                ? new("Question", question.Length > 0 && question.EndsWith('?'),
                    question.Length == 0 ? "An RFI needs a question." : question.EndsWith('?') ? "The draft asks a question." : "The question must end with a question mark.")
                : new("Question", question.Length == 0 && verified > 0,
                    question.Length > 0 ? "The draft says no RFI is needed but still asks a question."
                    : verified > 0 ? "No RFI needed, supported by a verified quote." : "Saying no RFI is needed requires at least one verified quote."),
            new("Evidence", draft.Sources.Count > 0 || draft.NotFound.Any(n => n.Trim().Length > 0),
                draft.Sources.Count > 0 ? "The draft cites the documents." : draft.NotFound.Any(n => n.Trim().Length > 0) ? "Nothing to quote; the draft lists what it did not find." : "A draft without sources must list what it did not find."),
            new("Lengths", lengths.Count == 0, lengths.Count == 0 ? "Every field is within its limit." : $"Required: {string.Join("; ", lengths)}."),
            new("No contact details or links", !contact, contact ? "The draft contains an email address or a link." : "No email addresses or links."),
        ];
    }

    public static bool Approvable(IReadOnlyList<CheckResult> checks) => checks.All(c => c.Passed);

    [GeneratedRegex(@"[^\s@]+@[^\s@]+\.[A-Za-z]{2,}")]
    private static partial Regex Email();

    [GeneratedRegex(@"(https?://|www\.)\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Link();
}
