using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using InvoiceDesk;
using InvoiceDesk.Components;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.FluentUI.AspNetCore.Components;

// The UI, fixtures and messages are US English; format numbers and money the same way on every machine.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-US");
var builder = WebApplication.CreateBuilder(args);
// Serve Fluent UI's packaged assets when running from build output outside Development, as Start-Demo.ps1 does.
builder.WebHost.UseStaticWebAssets();
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 32_768);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddConcurrencyLimiter("review", x => { x.PermitLimit = 5; x.QueueLimit = 100; });
});
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false)));
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddFluentUIComponents();

var settings = AgentSettings.From(builder.Configuration);
var live = settings.Configured
    ? new AgentClient(new HttpClient { Timeout = TimeSpan.FromSeconds(120) }, settings, Credentials.Create(settings.Credential))
    : null;
builder.Services.AddSingleton(sp => new DeskService(PurchasingRecords.Bundled, SimulationEngine.Bundled(), RecordedEngine.Bundled(), settings, live,
    sp.GetRequiredService<ILogger<DeskService>>()));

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

app.MapGet("/api/status", (DeskService desk) => new
{
    agentConfigured = desk.LiveConfigured,
    agentHelp = settings.Problem,
    agentLocal = settings.Local,
    recordedAvailable = desk.RecordedAvailable,
    recordedAt = desk.RecordedAt,
    simulation = "Hand-written proposals for the five invoices; not model output.",
    invoices = Intake.Bundled.Invoices.Count,
    priceTolerancePercent = MatchChecks.PriceTolerance * 100,
    runtime = ".NET 11 (app); the agent targets .NET 10",
    pricing = new { Pricing.UsdPerMillionInputTokens, Pricing.UsdPerMillionOutputTokens, source = Pricing.Source },
});

app.MapGet("/api/invoices", () => Intake.Bundled);

app.MapPost("/api/review", async (ReviewRequest request, DeskService desk, CancellationToken ct) =>
{
    var invoice = Intake.Bundled.Invoices.FirstOrDefault(i => i.InvoiceNumber == request.InvoiceNumber);
    if (invoice is null) return Results.NotFound(new { error = "Unknown invoice. Use one of /api/invoices." });
    if (!Sessions.Valid(request.SessionId)) return Results.BadRequest(new { error = "sessionId must be 1 to 64 letters, digits, '-' or '_'." });
    try
    {
        var outcome = await desk.ReviewAsync(invoice, request.Mode, request.SessionId!, request.Fault, ct);
        return Results.Ok(new
        {
            outcome.Mode,
            agent = outcome.Reply.AgentLabel,
            model = outcome.Reply.ModelLabel,
            sessionId = outcome.Reply.SessionId,
            outcome.Proposal,
            outcome.Rows,
            outcome.Exceptions,
            outcome.Checks,
            outcome.PayAllowed,
            outcome.Reply.Lookups,
            outcome.Reply.Records,
            requestSent = outcome.Reply.Sent,
            outcome.Reply.InputTokens,
            outcome.Reply.OutputTokens,
            outcome.Reply.ElapsedMs,
            estimatedModelCostUsd = outcome.Mode is "live" or "recorded" ? Pricing.Estimate(outcome.Reply.InputTokens, outcome.Reply.OutputTokens) : null,
        });
    }
    catch (ReviewFailure failure)
    {
        return Results.Json(new { error = failure.Message }, statusCode: failure.StatusCode);
    }
}).RequireRateLimiting("review");

app.MapPost("/api/decide", async (DecideRequest request, DeskService desk, CancellationToken ct) =>
{
    if (Intake.Bundled.Invoices.All(i => i.InvoiceNumber != request.InvoiceNumber)) return Results.NotFound(new { error = "Unknown invoice." });
    if (!Sessions.Valid(request.SessionId)) return Results.BadRequest(new { error = "sessionId must be 1 to 64 letters, digits, '-' or '_'." });
    if (string.IsNullOrWhiteSpace(request.Reviewer) || request.Reviewer.Length > 100) return Results.BadRequest(new { error = "reviewer must have 1 to 100 characters." });
    try
    {
        var agent = await desk.DecideAsync(request.Mode ?? "", request.SessionId!, request.InvoiceNumber!, request.Action ?? "", request.Reviewer.Trim(), ct);
        // Nothing is paid: a "pay" decision is recorded, here and in the agent's session in a live run.
        return Results.Ok(new { request.InvoiceNumber, decision = request.Action, recordedBy = agent is null ? "this page" : "the agent's session", agent, paid = false });
    }
    catch (ReviewFailure failure)
    {
        return Results.Json(new { error = failure.Message }, statusCode: failure.StatusCode);
    }
}).RequireRateLimiting("review");

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();

record ReviewRequest(string? InvoiceNumber, string? Mode, string? SessionId, SimulationFault Fault = SimulationFault.None);
record DecideRequest(string? InvoiceNumber, string? Mode, string? SessionId, string? Action, string? Reviewer);

static partial class Sessions
{
    public static bool Valid(string? id) => id is not null && Id().IsMatch(id);
    public static string New() => $"review-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";

    [System.Text.RegularExpressions.GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial System.Text.RegularExpressions.Regex Id();
}
