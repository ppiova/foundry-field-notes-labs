using System.Text.Json;
using System.Text.Json.Nodes;

namespace InvoiceAgent;

/// <summary>
/// Checks a model's proposal against the strict schema the agent sent with the request: the same embedded file, so the
/// two cannot drift. Strict structured output is a request, not a guarantee the agent may rely on; the application's own
/// checks and the reviewer's screen read these fields, so a proposal that does not follow the schema is an error.
/// </summary>
public static class ProposalValidator
{
    static readonly JsonObject Schema = JsonNode.Parse(Resources.Text("agent/proposal.schema.json"))!.AsObject();

    /// <summary>Returns what is wrong with the proposal, or null when it follows the schema.</summary>
    public static string? Validate(JsonNode? proposal) => Check(proposal, Schema, "proposal");

    // A number read from text and one built in code are different kinds of node; reading both as a JsonElement treats them alike.
    static JsonElement? Number(JsonNode? value, JsonValueKind kind) =>
        kind == JsonValueKind.Number && value is not null ? JsonDocument.Parse(value.ToJsonString()).RootElement : null;

    static string? Check(JsonNode? value, JsonNode? schema, string path)
    {
        if (schema is not JsonObject rules) return null;
        var type = (string?)rules["type"];
        var kind = value?.GetValueKind() ?? JsonValueKind.Null;
        switch (type)
        {
            case "object":
                if (value is not JsonObject obj) return $"{path} must be an object.";
                var properties = rules["properties"] as JsonObject ?? [];
                foreach (var required in (rules["required"] as JsonArray ?? []).Select(r => (string?)r))
                    if (required is not null && !obj.ContainsKey(required)) return $"{path}.{required} is missing.";
                foreach (var (name, child) in obj)
                {
                    if (!properties.TryGetPropertyValue(name, out var childSchema)) return (bool?)rules["additionalProperties"] == false ? $"{path}.{name} is not in the schema." : null;
                    if (Check(child, childSchema, $"{path}.{name}") is { } problem) return problem;
                }
                return null;
            case "array":
                if (value is not JsonArray array) return $"{path} must be an array.";
                for (var i = 0; i < array.Count; i++)
                    if (Check(array[i], rules["items"], $"{path}[{i}]") is { } problem) return problem;
                return null;
            case "string":
                if (kind != JsonValueKind.String) return $"{path} must be a string.";
                return rules["enum"] is JsonArray allowed && !allowed.Any(a => (string?)a == (string?)value) ? $"{path} is not one of the allowed values." : null;
            case "integer":
                return Number(value, kind) is { } w && w.TryGetInt64(out _) ? null : $"{path} must be an integer.";
            case "number":
                return Number(value, kind) is { } n && n.TryGetDouble(out var d) && double.IsFinite(d) ? null : $"{path} must be a number.";
            default:
                return null;
        }
    }
}
