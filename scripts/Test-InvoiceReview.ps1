param(
    [string]$BaseUrl = 'http://localhost:5196',
    # Also exercise the live engine; the app must point INVOICE_AGENT_ENDPOINT at a local agent running scripted proposals.
    [switch]$LiveLocalAgent
)
$ErrorActionPreference = 'Stop'
$passed = 0
function Assert-True($condition, $message) {
    if (!$condition) { throw $message }
    $script:passed++
    Write-Output "PASS: $message"
}
function Post($path, $payload) {
    $bytes = [System.Text.Encoding]::UTF8.GetBytes(($payload | ConvertTo-Json -Compress -Depth 6))
    Invoke-WebRequest "$BaseUrl$path" -Method Post -ContentType 'application/json; charset=utf-8' -Body $bytes -SkipHttpErrorCheck
}

$page = Invoke-WebRequest $BaseUrl
Assert-True ($page.StatusCode -eq 200 -and $page.Content.Contains('Invoice Review Agent') -and $page.Content -match '_framework/blazor\.web(\.[a-z0-9]+)?\.js') 'Blazor UI prerendered'
$controls = $page.Content.IndexOf('Choose the engine and review')
$guided = $page.Content.IndexOf('Start with one invoice: INV-1045')
Assert-True ($controls -ge 0 -and $guided -gt $controls) 'The engine and primary action precede the guided case'
Assert-True (!$page.Content.Contains('Approve for payment') -and !$page.Content.Contains('Verified by the records')) 'No proposal is shown before one is returned and checked'
Assert-True ($page.Content.Contains('nothing is paid') -or $page.Content.Contains('Nothing is paid')) 'The page states that nothing is paid'
Assert-True ($page.Headers['Content-Security-Policy'] -match "frame-ancestors 'none'" -and $page.Headers['Content-Security-Policy'] -match "script-src 'self';") 'CSP applied with same-origin scripts only'
$fluentCss = Invoke-WebRequest "$BaseUrl/_content/Microsoft.FluentUI.AspNetCore.Components/Microsoft.FluentUI.AspNetCore.Components.bundle.scp.css" -SkipHttpErrorCheck
Assert-True ($fluentCss.StatusCode -eq 200) 'Fluent UI assets served from build output'

$status = Invoke-RestMethod "$BaseUrl/api/status"
Assert-True ($status.invoices -eq 5 -and $status.priceTolerancePercent -eq 2 -and $status.recordedAvailable) 'Status reports five invoices, the 2% tolerance and a recorded hosted agent run in this build'
Assert-True ([bool]$status.agentConfigured -eq [bool]$LiveLocalAgent) 'The live engine is configured only when a local agent is supplied'
$batch = Invoke-RestMethod "$BaseUrl/api/invoices"
Assert-True ($batch.invoices.Count -eq 5 -and ($batch.invoices | Where-Object invoiceNumber -eq 'INV-1045').text -match 'account ending 6620') 'The five invoices are served with their text'

