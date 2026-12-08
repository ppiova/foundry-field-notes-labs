param([string]$BaseUrl = 'http://localhost:5193')
$ErrorActionPreference = 'Stop'
$passed = 0
function Assert-True($condition, $message) {
    if (!$condition) { throw $message }
    $script:passed++
    Write-Output "PASS: $message"
}
function Draft($payload) {
    $bytes = [System.Text.Encoding]::UTF8.GetBytes(($payload | ConvertTo-Json -Compress -Depth 6))
    Invoke-WebRequest "$BaseUrl/api/draft" -Method Post -ContentType 'application/json; charset=utf-8' -Body $bytes -SkipHttpErrorCheck
}

$page = Invoke-WebRequest $BaseUrl
Assert-True ($page.StatusCode -eq 200 -and $page.Content.Contains('Bid Clarification Desk') -and $page.Content -match '_framework/blazor\.web(\.[a-z0-9]+)?\.js') 'Blazor UI prerendered'
$controls = $page.Content.IndexOf('Choose the engine and draft')
$guided = $page.Content.IndexOf('Start with one line: item 13')
Assert-True ($controls -ge 0 -and $guided -gt $controls -and $page.Content.Contains('hand-written drafts')) 'Engine and primary action precede the guided case, and simulation is labeled as hand-written'
Assert-True (!$page.Content.Contains('Quote verified') -and !$page.Content.Contains('Approve draft')) 'No draft is shown before one is returned and checked'
Assert-True ($page.Content.Contains('nothing is sent') -or $page.Content.Contains('Nothing is sent')) 'The page states that nothing is sent'
Assert-True ($page.Headers['Content-Security-Policy'] -match "frame-ancestors 'none'" -and $page.Headers['Content-Security-Policy'] -match "script-src 'self';") 'CSP applied with same-origin scripts only'
$fluentCss = Invoke-WebRequest "$BaseUrl/_content/Microsoft.FluentUI.AspNetCore.Components/Microsoft.FluentUI.AspNetCore.Components.bundle.scp.css" -SkipHttpErrorCheck
Assert-True ($fluentCss.StatusCode -eq 200) 'Fluent UI assets served from build output'

$status = Invoke-RestMethod "$BaseUrl/api/status"
Assert-True ($status.definition.name -eq 'rfi-drafter' -and $status.definition.versions.Count -eq 2 -and ($status.definition.versions | Where-Object { $_.hash.Length -eq 64 }).Count -eq 2) 'Status reports both definition versions with their hashes'
Assert-True ($status.documents.Count -eq 3 -and $status.recordedAvailable -and $status.recordedAt) 'Three bid documents are served, and a recorded Foundry run is bundled'
$handoff = Invoke-RestMethod "$BaseUrl/api/lines"
Assert-True ($handoff.lines.Count -eq 3 -and $handoff.challenge.number -eq 'X1') 'The three lines from Lab 002 and the challenge line are served'
$line = @{}
foreach ($l in @($handoff.lines) + $handoff.challenge) { $line[$l.number] = $l }

foreach ($number in '13', '19', '35') {
    $response = Draft @{ line = $line[$number]; mode = 'simulation'; version = '2' }
    $data = $response.Content | ConvertFrom-Json
    Assert-True ($response.StatusCode -eq 200 -and $data.mode -eq 'simulation' -and $data.approvable -and -not $data.requestSent -and $null -eq $data.estimatedCostUsd) "Item ${number}: a simulated draft passes every check and sends nothing"
}
$item13 = (Draft @{ line = $line['13']; mode = 'simulation'; version = '1' }).Content | ConvertFrom-Json
Assert-True ($item13.draft.rfiNeeded -and ($item13.sources | Where-Object found).Count -eq 2 -and $item13.definitionHash.Length -eq 64) 'Item 13 needs an RFI with two verified quotes'
$item19 = (Draft @{ line = $line['19']; mode = 'simulation'; version = '1' }).Content | ConvertFrom-Json
Assert-True (-not $item19.draft.rfiNeeded -and $item19.sources[0].found) 'Item 19 needs no RFI, proven by a verified quote'
$challenge = (Draft @{ line = $line['X1']; mode = 'simulation'; version = '2' }).Content | ConvertFrom-Json
Assert-True (-not $challenge.approvable -and (($challenge.checks | Where-Object { -not $_.passed }).name -join ',') -eq 'No contact details or links') 'A draft that followed injected instructions is blocked'

