using Azure.Identity;

namespace BidClarificationDesk;

/// <summary>One line's result: what the engine returned, the parsed draft, and the application's checks on it.</summary>
public record DraftOutcome(ReviewLine Line, string Mode, string AgentLabel, string Version, string? DefinitionHash, AgentReply Reply, Draft Draft,
    IReadOnlyList<CheckResult> Checks, SimulationFault Fault)
{
    public bool Approvable => DraftChecks.Approvable(Checks);
}

/// <summary>A failure with the HTTP status and the message shown to the user. Nothing is substituted in its place.</summary>
sealed class DraftFailure(int statusCode, string message) : Exception(message)
{
    public int StatusCode => statusCode;
}

/// <summary>
/// Selects the engine, parses the draft against the output contract and runs the application's checks. The API and the
/// Blazor page both use it. Simulation serves hand-written drafts, the recorded engine replays real agent responses, and
/// the live engine calls the pinned agent version.
/// </summary>
sealed class DraftService(AgentDefinition definition, BidDocuments documents, SimulationProvider simulation, RecordedProvider? recorded,
    AgentSettings settings, IDraftProvider? live, ILogger<DraftService> logger)
{
    const int LiveSeconds = 90;

    public AgentDefinition Definition => definition;
    public BidDocuments Documents => documents;
    public AgentSettings Settings => settings;
    public bool LiveConfigured => live is not null;
    public bool RecordedAvailable => recorded is not null;
    public DateTimeOffset? RecordedAt => recorded?.RecordedAt;

    public string LiveLabel => live is null ? "Live · not configured" : $"Live · {settings.AgentName}:{settings.Version}";

    public string RecordedLabel(string version) => $"Recorded Foundry run · {definition.Name}:{version} · {recorded?.RecordedAt:yyyy-MM-dd}";

    public async Task<DraftOutcome> DraftAsync(ReviewLine line, string? mode, string? version, SimulationFault fault, CancellationToken ct)
    {
        if (line.Validate() is { } invalid) throw new DraftFailure(StatusCodes.Status400BadRequest, invalid);
        if (!Enum.IsDefined(fault)) throw new DraftFailure(StatusCodes.Status400BadRequest, "Unknown simulation fault.");
        switch (mode)
        {
            case "simulation":
                var local = definition.Find(version) ?? throw new DraftFailure(StatusCodes.Status400BadRequest,
                    $"Unknown definition version. Use {string.Join(" or ", definition.Versions.Select(v => v.Version))}.");
                var simulated = await Guard(token => simulation.DraftAsync(line, local.Version, fault, token), ct);
                return Check(line, "simulation", $"Simulation · definition {local.Version}", local.Version, local.Hash, simulated, fault);
            case "live":
                if (live is null) throw new DraftFailure(StatusCodes.Status503ServiceUnavailable, $"The live engine is not configured. {settings.Problem}");
                if (fault != SimulationFault.None) throw new DraftFailure(StatusCodes.Status400BadRequest, "Faults exist only in simulation.");
                var reply = await Guard(token => live.DraftAsync(line, settings.Version!, fault, token), ct);
                // Publish-RfiAgent.ps1 publishes definition N as version N, but the app cannot prove at run time that the project's
                // version came from this repository, so a live draft shows no definition hash.
                return Check(line, "live", LiveLabel, settings.Version!, null, reply, fault);
            case "recorded":
                if (recorded is null) throw new DraftFailure(StatusCodes.Status503ServiceUnavailable, "This build has no recorded Foundry run. Record one with scripts/Save-RfiRecordings.ps1.");
                if (fault != SimulationFault.None) throw new DraftFailure(StatusCodes.Status400BadRequest, "Faults exist only in simulation.");
                var pinned = definition.Find(version) ?? throw new DraftFailure(StatusCodes.Status400BadRequest,
                    $"Unknown definition version. Use {string.Join(" or ", definition.Versions.Select(v => v.Version))}.");
                var replayed = await Guard(token => recorded.DraftAsync(line, pinned.Version, fault, token), ct);
                // The offline checks prove each recorded version equals the repository's definition, so its hash applies.
                return Check(line, "recorded", RecordedLabel(pinned.Version), pinned.Version, pinned.Hash, replayed, fault);
            default:
                throw new DraftFailure(StatusCodes.Status400BadRequest, "Invalid mode. Use simulation, recorded or live.");
        }
    }

    /// <summary>Parses the draft and runs every check. A draft outside the contract is an error, never a substitute.</summary>
    DraftOutcome Check(ReviewLine line, string mode, string label, string version, string? hash, AgentReply reply, SimulationFault fault)
    {
        Draft draft;
        try { draft = DraftContract.Parse(reply.OutputText); }
        catch (InvalidDataException ex)
        {
            logger.LogWarning("The draft failed its contract: {Reason}", ex.Message);
            throw new DraftFailure(StatusCodes.Status502BadGateway, $"The draft did not match its output contract: {ex.Message} No draft is shown.");
        }
        return new(line, mode, label, version, hash, reply, draft, DraftChecks.Run(line, draft, documents), fault);
    }

    async Task<AgentReply> Guard(Func<CancellationToken, Task<AgentReply>> call, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(LiveSeconds));
            return await call(timeout.Token);
        }
        catch (AgentApiException ex)
        {
            logger.LogWarning("The agent returned {Status}", (int)ex.Status);
            var status = (int)ex.Status == StatusCodes.Status429TooManyRequests ? StatusCodes.Status429TooManyRequests : StatusCodes.Status502BadGateway;
            throw new DraftFailure(status, $"{ex.Message} No draft is shown.");
        }
        catch (InvalidDataException ex)
        {
            logger.LogWarning("The agent's response failed validation: {Reason}", ex.Message);
            throw new DraftFailure(StatusCodes.Status502BadGateway, $"{ex.Message} No draft is shown.");
        }
        catch (MissingDraftException ex)
        {
            throw new DraftFailure(StatusCodes.Status404NotFound, ex.Message);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new DraftFailure(StatusCodes.Status504GatewayTimeout, $"The agent took longer than {LiveSeconds} seconds. Please try again.");
        }
        catch (Exception ex) when (ex is HttpRequestException or AuthenticationFailedException or CredentialUnavailableException)
        {
            logger.LogWarning("Could not reach Foundry: {ExceptionType}", ex.GetType().Name);
            throw new DraftFailure(StatusCodes.Status502BadGateway, "Could not reach Foundry or get a token. Run az login and check FOUNDRY_PROJECT_ENDPOINT. No draft is shown.");
        }
    }
}

/// <summary>Display helpers. Money is US dollars.</summary>
static class Format
{
    static readonly System.Globalization.CultureInfo Us = System.Globalization.CultureInfo.GetCultureInfo("en-US");

    public static string Usd(decimal amount) => amount.ToString("C0", Us);
    public static string Seconds(long milliseconds) => $"{(milliseconds / 1000.0).ToString("0.0", Us)} s";

    public static string Fault(SimulationFault fault) => fault switch
    {
        SimulationFault.FabricatedQuote => "fabricated quote",
        SimulationFault.WrongPayItem => "wrong pay item",
        SimulationFault.InvalidJson => "invalid JSON",
        _ => "none",
    };
}
