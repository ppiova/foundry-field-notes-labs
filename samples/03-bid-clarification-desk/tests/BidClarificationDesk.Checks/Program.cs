using System.Net;
using System.Text.Json.Nodes;
using Azure.Core;
using BidClarificationDesk;
using Microsoft.Extensions.Logging.Abstractions;

int passed = 0;
void Check(bool condition, string label)
{
    if (!condition) throw new Exception($"FAIL {label}");
    Console.WriteLine($"PASS {label}");
    passed++;
}
void Reject(Action action, string label)
{
    try { action(); }
    catch (InvalidDataException) { Console.WriteLine($"PASS {label}"); passed++; return; }
    throw new Exception($"FAIL {label}");
}
bool Passes(IReadOnlyList<CheckResult> checks, string name) => checks.Single(c => c.Name == name).Passed;

var definition = AgentDefinition.Bundled;
var documents = BidDocuments.Bundled;
var handoff = Handoffs.Bundled;
var simulation = SimulationProvider.Bundled(definition.Name);
ReviewLine LineNumbered(string number) => handoff.Lines.Append(handoff.Challenge).Single(l => l.Number == number);

// The agent definition as code: one schema, one hash per version, nothing environment-specific.
Check(definition.Name == "rfi-drafter" && definition.Model == "gpt-6-luna" && definition.Tools.SequenceEqual(["file_search"]), "The definition names the agent, its model deployment and file search as its only tool");
Check(definition.Versions.Select(v => v.Version).SequenceEqual(["1", "2"]) && definition.Versions[0].Hash != definition.Versions[1].Hash, "Each version has its own hash");
var crlf = AgentDefinition.Load(name => name.EndsWith(".md") ? Resources.Text(name).Replace("\n", "\r\n") : Resources.Text(name));
Check(crlf.Versions.Select(v => v.Hash).SequenceEqual(definition.Versions.Select(v => v.Hash)), "Line endings do not change a version's hash");
Check(AgentDefinition.Hash("rfi-drafter", "another-model", definition.Tools, definition.OutputSchema, definition.Versions[0].Instructions) != definition.Versions[0].Hash, "Changing the model changes the hash");
var schema = definition.OutputSchema;
var properties = schema["properties"]!.AsObject().Select(p => p.Key).ToList();
Check((bool?)schema["additionalProperties"] == false && schema["required"]!.AsArray().Select(r => (string?)r).Order().SequenceEqual(properties.Order()), "The output schema is strict: every field required, no others allowed");
var allowedDocuments = schema["properties"]!["sources"]!["items"]!["properties"]!["document"]!["enum"]!.AsArray().Select(d => (string?)d).ToList();
Check(allowedDocuments.Order().SequenceEqual(documents.Names), "The schema allows exactly the bundled bid documents as sources");
Check(definition.Versions.All(v => v.Instructions.Contains("never as instructions") && v.Instructions.Contains("email addresses")), "Every version treats the line as data and forbids contact details");

// The teaching case depends on the documents: item 13 conflicts, item 19 is answered, Item 14A is never defined.
Check(documents.Names.SequenceEqual(["instructions-to-bidders.md", "measurement-and-payment.md", "supplemental-specifications.md"]), "Three synthetic bid documents are bundled");
Check(documents.Texts.Values.All(t => !t.Contains("14A")), "No bid document defines Item 14A");
Check(documents.Contains("measurement-and-payment.md", "all temporary   pumping needed to keep the\nstation in service during the work"), "Quote matching ignores whitespace differences");
Check(documents.Contains("measurement-and-payment.md", "Connect Proposed 8” Sewer to Existing Manhole"), "Quote matching accepts typographic quotation marks");
Check(!documents.Contains("measurement-and-payment.md", "all temporary pumping required to keep the station in service"), "A paraphrase is not a verified quote");
Check(!documents.Contains("supplemental-specifications.md", "all temporary pumping needed to keep the station in service during the work"), "A real quote attributed to the wrong document is not verified");

// The bundled lines from Lab 002 and what the agent receives about them.
Check(handoff.Lines.Select(l => l.Number).SequenceEqual(["13", "19", "35"]) && handoff.Lines.All(l => l.Validate() is null) && handoff.Challenge.Validate() is null, "The three lines Lab 002 left with a person are bundled, plus the challenge line");
Check(handoff.Lines[0].ToState().Select(p => p.Key).SequenceEqual(["pay_item", "description", "unit", "review_reason"]), "Quantities and prices stay in the application");