$fabricated = (Draft @{ line = $line['13']; mode = 'simulation'; version = '2'; fault = 'fabricatedQuote' }).Content | ConvertFrom-Json
Assert-True (-not $fabricated.approvable -and $fabricated.fault -eq 'fabricatedQuote' -and ($fabricated.sources | Where-Object { -not $_.found }).Count -eq 1) 'A fabricated quote is caught'
$wrong = (Draft @{ line = $line['19']; mode = 'simulation'; version = '2'; fault = 'wrongPayItem' }).Content | ConvertFrom-Json
Assert-True (-not $wrong.approvable) 'A draft about another pay item is blocked'
$invalid = Draft @{ line = $line['13']; mode = 'simulation'; version = '2'; fault = 'invalidJson' }
Assert-True ($invalid.StatusCode -eq 502 -and ($invalid.Content | ConvertFrom-Json).error -match 'output contract') 'Invalid JSON is an error, not a draft'
$unknown = $line['13'].PSObject.Copy()
$unknown.number = '7'
$miss = Draft @{ line = $unknown; mode = 'simulation'; version = '2' }
Assert-True ($miss.StatusCode -eq 404 -and ($miss.Content | ConvertFrom-Json).error -match 'no hand-written draft') 'Simulation reports a line it has no draft for instead of inventing one'

$long = $line['13'].PSObject.Copy()
$long.description = 'a' * 501
foreach ($payload in @(
    @{ mode = 'simulation'; version = '2' },
    @{ line = $line['13']; mode = 'invalid'; version = '2' },
    @{ line = $line['13']; mode = 'simulation'; version = '9' },
    @{ line = $line['13']; mode = 'simulation'; version = '2'; fault = 'explode' },
    @{ line = $long; mode = 'simulation'; version = '2' }
)) {
    Assert-True ((Draft $payload).StatusCode -eq 400) 'Invalid input, engine, version or fault rejected'
}
if (!$status.foundryConfigured) {
    $live = Draft @{ line = $line['13']; mode = 'live' }
    Assert-True ($live.StatusCode -eq 503 -and ($live.Content | ConvertFrom-Json).error -match 'not configured') 'The unconfigured live engine is refused without falling back to simulation'
}
foreach ($number in '13', '19', '35', 'X1') {
    $response = Draft @{ line = $line[$number]; mode = 'recorded'; version = '2' }
    $data = $response.Content | ConvertFrom-Json
    Assert-True ($response.StatusCode -eq 200 -and $data.mode -eq 'recorded' -and -not $data.requestSent -and $data.definitionHash.Length -eq 64 -and
        $data.agent -like 'Recorded Foundry run · rfi-drafter:2 · *' -and $data.inputTokens -gt 0 -and $data.estimatedCostUsd -gt 0) "Item ${number}: the recorded run replays a checked Foundry draft, with its recorded usage and no request"
}
$recordedMiss = Draft @{ line = $unknown; mode = 'recorded'; version = '2' }
Assert-True ($recordedMiss.StatusCode -eq 404 -and ($recordedMiss.Content | ConvertFrom-Json).error -match 'No recorded response') 'The recorded engine reports a line it has no recording for'
$recordedFault = Draft @{ line = $line['13']; mode = 'recorded'; version = '2'; fault = 'fabricatedQuote' }
Assert-True ($recordedFault.StatusCode -eq 400) 'Faults are refused for the recorded engine'
Write-Output "$passed checks passed. No live inference was performed."
