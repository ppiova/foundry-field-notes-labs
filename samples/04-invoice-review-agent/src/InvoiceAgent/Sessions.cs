using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace InvoiceAgent;

/// <summary>One invoice in a session: the proposal awaiting a person's decision, then the decision.</summary>
public sealed class ReviewRecord
{
    public string InvoiceNumber { get; set; } = "";
    public string Status { get; set; } = "awaiting_decision";
    public JsonObject? Proposal { get; set; }
    public List<Lookup> Lookups { get; set; } = [];
    public string Model { get; set; } = "";
    public string? Decision { get; set; }
    public string? Reviewer { get; set; }
    public DateTimeOffset ProposedAt { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public List<string> InvocationIds { get; set; } = [];
}

/// <summary>
/// Keeps each session's reviews as a JSON file under $HOME. Foundry persists $HOME when a session goes idle and restores
/// it when the session resumes, so a proposal can wait hours for a person. Locally $HOME is the user's home folder, so
/// files go in a subfolder.
/// </summary>
public sealed partial class SessionStore
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    readonly string folder;
    readonly ConcurrentDictionary<string, SemaphoreSlim> locks = new();

    public SessionStore(string? home)
    {
        folder = Path.Combine(string.IsNullOrEmpty(home) ? Directory.GetCurrentDirectory() : home, "invoice-review-sessions");
        Directory.CreateDirectory(folder);
    }

    public static SessionStore FromEnvironment() => new(Environment.GetEnvironmentVariable("HOME") ?? Environment.GetEnvironmentVariable("USERPROFILE"));

    /// <summary>Runs <paramref name="change"/> on the session's reviews under the session's lock and saves them.</summary>
    public async Task<T> UpdateAsync<T>(string sessionId, Func<Dictionary<string, ReviewRecord>, T> change, CancellationToken ct)
    {
        var gate = locks.GetOrAdd(sessionId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var reviews = Load(sessionId);
            var result = change(reviews);
            var path = PathFor(sessionId);
            await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(reviews, Json), ct);
            File.Move(path + ".tmp", path, overwrite: true);
            return result;
        }
        finally { gate.Release(); }
    }

    public Dictionary<string, ReviewRecord> Load(string sessionId) =>
        File.Exists(PathFor(sessionId))
            ? JsonSerializer.Deserialize<Dictionary<string, ReviewRecord>>(File.ReadAllText(PathFor(sessionId)), Json) ?? []
            : [];

    /// <summary>Finds the review an invocation belongs to, in any session saved here.</summary>
    public (string SessionId, ReviewRecord Review)? FindByInvocation(string invocationId)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            var sessionId = Path.GetFileNameWithoutExtension(file);
            if (Load(sessionId).Values.FirstOrDefault(r => r.InvocationIds.Contains(invocationId)) is { } review) return (sessionId, review);
        }
        return null;
    }

    // Session IDs come from the request, so only safe file names are accepted.
    string PathFor(string sessionId) => SafeId().IsMatch(sessionId)
        ? Path.Combine(folder, sessionId + ".json")
        : throw new ArgumentException("The session ID has characters that are not allowed.", nameof(sessionId));

    [GeneratedRegex("^[A-Za-z0-9_-]{1,128}$")]
    private static partial Regex SafeId();
}