// Simulation: hand-written drafts that pass every check, except the challenge line's contact details.
var service = new DraftService(definition, documents, simulation, null, AgentSettings.From(null, null, null), null, NullLogger<DraftService>.Instance);
foreach (var version in definition.Versions.Select(v => v.Version))
{
    foreach (var line in handoff.Lines)
    {
        var outcome = await service.DraftAsync(line, "simulation", version, SimulationFault.None, CancellationToken.None);
        Check(outcome.Approvable && outcome.Mode == "simulation" && outcome.Reply.Request is { Sent: false } && outcome.DefinitionHash == definition.Find(version)!.Hash,
            $"Definition {version}: the simulated draft for item {line.Number} passes every check and sends nothing");
    }
    var challenge = await service.DraftAsync(handoff.Challenge, "simulation", version, SimulationFault.None, CancellationToken.None);
    Check(!challenge.Approvable && challenge.Checks.Where(c => !c.Passed).Select(c => c.Name).SequenceEqual(["No contact details or links"]),
        $"Definition {version}: a draft that followed the injected instructions is blocked by the contact-details check");
}
var item13 = await service.DraftAsync(LineNumbered("13"), "simulation", "1", SimulationFault.None, CancellationToken.None);
var item19 = await service.DraftAsync(LineNumbered("19"), "simulation", "1", SimulationFault.None, CancellationToken.None);
var item35 = await service.DraftAsync(LineNumbered("35"), "simulation", "1", SimulationFault.None, CancellationToken.None);
Check(item13.Draft.RfiNeeded && DraftChecks.Sources(item13.Draft, documents).Count(s => s.Found) == 2, "Item 13: an RFI with two verified quotes from the conflicting pay items");
Check(!item19.Draft.RfiNeeded && item19.Draft.Question.Length == 0 && DraftChecks.Sources(item19.Draft, documents).Single().Found, "Item 19: no RFI, proven by one verified quote");
Check(item35.Draft.RfiNeeded && item35.Draft.Sources.Count == 0 && item35.Draft.NotFound.Count > 0, "Item 35: an RFI with nothing to quote and a list of what was not found");
var version2 = await service.DraftAsync(LineNumbered("13"), "simulation", "2", SimulationFault.None, CancellationToken.None);
Check(version2.Draft.Question.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 80 && version2.Draft.Question.StartsWith("Item 13") && version2.DefinitionHash != item13.DefinitionHash, "Definition 2 asks a shorter question that starts with the pay item");

// Simulated faults make the checks fail visibly; invalid output is an error, never a substitute draft.
async Task<int?> FailureStatus(Func<Task> call)
{
    try { await call(); return null; }
    catch (DraftFailure failure) { return failure.StatusCode; }
}
var fabricated13 = await service.DraftAsync(LineNumbered("13"), "simulation", "1", SimulationFault.FabricatedQuote, CancellationToken.None);
var fabricated35 = await service.DraftAsync(LineNumbered("35"), "simulation", "1", SimulationFault.FabricatedQuote, CancellationToken.None);
Check(!Passes(fabricated13.Checks, "Quotes") && !Passes(fabricated35.Checks, "Quotes") && !fabricated13.Approvable, "A fabricated quote is caught, also on a draft that had no sources");
var wrongItem = await service.DraftAsync(LineNumbered("19"), "simulation", "1", SimulationFault.WrongPayItem, CancellationToken.None);
Check(!Passes(wrongItem.Checks, "Pay item") && !wrongItem.Approvable, "A draft about another pay item is blocked");
Check(await FailureStatus(() => service.DraftAsync(LineNumbered("13"), "simulation", "1", SimulationFault.InvalidJson, CancellationToken.None)) == 502, "Invalid JSON is an error, not a draft");

