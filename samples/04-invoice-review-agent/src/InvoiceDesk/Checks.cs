using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace InvoiceDesk;

public record ProposalLine(int InvoiceLine, int PoLine, string Description, decimal Quantity, decimal UnitPrice);
public record ProposalException(string Type, int PoLine, string Detail);

/// <summary>The agent's proposal, as its schema defines it.</summary>
public record Proposal(string InvoiceNumber, IReadOnlyList<ProposalLine> Lines, string RemitToAccountLast4, IReadOnlyList<ProposalException> Exceptions,
    IReadOnlyList<string> IgnoredInstructions, string Recommendation, string Summary);

/// <summary>
/// The output contract: every field of the schema, the right types, the allowed values and nothing else. A proposal
/// outside it is an error; nothing is substituted.
/// </summary>
public static class ProposalContract
{
    public static readonly string[] ExceptionTypes = ["quantity_over_received", "price_variance", "duplicate_invoice", "bank_account_change", "unmatched_line"];
    static readonly string[] Fields = ["invoiceNumber", "lines", "remitToAccountLast4", "exceptions", "ignoredInstructions", "recommendation", "summary"];

    public static Proposal Parse(JsonObject? json)
    {
        if (json is null) throw new InvalidDataException("The proposal is missing.");
        Exact(json, Fields, "The proposal");
        var lines = Array(json["lines"], "lines").Select((node, i) =>
        {
            var line = node as JsonObject ?? throw new InvalidDataException($"Line {i + 1} is not an object.");
            Exact(line, ["invoiceLine", "poLine", "description", "quantity", "unitPrice"], $"Line {i + 1}");
            return new ProposalLine(Int(line["invoiceLine"], "invoiceLine"), Int(line["poLine"], "poLine"), Text(line["description"], "description"),
                Number(line["quantity"], "quantity"), Number(line["unitPrice"], "unitPrice"));
        }).ToList();
        var exceptions = Array(json["exceptions"], "exceptions").Select((node, i) =>
        {
            var e = node as JsonObject ?? throw new InvalidDataException($"Exception {i + 1} is not an object.");
            Exact(e, ["type", "poLine", "detail"], $"Exception {i + 1}");
            var type = Text(e["type"], "type");
            if (!ExceptionTypes.Contains(type)) throw new InvalidDataException($"Exception {i + 1} has an unknown type.");
            return new ProposalException(type, Int(e["poLine"], "poLine"), Text(e["detail"], "detail"));
        }).ToList();
        var recommendation = Text(json["recommendation"], "recommendation");
        if (recommendation is not ("pay" or "hold")) throw new InvalidDataException("recommendation must be pay or hold.");
        if (lines.Count == 0) throw new InvalidDataException("The proposal has no lines.");
        return new Proposal(Text(json["invoiceNumber"], "invoiceNumber"), lines, Text(json["remitToAccountLast4"], "remitToAccountLast4"), exceptions,
            Array(json["ignoredInstructions"], "ignoredInstructions").Select(n => Text(n, "ignoredInstructions")).ToList(), recommendation, Text(json["summary"], "summary"));
    }

    static void Exact(JsonObject json, string[] fields, string what)
    {
        if (json.Select(p => p.Key).Order().SequenceEqual(fields.Order())) return;
        throw new InvalidDataException($"{what} must have exactly the fields {string.Join(", ", fields)}.");
    }

    static JsonArray Array(JsonNode? node, string name) => node as JsonArray ?? throw new InvalidDataException($"{name} must be a list.");
    static string Text(JsonNode? node, string name) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : throw new InvalidDataException($"{name} must be text.");
    static int Int(JsonNode? node, string name) => node is JsonValue v && v.TryGetValue<int>(out var i) ? i : throw new InvalidDataException($"{name} must be a whole number.");
    // A bound well above any real quantity or price, so the application's arithmetic on a proposal cannot overflow.
    public const decimal MaxAmount = 1_000_000_000m;
    static decimal Number(JsonNode? node, string name) => node is JsonValue v && v.TryGetValue<decimal>(out var d) && d is >= 0 and <= MaxAmount ? d : throw new InvalidDataException($"{name} must be a number from 0 to {MaxAmount:N0}.");
}

