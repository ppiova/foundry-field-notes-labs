#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$preflight = Join-Path $PSScriptRoot 'Test-Prerequisites.ps1'
$startupState = @{
    Available = $true; AzureAvailable = $true; SdkExit = 0; RunExit = 0; AzureCalls = 0
    # Windows event log reads Start-Demo.ps1 makes after a failed start; null means no event log on this system.
    BlockEvents = $null; EventQueries = [Collections.Generic.List[object]]::new()
    Runs = [Collections.Generic.List[object]]::new()
    Requested = (Get-Content (Join-Path $root 'global.json') -Raw | ConvertFrom-Json).sdk.version
}

function Get-Command {
    param([string]$Name, $ErrorAction)
    if ($Name -eq 'dotnet' -and $startupState.Available) { [pscustomobject]@{ Source = 'Invoke-TestDotnet' } }
    elseif ($Name -eq 'az' -and $startupState.AzureAvailable) { [pscustomobject]@{ Source = 'az' } }
    elseif ($Name -eq 'Get-WinEvent' -and $null -ne $startupState.BlockEvents) { [pscustomobject]@{ Source = 'Get-WinEvent' } }
}
function Get-WinEvent {
    param([hashtable]$FilterHashtable, $ErrorAction)
    $startupState.EventQueries.Add($FilterHashtable)
    $startupState.BlockEvents
}
function Test-Path {
    param([string]$LiteralPath)
    if ($LiteralPath -like '*.dotnet/dotnet*' -or $LiteralPath -like '*.dotnet\dotnet*') { return $false }
    Microsoft.PowerShell.Management\Test-Path -LiteralPath $LiteralPath
}
function Invoke-TestDotnet {
    if ($args[0] -eq '--version') {
        if ((Get-Location).Path -ne $root) { throw 'SDK selection did not run at the repository root.' }
        $global:LASTEXITCODE = $startupState.SdkExit
        if ($startupState.SdkExit -eq 0) { $startupState.Requested } else { 'No compatible SDK found.' }
    } else {
        $startupState.Runs.Add(@($args))
        $global:LASTEXITCODE = $startupState.RunExit
    }
}
function az { $startupState.AzureCalls++; throw 'Startup checks must never reach Azure.' }
function Assert([bool]$Condition, [string]$Message) { if (!$Condition) { throw "Startup check failed: $Message" } }
function Expect-Failure([scriptblock]$Action, [string]$Pattern) {
    $message = $null
    try { & $Action | Out-Null } catch { $message = $_.Exception.Message }
    Assert ($message -like $Pattern) "Expected '$Pattern', got '$message'."
}

