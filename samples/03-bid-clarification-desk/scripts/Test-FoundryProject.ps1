#Requires -Version 7.0
# Offline checks of the helpers the administration scripts share: which endpoints may receive a bearer token, and how a
# published agent version is compared with the repository's definition. No network, no Azure.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'FoundryProject.ps1')
$passed = 0
function Assert([bool]$condition, [string]$message) { if (!$condition) { throw "FAIL: $message" }; $script:passed++ }
function Rejects([string]$endpoint) { try { $null = Assert-ProjectEndpoint $endpoint; $false } catch { $_.Exception.Message -like 'ProjectEndpoint must be*' } }

Assert ((Assert-ProjectEndpoint 'https://example.services.ai.azure.com/api/projects/proj-lab03/') -ceq 'https://example.services.ai.azure.com/api/projects/proj-lab03') 'A Foundry project endpoint is accepted and normalized'
$at = [char]64; $credentials = "user:pw$at"   # built here so the file holds no address-like text
foreach ($bad in 'http://example.services.ai.azure.com/api/projects/p', 'https://evil.example.com/api/projects/p', 'https://services.ai.azure.com.evil.net/api/projects/p', 'https://exampleXservices.ai.azure.com/api/projects/p',
    "https://example.services.ai.azure.com${at}evil.net/api/projects/p", "https://${credentials}example.services.ai.azure.com/api/projects/p",'https://example.services.ai.azure.com:8443/api/projects/p',
    'https://example.services.ai.azure.com/api/projects/p?x=1', 'https://example.services.ai.azure.com/other', 'not a uri') {
    Assert (Rejects $bad) "Refused before any token is sent: $bad"
}

$schema = '{"type":"object","properties":{"a":{"type":"string"},"b":{"type":"array","items":{"type":"integer"}}},"required":["a","b"],"additionalProperties":false}' | ConvertFrom-Json -AsHashtable
$reordered = '{"additionalProperties":false,"required":["a","b"],"properties":{"b":{"items":{"type":"integer"},"type":"array"},"a":{"type":"string"}},"type":"object"}' | ConvertFrom-Json -AsHashtable
Assert (Test-JsonEqual $schema $reordered) 'The same schema with its keys in another order is equal'
$changed = '{"type":"object","properties":{"a":{"type":"string"},"b":{"type":"array","items":{"type":"number"}}},"required":["a","b"],"additionalProperties":false}' | ConvertFrom-Json -AsHashtable
Assert (!(Test-JsonEqual $schema $changed)) 'A changed value is different'
$reorderedRequired = '{"type":"object","properties":{"a":{"type":"string"},"b":{"type":"array","items":{"type":"integer"}}},"required":["b","a"],"additionalProperties":false}' | ConvertFrom-Json -AsHashtable
Assert (!(Test-JsonEqual $schema $reorderedRequired)) 'Arrays keep their order'
$extra = '{"type":"object","properties":{"a":{"type":"string"},"b":{"type":"array","items":{"type":"integer"}}},"required":["a","b"],"additionalProperties":false,"x":1}' | ConvertFrom-Json -AsHashtable
Assert (!(Test-JsonEqual $schema $extra)) 'An extra key is different'

$definition = [pscustomobject]@{ Model = 'gpt-test'; Schema = $schema }
$version = [pscustomobject]@{ Instructions = 'Do the work.' }
function Published($schemaValue) {
    @{ definition = @{ kind = 'prompt'; model = 'gpt-test'; instructions = "Do the work.`r`n"; tools = @(@{ type = 'file_search' }); text = @{ format = @{ type = 'json_schema'; strict = $true; schema = $schemaValue } } } }
}
Assert (Test-PublishedDefinition (Published $reordered) $definition $version) 'A published version whose schema keys were reordered by the service still matches'
Assert (!(Test-PublishedDefinition (Published $changed) $definition $version)) 'A published version with a different schema does not match'

Write-Output "PASS: Lab 003 script helpers passed $passed checks: endpoint host validation and structural schema comparison."
