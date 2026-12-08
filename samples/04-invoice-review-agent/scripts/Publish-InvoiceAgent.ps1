#Requires -Version 7.0
<#
.SYNOPSIS
Deploys Lab 004's hosted agent to a Foundry project from source code, and gives the agent's own identity read access
to the purchasing records.

.DESCRIPTION
1. With -RecordsContainerUrl, uploads the five synthetic purchasing records to that blob container with your
   Microsoft Entra sign-in (the platform template gives you Storage Blob Data Contributor on the container).
2. Packages src/InvoiceAgent as source (no build output) and creates the agent named in infra/hosted-agent.json, or a
   new version of it, with remote_build on the dotnet_10 runtime: Foundry restores and publishes the project itself.
   Foundry versions by content, so the same source and definition reuse the existing version.
3. Waits until the version is active, then pins the agent endpoint to it, for the Invocations protocol.
4. With -RecordsContainerUrl, grants the agent's instance identity Storage Blob Data Reader on that container only.
   Without it, the agent reads the records bundled in its own build; nothing else changes.

Requires Foundry Project Manager on the project (the platform template assigns it to the deploying user) and, for the
role assignment, permission to assign roles on the storage account, such as Owner. Creating the agent costs nothing by
itself; a session is billed for CPU and memory while it is active, and each review for model tokens. Use synthetic data
only.
#>
[CmdletBinding()]
param(
    # Name or ID of the subscription you chose. Required on purpose: the CLI default is never assumed.
    [Parameter(Mandatory)] [string]$Subscription,
    # https://<resource>.services.ai.azure.com/api/projects/<project>, as Deploy-Labs.ps1 prints it.
    [Parameter(Mandatory)] [string]$ProjectEndpoint,
    # https://<account>.blob.core.windows.net/purchasing, as Deploy-Labs.ps1 prints it. Omit it to use bundled records.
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
$agentUri = "$endpoint/agents/$($definition.Name)"
$work = Join-Path ([IO.Path]::GetTempPath()) "invoice-agent-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $work | Out-Null
try {
    if ($records) {
        # A role assigned by the template can take a few minutes to apply, so an early upload is retried.
        Write-Host "Uploading the purchasing records to container $($records.Container) of storage account $($records.Account)..."
        $source = Join-Path $script:AgentRoot 'Data/purchasing'
        for ($attempt = 1; ; $attempt++) {
            & az storage blob upload-batch --account-name $records.Account --destination $records.Container --source $source --auth-mode login --overwrite `
                --subscription $Subscription --only-show-errors -o none
            if ($LASTEXITCODE -eq 0) { break }
            if ($attempt -ge 6) { throw 'Uploading the records failed. Check that your account has Storage Blob Data Contributor on the container; the platform template assigns it.' }
            Write-Host 'Upload refused; a new role assignment may still be applying. Retrying in 30 seconds...'
            Start-Sleep -Seconds 30
        }
    }

    $package = New-AgentPackage (Join-Path $work "$($definition.Name).zip")
    Write-Host "Packaged $($package.Files) source files from src/InvoiceAgent (SHA-256 $($package.Sha256))."
    $environment = [ordered]@{ INVOICE_AGENT_MODEL = $definition.modelDeployment; INVOICE_AGENT_RECORDS = $(if ($records) { $records.Url } else { 'bundled' }) }
    $metadata = [ordered]@{
        description = $definition.description
        definition = [ordered]@{
            kind = 'hosted'
            protocol_versions = @([ordered]@{ protocol = $definition.protocol; version = $definition.protocolVersion })
            cpu = $definition.cpu
            memory = $definition.memory
            code_configuration = [ordered]@{ runtime = $definition.runtime; entry_point = @($definition.entryPoint); dependency_resolution = $definition.dependencyResolution }
            environment_variables = $environment
        }
    } | ConvertTo-Json -Depth 10 -Compress

    $token = Get-FoundryToken $Subscription
    $existing = Invoke-Foundry -Method Get -Uri "$agentUri`?api-version=v1" -Token $token
    Assert-Status $existing 200, 404 "Reading agent $($definition.Name)"
    $content = [Net.Http.MultipartFormDataContent]::new()
    $content.Add([Net.Http.StringContent]::new($metadata, [Text.Encoding]::UTF8, 'application/json'), 'metadata')
    $zip = [Net.Http.ByteArrayContent]::new([IO.File]::ReadAllBytes($package.Path))
    $zip.Headers.ContentType = [Net.Http.Headers.MediaTypeHeaderValue]::new('application/zip')
    $content.Add($zip, 'code', "$($definition.Name).zip")
    $headers = @{ 'x-ms-code-zip-sha256' = $package.Sha256 }
    if ($existing.Status -eq 404) {
        Write-Host "Creating hosted agent $($definition.Name)..."
        $created = Invoke-Foundry -Method Post -Uri "$endpoint/agents?api-version=v1" -Token $token -Content $content -Headers ($headers + @{ 'x-ms-agent-name' = $definition.Name })
    }
    else {
        Write-Host "Agent $($definition.Name) exists; posting the source again. Foundry adds a version only if the source or definition changed..."
        $created = Invoke-Foundry -Method Post -Uri "$agentUri/versions?api-version=v1" -Token $token -Content $content -Headers $headers
    }
    Assert-Status $created 200, 201 "Deploying $($definition.Name)"
    $version = if ($created.Json.versions -and $created.Json.versions.latest) { $created.Json.versions.latest } else { $created.Json }
    $number = "$($version.version)"
    if (!$number) { throw "Foundry accepted the deployment but returned no version: $($created.Content)" }

    # remote_build restores and publishes the project in Foundry; that typically takes a few minutes.
    Write-Host "Version $number is $($version.status); waiting until it is active..."
    $deadline = (Get-Date).AddMinutes(20)
    while ($version.status -ne 'active') {
        if ($version.status -eq 'failed') {
            throw "Version $number failed: $($version.error.code) $($version.error.message)"
        }
        if ((Get-Date) -gt $deadline) { throw "Version $number is still $($version.status) after 20 minutes. Read its error with GET $agentUri/versions/$($number)?api-version=v1." }
        Start-Sleep -Seconds 10
        $token = Get-FoundryToken $Subscription
        $read = Invoke-Foundry -Method Get -Uri "$agentUri/versions/$number`?api-version=v1" -Token $token
        Assert-Status $read 200 "Reading version $number"
        $version = $read.Json
    }
    Write-Host "Version $number is active."

    # Pin the endpoint to this version, so a later deployment changes nothing the app sees until it is pinned too.
    $pin = [ordered]@{
        agent_endpoint = [ordered]@{
            version_selector = @{ version_selection_rules = @([ordered]@{ type = 'FixedRatio'; agent_version = $number; traffic_percentage = 100 }) }
            protocol_configuration = @{ $definition.protocol = @{} }
        }
    }
    $pinned = Invoke-Foundry -Method Patch -Uri "$agentUri`?api-version=v1" -Token $token -Body $pin -ContentType 'application/merge-patch+json'
    Assert-Status $pinned 200 "Pinning the endpoint of $($definition.Name) to version $number"
    Write-Host "The agent endpoint serves version $number."

    if ($records) {
        $agent = Invoke-Foundry -Method Get -Uri "$agentUri`?api-version=v1" -Token $token
        Assert-Status $agent 200 "Reading agent $($definition.Name)"
        $principal = Get-AgentPrincipalId $agent.Json
        if (!$principal) { throw "Agent $($definition.Name) reports no instance identity, so the records cannot be shared with it. Run this script again without -RecordsContainerUrl to use bundled records." }
        $accountId = Invoke-Az storage account show --name $records.Account --subscription $Subscription --query id -o tsv
        $scope = "$accountId/blobServices/default/containers/$($records.Container)"
        $readerRoleId = '2a2b9908-6ea1-4ae2-8e65-a410df84e7d1'
        # Matched by object ID in the query, not with --assignee, which would look the identity up in Microsoft Graph.
        $assigned = @(Invoke-Az role assignment list --scope $scope --subscription $Subscription `
            --query "[?principalId=='$principal' && ends_with(roleDefinitionId, '$readerRoleId')].id" -o json | ConvertFrom-Json)
        if ($assigned.Count -gt 0) { Write-Host "The agent's identity already holds Storage Blob Data Reader on container $($records.Container)." }
        else {
            Invoke-Az role assignment create --assignee-object-id $principal --assignee-principal-type ServicePrincipal --role $readerRoleId --scope $scope `
                --subscription $Subscription -o none
            Write-Host "Granted the agent's identity Storage Blob Data Reader on container $($records.Container). Azure can take a few minutes to apply it."
        }
    }
}
finally { Remove-Item -Recurse -Force -LiteralPath $work -ErrorAction SilentlyContinue }

Write-Host ''
Write-Host "Hosted agent $($definition.Name) version $number is ready: $agentUri/endpoint/protocols/invocations"
Write-Host "Records: $(if ($records) { "blob container $($records.Container), read with the agent's own identity" } else { 'bundled with the agent' }). Model deployment: $($definition.modelDeployment)."
Write-Host 'Record a run with Save-InvoiceRecordings.ps1, and remove the agent with Remove-InvoiceAgent.ps1.'
