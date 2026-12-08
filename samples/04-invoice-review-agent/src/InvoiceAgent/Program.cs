using Azure.AI.AgentServer.Invocations;
using Azure.Core;
using Azure.Identity;
using InvoiceAgent;

// Settings. FOUNDRY_* variables are injected by Foundry in a hosted agent; INVOICE_AGENT_* are this agent's own.
var hosted = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FOUNDRY_AGENT_NAME"));
var modelSetting = Environment.GetEnvironmentVariable("INVOICE_AGENT_MODEL")?.Trim();
var recordsSetting = Environment.GetEnvironmentVariable("INVOICE_AGENT_RECORDS")?.Trim();
var projectEndpoint = Environment.GetEnvironmentVariable("FOUNDRY_PROJECT_ENDPOINT")?.Trim();

// In Foundry the credential is the agent's own Microsoft Entra identity; on a developer machine, Azure CLI.
TokenCredential credential = hosted ? new DefaultAzureCredential() : new AzureCliCredential();

IReviewModel model = modelSetting switch
{
    "scripted" => ScriptedModel.Bundled(),
    { Length: > 0 } deployment when Uri.TryCreate(projectEndpoint, UriKind.Absolute, out var endpoint) && (endpoint.Scheme == Uri.UriSchemeHttps || endpoint.IsLoopback) =>
        new FoundryModel(new HttpClient { Timeout = TimeSpan.FromSeconds(90) }, endpoint, deployment, credential),
    _ => throw new InvalidOperationException("Set INVOICE_AGENT_MODEL to a model deployment name (with FOUNDRY_PROJECT_ENDPOINT) or to 'scripted'. The endpoint must be an HTTPS URL."),
};
IRecordsSource records = recordsSetting switch
{
    null or "" or "bundled" => new BundledRecords(),
    var url when Uri.TryCreate(url, UriKind.Absolute, out var container) && container.Scheme == Uri.UriSchemeHttps => new BlobRecords(container, credential),
    _ => throw new InvalidOperationException("INVOICE_AGENT_RECORDS must be 'bundled' or the HTTPS URL of a blob container."),
};

// The server listens on PORT (8088 by default) and maps /readiness and the Invocations routes.
InvocationsServer.Run<ReviewHandler>(args, builder =>
{
    builder.Services.AddSingleton(new ReviewService(records, model));
    builder.Services.AddSingleton(SessionStore.FromEnvironment());
});
