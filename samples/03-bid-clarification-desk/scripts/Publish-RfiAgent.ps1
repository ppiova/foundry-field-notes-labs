#Requires -Version 7.0
<#
.SYNOPSIS
Publishes Lab 003's prompt agent to a Foundry project: the bid documents, a vector store, and one agent version per
repository definition.

.DESCRIPTION
1. Uploads the three synthetic bid documents and creates a vector store from them, then waits until every file is
   processed.
2. Creates the agent named in Agent/agent.json, one version per repository definition in order, with the model
   deployment, the instructions, file search over the vector store and the strict output schema. Foundry numbers the
   versions; the script requires them to match the repository's numbers, so pinning version 2 means definition 2.
3. Prints the version to pin in FOUNDRY_RFI_AGENT_VERSION.

If the agent already exists and every version matches the repository, the script changes nothing. If it differs, the
script stops: remove the agent with Remove-RfiAgent.ps1, or publish a new definition as a new repository version.

Requires Foundry User on the project, or on its Foundry resource, for the signed-in Azure CLI account. Uploading
files and creating a vector store and agent versions cost nothing by themselves; the vector store is billed per GB
per day of storage (the documents are under 10 KB). Use synthetic data only.
#>
[CmdletBinding()]
param(
    # Name or ID of the subscription you chose. Required on purpose: the CLI default is never assumed.
    [Parameter(Mandatory)] [string]$Subscription,
    # https://<resource>.services.ai.azure.com/api/projects/<project>, as Deploy-Labs.ps1 prints it.
    [Parameter(Mandatory)] [string]$ProjectEndpoint,
    [string]$VectorStoreName = 'rfi-bid-documents'
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'FoundryProject.ps1')

$endpoint = Assert-ProjectEndpoint $ProjectEndpoint
$definition = Get-AgentDefinition
$token = Get-FoundryToken $Subscription
$agentUri = "$endpoint/agents/$($definition.Name)"

$existing = Invoke-Foundry -Method Get -Uri "$agentUri`?api-version=v1" -Token $token
Assert-Status $existing 200, 404 "Reading agent $($definition.Name)"
$published = @{}
if ($existing.Status -eq 200) {
    foreach ($version in $definition.Versions) {
        $found = Invoke-Foundry -Method Get -Uri "$agentUri/versions/$($version.Version)?api-version=v1" -Token $token
        Assert-Status $found 200, 404 "Reading version $($version.Version)"
        if ($found.Status -eq 404) { continue }
        if (!(Test-PublishedDefinition $found.Json $definition $version)) {
            throw "Agent $($definition.Name) version $($version.Version) differs from the repository's definition $($version.Version). Remove it with Remove-RfiAgent.ps1, or add the change as a new repository version."
        }
        $published[$version.Version] = $found.Json
    }
}
$missing = @($definition.Versions | Where-Object { !$published.ContainsKey($_.Version) })
if ($missing.Count -eq 0) {
    Write-Host "Agent $($definition.Name) already has versions $($definition.Versions.Version -join ', ') matching the repository. Nothing was changed."
}
else {
    # Reuse the vector store an existing version searches, so every version reads the same documents.
    $vectorStoreId = @($published.Values | ForEach-Object { $_.definition.tools[0].vector_store_ids } | Select-Object -First 1)[0]
    if (!$vectorStoreId) {
        $fileIds = @()
        foreach ($document in Get-BidDocuments) {
            Write-Host "Uploading $($document.Name)..."
            $upload = Invoke-Foundry -Method Post -Uri "$endpoint/openai/v1/files" -Token $token -Form @{ purpose = 'assistants'; file = $document }
            Assert-Status $upload 200, 201 "Uploading $($document.Name)"
            $fileIds += $upload.Json.id
        }
        $store = Invoke-Foundry -Method Post -Uri "$endpoint/openai/v1/vector_stores" -Token $token -Body ([ordered]@{ name = $VectorStoreName; file_ids = $fileIds })
        Assert-Status $store 200, 201 'Creating the vector store'
        $vectorStoreId = $store.Json.id
        Write-Host "Created vector store $VectorStoreName; waiting for its $($fileIds.Count) files to be processed..."
        $deadline = (Get-Date).AddMinutes(5)
        do {
            Start-Sleep -Seconds 3
            $state = Invoke-Foundry -Method Get -Uri "$endpoint/openai/v1/vector_stores/$vectorStoreId" -Token $token
            Assert-Status $state 200 'Reading the vector store'
            $counts = $state.Json.file_counts
        } while ($counts.in_progress -gt 0 -and (Get-Date) -lt $deadline)
        if ($counts.completed -ne $fileIds.Count) {
            throw "The vector store processed $($counts.completed) of $($fileIds.Count) files ($($counts.failed) failed, $($counts.in_progress) in progress). Nothing was published; remove it with Remove-RfiAgent.ps1."
        }
    }

    foreach ($version in $missing) {
        $body = [ordered]@{
            description = "Lab 003 RFI drafter, repository definition $($version.Version)."
            metadata = @{ repository_definition = $version.Version }
            definition = [ordered]@{
                kind = 'prompt'
                model = $definition.Model
                instructions = $version.Instructions
                tools = @([ordered]@{ type = 'file_search'; vector_store_ids = @($vectorStoreId) })
                text = @{ format = [ordered]@{ type = 'json_schema'; name = 'rfi_draft'; schema = $definition.Schema; strict = $true } }
            }
        }
        # Creating a version of an agent that does not exist yet creates the agent, as the SDKs' CreateAgentVersion does.
        $created = Invoke-Foundry -Method Post -Uri "$agentUri/versions?api-version=v1" -Token $token -Body $body
        if ($created.Status -eq 404) {
            $body.name = $definition.Name
            $created = Invoke-Foundry -Method Post -Uri "$endpoint/agents?api-version=v1" -Token $token -Body $body
            if ($created.Json -and $created.Json.versions.latest) { $created.Json = $created.Json.versions.latest }
        }
        Assert-Status $created 200, 201 "Creating version $($version.Version)"
        if ("$($created.Json.version)" -ne $version.Version) {
            throw "Foundry numbered the new version $($created.Json.version), not $($version.Version), so the numbers no longer match the repository. Remove the agent with Remove-RfiAgent.ps1 and publish again."
        }
        Write-Host "Published $($definition.Name) version $($version.Version) from repository definition $($version.Version)."
    }
}

Write-Host ''
Write-Host "Agent $($definition.Name) is ready in $endpoint. The app pins the version in FOUNDRY_RFI_AGENT_VERSION; the platform template sets 2."
Write-Host 'Record responses with Save-RfiRecordings.ps1, and remove everything this script created with Remove-RfiAgent.ps1.'
