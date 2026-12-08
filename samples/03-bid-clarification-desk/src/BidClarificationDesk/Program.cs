using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using BidClarificationDesk;
using BidClarificationDesk.Components;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.FluentUI.AspNetCore.Components;

// The UI, fixtures and messages are US English; format numbers and money the same way on every machine.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-US");
var builder = WebApplication.CreateBuilder(args);
// Serve Fluent UI's packaged assets when running from build output outside Development, as Start-Demo.ps1 does.
builder.WebHost.UseStaticWebAssets();
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 16_384);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddConcurrencyLimiter("draft", x => { x.PermitLimit = 4; x.QueueLimit = 100; });
});
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false)));
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddFluentUIComponents();

var definition = AgentDefinition.Bundled;
var settings = AgentSettings.From(builder.Configuration);
var live = settings.Configured
    ? new FoundryAgentProvider(new HttpClient { Timeout = TimeSpan.FromSeconds(90) }, settings, Credentials.Create(builder.Configuration["FOUNDRY_CREDENTIAL"]))
    : null;
builder.Services.AddSingleton(sp => new DraftService(definition, BidDocuments.Bundled, SimulationProvider.Bundled(definition.Name),
    RecordedProvider.Bundled(definition.Name), settings, live, sp.GetRequiredService<ILogger<DraftService>>()));

var app = builder.Build();
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    // Fluent UI components set inline style attributes, so styles allow 'unsafe-inline'. Scripts stay same-origin only.
    ctx.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
    await next();
});
app.UseRateLimiter();
app.UseAntiforgery();
app.MapStaticAssets();

app.MapGet("/api/status", (DraftService drafts) => new
{
    foundryConfigured = drafts.LiveConfigured,
    foundryHelp = settings.Problem,
    agent = new { name = settings.AgentName, pinnedVersion = settings.Version },
    definition = new
    {
        definition.Name,
        definition.Model,
        definition.Tools,
        versions = definition.Versions.Select(v => new { v.Version, v.Hash }),
    },
    documents = drafts.Documents.Names,
    simulation = "Hand-written drafts for the bundled lines; not model output.",
    recordedAvailable = drafts.RecordedAvailable,
    recordedAt = drafts.RecordedAt,
    runtime = ".NET 11",
    pricing = new { model = Pricing.Model, Pricing.UsdPerMillionInputTokens, Pricing.UsdPerMillionOutputTokens, Pricing.UsdPerThousandFileSearchCalls, source = Pricing.Source },
});

app.MapGet("/api/lines", () => Handoffs.Bundled);

app.MapPost("/api/draft", async (DraftRequest request, DraftService drafts, CancellationToken ct) =>
{
    if (request.Line is null) return Results.BadRequest(new { error = "Provide a line to draft." });
    try
    {
        var outcome = await drafts.DraftAsync(request.Line, request.Mode, request.Version, request.Fault, ct);
        return Results.Ok(new
        {
            outcome.Mode,
            agent = outcome.AgentLabel,
            outcome.Version,
            outcome.DefinitionHash,
            fault = outcome.Fault,
            outcome.Draft,
            outcome.Checks,
            outcome.Approvable,
            sources = DraftChecks.Sources(outcome.Draft, drafts.Documents).Select(s => new { s.Source.Document, s.Source.Quote, s.KnownDocument, s.Found }),
            requestSent = outcome.Reply.Request?.Sent ?? false,
            outcome.Reply.InputTokens,
            outcome.Reply.OutputTokens,
            outcome.Reply.FileSearchCalls,
            outcome.Reply.CitedFiles,
            outcome.Reply.ElapsedMs,
            // For a recorded draft, the cost of the call when it was recorded.
            estimatedCostUsd = outcome.Mode is "live" or "recorded" ? Pricing.Estimate(definition.Model, outcome.Reply.InputTokens, outcome.Reply.OutputTokens, outcome.Reply.FileSearchCalls) : null,
        });
    }
    catch (DraftFailure failure)
    {
        return Results.Json(new { error = failure.Message }, statusCode: failure.StatusCode);
    }
}).RequireRateLimiting("draft");

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();

record DraftRequest(ReviewLine? Line, string? Mode, string? Version, SimulationFault Fault = SimulationFault.None);
