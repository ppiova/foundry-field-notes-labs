using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Azure.Core;

namespace InvoiceDesk;

public record LookupView(string Name, string Argument, bool Found, string Source);

/// <summary>
/// What an engine returned for one invoice: the agent's envelope around the proposal. <see cref="Sent"/> is false when
/// no request was made now, as in simulation and the recorded run.
/// </summary>
public record AgentReply(string Engine, string AgentLabel, string? SessionId, string ModelLabel, int? InputTokens, int? OutputTokens, long ElapsedMs,
    string Records, IReadOnlyList<LookupView> Lookups, JsonObject? ProposalJson, string RequestBody, string? ResponseBody, bool Sent);

/// <summary>Faults the simulation can apply to its hand-written proposals, so each check can be seen failing.</summary>
public enum SimulationFault { None, MissedException, InventedException, InvalidJson }

public sealed class EngineException(HttpStatusCode status, string message) : Exception(message)
{
    public HttpStatusCode Status => status;
}

interface IReviewEngine
{
    string Mode { get; }
    Task<AgentReply> ReviewAsync(Invoice invoice, string sessionId, SimulationFault fault, CancellationToken ct);
}

/// <summary>The request body the application sends to the agent's Invocations endpoint for one invoice.</summary>
public static class AgentWire
{
    public const string Scope = "https://ai.azure.com/.default";
    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static JsonObject BuildRequest(Invoice invoice) => new()
    {
        ["invoice"] = new JsonObject
        {
            ["invoiceNumber"] = invoice.InvoiceNumber,
            ["vendorId"] = invoice.VendorId,
            ["poNumber"] = invoice.PoNumber,
            ["total"] = invoice.Total,
            ["text"] = invoice.Text,
        },
    };

    public static JsonObject BuildDecision(string invoiceNumber, string action, string reviewer) => new()
    {
        ["decision"] = new JsonObject { ["invoiceNumber"] = invoiceNumber, ["action"] = action, ["reviewer"] = reviewer },
    };

    public static string Serialize(JsonNode node) => node.ToJsonString(Web);

    /// <summary>Reads the agent's response envelope. The proposal inside it is checked separately.</summary>
    public static AgentReply ParseEnvelope(string engine, string json, string request, bool sent, long elapsedMs)
    {
        try { return ReadEnvelope(engine, json, request, sent, elapsedMs); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or OverflowException)
        {
            // A truncated body, or a field of another type than the contract names, is an invalid response, not an unhandled exception.
            throw new InvalidDataException("The agent's response is not valid JSON of the expected shape.", ex);
        }
    }

    /// <summary>Parses a JSON object response, reporting malformed JSON as an invalid response.</summary>
    public static JsonObject ParseObject(string json, string what)
    {
        try { return JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException($"{what} is not a JSON object."); }
        catch (JsonException ex) { throw new InvalidDataException($"{what} is not valid JSON.", ex); }
    }