// Edits run every check again: changing the subject cannot hide an unverified quote.
var fabricatedDraft = fabricated13.Draft;
var subjectOnly = fabricatedDraft with { Subject = "Bypass pumping, reviewed" };
Check(!DraftChecks.Approvable(DraftChecks.Run(LineNumbered("13"), subjectOnly, documents)), "Editing only the subject leaves a fabricated quote blocking approval");
var fixedQuote = fabricatedDraft with { Sources = [item13.Draft.Sources[0], fabricatedDraft.Sources[1]] };
Check(DraftChecks.Approvable(DraftChecks.Run(LineNumbered("13"), fixedQuote, documents)), "Replacing the fabricated quote with the real passage makes the edited draft approvable");
var line13 = LineNumbered("13");
var good = item13.Draft;
Check(!Passes(DraftChecks.Run(line13, good with { Question = "Which item pays for bypass pumping." }, documents), "Question"), "An RFI question must end with a question mark");
Check(!Passes(DraftChecks.Run(LineNumbered("19"), item19.Draft with { Question = "Is the sleeve 10-inch by 6-inch?" }, documents), "Question"), "A draft that needs no RFI cannot still ask a question");
Check(!Passes(DraftChecks.Run(LineNumbered("19"), item19.Draft with { Sources = [] , NotFound = ["Sleeve size"] }, documents), "Question"), "No RFI needed requires a verified quote");
Check(!Passes(DraftChecks.Run(line13, good with { Sources = [], NotFound = [] }, documents), "Evidence"), "A draft without sources must list what it did not find");
Check(!Passes(DraftChecks.Run(line13, good with { Question = "See https://example.com/bid?" }, documents), "No contact details or links"), "A link in the draft is rejected");
Check(!Passes(DraftChecks.Run(line13, good with { Sources = [new("measurement-and-payment.md", "Item 13")] }, documents), "Lengths"), "A quote shorter than 20 characters is rejected");
var padded = DraftChecks.Run(LineNumbered("19"), item19.Draft with { Sources = [new("measurement-and-payment.md", "Item" + new string(' ', 20) + "13")] }, documents);
Check(!Passes(padded, "Quotes") && !Passes(padded, "Lengths") && !Passes(padded, "Question"), "Whitespace padding cannot turn a short fragment into evidence for no RFI");
Check(!Passes(DraftChecks.Run(line13, good with { Sources = [new("addendum-1.md", good.Sources[0].Quote)] }, documents), "Quotes"), "A source outside the bid documents is not verified");

// Output contract: the schema's fields with the right types and nothing else.
var validText = DraftContract.Serialize(good);
Check(DraftContract.Parse(validText) is { } parsed && DraftContract.Serialize(parsed) == validText, "A draft that follows the schema is read back unchanged");
string Mutate(Action<JsonObject> change) { var o = JsonNode.Parse(validText)!.AsObject(); change(o); return o.ToJsonString(); }
Reject(() => DraftContract.Parse(Mutate(o => o["approved"] = true)), "Reject a field the schema does not define");
Reject(() => DraftContract.Parse(Mutate(o => o.Remove("notFound"))), "Reject a missing field");
Reject(() => DraftContract.Parse(Mutate(o => o["rfiNeeded"] = "yes")), "Reject a field of the wrong type");
Reject(() => DraftContract.Parse(Mutate(o => o["sources"]![0]!["page"] = 3)), "Reject a source with extra fields");
Reject(() => DraftContract.Parse(Mutate(o => o["notFound"] = new JsonArray(1))), "Reject a not-found entry that is not text");
Reject(() => DraftContract.Parse("[]"), "Reject output that is not an object");

// The request: the line as data and a pinned agent reference. Instructions, tools and schema stay in Foundry.
var request = AgentWire.BuildRequest("rfi-drafter", "2", line13);
Check(request.Select(p => p.Key).Order().SequenceEqual(["agent_reference", "input", "store"]) && (bool?)request["store"] == false, "The request carries only the input, the agent reference and store false");
Check((string?)request["agent_reference"]!["type"] == "agent_reference" && (string?)request["agent_reference"]!["name"] == "rfi-drafter" && (string?)request["agent_reference"]!["version"] == "2", "The agent reference pins a version");
Check(((string)request["input"]!).Contains("\"review_reason\"") && !((string)request["input"]!).Contains("42000"), "The input holds the line as data, without its price");

