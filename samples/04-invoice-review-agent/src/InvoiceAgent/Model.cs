using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Azure.Core;

namespace InvoiceAgent;

/// <summary>What the model returned for one invoice: the proposal text before the agent parses it, and its usage.</summary>
public record ModelReply(string OutputText, int? InputTokens, int? OutputTokens, long ElapsedMs);

public interface IReviewModel
{
    /// <summary>Shown to the reviewer: which model, or that the proposal was scripted.</summary>
    string Label { get; }
    Task<ModelReply> ProposeAsync(string invoiceNumber, string input, CancellationToken ct);
}

public sealed class ModelException(string message) : Exception(message);

/// <summary>
/// Returns hand-written proposals instead of calling a model, so the agent's code, lookups, sessions and HTTP contract
/// can run without Azure, as they do in CI. Never a substitute for a model in a hosted agent.
/// </summary>
public sealed class ScriptedModel : IReviewModel
{
    readonly Dictionary<string, string> proposals;

    public ScriptedModel(string json)
    {
        var root = JsonNode.Parse(json)?["proposals"] as JsonArray ?? throw new InvalidDataException("The scripted proposals file has no proposals.");
        proposals = root.OfType<JsonObject>().ToDictionary(p => (string?)p["invoiceNumber"] ?? "", p => p.ToJsonString());
    }

    public static ScriptedModel Bundled() => new(Resources.Text("scripted/proposals.json"));

    public string Label => "scripted proposals, no model";

    public Task<ModelReply> ProposeAsync(string invoiceNumber, string input, CancellationToken ct) =>
        proposals.TryGetValue(invoiceNumber, out var text)
            ? Task.FromResult(new ModelReply(text, null, null, 0))
            : throw new ModelException($"No scripted proposal exists for {invoiceNumber}.");
}

/// <summary>
/// Calls a model deployment through the Foundry project's Responses API with a strict JSON schema. In a hosted agent the
/// credential is the agent's own identity, which may use models through its project endpoint by default.
/// </summary>
public sealed class FoundryModel(HttpClient http, Uri projectEndpoint, string deployment, TokenCredential credential) : IReviewModel
{
    public const string Scope = "https://ai.azure.com/.default";
    static readonly JsonObject Schema = JsonNode.Parse(Resources.Text("agent/proposal.schema.json"))!.AsObject();
    static readonly string Instructions = Resources.Text("agent/instructions.md").Replace("\r\n", "\n").Trim();

    public string Label => deployment;
    // The bearer token goes to this address, so it must be HTTPS; plain HTTP is allowed only to a loopback address for a local stub.
    public Uri RequestUri { get; } = projectEndpoint.Scheme == Uri.UriSchemeHttps || (projectEndpoint.Scheme == Uri.UriSchemeHttp && projectEndpoint.IsLoopback)
        ? new(projectEndpoint.ToString().TrimEnd('/') + "/openai/v1/responses")
        : throw new ArgumentException("FOUNDRY_PROJECT_ENDPOINT must be an HTTPS URL.", nameof(projectEndpoint));

    public static JsonObject BuildRequest(string deployment, string input) => new()
    {
        ["model"] = deployment,
        ["instructions"] = Instructions,
        ["input"] = input,
        ["text"] = new JsonObject
        {
            ["format"] = new JsonObject { ["type"] = "json_schema", ["name"] = "invoice_proposal", ["schema"] = Schema.DeepClone(), ["strict"] = true },
        },
        // The agent's session keeps the proposal; the service need not store the response.
        ["store"] = false,
    };

    public async Task<ModelReply> ProposeAsync(string invoiceNumber, string input, CancellationToken ct)
    {
        var body = BuildRequest(deployment, input).ToJsonString();
        var token = await credential.GetTokenAsync(new TokenRequestContext([Scope]), ct);
        var watch = Stopwatch.StartNew();
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, RequestUri) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
            using var response = await http.SendAsync(request, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            // One retry for a service-side timeout, a rate limit or a transient server error.
            if (attempt == 1 && (int)response.StatusCode is 408 or 429 or >= 500)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
                continue;
            }
            if (!response.IsSuccessStatusCode) throw new ModelException($"The model deployment returned HTTP {(int)response.StatusCode}.");
            return Parse(text, watch.ElapsedMilliseconds);
        }
    }

    /// <summary>Accepts only a completed response with output text and no refusal.</summary>
    public static ModelReply Parse(string json, long elapsedMs)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject body || (string?)body["status"] != "completed") throw new ModelException("The model did not complete its response.");
            var content = (body["output"] as JsonArray ?? []).OfType<JsonObject>().Where(o => (string?)o["type"] == "message")
                .SelectMany(o => (o["content"] as JsonArray ?? []).OfType<JsonObject>()).ToList();
            if (content.Any(c => (string?)c["type"] == "refusal")) throw new ModelException("The model refused to answer.");
            var text = string.Concat(content.Where(c => (string?)c["type"] == "output_text").Select(c => (string?)c["text"]));
            if (text.Length == 0) throw new ModelException("The model returned no output text.");
            var usage = body["usage"] as JsonObject;
            return new ModelReply(text, (int?)usage?["input_tokens"], (int?)usage?["output_tokens"], elapsedMs);
        }
        // A truncated body, or a field of another type than documented, is a model error with a clear message, never a 500.
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or OverflowException)
        {
            throw new ModelException("The model's response could not be read.");
        }
    }
}