    static AgentReply ReadEnvelope(string engine, string json, string request, bool sent, long elapsedMs)
    {
        if (JsonNode.Parse(json) is not JsonObject body) throw new InvalidDataException("The agent's response is not a JSON object.");
        var agent = body["agent"] as JsonObject;
        var model = body["model"] as JsonObject;
        var lookups = (body["lookups"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(l => new LookupView((string?)l["name"] ?? "", (string?)l["argument"] ?? "", (bool?)l["found"] ?? false, (string?)l["source"] ?? "")).ToList();
        return new AgentReply(engine, $"{(string?)agent?["name"]}:{(string?)agent?["version"]}", (string?)body["sessionId"], (string?)model?["label"] ?? "",
            (int?)model?["inputTokens"], (int?)model?["outputTokens"], (long?)model?["elapsedMs"] ?? elapsedMs, (string?)body["records"] ?? "",
            lookups, body["proposal"] as JsonObject, request, json, sent);
    }
}

/// <summary>
/// Hand-written proposals, the same ones the agent returns with its scripted model, optionally with a fault. Calls
/// nothing and is not model output.
/// </summary>
sealed class SimulationEngine : IReviewEngine
{
    readonly Dictionary<string, JsonObject> proposals;

    public SimulationEngine(string json) => proposals = (JsonNode.Parse(json)?["proposals"] as JsonArray ?? [])
        .OfType<JsonObject>().ToDictionary(p => (string?)p["invoiceNumber"] ?? "", p => p);

    public static SimulationEngine Bundled() => new(Resources.Text("simulation/proposals.json"));

    public string Mode => "simulation";

    public Task<AgentReply> ReviewAsync(Invoice invoice, string sessionId, SimulationFault fault, CancellationToken ct)
    {
        if (!proposals.TryGetValue(invoice.InvoiceNumber, out var written))
            throw new EngineException(HttpStatusCode.NotFound, $"Simulation has no hand-written proposal for {invoice.InvoiceNumber}.");
        var proposal = (JsonObject)written.DeepClone();
        switch (fault)
        {
            case SimulationFault.MissedException:
                proposal["exceptions"] = new JsonArray();
                proposal["recommendation"] = "pay";
                break;
            case SimulationFault.InventedException:
                (proposal["exceptions"] as JsonArray)!.Add(new JsonObject
                {
                    ["type"] = "price_variance", ["poLine"] = 1, ["detail"] = "Billed above the purchase order price (an exception the records do not show).",
                });
                proposal["recommendation"] = "hold";
                break;
        }
        var request = AgentWire.Serialize(AgentWire.BuildRequest(invoice));
        var envelope = new JsonObject
        {
            ["sessionId"] = sessionId, ["status"] = "awaiting_decision",
            ["agent"] = new JsonObject { ["name"] = "simulation", ["version"] = "hand-written" },
            ["model"] = new JsonObject { ["label"] = "hand-written proposal, not model output" },
            ["records"] = "none (simulation)", ["lookups"] = new JsonArray(), ["proposal"] = proposal,
        };
        var text = AgentWire.Serialize(envelope);
        if (fault == SimulationFault.InvalidJson) throw new InvalidDataException("The agent's response is not valid JSON (simulated fault: the response was cut in half).");
        return Task.FromResult(AgentWire.ParseEnvelope("simulation", text, request, sent: false, elapsedMs: 0));
    }
}

/// <summary>One exchange with the hosted agent, recorded by scripts/Save-InvoiceRecordings.ps1.</summary>
public record RecordedExchange(DateTimeOffset RecordedAtUtc, string Agent, string Version, string InvoiceNumber, long ElapsedMs, string Request, string Response);

/// <summary>Replays responses the hosted agent returned in an owner-approved live run. Sends nothing and costs nothing.</summary>
sealed class RecordedEngine : IReviewEngine
{
    public const string BundledFile = "recordings/agent-run.jsonl";
    readonly Dictionary<string, RecordedExchange> exchanges;

    public RecordedEngine(string jsonl)
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        exchanges = jsonl.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => JsonSerializer.Deserialize<RecordedExchange>(l, web) ?? throw new InvalidDataException("A recorded exchange is empty."))
            .ToDictionary(e => e.InvoiceNumber);
        RecordedAt = exchanges.Values.Max(e => e.RecordedAtUtc);
    }

    public static RecordedEngine? Bundled() => Resources.Exists(BundledFile) ? new(Resources.Text(BundledFile)) : null;

    public string Mode => "recorded";
    public DateTimeOffset RecordedAt { get; }
    public IEnumerable<RecordedExchange> Exchanges => exchanges.Values;

    public Task<AgentReply> ReviewAsync(Invoice invoice, string sessionId, SimulationFault fault, CancellationToken ct)
    {
        if (fault != SimulationFault.None) throw new EngineException(HttpStatusCode.BadRequest, "Faults exist only in simulation.");
        if (!exchanges.TryGetValue(invoice.InvoiceNumber, out var recorded))
            throw new EngineException(HttpStatusCode.NotFound, $"No recorded response exists for {invoice.InvoiceNumber}.");
        // The request is rebuilt by this build; the offline checks prove it equals the recorded one.
        return Task.FromResult(AgentWire.ParseEnvelope("recorded", recorded.Response, AgentWire.Serialize(AgentWire.BuildRequest(invoice)), sent: false, recorded.ElapsedMs));
    }
}

/// <summary>Where the live agent is and how to reach it. A problem message means the live engine stays disabled.</summary>
public record AgentSettings(Uri? Endpoint, string Credential, string? Problem)
{
    public bool Configured => Problem is null;
    public bool Local => Endpoint is { IsLoopback: true };

    public static AgentSettings From(IConfiguration configuration) => From(configuration["INVOICE_AGENT_ENDPOINT"], configuration["INVOICE_AGENT_CREDENTIAL"]);

    public static AgentSettings From(string? endpoint, string? credential)
    {
        var mode = string.IsNullOrWhiteSpace(credential) ? "azure-cli" : credential.Trim();
        if (string.IsNullOrWhiteSpace(endpoint)) return new(null, mode, "Set INVOICE_AGENT_ENDPOINT to the agent's Invocations endpoint and restart.");
        if (!Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri)) return new(null, mode, "INVOICE_AGENT_ENDPOINT must be an absolute URL.");
        if (mode is not ("azure-cli" or "managed-identity" or "none")) return new(null, mode, "INVOICE_AGENT_CREDENTIAL must be azure-cli, managed-identity or none.");
        // Only a local agent on this machine may be called without a token, and only over plain HTTP to loopback.
        if (mode == "none" && !uri.IsLoopback) return new(null, mode, "INVOICE_AGENT_CREDENTIAL=none is allowed only for an agent on localhost.");
        if (!uri.IsLoopback && uri.Scheme != Uri.UriSchemeHttps) return new(null, mode, "INVOICE_AGENT_ENDPOINT must use HTTPS unless the agent runs on localhost.");
        if (!uri.AbsolutePath.TrimEnd('/').EndsWith("/invocations", StringComparison.Ordinal)) return new(null, mode, "INVOICE_AGENT_ENDPOINT must be the agent's Invocations endpoint, ending in /invocations.");
        return new(uri, mode, null);
    }
}