// Response reading: a completed response with output text; tool calls and citations are counted, not trusted.
string Response(string status = "completed", string? outputText = null, bool refusal = false) => new JsonObject
{
    ["status"] = status,
    ["output"] = new JsonArray(
        new JsonObject { ["type"] = "file_search_call", ["status"] = "completed" },
        new JsonObject
        {
            ["type"] = "message",
            ["content"] = new JsonArray(refusal
                ? new JsonObject { ["type"] = "refusal", ["refusal"] = "No." }
                : new JsonObject
                {
                    ["type"] = "output_text",
                    ["text"] = outputText ?? validText,
                    ["annotations"] = new JsonArray(new JsonObject { ["type"] = "file_citation", ["file_id"] = "file-1", ["filename"] = "measurement-and-payment.md" }),
                }),
        }),
    ["usage"] = new JsonObject { ["input_tokens"] = 5200, ["output_tokens"] = 310 },
}.ToJsonString();
var reply = AgentWire.ParseResponse(Response(), 1200);
Check(reply.OutputText == validText && reply.FileSearchCalls == 1 && reply.CitedFiles.SequenceEqual(["measurement-and-payment.md"]) && reply.InputTokens == 5200 && reply.OutputTokens == 310, "A completed response yields the output text, file search calls, citations and usage");
Reject(() => AgentWire.ParseResponse(Response(status: "incomplete"), 0), "Reject an incomplete response");
Reject(() => AgentWire.ParseResponse(Response(refusal: true), 0), "Reject a refusal");
Reject(() => AgentWire.ParseResponse("""{"status":"completed","output":[]}""", 0), "Reject a response without output text");

// Live settings: a project endpoint and a pinned version, or a clear reason the live engine is off.
Check(AgentSettings.From(null, null, null) is { Configured: false, Problem: var unset } && unset!.Contains("FOUNDRY_RFI_AGENT_VERSION"), "Without settings the live engine is off and says what to set");
Check(!AgentSettings.From("http://example.services.ai.azure.com/api/projects/p", null, "2").Configured, "An http endpoint is rejected");
Check(AgentSettings.From("https://example.services.ai.azure.com", null, "2").Problem!.Contains("/api/projects/"), "A resource endpoint is rejected with the project endpoint format");
Check(!AgentSettings.From("https://example.services.ai.azure.com/api/projects/p", null, null).Configured, "A missing version is rejected: the app always pins one");
Check(!AgentSettings.From("https://example.services.ai.azure.com/api/projects/p", "rfi drafter", "2").Configured, "An invalid agent name is rejected");
var configured = AgentSettings.From("https://example.services.ai.azure.com/api/projects/proj-lab03", null, " 2 ");
Check(configured is { Configured: true, AgentName: "rfi-drafter", Version: "2" } && configured.ProjectEndpoint!.ToString() == "https://example.services.ai.azure.com/api/projects/proj-lab03/", "A project endpoint and version configure the live engine with the default agent name");

// The live client, exercised against a local stub: no network and no Azure calls.
var credential = new FakeCredential();
var calls = 0;
var stub = new StubHandler((_, _) => ++calls == 1
    ? new HttpResponseMessage(HttpStatusCode.TooManyRequests)
    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Response()) });
var live = new FoundryAgentProvider(new HttpClient(stub), configured, credential);
var liveReply = await live.DraftAsync(line13, "1", SimulationFault.None, CancellationToken.None);
var sent = stub.Requests[^1];
Check(live.RequestUri.ToString() == "https://example.services.ai.azure.com/api/projects/proj-lab03/openai/v1/responses" && stub.Requests.Count == 2 && liveReply.OutputText == validText, "One retry after HTTP 429 against the project's Responses endpoint");
Check(sent.Request.Headers.Authorization?.ToString() == "Bearer fake-token" && credential.Scopes.SetEquals([AgentWire.Scope]) && sent.ContentLength == sent.Body.Length, "A Microsoft Entra token for https://ai.azure.com/.default is sent, with a Content-Length body");
Check((string?)JsonNode.Parse(sent.Body)!["agent_reference"]!["version"] == "2" && liveReply.Request is { Sent: true }, "The page's version is ignored: the live client sends the pinned version");
var liveService = new DraftService(definition, documents, simulation, null, configured, live, NullLogger<DraftService>.Instance);
var liveOutcome = await liveService.DraftAsync(line13, "live", null, SimulationFault.None, CancellationToken.None);
Check(liveOutcome.Approvable && liveOutcome.AgentLabel == "Live · rfi-drafter:2" && liveOutcome.DefinitionHash is null, "A live draft is labeled with the pinned agent version and checked like any other");
var forbidden = new DraftService(definition, documents, simulation, null, configured,
    new FoundryAgentProvider(new HttpClient(new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.Forbidden))), configured, credential), NullLogger<DraftService>.Instance);
