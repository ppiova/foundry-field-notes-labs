using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BidClarificationDesk;

/// <summary>One reviewed version of the agent's definition as the repository holds it.</summary>
public record DefinitionVersion(string Version, string Instructions, string Hash)
{
    /// <summary>The first 12 hexadecimal digits, enough to tell versions apart on screen.</summary>
    public string ShortHash => Hash[..12];
}

/// <summary>
/// The prompt agent's definition as code: name, model deployment, tools, output schema and one instructions file per
/// version, all embedded from the <c>Agent</c> folder. The hash covers everything that defines a version except the
/// vector store, whose ID differs in every project, so a recording can show which definition produced it.
/// </summary>
sealed class AgentDefinition
{
    AgentDefinition(string name, string model, IReadOnlyList<string> tools, JsonObject schema, IReadOnlyList<DefinitionVersion> versions)
    {
        Name = name;
        Model = model;
        Tools = tools;
        OutputSchema = schema;
        Versions = versions;
    }

    public string Name { get; }
    public string Model { get; }
    public IReadOnlyList<string> Tools { get; }
    public JsonObject OutputSchema { get; }
    public IReadOnlyList<DefinitionVersion> Versions { get; }

    public DefinitionVersion? Find(string? version) => Versions.FirstOrDefault(v => v.Version == version);

    public static AgentDefinition Bundled { get; } = Load(Resources.Text);

    public static AgentDefinition Load(Func<string, string> read)
    {
        var manifest = JsonNode.Parse(read("agent/agent.json")) as JsonObject ?? throw new InvalidDataException("agent.json is not an object.");
        var name = (string?)manifest["name"] ?? throw new InvalidDataException("agent.json has no name.");
        var model = (string?)manifest["model"] ?? throw new InvalidDataException("agent.json has no model.");
        var tools = (manifest["tools"] as JsonArray ?? []).Select(t => (string?)t ?? "").ToList();
        var schemaFile = (string?)manifest["outputSchema"] ?? throw new InvalidDataException("agent.json names no output schema.");
        var schema = JsonNode.Parse(read($"agent/{schemaFile}")) as JsonObject ?? throw new InvalidDataException("The output schema is not an object.");
        var versions = (manifest["versions"] as JsonArray ?? []).OfType<JsonObject>().Select(v =>
        {
            var version = (string?)v["version"] ?? throw new InvalidDataException("A version has no number.");
            var instructions = read($"agent/{(string?)v["instructions"]}").Replace("\r\n", "\n").Trim();
            return new DefinitionVersion(version, instructions, Hash(name, model, tools, schema, instructions));
        }).ToList();
        if (versions.Count == 0) throw new InvalidDataException("agent.json lists no versions.");
        return new(name, model, tools, schema, versions);
    }

    /// <summary>SHA-256 of a canonical JSON document holding the name, model, tools, schema and instructions.</summary>
    public static string Hash(string name, string model, IReadOnlyList<string> tools, JsonObject schema, string instructions)
    {
        var canonical = new JsonObject
        {
            ["name"] = name,
            ["model"] = model,
            ["tools"] = new JsonArray(tools.Select(t => (JsonNode?)t).ToArray()),
            ["outputSchema"] = schema.DeepClone(),
            ["instructions"] = instructions,
        }.ToJsonString();
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}

/// <summary>
/// The synthetic bid documents the agent searches, and the check that a quoted passage really appears in one of them.
/// Matching ignores differences in whitespace and in typographic quotes and dashes, nothing else: a paraphrase fails.
/// </summary>
public sealed partial class BidDocuments(IReadOnlyDictionary<string, string> texts)
{
    readonly Dictionary<string, string> normalized = texts.ToDictionary(t => t.Key, t => Normalize(t.Value), StringComparer.Ordinal);

    public IReadOnlyDictionary<string, string> Texts => texts;
    public IEnumerable<string> Names => texts.Keys.Order(StringComparer.Ordinal);

    public static BidDocuments Bundled { get; } = new(Resources.Names("documents/").ToDictionary(n => n["documents/".Length..], Resources.Text, StringComparer.Ordinal));

    public bool Knows(string document) => texts.ContainsKey(document);

    public bool Contains(string document, string quote) =>
        normalized.TryGetValue(document, out var text) && Normalize(quote) is { Length: > 0 } q && text.Contains(q, StringComparison.Ordinal);

    public static string Normalize(string text) => Whitespace().Replace(text
        .Replace('‘', '\'').Replace('’', '\'').Replace('“', '"').Replace('”', '"')
        .Replace('–', '-').Replace('—', '-'), " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