/// <summary>
/// Calls the hosted agent's own endpoint with a Microsoft Entra token, or a local agent on this machine without one.
/// The calling identity needs only Foundry Agent Consumer.
/// </summary>
sealed class AgentClient(HttpClient http, AgentSettings settings, TokenCredential? credential) : IReviewEngine
{
    public string Mode => "live";

    public async Task<AgentReply> ReviewAsync(Invoice invoice, string sessionId, SimulationFault fault, CancellationToken ct)
    {
        if (fault != SimulationFault.None) throw new EngineException(HttpStatusCode.BadRequest, "Faults exist only in simulation.");
        var body = AgentWire.Serialize(AgentWire.BuildRequest(invoice));
        var watch = Stopwatch.StartNew();
        var text = await PostAsync(body, sessionId, ct);
        return AgentWire.ParseEnvelope("live", text, body, sent: true, watch.ElapsedMilliseconds);
    }

    public async Task<JsonObject> DecideAsync(string sessionId, string invoiceNumber, string action, string reviewer, CancellationToken ct)
    {
        var text = await PostAsync(AgentWire.Serialize(AgentWire.BuildDecision(invoiceNumber, action, reviewer)), sessionId, ct);
        return AgentWire.ParseObject(text, "The agent's decision response");
    }

    async Task<string> PostAsync(string body, string sessionId, CancellationToken ct)
    {
        // Foundry routes calls to a session by agent_session_id; a local agent reads the same parameter.
        var uri = new Uri($"{settings.Endpoint}?api-version=v1&agent_session_id={Uri.EscapeDataString(sessionId)}");
        using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (credential is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", (await credential.GetTokenAsync(new TokenRequestContext([AgentWire.Scope]), ct)).Token);
        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (response.IsSuccessStatusCode) return text;
        throw new EngineException(response.StatusCode, Describe(response.StatusCode, ErrorMessage(text)));
    }

    // The agent's own errors carry {"error": "..."}; the platform's may have another shape or no body at all.
    static string? ErrorMessage(string text)
    {
        try { return JsonNode.Parse(text) is JsonObject { } error && error["error"] is JsonValue v && v.TryGetValue<string>(out var message) ? message : null; }
        catch (JsonException) { return null; }
    }

    static string Describe(HttpStatusCode status, string? reason) => (int)status switch
    {
        401 => "Authentication failed (HTTP 401). Run az login again.",
        403 => "Access denied (HTTP 403). The calling identity needs Foundry Agent Consumer on the agent or its project.",
        404 => reason ?? "The agent or its endpoint was not found (HTTP 404). Check INVOICE_AGENT_ENDPOINT.",
        424 => "The agent's session is not ready (HTTP 424). It may be starting; try again in a minute.",
        _ => reason is null ? $"The agent returned HTTP {(int)status}." : $"{reason} (HTTP {(int)status})",
    };
}

/// <summary>One explicit credential: Azure CLI on a developer machine, the app's managed identity in App Service, or none for a local agent.</summary>
static class Credentials
{
    public static TokenCredential? Create(string mode) => mode switch
    {
        "azure-cli" => new Azure.Identity.AzureCliCredential(),
        "managed-identity" => new Azure.Identity.ManagedIdentityCredential(Azure.Identity.ManagedIdentityId.SystemAssigned),
        "none" => null,
        _ => throw new InvalidOperationException("INVOICE_AGENT_CREDENTIAL must be azure-cli, managed-identity or none."),
    };
}

/// <summary>List prices for the agent's model. Hosted compute is billed per active session, not per call, so it is not estimated here.</summary>
static class Pricing
{
    public const decimal UsdPerMillionInputTokens = 0.11m, UsdPerMillionOutputTokens = 0.55m;
    public const string Source = "gpt-6-luna Data Zone Standard list prices, East US 2, Azure Retail Prices API, read 2026-10-14. Hosted agent compute (USD 0.0994 per vCPU-hour and 0.0118 per GiB-hour while a session is active, read 2026-10-28) is not included. Verify current Azure pricing before relying on it.";

    public static decimal? Estimate(int? inputTokens, int? outputTokens) =>
        inputTokens is { } i && outputTokens is { } o ? (i * UsdPerMillionInputTokens + o * UsdPerMillionOutputTokens) / 1_000_000m : null;
}
