using System.Text.Json;
using System.Text.Json.Nodes;
using Azure.AI.AgentServer.Invocations;

namespace InvoiceAgent;

/// <summary>
/// The agent's Invocations endpoint. One session holds a batch of invoices:
/// <list type="bullet">
/// <item><c>POST /invocations</c> with <c>{"invoice": {...}}</c> reviews an invoice and returns a proposal awaiting a decision.</item>
/// <item><c>POST /invocations</c> with <c>{"decision": {"invoiceNumber", "action": "pay" | "hold", "reviewer"}}</c> records a person's decision in the same session.</item>
/// <item><c>GET /invocations/{id}</c> returns the state of the invoice that invocation reviewed or decided.</item>
/// </list>
/// The agent never pays anything: a "pay" decision is recorded for the application, which owns every action.
/// </summary>
public sealed class ReviewHandler(ReviewService reviews, SessionStore sessions, ILogger<ReviewHandler> logger) : InvocationHandler
{
    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public override async Task HandleAsync(HttpRequest request, HttpResponse response, InvocationContext context, CancellationToken ct)
    {
        JsonObject body;
        try { body = await JsonSerializer.DeserializeAsync<JsonObject>(request.Body, Web, ct) ?? throw new JsonException(); }
        catch (JsonException)
        {
            await Fail(response, 400, "The body must be a JSON object with an \"invoice\" or a \"decision\".", ct);
            return;
        }
        if (body["invoice"] is JsonObject invoice && body["decision"] is null) await ReviewAsync(invoice, response, context, ct);
        else if (body["decision"] is JsonObject decision && body["invoice"] is null) await DecideAsync(decision, response, context, ct);
        else await Fail(response, 400, "Send either an \"invoice\" to review or a \"decision\" about a reviewed invoice, not both.", ct);
    }

    async Task ReviewAsync(JsonObject invoiceJson, HttpResponse response, InvocationContext context, CancellationToken ct)
    {
        InvoiceSubmission? invoice;
        try { invoice = invoiceJson.Deserialize<InvoiceSubmission>(Web); }
        catch (JsonException) { invoice = null; }
        if (invoice is null || invoice.Validate() is not null)
        {
            await Fail(response, 400, invoice?.Validate() ?? "The invoice does not have the expected fields.", ct);
            return;
        }
        var pending = sessions.Load(context.SessionId).GetValueOrDefault(invoice.InvoiceNumber);
        if (pending?.Status == "decided")
        {
            await Fail(response, 409, $"{invoice.InvoiceNumber} was already decided in this session.", ct);
            return;
        }
        ReviewOutcome outcome;
        try { outcome = await reviews.ReviewAsync(invoice, ct); }
        catch (Exception ex) when (ex is ModelException or RecordsUnavailableException)
        {
            logger.LogWarning("The review of an invoice failed: {Reason}", ex.Message);
            await Fail(response, 502, $"{ex.Message} No proposal is shown.", ct);
            return;
        }
        var record = await sessions.UpdateAsync(context.SessionId, all =>
        {
            var review = all[invoice.InvoiceNumber] = new ReviewRecord
            {
                InvoiceNumber = invoice.InvoiceNumber, Proposal = outcome.Proposal, Lookups = [.. outcome.Lookups], Model = outcome.Model,
                ProposedAt = DateTimeOffset.UtcNow, InvocationIds = [.. pending?.InvocationIds ?? [], context.InvocationId],
            };
            return review;
        }, ct);
        await response.WriteAsJsonAsync(new
        {
            sessionId = context.SessionId,
            invocationId = context.InvocationId,
            status = record.Status,
            agent = Agent(),
            model = new { label = outcome.Model, outcome.InputTokens, outcome.OutputTokens, outcome.ElapsedMs },
            records = reviews.RecordsLabel,
            lookups = outcome.Lookups,
            proposal = outcome.Proposal,
        }, Web, ct);
    }

    async Task DecideAsync(JsonObject decision, HttpResponse response, InvocationContext context, CancellationToken ct)
    {
        var number = (string?)decision["invoiceNumber"];
        var action = (string?)decision["action"];
        var reviewer = ((string?)decision["reviewer"])?.Trim();
        if (action is not ("pay" or "hold") || string.IsNullOrEmpty(number) || string.IsNullOrEmpty(reviewer) || reviewer.Length > 100)
        {
            await Fail(response, 400, "A decision needs invoiceNumber, an action of \"pay\" or \"hold\", and a reviewer of at most 100 characters.", ct);
            return;
        }
        var (status, message, record) = await sessions.UpdateAsync(context.SessionId, all =>
        {
            if (!all.TryGetValue(number, out var review)) return (404, $"{number} was not reviewed in this session.", (ReviewRecord?)null);
            if (review.Status == "decided") return (409, $"{number} was already decided: {review.Decision}.", review);
            review.Status = "decided";
            review.Decision = action;
            review.Reviewer = reviewer;
            review.DecidedAt = DateTimeOffset.UtcNow;
            review.InvocationIds.Add(context.InvocationId);
            return (200, "", review);
        }, ct);
        if (status != 200)
        {
            await Fail(response, status, message, ct);
            return;
        }
        await response.WriteAsJsonAsync(new
        {
            sessionId = context.SessionId,
            invocationId = context.InvocationId,
            status = record!.Status,
            agent = Agent(),
            invoiceNumber = number,
            decision = action,
            record.Reviewer,
            record.DecidedAt,
            // A hold needs a message to the vendor; it is a draft for the person, never sent.
            noteToVendor = action == "hold" ? VendorNote(record) : null,
        }, Web, ct);
    }

    public override async Task GetAsync(string invocationId, HttpRequest request, HttpResponse response, InvocationContext context, CancellationToken ct)
    {
        if (sessions.FindByInvocation(invocationId) is not { } found)
        {
            await Fail(response, 404, "No review with this invocation ID.", ct);
            return;
        }
        await response.WriteAsJsonAsync(new
        {
            found.SessionId,
            invocationId,
            found.Review.InvoiceNumber,
            found.Review.Status,
            found.Review.Decision,
            found.Review.ProposedAt,
            found.Review.DecidedAt,
            recommendation = (string?)found.Review.Proposal?["recommendation"],
        }, Web, ct);
    }

    /// <summary>A plain draft built from the exceptions the person accepted; the model is not called again.</summary>
    public static string VendorNote(ReviewRecord review)
    {
        var exceptions = (review.Proposal?["exceptions"] as JsonArray ?? []).OfType<JsonObject>().Select(e => $"- {(string?)e["detail"]}").ToList();
        return $"We are holding invoice {review.InvoiceNumber} for review." + (exceptions.Count == 0 ? "" : "\n" + string.Join("\n", exceptions))
            + "\nWe will contact you at the phone number we have on file. Please do not reply with new bank details.";
    }

    static object Agent() => new
    {
        name = Environment.GetEnvironmentVariable("FOUNDRY_AGENT_NAME") ?? "invoice-reviewer (local)",
        version = Environment.GetEnvironmentVariable("FOUNDRY_AGENT_VERSION") ?? "local",
    };

    static async Task Fail(HttpResponse response, int status, string message, CancellationToken ct)
    {
        response.StatusCode = status;
        await response.WriteAsJsonAsync(new { error = message }, Web, ct);
    }
}