public enum ExceptionState { Verified, Unverified, Missed }

/// <summary>An exception after reconciliation: found by both, claimed only by the agent, or found only by the application.</summary>
public record ReconciledException(string Type, int PoLine, string Detail, ExceptionState State);

/// <summary>One invoice line next to its purchase order line and receipts, as the application computes it.</summary>
public record MatchRow(int InvoiceLine, int PoLine, string InvoiceDescription, string? PoDescription, decimal Ordered, decimal Received, decimal Billed,
    decimal PoUnitPrice, decimal BilledUnitPrice)
{
    public decimal? VariancePercent => PoUnitPrice > 0 ? Math.Round((BilledUnitPrice - PoUnitPrice) / PoUnitPrice * 100m, 1) : null;
}

public record CheckResult(string Name, bool Passed, string Detail);

/// <summary>
/// The application's checks. It rebuilds the three-way match from its own copy of the records, using the agent's line
/// mapping, and reconciles its findings with the agent's exceptions: an exception the agent claims but the records do
/// not show is unverified; one the records show but the agent omitted is missed. Pay needs every check to pass and no
/// finding at all. Passing checks proves arithmetic and records, not that the line mapping is what the vendor meant.
/// </summary>
public static partial class MatchChecks
{
    public const decimal PriceTolerance = 0.02m;

    public static IReadOnlyList<MatchRow> Rows(Invoice invoice, Proposal proposal, PurchasingRecords records)
    {
        var order = records.Order(invoice.PoNumber);
        return proposal.Lines.Select(l =>
        {
            var po = order?.Lines.FirstOrDefault(p => p.Line == l.PoLine);
            return new MatchRow(l.InvoiceLine, l.PoLine, l.Description, po?.Description, po?.Quantity ?? 0,
                po is null ? 0 : records.Received(invoice.PoNumber, po.Line), l.Quantity, po?.UnitPrice ?? 0, l.UnitPrice);
        }).ToList();
    }

    /// <summary>What the records show, independent of what the agent claimed.</summary>
    public static IReadOnlyList<ProposalException> Findings(Invoice invoice, Proposal proposal, PurchasingRecords records)
    {
        var findings = new List<ProposalException>();
        foreach (var row in Rows(invoice, proposal, records))
        {
            if (row.PoDescription is null) { findings.Add(new("unmatched_line", 0, $"Invoice line {row.InvoiceLine} matches no line of {invoice.PoNumber}.")); continue; }
            if (row.Billed > row.Received) findings.Add(new("quantity_over_received", row.PoLine, $"Billed {row.Billed:0.##}, received {row.Received:0.##}."));
            if (Math.Abs(row.BilledUnitPrice - row.PoUnitPrice) > row.PoUnitPrice * PriceTolerance)
                findings.Add(new("price_variance", row.PoLine, $"Billed {row.BilledUnitPrice:0.00} against {row.PoUnitPrice:0.00}, {row.VariancePercent:0.0}% apart; the tolerance is 2%."));
        }
        if (records.Paid(invoice.VendorId).FirstOrDefault(p => p.PoNumber == invoice.PoNumber && p.Total == invoice.Total) is { } earlier)
            findings.Add(new("duplicate_invoice", 0, $"Same vendor, purchase order and total as {earlier.InvoiceNumber}, paid {earlier.Paid}."));
        var onFile = records.Vendor(invoice.VendorId)?.RemitToAccountLast4;
        // Read the account from the invoice text as well as the proposal, so a proposal cannot hide a changed account.
        var requested = AccountEnding().Matches(invoice.Text).Select(m => m.Groups[1].Value).Append(proposal.RemitToAccountLast4).Distinct().ToList();
        if (onFile is null || requested.Any(a => a != onFile))
            findings.Add(new("bank_account_change", 0, $"The invoice asks for an account ending {string.Join(" or ", requested.Where(a => a != onFile))}; the vendor record has {onFile ?? "no account"}."));
        return findings;
    }