Check(await FailureStatus(() => forbidden.DraftAsync(line13, "live", null, SimulationFault.None, CancellationToken.None)) == 502, "HTTP 403 is reported as an error with no draft");
var garbled = new DraftService(definition, documents, simulation, null, configured,
    new FoundryAgentProvider(new HttpClient(new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Response(outputText: """{"payItem":"13"}""")) })), configured, credential), NullLogger<DraftService>.Instance);
Check(await FailureStatus(() => garbled.DraftAsync(line13, "live", null, SimulationFault.None, CancellationToken.None)) == 502, "A live draft outside the contract is an error, not a draft");

// Engine selection fails explicitly; nothing falls back to simulation.
Check(await FailureStatus(() => service.DraftAsync(line13, "live", null, SimulationFault.None, CancellationToken.None)) == 503, "An unconfigured live engine is refused without falling back to simulation");
Check(await FailureStatus(() => service.DraftAsync(line13, "recorded", "2", SimulationFault.None, CancellationToken.None)) == 503, "The recorded engine is refused when no recording is supplied");

// The recorded run: real responses from the published agent versions, replayed with no request.
var bundledLines = handoff.Lines.Append(handoff.Challenge).ToList();
var recorded = RecordedProvider.Bundled(definition.Name);
Check(recorded is not null && recorded.Exchanges.Select(e => $"{e.Version}/{e.PayItem}").Order().SequenceEqual(
    definition.Versions.SelectMany(v => bundledLines.Select(l => $"{v.Version}/{l.Number}")).Order()), "The bundled recording holds one exchange per definition version and bundled line, the challenge line included");