Push-Location $PSScriptRoot
try {
    Assert (((Get-Content (Join-Path $root 'global.json') -Raw | ConvertFrom-Json).sdk.rollForward) -eq 'disable') 'SDK roll-forward must stay disabled: a different SDK can change implicit packages and break locked restore.'
    Assert ((& $preflight) -eq 'Invoke-TestDotnet') 'The selected SDK was not returned.'
    Assert ((Get-Location).Path -eq $PSScriptRoot) 'The caller directory was not restored.'
    $startupState.Available = $false
    Expect-Failure { & $preflight } '*SDK is missing*'
    $startupState.Available = $true
    $startupState.SdkExit = 1
    Expect-Failure { & $preflight } '*No usable SDK*'
    foreach ($labs in @('01'), @('02'), @('03'), @('04'), @('01', '02', '03', '04')) {
        Expect-Failure { & (Join-Path $root 'infra/Deploy-Labs.ps1') -Subscription 'selected-subscription' -Labs $labs } '*No usable SDK*'
    }
    Assert ($startupState.AzureCalls -eq 0) 'A deployment reached Azure before checking the SDK.'
    Assert ($null -eq (& $preflight -Azure -SkipSdk)) 'Preview prerequisites should not require an SDK.'
    $startupState.AzureAvailable = $false
    Expect-Failure { & $preflight -Azure -SkipSdk } '*Azure CLI is missing*'
    $startupState.SdkExit = 0
    foreach ($lab in 1, 2, 3, 4) { & (Join-Path $root 'Start-Demo.ps1') -Lab $lab -Offline }
    Assert ($startupState.Runs.Count -eq 4) 'Offline startup did not launch all four apps.'
    Assert ($startupState.Runs[0] -contains '--FOUNDRY_PROJECT_ENDPOINT=' -and $startupState.Runs[0] -contains '--SUPPORT_SIGNAL_LIVE_ONLY=false') 'Offline Lab 001 retained live settings.'
    foreach ($setting in 'FOUNDRY_RESOURCE_ENDPOINT', 'FOUNDRY_DECISION_DEPLOYMENT', 'FOUNDRY_ESCALATION_DEPLOYMENT', 'BID_REVIEW_REPLAY_FILE', 'BID_REVIEW_ESCALATION_REPLAY_FILE') {
        Assert ($startupState.Runs[1] -contains "--$setting=") "Offline Lab 002 retained $setting."
    }
    foreach ($setting in 'FOUNDRY_PROJECT_ENDPOINT', 'FOUNDRY_RFI_AGENT', 'FOUNDRY_RFI_AGENT_VERSION') {
        Assert ($startupState.Runs[2] -contains "--$setting=") "Offline Lab 003 retained $setting."
    }
    Assert ($startupState.Runs[2] -contains 'samples/03-bid-clarification-desk/src/BidClarificationDesk' -and $startupState.Runs[2] -contains 'http://localhost:5193') 'Lab 003 did not start its project on port 5193.'
    foreach ($setting in 'INVOICE_AGENT_ENDPOINT', 'INVOICE_AGENT_CREDENTIAL') {
        Assert ($startupState.Runs[3] -contains "--$setting=") "Offline Lab 004 retained $setting."
    }
    Assert ($startupState.Runs[3] -contains 'samples/04-invoice-review-agent/src/InvoiceDesk' -and $startupState.Runs[3] -contains 'http://localhost:5196') 'Lab 004 did not start its project on port 5196.'
    & (Join-Path $root 'Start-Demo.ps1') -Lab 2
    Assert (!(@($startupState.Runs[4] | Where-Object { $_ -like '--FOUNDRY*' }).Count)) 'Normal startup changed live configuration.'
    # Lab 004 can call an agent on this machine, without a token; no other lab, and not with -Offline.
    & (Join-Path $root 'Start-Demo.ps1') -Lab 4 -LocalAgent 18088
    Assert ($startupState.Runs[5] -contains '--INVOICE_AGENT_ENDPOINT=http://localhost:18088/invocations' -and $startupState.Runs[5] -contains '--INVOICE_AGENT_CREDENTIAL=none') 'Lab 004 did not point its live engine at the local agent.'
    Expect-Failure { & (Join-Path $root 'Start-Demo.ps1') -Lab 3 -LocalAgent 18088 } '*Lab 004 only*'
    Expect-Failure { & (Join-Path $root 'Start-Demo.ps1') -Lab 4 -LocalAgent 18088 -Offline } '*exclude each other*'
    Assert ($startupState.Runs.Count -eq 6) 'A rejected -LocalAgent still started an app.'
    # A failed start names Windows Application Control only when it logged a block (event 3077) for this lab's files.
    $startupState.RunExit = 1
    Expect-Failure { & (Join-Path $root 'Start-Demo.ps1') -Lab 3 -Offline } 'Demo failed to start*'
    Assert ($startupState.EventQueries.Count -eq 0) 'A system without Windows event logs was queried for them.'
    $startupState.BlockEvents = @([pscustomobject]@{ Message = 'Code Integrity determined that a process attempted to load \Device\HarddiskVolume3\repo\samples\03-bid-clarification-desk\src\BidClarificationDesk\bin\Debug\net11.0\BidClarificationDesk.dll that did not meet the policy requirements.' })
    Expect-Failure { & (Join-Path $root 'Start-Demo.ps1') -Lab 3 -Offline } '*Application Control blocked this lab*event 3077*hosted lab*'
    $query = $startupState.EventQueries[-1]
    Assert ($query.LogName -eq 'Microsoft-Windows-CodeIntegrity/Operational' -and $query.Id -eq 3077 -and $query.StartTime -is [datetime]) 'The block query did not read enforced App Control events since the start.'
    Expect-Failure { & (Join-Path $root 'Start-Demo.ps1') -Lab 2 -Offline } 'Demo failed to start*'
    $startupState.BlockEvents = $null
    $startupState.RunExit = 0
    $startupState.SdkExit = 1
    Expect-Failure { & (Join-Path $root 'Start-Demo.ps1') -Offline } '*No usable SDK*'
    Assert ($startupState.Runs.Count -eq 9) 'Startup continued after an SDK failure.'
} finally { Pop-Location }
Write-Output 'PASS: SDK diagnostics, working directory, pre-deployment checks, SDK-free preview, explicit offline startup, Lab 004''s local agent option and the Application Control hint after a blocked start; no Azure calls.'
$global:LASTEXITCODE = 0