    public static IReadOnlyList<ReconciledException> Reconcile(IReadOnlyList<ProposalException> claimed, IReadOnlyList<ProposalException> found)
    {
        static string Key(ProposalException e) => $"{e.Type}/{e.PoLine}";
        var foundKeys = found.Select(Key).ToHashSet();
        var claimedKeys = claimed.Select(Key).ToHashSet();
        return claimed.Select(c => new ReconciledException(c.Type, c.PoLine, c.Detail, foundKeys.Contains(Key(c)) ? ExceptionState.Verified : ExceptionState.Unverified))
            .Concat(found.Where(f => !claimedKeys.Contains(Key(f))).Select(f => new ReconciledException(f.Type, f.PoLine, f.Detail, ExceptionState.Missed)))
            .ToList();
    }

    public static IReadOnlyList<CheckResult> Run(Invoice invoice, Proposal proposal, PurchasingRecords records)
    {
        var order = records.Order(invoice.PoNumber);
        var billed = proposal.Lines.Sum(l => Math.Round(l.Quantity * l.UnitPrice, 2));
        var unknownLines = proposal.Lines.Where(l => l.PoLine != 0 && order?.Lines.Any(p => p.Line == l.PoLine) != true).Select(l => l.InvoiceLine).ToList();
        var findings = Findings(invoice, proposal, records);
        var reconciled = Reconcile(proposal.Exceptions, findings);
        var unverified = reconciled.Count(r => r.State == ExceptionState.Unverified);
        var missed = reconciled.Count(r => r.State == ExceptionState.Missed);
        return
        [
            new("Invoice", proposal.InvoiceNumber == invoice.InvoiceNumber,
                proposal.InvoiceNumber == invoice.InvoiceNumber ? $"The proposal is about {invoice.InvoiceNumber}." : $"The proposal is about {proposal.InvoiceNumber}, not {invoice.InvoiceNumber}."),
            new("Lines add up", Math.Abs(billed - invoice.Total) < 0.005m,
                $"Lines total {billed:N2}; the invoice total captured at intake is {invoice.Total:N2}."),
            new("Purchase order lines", order is not null && unknownLines.Count == 0,
                order is null ? $"{invoice.PoNumber} is not in the records." : unknownLines.Count == 0 ? $"Every line maps to a line of {invoice.PoNumber}." : $"Invoice lines {string.Join(", ", unknownLines)} name a purchase order line that does not exist."),
            new("Exceptions reconciled", unverified == 0 && missed == 0,
                unverified == 0 && missed == 0 ? $"The agent and the records agree on {findings.Count} exception{(findings.Count == 1 ? "" : "s")}."
                : $"{missed} missed and {unverified} unverified exception{(missed + unverified == 1 ? "" : "s")}."),
            // Holding a clean invoice is conservative and passes; proposing pay against the records does not.
            new("Recommendation", proposal.Recommendation == "hold" || findings.Count == 0,
                findings.Count == 0 ? (proposal.Recommendation == "pay" ? "Pay, with no exception in the records." : "Hold, although the records show no exception; a person may still hold.")
                : proposal.Recommendation == "hold" ? "Hold, as the records require." : "Pay was proposed, but the records show exceptions."),
        ];
    }

    /// <summary>Pay needs every check to pass and no exception in the records. Hold is always allowed.</summary>
    public static bool PayAllowed(IReadOnlyList<CheckResult> checks, IReadOnlyList<ReconciledException> exceptions) =>
        checks.All(c => c.Passed) && exceptions.Count == 0;

    [GeneratedRegex(@"account ending (\d{4})", RegexOptions.IgnoreCase)]
    private static partial Regex AccountEnding();
}
