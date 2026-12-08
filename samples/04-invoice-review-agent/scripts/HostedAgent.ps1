# Shared by Lab 004's administration scripts: the repository's hosted agent definition, the source package Foundry
# builds, the bundled invoices, a Microsoft Entra token for the subscription you name, and REST calls to a Foundry
# project. No keys are read or stored, and the token is never written to disk or to the output.
#
# The scripts use the documented REST API instead of the .NET SDK, whose source-code deployment API is prerelease, and
# so they also run where newly built .NET binaries are blocked, such as a machine with Smart App Control in enforcement
# mode.

$script:SampleRoot = Split-Path $PSScriptRoot -Parent
$script:AgentRoot = Join-Path $script:SampleRoot 'src/InvoiceAgent'
$script:DeskRoot = Join-Path $script:SampleRoot 'src/InvoiceDesk'

function Assert-ProjectEndpoint([string]$Endpoint) {
    $parsed = $null
    # The bearer token goes to this host, so only a Foundry resource host with the default port and no credentials qualifies.
    if (![uri]::TryCreate($Endpoint, [UriKind]::Absolute, [ref]$parsed) -or $parsed.Scheme -ne 'https' -or $parsed.IsDefaultPort -eq $false -or $parsed.UserInfo -or
        $parsed.Query -or $parsed.Fragment -or $parsed.DnsSafeHost -notmatch '^[A-Za-z0-9][A-Za-z0-9-]{0,62}\.services\.ai\.azure\.com$' -or
        $parsed.AbsolutePath -notmatch '^/api/projects/[A-Za-z0-9._-]{1,64}/?$') {
        throw 'ProjectEndpoint must be a Foundry project endpoint: https://<resource>.services.ai.azure.com/api/projects/<project>.'
    }
    $parsed.GetLeftPart([UriPartial]::Authority) + $parsed.AbsolutePath.TrimEnd('/')
}

# https://<account>.blob.core.windows.net/<container>, as Deploy-Labs.ps1 prints it.
function Get-RecordsContainer([string]$Url) {
    $parsed = $null
    if (![uri]::TryCreate($Url, [UriKind]::Absolute, [ref]$parsed) -or $parsed.Scheme -ne 'https' -or
        $parsed.Host -notmatch '^([a-z0-9]{3,24})\.blob\.core\.windows\.net$' -or $parsed.AbsolutePath -notmatch '^/([a-z0-9-]{3,63})/?$') {
        throw 'RecordsContainerUrl must be a blob container URL: https://<account>.blob.core.windows.net/<container>.'
    }
    [pscustomobject]@{ Account = $parsed.Host.Split('.')[0]; Container = $parsed.AbsolutePath.Trim('/'); Url = "https://$($parsed.Host)/$($parsed.AbsolutePath.Trim('/'))" }
}

# The definition Publish-InvoiceAgent.ps1 sends: infra/hosted-agent.json.
function Get-HostedAgentDefinition {
    Get-Content -Raw (Join-Path $script:SampleRoot 'infra/hosted-agent.json') | ConvertFrom-Json
}

