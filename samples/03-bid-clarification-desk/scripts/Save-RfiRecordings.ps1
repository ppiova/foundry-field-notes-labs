#Requires -Version 7.0
<#
.SYNOPSIS
Calls each published version of Lab 003's agent once per bundled line and saves the responses for the recorded engine.

.DESCRIPTION
For every repository definition, the script first reads the agent version with the same number from Foundry and stops
unless it matches the repository. It then sends each bundled line (the three Lab 002 lines and the challenge line X1)
to that version through the project's Responses API, with the request the application builds: the line as data,
store false and a pinned agent_reference. It writes:

- Data/recordings/agent-versions.json: each version's definition as Foundry returned it, without vector store IDs.
- Data/recordings/foundry-run.jsonl: one exchange per line and version, with the request sent and the raw response,
  in which the project's vector store ID is replaced by <vector-store-id>.

The offline checks prove that each recorded request equals the one the application builds, that each recorded version
matches the repository's definition, and that every response passes the output contract. A failed call is reported
and nothing is written.

Each call is billed: model tokens and file search tool calls. 4 lines x 2 versions cost under USD 0.05 in the design's
estimate; the script prints the measured tokens and calls.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$Subscription,
    [Parameter(Mandatory)] [string]$ProjectEndpoint,
    [string]$OutputDirectory = (Join-Path (Split-Path $PSScriptRoot -Parent) 'src/BidClarificationDesk/Data/recordings')
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'FoundryProject.ps1')

$endpoint = Assert-ProjectEndpoint $ProjectEndpoint
$definition = Get-AgentDefinition
$lines = Get-BundledLines
$token = Get-FoundryToken $Subscription
$projectHost = ([uri]$endpoint).Host

$versions = @()
$vectorStoreIds = @()
foreach ($version in $definition.Versions) {
    $found = Invoke-Foundry -Method Get -Uri "$endpoint/agents/$($definition.Name)/versions/$($version.Version)?api-version=v1" -Token $token
    Assert-Status $found 200 "Reading $($definition.Name) version $($version.Version)"
    if (!(Test-PublishedDefinition $found.Json $definition $version)) {
        throw "$($definition.Name) version $($version.Version) in Foundry differs from repository definition $($version.Version). Publish the repository's definitions with Publish-RfiAgent.ps1 first."
    }
    $d = $found.Json.definition
    # The vector store ID belongs to one project; the repository keeps everything else that defines the version, and
    # the responses, which echo the agent's tools, get a placeholder instead.
    $vectorStoreIds += @($d.tools | ForEach-Object { $_.vector_store_ids })
    $versions += [ordered]@{
        version = "$($found.Json.version)"
        createdAt = $found.Json.created_at
        definition = [ordered]@{
            kind = $d.kind
            model = $d.model
            instructions = $d.instructions
            tools = @($d.tools | ForEach-Object { [ordered]@{ type = $_.type } })
            text = $d.text
        }
    }
}
function Hide-VectorStoreIds([string]$Text) {
    foreach ($id in @($vectorStoreIds | Select-Object -Unique)) { $Text = $Text.Replace($id, '<vector-store-id>') }
    $Text
}

$exchanges = @()
$failures = 0
foreach ($version in $definition.Versions) {
    foreach ($line in $lines) {
        $body = [ordered]@{
            input = Get-AgentPrompt $line
            store = $false
            agent_reference = [ordered]@{ type = 'agent_reference'; name = $definition.Name; version = $version.Version }
        }
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $result = Invoke-Foundry -Method Post -Uri "$endpoint/openai/v1/responses" -Token $token -Body $body
        # One retry for a service-side timeout, a rate limit or a transient server error, as the application does.
        if ($result.Status -in 408, 429 -or $result.Status -ge 500) {
            Start-Sleep -Seconds 5
            $result = Invoke-Foundry -Method Post -Uri "$endpoint/openai/v1/responses" -Token $token -Body $body
        }
        $elapsed = $watch.ElapsedMilliseconds
        $label = "Version $($version.Version), item $($line.number)"
        if ($result.Status -ne 200) {
            $failures++
            $message = if ($result.Json -and $result.Json.error) { $result.Json.error.message } else { $result.Content }
            Write-Host "FAIL $label`: HTTP $($result.Status): $message"
            continue
        }
        $output = @($result.Json.output)
        $searches = @($output | Where-Object { $_.type -eq 'file_search_call' }).Count
        $usage = $result.Json.usage
        Write-Host "OK   $label`: $($result.Json.status), $($usage.input_tokens) input and $($usage.output_tokens) output tokens, $searches file search call(s), $elapsed ms"
        $exchanges += [ordered]@{
            recordedAtUtc = [DateTimeOffset]::UtcNow.ToString('o')
            agent = $definition.Name
            version = $version.Version
            payItem = $line.number
            description = $line.description
            unit = $line.unit
            elapsedMs = $elapsed
            request = $body | ConvertTo-Json -Depth 10 -Compress
            response = Hide-VectorStoreIds $result.Content
        }
    }
}
if ($failures) { throw "$failures call(s) failed. Nothing was written." }

$text = ($exchanges | ForEach-Object { $_ | ConvertTo-Json -Depth 10 -Compress }) -join "`n"
# Recordings are committed: they must not name the project's host. Responses carry IDs of their own, nothing else.
if ($text.Contains($projectHost) -or ($versions | ConvertTo-Json -Depth 40).Contains($projectHost)) { throw "A recording names the project host $projectHost. Nothing was written." }
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
Set-Content -LiteralPath (Join-Path $OutputDirectory 'foundry-run.jsonl') -Value $text -Encoding utf8NoBOM -NoNewline
Set-Content -LiteralPath (Join-Path $OutputDirectory 'agent-versions.json') -Value ($versions | ConvertTo-Json -Depth 40) -Encoding utf8NoBOM
$inputTokens = ($exchanges | ForEach-Object { ($_.response | ConvertFrom-Json).usage.input_tokens } | Measure-Object -Sum).Sum
$outputTokens = ($exchanges | ForEach-Object { ($_.response | ConvertFrom-Json).usage.output_tokens } | Measure-Object -Sum).Sum
$calls = ($exchanges | ForEach-Object { @(($_.response | ConvertFrom-Json).output | Where-Object { $_.type -eq 'file_search_call' }).Count } | Measure-Object -Sum).Sum
Write-Host ''
Write-Host "Saved $($exchanges.Count) exchanges to $($OutputDirectory): $inputTokens input and $outputTokens output tokens, $calls file search call(s) in total."