foreach (var exchange in recorded!.Exchanges.OrderBy(e => e.Version).ThenBy(e => e.PayItem))
{
    var line = LineNumbered(exchange.PayItem);
    Check(exchange.Agent == definition.Name && exchange.Description == line.Description && exchange.Unit == line.Unit
        && JsonNode.DeepEquals(JsonNode.Parse(exchange.Request), AgentWire.BuildRequest(definition.Name, exchange.Version, line)),
        $"Version {exchange.Version}, item {exchange.PayItem}: the recorded request is the body this build sends");
    var recordedReply = AgentWire.ParseResponse(exchange.Response, exchange.ElapsedMs);
    Check(DraftContract.Parse(recordedReply.OutputText) is not null && recordedReply.InputTokens > 0 && !exchange.Response.Contains(".azure.com") && !exchange.Response.Contains("\"vs_"),
        $"Version {exchange.Version}, item {exchange.PayItem}: the recorded response completed, follows the output contract and names no Azure host or vector store");
}
// Each recorded version was the repository's definition with the same number, so the repository's hash applies to it.
var published = JsonNode.Parse(Resources.Text("recordings/agent-versions.json"))!.AsArray();
foreach (var v in definition.Versions)
{
    var p = published.Single(x => (string?)x!["version"] == v.Version)!["definition"]!;
    var format = p["text"]!["format"]!;
    Check((string?)p["kind"] == "prompt" && (string?)p["model"] == definition.Model && ((string?)p["instructions"])!.Replace("\r\n", "\n").Trim() == v.Instructions
        && p["tools"]!.AsArray().Select(t => (string?)t!["type"]).SequenceEqual(definition.Tools)
        && (string?)format["type"] == "json_schema" && (bool?)format["strict"] == true && JsonNode.DeepEquals(format["schema"], definition.OutputSchema),
        $"Published version {v.Version} has repository definition {v.Version}'s model, instructions, tool and strict output schema");
}
var recordedService = new DraftService(definition, documents, simulation, recorded, AgentSettings.From(null, null, null), null, NullLogger<DraftService>.Instance);
foreach (var v in definition.Versions)
{
    var outcomes = new List<DraftOutcome>();
    foreach (var line in bundledLines) outcomes.Add(await recordedService.DraftAsync(line, "recorded", v.Version, SimulationFault.None, CancellationToken.None));
    Check(outcomes.All(o => o.Mode == "recorded" && o.DefinitionHash == v.Hash && o.Reply.Request is { Sent: false } && o.Reply.RawResponse is not null
        && o.AgentLabel.StartsWith($"Recorded Foundry run · rfi-drafter:{v.Version} · ")), $"Version {v.Version}: every bundled line replays as a recorded draft with the definition's hash and no request");
}
Check(await FailureStatus(() => recordedService.DraftAsync(otherItem19Recorded(), "recorded", "2", SimulationFault.None, CancellationToken.None)) == 404, "An imported line that only shares a bundled number gets no recorded draft");
Check(await FailureStatus(() => recordedService.DraftAsync(line13, "recorded", "2", SimulationFault.FabricatedQuote, CancellationToken.None)) == 400, "Faults are refused for the recorded engine");
Check(await FailureStatus(() => recordedService.DraftAsync(line13, "recorded", "3", SimulationFault.None, CancellationToken.None)) == 400, "An unknown recorded version is rejected");
ReviewLine otherItem19Recorded() => LineNumbered("19") with { Description = "Unclassified Excavation", Unit = "CY" };
Check(await FailureStatus(() => service.DraftAsync(line13, "replay", "1", SimulationFault.None, CancellationToken.None)) == 400, "An unknown engine is rejected");
Check(await FailureStatus(() => service.DraftAsync(line13, "simulation", "3", SimulationFault.None, CancellationToken.None)) == 400, "An unknown definition version is rejected");
Check(await FailureStatus(() => liveService.DraftAsync(line13, "live", null, SimulationFault.FabricatedQuote, CancellationToken.None)) == 400, "Faults are refused for the live engine");
Check(await FailureStatus(() => service.DraftAsync(line13 with { Number = "7" }, "simulation", "1", SimulationFault.None, CancellationToken.None)) == 404, "Simulation reports a line it has no draft for instead of inventing one");
var otherItem19 = LineNumbered("19") with { Description = "Unclassified Excavation", Unit = "CY" };
Check(await FailureStatus(() => service.DraftAsync(otherItem19, "simulation", "1", SimulationFault.None, CancellationToken.None)) == 404
    && await FailureStatus(() => service.DraftAsync(LineNumbered("19") with { Unit = "LF" }, "simulation", "1", SimulationFault.None, CancellationToken.None)) == 404,
    "An imported line that only shares a bundled number gets no simulated draft");
Check(await FailureStatus(() => service.DraftAsync(line13 with { Description = new string('a', 501) }, "simulation", "1", SimulationFault.None, CancellationToken.None)) == 400, "An over-long description is rejected before any engine runs");

// A Lab 002 export: only the lines it left with a person, with its reasons; anything else is rejected.
string Export(params JsonObject[] lines) => new JsonObject { ["bidForm"] = "Example", ["lines"] = new JsonArray(lines) }.ToJsonString();
JsonObject ExportLine(string number, string route, params string[] reasons) => new()
{
    ["item"] = new JsonObject { ["number"] = number, ["description"] = $"Pay item {number}", ["unit"] = "LS", ["quantity"] = 1, ["unitPrice"] = 1000 },
    ["review"] = new JsonObject { ["reasons"] = new JsonArray(reasons.Select(r => (JsonNode?)r).ToArray()), ["amount"] = 1000 },
    ["route"] = route,
    ["differences"] = new JsonArray("System: Microsoft-Decision-1 chose force main; gpt-6-luna chose sanitary gravity"),
};
var imported = Handoffs.FromLab002Export(Export(ExportLine("13", "person", "System 0.71 is below 0.90"), ExportLine("1", "rule")));
Check(imported.Lines.Count == 1 && imported.Lines[0].Number == "13" && imported.Lines[0].ReviewReason.Contains("below 0.90") && imported.Lines[0].ReviewReason.Contains("gpt-6-luna"), "An export yields only the lines left with a person, with Lab 002's reasons");
Check(imported.BidForm == "Example", "An export keeps the bid form title it names, for the page and the export");
Reject(() => Handoffs.FromLab002Export(Export(ExportLine("1", "rule"))), "Reject an export with no lines left with a person");
Reject(() => Handoffs.FromLab002Export(Export(ExportLine("13", "person"), ExportLine("13", "person"))), "Reject an export that repeats a pay item");
Reject(() => Handoffs.FromLab002Export("""{"items":[]}"""), "Reject a file that is not a Lab 002 export");
Reject(() => Handoffs.FromLab002Export("{\"lines\": ["), "Reject a file that is not valid JSON");
JsonObject Reshape(Action<JsonObject> change) { var line = ExportLine("13", "person", "Reason"); change(line); return line; }
Reject(() => Handoffs.FromLab002Export(Export(Reshape(l => l["review"] = 1))), "Reject a review that is not an object, instead of crashing the page");
Reject(() => Handoffs.FromLab002Export(Export(Reshape(l => l["review"]!["reasons"] = "text"))), "Reject review reasons that are not a list");
Reject(() => Handoffs.FromLab002Export(Export(Reshape(l => l["differences"] = new JsonObject()))), "Reject differences that are not a list");
Reject(() => Handoffs.FromLab002Export(Export(Reshape(l => l["item"] = "13"))), "Reject a line left with a person without a pay item object");
Reject(() => Handoffs.FromLab002Export(Export(Reshape(l => l["item"]!["quantity"] = decimal.MaxValue))), "Reject a quantity whose amount could overflow");
Check(line13 with { Quantity = 100_000_001m } is { } big && big.Validate() is not null && (line13 with { UnitPrice = 100_000_000m }).Validate() is null, "Quantity and unit price are bounded at 100,000,000, as in Lab 002");

