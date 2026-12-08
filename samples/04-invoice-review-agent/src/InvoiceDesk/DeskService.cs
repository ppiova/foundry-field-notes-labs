using System.Net;
using System.Text.Json.Nodes;
using Azure.Identity;

namespace InvoiceDesk;

/// <summary>One invoice's result: what the engine returned, the parsed proposal, and the application's checks on it.</summary>
public record ReviewOutcome(Invoice Invoice, string Mode, AgentReply Reply, Proposal Proposal, IReadOnlyList<MatchRow> Rows,
    IReadOnlyList<ReconciledException> Exceptions, IReadOnlyList<CheckResult> Checks)
{
    public bool PayAllowed => MatchChecks.PayAllowed(Checks, Exceptions);
}

/// <summary>A failure with the HTTP status and the message shown to the user. Nothing is substituted in its place.</summary>
public sealed class ReviewFailure(int statusCode, string message) : Exception(message)
{
    public int StatusCode => statusCode;
}

/// <summary>
/// Selects the engine, parses the proposal against its contract and runs the application's checks. The API and the
/// Blazor page both use it. Decisions in a live run go back to the agent's session; elsewhere they stay on the page.
/// </summary>
sealed class DeskService(PurchasingRecords records, SimulationEngine simulation, RecordedEngine? recorded, AgentSettings settings, AgentClient? live,
    ILogger<DeskService> logger)
{
    const int TimeoutSeconds = 120;
    const int MaxRememberedReviews = 5_000;

    // Whether the latest review of an invoice in a mode and session passed every check. A person may approve payment only
    // for a review the application itself verified, whoever calls the API; a new review replaces the earlier one.
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> payable = new();
    static string ReviewKey(string mode, string sessionId, string invoiceNumber) => $"{mode}|{sessionId}|{invoiceNumber}";

    public PurchasingRecords Records => records;
    public AgentSettings Settings => settings;
    public bool LiveConfigured => live is not null;
    public bool RecordedAvailable => recorded is not null;
    public DateTimeOffset? RecordedAt => recorded?.RecordedAt;

    public string LiveLabel => live is null ? "Live · not configured" : settings.Local ? "Live · local agent" : "Live · invoice-reviewer";

    public async Task<ReviewOutcome> ReviewAsync(Invoice invoice, string? mode, string sessionId, SimulationFault fault, CancellationToken ct)
    {
        if (!Enum.IsDefined(fault)) throw new ReviewFailure(400, "Unknown simulation fault.");
        // A bad request is refused as such before the engine's availability is checked.
        if (fault != SimulationFault.None && mode != "simulation") throw new ReviewFailure(400, "Faults exist only in simulation.");
        IReviewEngine engine = mode switch
        {
            "simulation" => simulation,
            "recorded" => recorded ?? throw new ReviewFailure(503, "This build has no recorded run. Record one with scripts/Save-InvoiceRecordings.ps1."),
            "live" => live ?? throw new ReviewFailure(503, $"The live engine is not configured. {settings.Problem}"),
            _ => throw new ReviewFailure(400, "Invalid mode. Use simulation, recorded or live."),
        };
        var reply = await Guard(token => engine.ReviewAsync(invoice, sessionId, fault, token), "No proposal is shown.", ct);
        Proposal proposal;
        try { proposal = ProposalContract.Parse(reply.ProposalJson); }
        catch (InvalidDataException ex)
        {
            logger.LogWarning("The proposal failed its contract: {Reason}", ex.Message);
            throw new ReviewFailure(502, $"The proposal did not match its contract: {ex.Message} No proposal is shown.");
        }
        ReviewOutcome outcome;
        try
        {
            var findings = MatchChecks.Findings(invoice, proposal, records);
            outcome = new ReviewOutcome(invoice, engine.Mode, reply, proposal, MatchChecks.Rows(invoice, proposal, records),
                MatchChecks.Reconcile(proposal.Exceptions, findings), MatchChecks.Run(invoice, proposal, records));
        }
        catch (OverflowException)
        {
            // Amounts the contract accepts can still overflow decimal arithmetic; the proposal is wrong, not the application.
            payable[ReviewKey(engine.Mode, sessionId, invoice.InvoiceNumber)] = false;
            throw new ReviewFailure(502, "The proposal's amounts are too large to check. No proposal is shown.");
        }
        if (payable.Count >= MaxRememberedReviews) payable.Clear();
        payable[ReviewKey(engine.Mode, sessionId, invoice.InvoiceNumber)] = outcome.PayAllowed;
        return outcome;
    }

    /// <summary>Sends a person's decision to the agent's session in a live run. Returns the agent's response, or null when there is no agent session.</summary>
    public async Task<JsonObject?> DecideAsync(string mode, string sessionId, string invoiceNumber, string action, string reviewer, CancellationToken ct)
    {
        if (action is not ("pay" or "hold")) throw new ReviewFailure(400, "The decision must be pay or hold.");
        if (action == "pay" && !(payable.TryGetValue(ReviewKey(mode, sessionId, invoiceNumber), out var allowed) && allowed))
            throw new ReviewFailure(409, "Pay is blocked: this invoice has no review in this session whose checks all pass. Nothing was recorded.");
        if (mode != "live") return null;
        if (live is null) throw new ReviewFailure(503, $"The live engine is not configured. {settings.Problem}");
        return await Guard(token => live.DecideAsync(sessionId, invoiceNumber, action, reviewer, token), "Nothing was recorded.", ct);
    }

    // outcome says what the person did not get: a proposal for a review, a recorded decision for a decision.
    async Task<T> Guard<T>(Func<CancellationToken, Task<T>> call, string outcome, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
            return await call(timeout.Token);
        }
        catch (EngineException ex)
        {
            logger.LogWarning("The engine returned {Status}", (int)ex.Status);
            throw new ReviewFailure(ex.Status is HttpStatusCode.NotFound or HttpStatusCode.BadRequest or HttpStatusCode.Conflict ? (int)ex.Status : 502, $"{ex.Message} {outcome}");
        }
        catch (InvalidDataException ex)
        {
            logger.LogWarning("The agent's response failed validation: {Reason}", ex.Message);
            throw new ReviewFailure(502, $"{ex.Message} {outcome}");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ReviewFailure(504, $"The agent took longer than {TimeoutSeconds} seconds. A new session can take a minute to start; try again.");
        }
        catch (Exception ex) when (ex is HttpRequestException or AuthenticationFailedException or CredentialUnavailableException)
        {
            // The message helps diagnose a cold start; on 2026-10-28 the hosted app's first call after a restart failed here.
            logger.LogWarning("Could not reach the agent: {ExceptionType}: {Reason}", ex.GetType().Name, ex.Message);
            throw new ReviewFailure(502, $"Could not reach the agent or get a token. A restarted app or a new agent session can take a minute; try again. If it persists, check INVOICE_AGENT_ENDPOINT and the credential. {outcome}");
        }
    }
}

/// <summary>Display helpers. Money is US dollars.</summary>
static class Format
{
    static readonly System.Globalization.CultureInfo Us = System.Globalization.CultureInfo.GetCultureInfo("en-US");

    public static string Usd(decimal amount) => amount.ToString("C2", Us);
    public static string Seconds(long milliseconds) => $"{(milliseconds / 1000.0).ToString("0.0", Us)} s";

    public static string Exception(string type) => type switch
    {
        "quantity_over_received" => "Billed more than received",
        "price_variance" => "Price above tolerance",
        "duplicate_invoice" => "Possible duplicate",
        "bank_account_change" => "Bank account change",
        "unmatched_line" => "Line without a purchase order line",
        _ => type,
    };

    public static string Fault(SimulationFault fault) => fault switch
    {
        SimulationFault.MissedException => "missed exceptions",
        SimulationFault.InventedException => "invented exception",
        SimulationFault.InvalidJson => "invalid JSON",
        _ => "none",
    };
}
