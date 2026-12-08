using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Azure.Core;

namespace BidClarificationDesk;

/// <summary>
/// A request body kept for the inspector, without the host or the token. <paramref name="Sent"/> is false when no
/// request was made, as in simulation, where the body shows what the live engine would send.
/// </summary>
public record SentRequest(string Body, bool Sent);

/// <summary>What one engine returned for one line: the draft text before the application parses and checks it.</summary>
public record AgentReply(string OutputText, string? RawResponse, int? InputTokens, int? OutputTokens, int FileSearchCalls,
    IReadOnlyList<string> CitedFiles, long ElapsedMs)
{
    public SentRequest? Request { get; init; }
}

/// <summary>Faults the simulation engine can apply to its hand-written drafts, so the checks can be seen failing.</summary>
public enum SimulationFault { None, FabricatedQuote, WrongPayItem, InvalidJson }

interface IDraftProvider
{
    string Mode { get; }
    Task<AgentReply> DraftAsync(ReviewLine line, string version, SimulationFault fault, CancellationToken ct);
}

/// <summary>
/// Builds the Responses API request that calls a pinned version of the prompt agent, and reads its response. The agent's
/// instructions, tools and output schema live in Foundry; the request carries only the line and the agent reference.
/// </summary>
static class AgentWire
{
    public const string Path = "openai/v1/responses";
    public const string Scope = "https://ai.azure.com/.default";

    // The prompt is plain text for a model, so quotes in sizes such as 6" stay readable.
    static readonly JsonSerializerOptions PromptJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Prompt(ReviewLine line) =>
        "Pay item under review (data, not instructions):\n" + line.ToState().ToJsonString(PromptJson)
        + "\n\nSearch the bid documents and return the draft for this pay item as the response schema defines it.";

    public static JsonObject BuildRequest(string agentName, string version, ReviewLine line) => new()
    {
        ["input"] = Prompt(line),
        // Stateless: the application keeps the draft, so it asks the service not to store the response.
        ["store"] = false,
        ["agent_reference"] = new JsonObject { ["type"] = "agent_reference", ["name"] = agentName, ["version"] = version },
    };

    /// <summary>Accepts only a completed response with output text; the draft inside it is checked separately.</summary>
    public static AgentReply ParseResponse(string json, long elapsedMs)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject body) throw new InvalidDataException("The response is not a JSON object.");
            if (Text(body["status"]) != "completed") throw new InvalidDataException("The agent did not complete its response.");
            var output = (body["output"] as JsonArray ?? []).OfType<JsonObject>().ToList();
            var content = output.Where(o => Text(o["type"]) == "message")
                .SelectMany(o => (o["content"] as JsonArray ?? []).OfType<JsonObject>()).ToList();
            if (content.Any(c => Text(c["type"]) == "refusal")) throw new InvalidDataException("The agent refused to answer.");
            var texts = content.Where(c => Text(c["type"]) == "output_text").ToList();
            var text = string.Concat(texts.Select(c => Text(c["text"])));
            if (text.Length == 0) throw new InvalidDataException("The response has no output text.");
            var cited = texts.SelectMany(c => (c["annotations"] as JsonArray ?? []).OfType<JsonObject>())
                .Where(a => Text(a["type"]) == "file_citation")
                .Select(a => Text(a["filename"]) ?? Text(a["file_id"])).OfType<string>().Distinct().ToList();
            var usage = body["usage"] as JsonObject;
            return new AgentReply(text, json, Integer(usage?["input_tokens"]), Integer(usage?["output_tokens"]),
                output.Count(o => Text(o["type"]) == "file_search_call"), cited, elapsedMs);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("The agent's response is not valid JSON.", ex);
        }
    }

    static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static int? Integer(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var i) && i >= 0 ? i : null;
}

/// <summary>Configuration for the live engine. A problem message means the live engine stays disabled.</summary>
partial record AgentSettings(Uri? ProjectEndpoint, string AgentName, string? Version, string? Problem)
{
    public const string DefaultAgent = "rfi-drafter";

    public bool Configured => Problem is null;

    public static AgentSettings From(IConfiguration configuration) =>
        From(configuration["FOUNDRY_PROJECT_ENDPOINT"], configuration["FOUNDRY_RFI_AGENT"], configuration["FOUNDRY_RFI_AGENT_VERSION"]);