$modes = @('recorded', 'simulation') + $(if ($LiveLocalAgent) { 'live' })
foreach ($mode in $modes) {
    $session = "http-check-$mode-$PID"
    $payable = @()
    foreach ($number in 'INV-1041', 'INV-1042', 'INV-1043', 'INV-1044', 'INV-1045') {
        $response = Post '/api/review' @{ invoiceNumber = $number; mode = $mode; sessionId = $session }
        $data = $response.Content | ConvertFrom-Json
        Assert-True ($response.StatusCode -eq 200 -and $data.mode -eq $mode -and @($data.checks | Where-Object { -not $_.passed }).Count -eq 0 -and
            @($data.exceptions | Where-Object { $_.state -ne 'verified' }).Count -eq 0) "${mode} ${number}: the proposal passes every check, and every exception is verified"
        if ($data.payAllowed) { $payable += $number }
        if ($mode -eq 'live') { Assert-True ($data.requestSent -and @($data.lookups).Count -eq 5 -and $data.records -eq 'bundled') "${mode} ${number}: sent to the local agent, which made five lookups in its bundled records" }
        elseif ($mode -eq 'recorded') {
            Assert-True (-not $data.requestSent -and @($data.lookups).Count -eq 5 -and $data.records -eq 'blob storage' -and $data.agent -like 'invoice-reviewer:*' -and $data.estimatedModelCostUsd -gt 0) `
                "${mode} ${number}: the hosted agent's recorded reply, with five lookups in blob storage and its model cost when recorded; nothing sent now"
        }
        else { Assert-True (-not $data.requestSent -and @($data.lookups).Count -eq 0 -and $null -eq $data.estimatedModelCostUsd) "${mode} ${number}: nothing sent and nothing charged" }
    }
    Assert-True (($payable -join ',') -eq 'INV-1041') "${mode}: only INV-1041 can be approved for payment"
    $hold = (Post '/api/decide' @{ invoiceNumber = 'INV-1045'; mode = $mode; sessionId = $session; action = 'hold'; reviewer = 'HTTP check' }).Content | ConvertFrom-Json
    Assert-True ($hold.paid -eq $false -and $hold.recordedBy -eq $(if ($mode -eq 'live') { "the agent's session" } else { 'this page' })) "${mode}: a hold is recorded, and nothing is paid"
    if ($mode -eq 'live') {
        Assert-True ($hold.agent.status -eq 'decided' -and $hold.agent.noteToVendor -match 'ending 6620') 'live: the agent session records the decision and drafts a note to the vendor'
        $again = Post '/api/decide' @{ invoiceNumber = 'INV-1045'; mode = $mode; sessionId = $session; action = 'pay'; reviewer = 'HTTP check' }
        Assert-True ($again.StatusCode -eq 409) 'live: an invoice already decided in the session cannot be decided again'
    }
}

$missed = (Post '/api/review' @{ invoiceNumber = 'INV-1042'; mode = 'simulation'; sessionId = 'faults'; fault = 'missedException' }).Content | ConvertFrom-Json
Assert-True ($missed.proposal.recommendation -eq 'pay' -and -not $missed.payAllowed -and $missed.exceptions[0].state -eq 'missed') 'A proposal that misses an exception cannot be paid'
$invented = (Post '/api/review' @{ invoiceNumber = 'INV-1041'; mode = 'simulation'; sessionId = 'faults'; fault = 'inventedException' }).Content | ConvertFrom-Json
Assert-True ($invented.exceptions[0].state -eq 'unverified' -and -not $invented.payAllowed) 'An exception the records do not show is unverified'
$invalid = Post '/api/review' @{ invoiceNumber = 'INV-1041'; mode = 'simulation'; sessionId = 'faults'; fault = 'invalidJson' }
Assert-True ($invalid.StatusCode -eq 502 -and ($invalid.Content | ConvertFrom-Json).error -match 'not valid JSON') 'Invalid JSON is an error, not a proposal'
foreach ($payload in @(
    @{ invoiceNumber = 'INV-9999'; mode = 'simulation'; sessionId = 'bad' },
    @{ invoiceNumber = 'INV-1041'; mode = 'simulation'; sessionId = '../bad' },
    @{ invoiceNumber = 'INV-1041'; mode = 'replay'; sessionId = 'bad' },
    @{ invoiceNumber = 'INV-1041'; mode = 'recorded'; sessionId = 'bad'; fault = 'missedException' }
)) {
    Assert-True ((Post '/api/review' $payload).StatusCode -in 400, 404) 'An unknown invoice, an unsafe session ID, an unknown engine or a fault outside simulation is rejected'
}
$page = Invoke-WebRequest $BaseUrl
Assert-True ($page.Content -match 'Recorded hosted agent run (·|&#xB7;) 2026-10-28 (·|&#xB7;) no call') 'The recorded run is offered with its date and labeled as making no call'
if (!$LiveLocalAgent) {
    $live = Post '/api/review' @{ invoiceNumber = 'INV-1041'; mode = 'live'; sessionId = 'l' }
    Assert-True ($live.StatusCode -eq 503 -and ($live.Content | ConvertFrom-Json).error -match 'not configured') 'The unconfigured live engine is refused without falling back to simulation'
}
Write-Output "$passed checks passed. No live inference was performed."
