#Requires -Version 7.0
<#
.SYNOPSIS
Sends the five bundled invoices to Lab 004's hosted agent once, in one new session, and saves the responses for the
recorded engine.

.DESCRIPTION
The script calls the agent's own Invocations endpoint, as the application does, with the request the application
builds for each invoice. It writes src/InvoiceDesk/Data/recordings/agent-run.jsonl: one exchange per invoice, with the
request sent and the agent's raw response. It stops, and writes nothing, if a call fails, if a response is not an
awaiting_decision envelope for the invoice sent, or if a response names an Azure host.

The offline checks prove that each recorded request equals the one the application builds and that every recorded
proposal passes the output contract. The script decides nothing: the proposals stay awaiting a decision in the
session, which ends after the agent's idle timeout.

Each call is billed: model tokens for one review, and the session's CPU and memory while it is active. The script
prints the measured tokens.
#>
[CmdletBinding()]
param(
    # Name or ID of the subscription you chose. Required on purpose: the CLI default is never assumed.
    [Parameter(Mandatory)] [string]$Subscription,
    [Parameter(Mandatory)] [string]$ProjectEndpoint,
    [string]$OutputDirectory = (Join-Path (Split-Path $PSScriptRoot -Parent) 'src/InvoiceDesk/Data/recordings')
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'HostedAgent.ps1')

$endpoint = Assert-ProjectEndpoint $ProjectEndpoint
$definition = Get-HostedAgentDefinition
$invocations = "$endpoint/agents/$($definition.name)/endpoint/protocols/invocations"
$session = "recording-$((Get-Date).ToUniversalTime().ToString('yyyyMMddHHmmss'))"
$token = Get-FoundryToken $Subscription

$exchanges = @()
foreach ($invoice in Get-BundledInvoices) {
    $request = Get-ReviewRequest $invoice
    Write-Host "Reviewing $($invoice.InvoiceNumber) in session $session..."
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $reply = Invoke-Foundry -Method Post -Uri "$invocations`?api-version=v1&agent_session_id=$session" -Token $token -RawBody $request
    $timer.Stop()
    Assert-Status $reply 200 "Reviewing $($invoice.InvoiceNumber)"
    $envelope = $reply.Json
    if (!$envelope -or $envelope.status -ne 'awaiting_decision' -or $envelope.proposal.invoiceNumber -ne $invoice.InvoiceNumber -or $envelope.sessionId -ne $session) {
        throw "The agent's response for $($invoice.InvoiceNumber) is not an awaiting_decision proposal for it in session ${session}: $($reply.Content)"
    }
    # The recordings name no Azure resource: the agent reports its records as "blob storage", not by host.
    if ($reply.Content -match '\.(blob\.core\.windows\.net|services\.ai\.azure\.com|azurewebsites\.net)') {
        throw "The response for $($invoice.InvoiceNumber) names an Azure host. Nothing was written."
    }
    $exceptions = @($envelope.proposal.exceptions | ForEach-Object { $_.type }) -join ', '
    Write-Host ("  {0}: {1}{2}; {3} input and {4} output tokens; {5} ms" -f $invoice.InvoiceNumber, $envelope.proposal.recommendation,
        $(if ($exceptions) { " ($exceptions)" }), $envelope.model.inputTokens, $envelope.model.outputTokens, $timer.ElapsedMilliseconds)
    $exchanges += [ordered]@{
        recordedAtUtc = (Get-Date).ToUniversalTime().ToString('o')
        agent = $envelope.agent.name
        version = "$($envelope.agent.version)"
        invoiceNumber = $invoice.InvoiceNumber
        elapsedMs = $timer.ElapsedMilliseconds
        request = $request
        response = $reply.Content
    }
}

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$file = Join-Path $OutputDirectory 'agent-run.jsonl'
[IO.File]::WriteAllText($file, (($exchanges | ForEach-Object { $_ | ConvertTo-Json -Compress -Depth 5 }) -join "`n") + "`n", [Text.UTF8Encoding]::new($false))
$inputTokens = ($exchanges | ForEach-Object { ($_.response | ConvertFrom-Json).model.inputTokens } | Measure-Object -Sum).Sum
$outputTokens = ($exchanges | ForEach-Object { ($_.response | ConvertFrom-Json).model.outputTokens } | Measure-Object -Sum).Sum
Write-Host ''
Write-Host "Saved $($exchanges.Count) exchanges with $($definition.name) version $($exchanges[0].version) to $file."
Write-Host "Model tokens: $inputTokens input and $outputTokens output. Rebuild the application to bundle the recording, and run scripts/Validate.ps1."