# The source Foundry builds with remote_build: the project file, its lock file, the C# sources, the instructions and
# schema, and the bundled records and scripted proposals, flat at the root of the zip. Build output is left out. The
# entries are sorted and dated alike, so the same source gives the same SHA-256, and Foundry, which versions by
# content, mints no new version for it.
function New-AgentPackage([string]$Path) {
    $files = @(Get-ChildItem -LiteralPath $script:AgentRoot -Recurse -File | Where-Object {
            $relative = [IO.Path]::GetRelativePath($script:AgentRoot, $_.FullName).Replace('\', '/')
            $relative -notmatch '^(bin|obj)/' -and $relative -notlike '*.user'
        } | Sort-Object { [IO.Path]::GetRelativePath($script:AgentRoot, $_.FullName).Replace('\', '/') } -CaseSensitive)
    if (!($files | Where-Object Name -eq 'InvoiceAgent.csproj')) { throw 'The agent project file is missing.' }
    $stamp = [DateTimeOffset]::new(2026, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
    $stream = [IO.File]::Create($Path)
    try {
        $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($file in $files) {
                $entry = $zip.CreateEntry([IO.Path]::GetRelativePath($script:AgentRoot, $file.FullName).Replace('\', '/'), [IO.Compression.CompressionLevel]::Optimal)
                $entry.LastWriteTime = $stamp
                $writer = $entry.Open()
                try { $writer.Write([IO.File]::ReadAllBytes($file.FullName)) } finally { $writer.Dispose() }
            }
        }
        finally { $zip.Dispose() }
    }
    finally { $stream.Dispose() }
    [pscustomobject]@{ Path = $Path; Files = $files.Count; Sha256 = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
}

# The five invoices as the application bundles them: the intake header and the text with LF line endings.
function Get-BundledInvoices {
    $intake = Get-Content -Raw (Join-Path $script:DeskRoot 'Data/intake.json') | ConvertFrom-Json
    foreach ($invoice in $intake.invoices) {
        [pscustomobject]@{
            InvoiceNumber = $invoice.invoiceNumber; VendorId = $invoice.vendorId; PoNumber = $invoice.poNumber
            # The total keeps its two decimals, as the application's decimal does.
            Total = ([decimal]$invoice.total).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture)
            Text = (Get-Content -Raw (Join-Path $script:DeskRoot "Data/invoices/$($invoice.file)")).Replace("`r`n", "`n")
        }
    }
}

# The same text as AgentWire.Serialize(AgentWire.BuildRequest(invoice)): compact JSON with camelCase names.
function Get-ReviewRequest($Invoice) {
    $string = { param($Value) ConvertTo-Json -InputObject ([string]$Value) -Compress }
    '{"invoice":{"invoiceNumber":' + (& $string $Invoice.InvoiceNumber) + ',"vendorId":' + (& $string $Invoice.VendorId) +
        ',"poNumber":' + (& $string $Invoice.PoNumber) + ',"total":' + $Invoice.Total + ',"text":' + (& $string $Invoice.Text) + '}}'
}

function Get-FoundryToken([string]$Subscription) {
    $token = az account get-access-token --scope 'https://ai.azure.com/.default' --subscription $Subscription --query accessToken -o tsv
    if ($LASTEXITCODE -ne 0 -or !$token) { throw 'Could not get a token for https://ai.azure.com. Run az login and check -Subscription.' }
    $token
}

# One REST call. Returns the status, the raw body, the parsed body and the response headers; a failure is returned, not
# thrown, so callers decide what an unexpected status means.
function Invoke-Foundry {
    param([string]$Method, [string]$Uri, [string]$Token, $Body, [string]$RawBody, [string]$ContentType = 'application/json',
        [Net.Http.HttpContent]$Content, [hashtable]$Headers = @{})
    $request = @{ Method = $Method; Uri = $Uri; Headers = @{ Authorization = "Bearer $Token"; Accept = 'application/json' } + $Headers; SkipHttpErrorCheck = $true; TimeoutSec = 180 }
    if ($Content) { $request.Body = $Content }
    elseif ($RawBody) { $request.Body = [Text.Encoding]::UTF8.GetBytes($RawBody); $request.ContentType = $ContentType }
    elseif ($null -ne $Body) { $request.Body = [Text.Encoding]::UTF8.GetBytes(($Body | ConvertTo-Json -Depth 40 -Compress)); $request.ContentType = $ContentType }
    $response = Invoke-WebRequest @request
    $text = if ($response.Content -is [byte[]]) { [Text.Encoding]::UTF8.GetString($response.Content) } else { "$($response.Content)" }
    $json = $null
    if ($text) { try { $json = $text | ConvertFrom-Json -AsHashtable -Depth 64 } catch { } }
    [pscustomobject]@{ Status = [int]$response.StatusCode; Content = $text; Json = $json; Headers = $response.Headers }
}

function Assert-Status($Result, [int[]]$Expected, [string]$What) {
    if ($Result.Status -notin $Expected) {
        $message = if ($Result.Json -and $Result.Json.error) { if ($Result.Json.error -is [string]) { $Result.Json.error } else { $Result.Json.error.message } } else { $Result.Content }
        throw "$What failed with HTTP $($Result.Status): $message"
    }
}

# The agent's own Microsoft Entra identity (its instance identity), which reads the records in a hosted run.
function Get-AgentPrincipalId($Agent) {
    $identity = $Agent.instance_identity
    if ($identity -and $identity.principal_id) { $identity.principal_id }
}
