#Requires -Version 7.0
<#
.SYNOPSIS
Runs Lab 004's agent on this machine: the same code Foundry hosts, with the Invocations server on localhost.

.DESCRIPTION
With -Model scripted (the default) the agent returns the hand-written proposals and calls nothing: no model, no Azure,
no charge. With a model deployment name and -ProjectEndpoint it calls that deployment through the project with your
Azure CLI sign-in, which is billed per token. The agent reads its bundled records either way.

The agent targets .NET 10, the hosted runtime. The repository pins a .NET 11 SDK, so the script lets the agent roll
forward to that runtime when .NET 10 is not installed.

Then start the application against it in another terminal, from the repository root:
  ./Start-Demo.ps1 -Lab 4 -LocalAgent 8088
Stop the agent with Ctrl+C.
#>
[CmdletBinding()]
param(
    [ValidateRange(1, 65535)] [int]$Port = 8088,
    # 'scripted', or a model deployment in the project, such as gpt-6-luna.
    [string]$Model = 'scripted',
    # Required with a model deployment: https://<resource>.services.ai.azure.com/api/projects/<project>.
    [string]$ProjectEndpoint
)
$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$project = Join-Path $repoRoot 'samples/04-invoice-review-agent/src/InvoiceAgent'
if ($Model -ne 'scripted' -and !$ProjectEndpoint) { throw 'Pass -ProjectEndpoint with a model deployment, or use -Model scripted.' }

Push-Location $repoRoot
try {
    $sdk = & (Join-Path $repoRoot 'scripts/Test-Prerequisites.ps1')
    & $sdk build $project -v q --nologo
    if ($LASTEXITCODE -ne 0) { throw 'The agent did not build. Check the pinned SDK and the README.' }
}
finally { Pop-Location }

$sessions = Join-Path ([IO.Path]::GetTempPath()) 'invoice-agent-local'
$settings = @{
    PORT = "$Port"; INVOICE_AGENT_MODEL = $Model; INVOICE_AGENT_RECORDS = 'bundled'; HOME = $sessions
    FOUNDRY_PROJECT_ENDPOINT = $ProjectEndpoint; DOTNET_ROLL_FORWARD = 'Major'; DOTNET_ROLL_FORWARD_TO_PRERELEASE = '1'
}
$saved = @{}
foreach ($name in $settings.Keys) { $saved[$name] = [Environment]::GetEnvironmentVariable($name); [Environment]::SetEnvironmentVariable($name, $settings[$name]) }
Write-Host $(if ($Model -eq 'scripted') { 'LOCAL AGENT: scripted proposals, not AI inference. Nothing is sent and nothing is charged.' }
    else { "LOCAL AGENT: calls model deployment $Model through $ProjectEndpoint with your Azure CLI sign-in. Each review is billed." })
Write-Host "Sessions are kept in $sessions. Start the application in another terminal, from the repository root:"
Write-Host "  ./Start-Demo.ps1 -Lab 4 -LocalAgent $Port"
try { & $sdk (Join-Path $project 'bin/Debug/net10.0/InvoiceAgent.dll') }
finally { foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) } }