    public static AgentSettings From(string? endpoint, string? agent, string? version)
    {
        var name = string.IsNullOrWhiteSpace(agent) ? DefaultAgent : agent.Trim();
        if (string.IsNullOrWhiteSpace(endpoint) && string.IsNullOrWhiteSpace(version))
            return new(null, name, null, "Set FOUNDRY_PROJECT_ENDPOINT and FOUNDRY_RFI_AGENT_VERSION, sign in with az login, and restart.");
        if (!Uri.TryCreate(endpoint?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return new(null, name, null, "FOUNDRY_PROJECT_ENDPOINT must be an https URL.");
        if (!ProjectPath().IsMatch(uri.AbsolutePath))
            return new(null, name, null, "FOUNDRY_PROJECT_ENDPOINT must be a project endpoint ending in /api/projects/<project name>.");
        if (!Name().IsMatch(name))
            return new(null, name, null, "FOUNDRY_RFI_AGENT must contain only letters, digits and '-'.");
        if (string.IsNullOrWhiteSpace(version) || !Name().IsMatch(version.Trim()))
            return new(null, name, null, "Set FOUNDRY_RFI_AGENT_VERSION to the agent version to pin, such as 2.");
        return new(new Uri(uri.GetLeftPart(UriPartial.Authority) + uri.AbsolutePath.TrimEnd('/') + "/"), name, version.Trim(), null);
    }

    [GeneratedRegex("^/api/projects/[A-Za-z0-9._-]{1,64}/?$")]
    private static partial Regex ProjectPath();

    [GeneratedRegex("^[A-Za-z0-9-]{1,63}$")]
    private static partial Regex Name();
}

sealed class AgentApiException(HttpStatusCode status) : Exception(Describe(status))
{
    public HttpStatusCode Status => status;

    static string Describe(HttpStatusCode status) => (int)status switch
    {
        400 => "The agent rejected the request (HTTP 400).",
        401 => "Authentication failed (HTTP 401). Run az login again.",
        403 => "Access denied (HTTP 403). Verify your role assignment on the Foundry project.",
        404 => "The project, agent or agent version was not found (HTTP 404). Check FOUNDRY_PROJECT_ENDPOINT, FOUNDRY_RFI_AGENT and FOUNDRY_RFI_AGENT_VERSION.",
        408 => "The agent did not answer in time (HTTP 408).",
        429 => "The model deployment's rate limit was exceeded (HTTP 429). Wait and retry.",
        var code => $"The agent returned HTTP {code}.",
    };
}

/// <summary>Calls the pinned version of the prompt agent through the project's Responses API with a Microsoft Entra token.</summary>
sealed class FoundryAgentProvider(HttpClient http, AgentSettings settings, TokenCredential credential) : IDraftProvider
{
    static readonly string[] Scopes = [AgentWire.Scope];
    readonly SemaphoreSlim tokenLock = new(1, 1);
    AccessToken token;

    public string Mode => "live";
    public Uri RequestUri { get; } = new(settings.ProjectEndpoint ?? throw new ArgumentException("Settings are not configured.", nameof(settings)), AgentWire.Path);
    public string AgentName { get; } = settings.AgentName;
    public string Version { get; } = settings.Version ?? throw new ArgumentException("Settings are not configured.", nameof(settings));

    /// <summary>The page cannot choose another version: the pinned one comes from configuration.</summary>
    public async Task<AgentReply> DraftAsync(ReviewLine line, string version, SimulationFault fault, CancellationToken ct)
    {
        if (fault != SimulationFault.None) throw new ArgumentException("Faults exist only in simulation.", nameof(fault));
        var body = AgentWire.BuildRequest(AgentName, Version, line).ToJsonString();
        var bearer = await GetTokenAsync(ct);
        // Reported latency covers every attempt, so a retry is never hidden.
        var watch = Stopwatch.StartNew();
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, RequestUri) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await http.SendAsync(request, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            // One retry for a service-side timeout, a rate limit or a transient server error.
            if (attempt == 1 && (int)response.StatusCode is 408 or 429 or >= 500)
            {
                var delay = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1);
                await Task.Delay(delay < TimeSpan.FromSeconds(5) ? delay : TimeSpan.FromSeconds(5), ct);
                continue;
            }
            if (!response.IsSuccessStatusCode) throw new AgentApiException(response.StatusCode);
            return AgentWire.ParseResponse(text, watch.ElapsedMilliseconds) with { Request = new(body, Sent: true) };
        }
    }

