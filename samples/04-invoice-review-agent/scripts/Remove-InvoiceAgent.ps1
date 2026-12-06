#Requires -Version 7.0
<#
.SYNOPSIS
Removes what Publish-InvoiceAgent.ps1 created: the hosted agent with all its versions and sessions, and its identity's
role on the records container.

.DESCRIPTION
Run it to clean up, or before deploying again from scratch. It deletes only the agent named in infra/hosted-agent.json,
with force=true, which also ends its active sessions. With -RecordsContainerUrl it first removes the agent identity's
role assignments on that container; the records themselves, the storage account and the project belong to the platform
template, so delete them there. The hosted app's live engine fails until the agent is deployed again; its recorded run
and simulation keep working.
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High')]
param(
    [Parameter(Mandatory)] [string]$Subscription,
    [Parameter(Mandatory)] [string]$ProjectEndpoint,
    [string]$RecordsContainerUrl
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'HostedAgent.ps1')

function Invoke-Az {
    $output = & az @args
    if ($LASTEXITCODE -ne 0) { throw "az $($args[0]) $($args[1]) failed. See the error above." }
    $output
}

$endpoint = Assert-ProjectEndpoint $ProjectEndpoint
$records = if ($RecordsContainerUrl) { Get-RecordsContainer $RecordsContainerUrl }
$definition = Get-HostedAgentDefinition
$agentUri = "$endpoint/agents/$($definition.name)"
$token = Get-FoundryToken $Subscription

$agent = Invoke-Foundry -Method Get -Uri "$agentUri`?api-version=v1" -Token $token
Assert-Status $agent 200, 404 "Reading agent $($definition.name)"
if ($agent.Status -eq 404) { Write-Host "Agent $($definition.name) does not exist. Nothing was removed."; return }

$principal = Get-AgentPrincipalId $agent.Json
if ($records -and $principal) {
    $accountId = Invoke-Az storage account show --name $records.Account --subscription $Subscription --query id -o tsv
    $scope = "$accountId/blobServices/default/containers/$($records.Container)"
    $assignments = @(Invoke-Az role assignment list --scope $scope --subscription $Subscription --query "[?principalId=='$principal'].id" -o json | ConvertFrom-Json)
    foreach ($id in $assignments) {
        if ($PSCmdlet.ShouldProcess($scope, "Remove the agent identity's role assignment $($id.Split('/')[-1])")) {
            Invoke-Az role assignment delete --ids $id --subscription $Subscription -o none
            Write-Host "Removed the agent identity's role assignment on container $($records.Container)."
        }
    }
}

if ($PSCmdlet.ShouldProcess($endpoint, "Delete hosted agent $($definition.name), all its versions and its active sessions")) {
    $deleted = Invoke-Foundry -Method Delete -Uri "$agentUri`?api-version=v1&force=true" -Token $token
    Assert-Status $deleted 200, 202, 204, 404 "Deleting agent $($definition.name)"
    Write-Host "Deleted agent $($definition.name)."
}
