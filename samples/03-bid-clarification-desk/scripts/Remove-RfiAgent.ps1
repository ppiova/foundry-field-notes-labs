#Requires -Version 7.0
<#
.SYNOPSIS
Removes what Publish-RfiAgent.ps1 created in a Foundry project: the agent and all its versions, the vector stores with
the script's name, and the uploaded bid documents.

.DESCRIPTION
Run it to clean up, or before publishing again from scratch. It deletes only the agent named in Agent/agent.json, vector
stores named -VectorStoreName, and uploaded files whose names are the lab's bid documents. The project itself belongs to
the platform template; delete it there. The hosted app's live engine returns HTTP 404 until the agent is published again.
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High')]
param(
    [Parameter(Mandatory)] [string]$Subscription,
    [Parameter(Mandatory)] [string]$ProjectEndpoint,
    [string]$VectorStoreName = 'rfi-bid-documents'
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'FoundryProject.ps1')

$endpoint = Assert-ProjectEndpoint $ProjectEndpoint
$definition = Get-AgentDefinition
$documents = @(Get-BidDocuments | ForEach-Object { $_.Name })
$token = Get-FoundryToken $Subscription

if ($PSCmdlet.ShouldProcess("$endpoint", "Delete agent $($definition.Name) and all its versions")) {
    $deleted = Invoke-Foundry -Method Delete -Uri "$endpoint/agents/$($definition.Name)?api-version=v1" -Token $token
    Assert-Status $deleted 200, 204, 404 "Deleting agent $($definition.Name)"
    Write-Host $(if ($deleted.Status -eq 404) { "Agent $($definition.Name) did not exist." } else { "Deleted agent $($definition.Name)." })
}

$stores = Invoke-Foundry -Method Get -Uri "$endpoint/openai/v1/vector_stores?limit=100" -Token $token
Assert-Status $stores 200 'Listing vector stores'
foreach ($store in @($stores.Json.data | Where-Object { $_.name -eq $VectorStoreName })) {
    if ($PSCmdlet.ShouldProcess($store.id, "Delete vector store $VectorStoreName")) {
        Assert-Status (Invoke-Foundry -Method Delete -Uri "$endpoint/openai/v1/vector_stores/$($store.id)" -Token $token) 200, 204 "Deleting vector store $($store.id)"
        Write-Host "Deleted vector store $VectorStoreName ($($store.id))."
    }
}

$files = Invoke-Foundry -Method Get -Uri "$endpoint/openai/v1/files" -Token $token
Assert-Status $files 200 'Listing files'
foreach ($file in @($files.Json.data | Where-Object { $_.filename -in $documents -and $_.purpose -eq 'assistants' })) {
    if ($PSCmdlet.ShouldProcess($file.id, "Delete uploaded file $($file.filename)")) {
        Assert-Status (Invoke-Foundry -Method Delete -Uri "$endpoint/openai/v1/files/$($file.id)" -Token $token) 200, 204 "Deleting file $($file.id)"
        Write-Host "Deleted file $($file.filename) ($($file.id))."
    }
}