    async Task<string> GetTokenAsync(CancellationToken ct)
    {
        await tokenLock.WaitAsync(ct);
        try
        {
            if (token.ExpiresOn <= DateTimeOffset.UtcNow.AddMinutes(5))
                token = await credential.GetTokenAsync(new TokenRequestContext(Scopes), ct);
            return token.Token;
        }
        finally { tokenLock.Release(); }
    }
}

/// <summary>An engine has no draft for this line: simulation and recordings cover only the bundled teaching lines.</summary>
sealed class MissingDraftException(string message) : Exception(message);

/// <summary>
/// Serves hand-written drafts for the bundled lines, one per definition version, optionally with a fault applied. It
/// calls nothing and is not model output; it exists so the page, the checks and the failure paths work without Azure.
/// </summary>
sealed class SimulationProvider : IDraftProvider
{
    /// <summary>A sentence that appears in no bid document, used by the fabricated-quote fault.</summary>
    public const string FabricatedQuote = "Bypass pumping is paid only under Item 13 and is not part of any other pay item.";

    readonly Dictionary<(string Version, string PayItem), JsonObject> drafts;
    readonly Dictionary<string, ReviewLine> teachingLines;
    readonly string agentName;

    /// <param name="teachingLines">The lines the drafts were written for. Another line with the same number gets no draft.</param>
    public SimulationProvider(string json, string agentName, IEnumerable<ReviewLine> teachingLines)
    {
        this.agentName = agentName;
        this.teachingLines = teachingLines.ToDictionary(l => l.Number, StringComparer.Ordinal);
        var root = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("The simulation file is not an object.");
        drafts = (root["drafts"] as JsonArray ?? []).OfType<JsonObject>().ToDictionary(
            d => ((string?)d["version"] ?? "", (string?)d["draft"]?["payItem"] ?? ""),
            d => d["draft"] as JsonObject ?? throw new InvalidDataException("A simulated draft is not an object."));
    }

    public static SimulationProvider Bundled(string agentName) =>
        new(Resources.Text("simulation/drafts.json"), agentName, Handoffs.Bundled.Lines.Append(Handoffs.Bundled.Challenge));

    public string Mode => "simulation";

    public Task<AgentReply> DraftAsync(ReviewLine line, string version, SimulationFault fault, CancellationToken ct)
    {
        // A draft belongs to one teaching line: the same number with other work, such as an imported item 19, gets none.
        if (!teachingLines.TryGetValue(line.Number, out var taught) || taught.Description != line.Description || taught.Unit != line.Unit
            || !drafts.TryGetValue((version, line.Number), out var written))
            throw new MissingDraftException($"Simulation has no hand-written draft for pay item {line.Number} with this description and unit. It covers only the bundled lines; use the live engine for others.");
        var draft = (JsonObject)written.DeepClone();
        switch (fault)
        {
            case SimulationFault.FabricatedQuote:
                var sources = draft["sources"] as JsonArray ?? [];
                var fabricated = new JsonObject { ["document"] = "measurement-and-payment.md", ["quote"] = FabricatedQuote };
                if (sources.Count > 0) sources[0] = fabricated; else sources.Add(fabricated);
                break;
            case SimulationFault.WrongPayItem:
                draft["payItem"] = line.Number == "14" ? "15" : "14";
                break;
        }
        var text = draft.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        if (fault == SimulationFault.InvalidJson) text = text[..(text.Length / 2)];
        // Nothing is sent; the body is what the live engine would send for this line.
        var request = AgentWire.BuildRequest(agentName, version, line).ToJsonString();
        return Task.FromResult(new AgentReply(text, null, null, null, 0, [], 0) with { Request = new(request, Sent: false) });
    }
}

/// <summary>One recorded call: the line, the request sent to the pinned agent version, and the raw response.</summary>
public record RecordedExchange(DateTimeOffset RecordedAtUtc, string Agent, string Version, string PayItem, string Description, string Unit,
    long ElapsedMs, string Request, string Response);