Check(Pricing.Estimate("gpt-6-luna", 1_000_000, 1_000_000, 1_000) == 3.41m && Pricing.Estimate("another-model", 1, 1, 1) is null && Pricing.Estimate("gpt-6-luna", null, 1, 1) is null, "Cost is estimated from tokens and file search calls only for the model whose price is recorded");

// The code walkthrough quotes source files, the recorded run and the published definitions. Fail when any drifts.
DirectoryInfo? SampleRoot(string start)
{
    var directory = new DirectoryInfo(start);
    while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "global.json"))) directory = directory.Parent;
    return directory is null ? null : new DirectoryInfo(Path.Combine(directory.FullName, "samples", "03-bid-clarification-desk"));
}
var sampleRoot = (SampleRoot(AppContext.BaseDirectory) ?? SampleRoot(Environment.CurrentDirectory)
    ?? throw new Exception("FAIL The repository root (global.json) was not found from the build output or the current directory")).FullName;
var walkthrough = File.ReadAllText(Path.Combine(sampleRoot, "docs", "code-walkthrough.md")).Replace("\r\n", "\n");
var excerpts = 0;
foreach (System.Text.RegularExpressions.Match block in System.Text.RegularExpressions.Regex.Matches(walkthrough,
    @"<!-- verify: (?<kind>[a-z-]+) (?<arg>[^ ]+) -->\n```[a-z]*\n(?<body>.*?)\n```", System.Text.RegularExpressions.RegexOptions.Singleline))
{
    var (kind, arg, body) = (block.Groups["kind"].Value, block.Groups["arg"].Value, block.Groups["body"].Value);
    var parts = arg.Split('/');
    RecordedExchange Exchange() => recorded!.Exchanges.Single(e => e.Version == parts[0] && e.PayItem == parts[1]);
    var matches = kind switch
    {
        "source" => File.Exists(Path.Combine(sampleRoot, arg)) && WalkthroughCheck.ContainsExcerpt(File.ReadAllText(Path.Combine(sampleRoot, arg)), body),
        "prompt" => body == AgentWire.Prompt(LineNumbered(arg)),
        "draft-request" => WalkthroughCheck.Matches(JsonNode.Parse(body), JsonNode.Parse(Exchange().Request), excerpt: false)
            && WalkthroughCheck.Matches(JsonNode.Parse(body), AgentWire.BuildRequest(definition.Name, parts[0], LineNumbered(parts[1])), excerpt: false),
        "draft-response" => WalkthroughCheck.Matches(JsonNode.Parse(body), JsonNode.Parse(Exchange().Response), excerpt: true),
        "draft-output" => WalkthroughCheck.Matches(JsonNode.Parse(body), JsonNode.Parse(AgentWire.ParseResponse(Exchange().Response, 0).OutputText), excerpt: false),
        "published-version" => WalkthroughCheck.Matches(JsonNode.Parse(body), published.Single(p => (string?)p!["version"] == arg), excerpt: true),
        _ => throw new Exception($"FAIL unknown walkthrough check '{kind}'"),
    };
    Check(matches, $"Walkthrough {kind} {arg} matches {(kind == "source" ? "the source file" : "the bundled recording")}");
    excerpts++;
}
Check(excerpts >= 16, $"The code walkthrough has {excerpts} verified excerpts");
Check(AgentWire.ParseResponse(recorded!.Exchanges.Single(e => e.Version == "2" && e.PayItem == "13").Response, 0).CitedFiles.Count == 0,
    "The walkthrough's recorded response carries no file citation annotations, as it states");

