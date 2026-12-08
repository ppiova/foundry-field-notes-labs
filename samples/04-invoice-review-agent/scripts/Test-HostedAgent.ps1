#Requires -Version 7.0
# Offline checks of the helpers Lab 004's scripts share: which endpoints may receive a bearer token. No network.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'HostedAgent.ps1')
$passed = 0
function Assert([bool]$condition, [string]$message) { if (!$condition) { throw "FAIL: $message" }; $script:passed++ }
function Rejects([string]$endpoint) { try { $null = Assert-ProjectEndpoint $endpoint; $false } catch { $_.Exception.Message -like 'ProjectEndpoint must be*' } }

Assert ((Assert-ProjectEndpoint 'https://example.services.ai.azure.com/api/projects/proj-lab04/') -ceq 'https://example.services.ai.azure.com/api/projects/proj-lab04') 'A Foundry project endpoint is accepted and normalized'
$at = [char]64; $credentials = "user:pw$at"   # built here so the file holds no address-like text
foreach ($bad in 'http://example.services.ai.azure.com/api/projects/p', 'https://evil.example.com/api/projects/p', 'https://services.ai.azure.com.evil.net/api/projects/p',
    'https://exampleXservices.ai.azure.com/api/projects/p', "https://example.services.ai.azure.com${at}evil.net/api/projects/p", "https://${credentials}example.services.ai.azure.com/api/projects/p",
    'https://example.services.ai.azure.com:8443/api/projects/p', 'https://example.services.ai.azure.com/api/projects/p?x=1', 'https://example.services.ai.azure.com/other', 'not a uri') {
    Assert (Rejects $bad) "Refused before any token is sent: $bad"
}
Write-Output "PASS: Lab 004 script helpers passed $passed checks: endpoint host validation."