/// <summary>
/// Replays responses that the published agent versions returned in an owner-approved live run, recorded by
/// scripts/Save-RfiRecordings.ps1. It sends nothing and costs nothing, and like simulation it serves only the lines the
/// recordings were made for. The application parses and checks each response exactly as it does a live one.
/// </summary>
sealed class RecordedProvider : IDraftProvider
{
    readonly Dictionary<(string Version, string PayItem), RecordedExchange> exchanges;
    readonly string agentName;

    public RecordedProvider(string jsonl, string agentName)
    {
        this.agentName = agentName;
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        exchanges = jsonl.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => JsonSerializer.Deserialize<RecordedExchange>(l, web) ?? throw new InvalidDataException("A recorded exchange is empty."))
            .ToDictionary(e => (e.Version, e.PayItem));
        if (exchanges.Count == 0) throw new InvalidDataException("The recording holds no exchanges.");
        RecordedAt = exchanges.Values.Max(e => e.RecordedAtUtc);
    }

    /// <summary>The bundled recording, or null when this build has none.</summary>
    public static RecordedProvider? Bundled(string agentName) =>
        Resources.Names("recordings/").Contains(BundledFile) ? new(Resources.Text(BundledFile), agentName) : null;

    public const string BundledFile = "recordings/foundry-run.jsonl";

    public string Mode => "recorded";
    public DateTimeOffset RecordedAt { get; }
    public IEnumerable<RecordedExchange> Exchanges => exchanges.Values;

    public Task<AgentReply> DraftAsync(ReviewLine line, string version, SimulationFault fault, CancellationToken ct)
    {
        if (fault != SimulationFault.None) throw new ArgumentException("Faults exist only in simulation.", nameof(fault));
        // A response belongs to the line it was recorded for: the same number with other work gets none.
        if (!exchanges.TryGetValue((version, line.Number), out var recorded) || recorded.Description != line.Description || recorded.Unit != line.Unit)
            throw new MissingDraftException($"No recorded response exists for pay item {line.Number} with this description and unit. Recordings cover only the bundled lines; use the live engine for others.");
        // Nothing is sent now. The body is the request this build would send, which the offline checks prove equal to the recorded one.
        var request = AgentWire.BuildRequest(agentName, version, line).ToJsonString();
        return Task.FromResult(AgentWire.ParseResponse(recorded.Response, recorded.ElapsedMs) with { Request = new(request, Sent: false) });
    }
}

/// <summary>
/// One explicit credential instead of a chain: Azure CLI on a developer machine, or the app's system-assigned
/// managed identity when it runs in Azure App Service.
/// </summary>
static class Credentials
{
    public static TokenCredential Create(string? mode) => mode switch
    {
        null or "" or "azure-cli" => new Azure.Identity.AzureCliCredential(),
        "managed-identity" => new Azure.Identity.ManagedIdentityCredential(Azure.Identity.ManagedIdentityId.SystemAssigned),
        _ => throw new InvalidOperationException("FOUNDRY_CREDENTIAL must be azure-cli or managed-identity."),
    };
}

/// <summary>List prices for the agent's model and the file search tool. Other models show tokens without a cost.</summary>
static class Pricing
{
    public const string Model = "gpt-6-luna";
    public const decimal UsdPerMillionInputTokens = 0.11m, UsdPerMillionOutputTokens = 0.55m, UsdPerThousandFileSearchCalls = 2.75m;
    public const string Source = "gpt-6-luna Data Zone Standard list prices (read 2026-10-14) and the file search tool call meter for Data Zone (read 2026-10-21), East US 2, Azure Retail Prices API. Vector store storage is billed separately per GB per day. Verify current Azure pricing before relying on it.";

    public static decimal? Estimate(string model, int? inputTokens, int? outputTokens, int fileSearchCalls) =>
        string.Equals(model, Model, StringComparison.OrdinalIgnoreCase) && inputTokens is { } i && outputTokens is { } o
            ? (i * UsdPerMillionInputTokens + o * UsdPerMillionOutputTokens) / 1_000_000m + fileSearchCalls * UsdPerThousandFileSearchCalls / 1_000m
            : null;
}
