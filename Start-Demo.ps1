#Requires -Version 7.0
param(
    [ValidateRange(0, 65535)][int]$Port = 0, [ValidateSet(1, 2, 3, 4)][int]$Lab = 1, [switch]$Offline,
    # Lab 004 only: the port of an agent started on this machine with samples/04-invoice-review-agent/scripts/Start-LocalAgent.ps1.
    [ValidateRange(0, 65535)][int]$LocalAgent = 0
)
$ErrorActionPreference = 'Stop'
if ($LocalAgent -and $Lab -ne 4) { throw '-LocalAgent applies to Lab 004 only.' }
if ($LocalAgent -and $Offline) { throw '-LocalAgent and -Offline exclude each other: -Offline turns the live engine off.' }
# Windows App Control, which Smart App Control uses, logs event 3077 in CodeIntegrity/Operational for each file it
# blocks under an enforced policy. Nothing is read on systems without Windows event logs.
function Find-ApplicationControlBlock([datetime]$Since, [string]$Name) {
    if (!(Get-Command Get-WinEvent -ErrorAction SilentlyContinue)) { return }
    Get-WinEvent -FilterHashtable @{ LogName = 'Microsoft-Windows-CodeIntegrity/Operational'; Id = 3077; StartTime = $Since } -ErrorAction SilentlyContinue |
        Where-Object { $_.Message -like "*$Name*" } | Select-Object -First 1
}
$labs = @{
    1 = @{ Project = 'samples/01-support-signal/src/SupportSignal'; Port = 5187 }
    2 = @{ Project = 'samples/02-bid-review-queue/src/BidReviewQueue'; Port = 5190 }
    3 = @{ Project = 'samples/03-bid-clarification-desk/src/BidClarificationDesk'; Port = 5193 }
    4 = @{ Project = 'samples/04-invoice-review-agent/src/InvoiceDesk'; Port = 5196 }
}
if ($Port -eq 0) { $Port = $labs[$Lab].Port }
Push-Location $PSScriptRoot
try {
    $sdk = & (Join-Path $PSScriptRoot 'scripts/Test-Prerequisites.ps1')
    $settings = @()
    if ($Offline) {
        $settings = switch ($Lab) {
            1 { @('--FOUNDRY_PROJECT_ENDPOINT=', '--FOUNDRY_MODEL=', '--FOUNDRY_CREDENTIAL=azure-cli', '--SUPPORT_SIGNAL_LIVE_ONLY=false') }
            2 {
                @('--FOUNDRY_RESOURCE_ENDPOINT=', '--FOUNDRY_DECISION_DEPLOYMENT=', '--FOUNDRY_ESCALATION_DEPLOYMENT=',
                    '--FOUNDRY_ESCALATION_MODEL=', '--BID_REVIEW_REPLAY_FILE=', '--BID_REVIEW_ESCALATION_REPLAY_FILE=')
            }
            3 { @('--FOUNDRY_PROJECT_ENDPOINT=', '--FOUNDRY_RFI_AGENT=', '--FOUNDRY_RFI_AGENT_VERSION=') }
            4 { @('--INVOICE_AGENT_ENDPOINT=', '--INVOICE_AGENT_CREDENTIAL=') }
        }
        Write-Host $(switch ($Lab) {
            1 { 'OFFLINE: deterministic simulation, not AI inference.' }
            2 { 'OFFLINE: bundled recorded responses, not new AI inference.' }
            3 { 'OFFLINE: bundled recorded agent responses and hand-written simulated drafts, not new AI inference.' }
            4 { 'OFFLINE: bundled recorded hosted agent responses and hand-written simulated proposals, not new AI inference.' }
        })
        Write-Host 'Live model configuration is disabled for this process. Package restore may still need internet access.'
    }
    elseif ($LocalAgent) {
        # The agent on this machine is called without a token; the application allows that only for localhost.
        $settings = @("--INVOICE_AGENT_ENDPOINT=http://localhost:$LocalAgent/invocations", '--INVOICE_AGENT_CREDENTIAL=none')
        Write-Host "LOCAL AGENT: the live engine calls the agent on http://localhost:$LocalAgent. Whether that agent calls a model depends on how it was started."
    }
    $started = Get-Date
    & $sdk run --project $labs[$Lab].Project -- --urls "http://localhost:$Port" @settings
    if ($LASTEXITCODE -ne 0) {
        if (Find-ApplicationControlBlock -Since $started -Name (Split-Path $labs[$Lab].Project -Leaf)) {
            throw "Windows Application Control blocked this lab's newly built files (event 3077), as Smart App Control does in enforcement mode. This machine's policy, not the lab, stopped it. Use the hosted lab or another machine; see Troubleshooting in the lab's README. Changing the Windows setting is your decision."
        }
        throw 'Demo failed to start. Check the pinned SDK and README.'
    }
} finally { Pop-Location }