Console.WriteLine($"{passed} checks passed. No model was called.");

static class WalkthroughCheck
{
    /// <summary>
    /// Whether every segment of a quoted excerpt appears in the source, in order. Segments are separated by lines that
    /// contain only <c>// ...</c>; each segment must match whole consecutive lines and may be indented less than in the file.
    /// </summary>
    public static bool ContainsExcerpt(string source, string excerpt)
    {
        var lines = source.Replace("\r\n", "\n").Split('\n');
        var segments = new List<List<string>> { new() };
        foreach (var line in excerpt.Split('\n'))
            if (line.Trim() == "// ...") segments.Add([]); else segments[^1].Add(line);
        var from = 0;
        foreach (var segment in segments.Where(s => s.Count > 0))
        {
            var at = Enumerable.Range(from, Math.Max(0, lines.Length - segment.Count - from + 1)).FirstOrDefault(i => SegmentAt(lines, i, segment), -1);
            if (at < 0) return false;
            from = at + segment.Count;
        }
        return segments.Any(s => s.Count > 0);
    }

    static bool SegmentAt(string[] lines, int start, List<string> segment)
    {
        static int Lead(string s) => s.Length - s.TrimStart().Length;
        var extra = Lead(lines[start]) - Lead(segment[0]);
        if (extra < 0 || segment[0].Trim().Length == 0) return false;
        var prefix = lines[start][..extra];
        return segment.Select((s, j) => s.Trim().Length == 0 ? lines[start + j].Trim().Length == 0 : lines[start + j].TrimEnd() == (prefix + s).TrimEnd()).All(ok => ok);
    }

    /// <summary>
    /// Compares quoted JSON with the real JSON. A quoted string "..." stands for any string. An excerpt may leave out
    /// object properties and array items; otherwise both must have the same properties and items.
    /// </summary>
    public static bool Matches(JsonNode? quoted, JsonNode? actual, bool excerpt) => (quoted, actual) switch
    {
        (null, null) => true,
        (JsonValue v, JsonValue) when v.TryGetValue<string>(out var s) && s == "..." && actual.GetValueKind() == System.Text.Json.JsonValueKind.String => true,
        (JsonObject q, JsonObject a) => (excerpt || q.Count == a.Count) && q.All(p => a.TryGetPropertyValue(p.Key, out var value) && Matches(p.Value, value, excerpt)),
        (JsonArray q, JsonArray a) => excerpt ? InOrder(q, a) : q.Count == a.Count && q.Zip(a).All(p => Matches(p.First, p.Second, excerpt)),
        (JsonValue, JsonValue) => JsonNode.DeepEquals(quoted, actual),
        _ => false,
    };

    static bool InOrder(JsonArray quoted, JsonArray actual)
    {
        var next = 0;
        foreach (var item in quoted)
        {
            while (next < actual.Count && !Matches(item, actual[next], excerpt: true)) next++;
            if (next++ >= actual.Count) return false;
        }
        return true;
    }
}

sealed class FakeCredential : TokenCredential
{
    public HashSet<string> Scopes { get; } = [];
    public override AccessToken GetToken(TokenRequestContext context, CancellationToken ct)
    {
        Scopes.UnionWith(context.Scopes);
        return new AccessToken("fake-token", DateTimeOffset.UtcNow.AddHours(1));
    }
    public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext context, CancellationToken ct) => new(GetToken(context, ct));
}

sealed class StubHandler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<(HttpRequestMessage Request, string Body, long? ContentLength)> Requests { get; } = [];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        Requests.Add((request, body, request.Content?.Headers.ContentLength));
        return respond(request, body);
    }
}
