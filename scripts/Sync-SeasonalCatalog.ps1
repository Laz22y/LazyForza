#requires -Version 7.0
[CmdletBinding()]
param([switch]$Publish)

$ErrorActionPreference = 'Stop'
$path = Join-Path $PSScriptRoot '../src/LazyForza.App/Seasonal/catalog.json'
$repository = 'Laz22y/LazyForza.Components'
$asset = 'seasonal/v1/catalog.json'
$githubApi = "repos/$repository/contents/$asset"
$gitCodeApi = "https://api.gitcode.com/api/v5/repos/$repository/contents/$asset"
$mirrors = [ordered]@{
    GitCode = $gitCodeApi + '?ref=main'
    GitHub = "https://api.github.com/$githubApi" + '?ref=main'
}

$bytes = [IO.File]::ReadAllBytes($path)
$hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))

function Read-PublicCatalog([string]$Uri) {
    $response = Invoke-WebRequest -Uri $Uri -SkipHttpErrorCheck -TimeoutSec 20 -Headers @{'Cache-Control' = 'no-cache'}
    if ($response.StatusCode -eq 404) { return $null }
    if ($response.StatusCode -ne 200) { throw "Catalog read failed with HTTP $($response.StatusCode) at $Uri" }
    $file = $response.Content | ConvertFrom-Json
    if ($file.encoding -ne 'base64') { throw "Expected inline catalog content from $Uri" }
    $download = [Convert]::FromBase64String($file.content)
    if ($download.Length -ne $file.size) { throw "Catalog size mismatch at $Uri" }
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($download))
}

if ($Publish) {
    if ([string]::IsNullOrWhiteSpace($env:LAZYFORZA_GITCODE_TOKEN)) { throw 'Provide the GitCode token in LAZYFORZA_GITCODE_TOKEN.' }
    $document = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json -AsHashtable
    if ($document.schemaVersion -ne 1 -or $document.series.Count -eq 0 -or $bytes.Length -gt 8MB) {
        throw 'Expected a nonempty v1 playlist catalog within the application size limit.'
    }

    $token = ConvertTo-SecureString $env:LAZYFORZA_GITCODE_TOKEN -AsPlainText -Force
    $body = @{
        branch = 'main'
        message = 'Update FH6 seasonal playlist catalog'
        content = [Convert]::ToBase64String($bytes)
    }

    if ((Read-PublicCatalog $mirrors.GitCode) -ne $hash) {
        $existing = Invoke-WebRequest -Uri ($gitCodeApi + '?ref=main') -Authentication Bearer -Token $token -TimeoutSec 20 -SkipHttpErrorCheck
        switch ($existing.StatusCode) {
            200 { $body.sha = ($existing.Content | ConvertFrom-Json).sha; $method = 'Put' }
            404 { $method = 'Post' }
            default { throw "GitCode catalog metadata returned HTTP $($existing.StatusCode)." }
        }
        if ($method -eq 'Put' -and !$body.sha) { throw 'Missing GitCode blob SHA.' }
        $request = @{
            Uri = $gitCodeApi
            Method = $method
            Authentication = 'Bearer'
            Token = $token
            TimeoutSec = 30
            ContentType = 'application/json'
            Body = ($body | ConvertTo-Json -Compress)
            SkipHttpErrorCheck = $true
        }
        $response = Invoke-WebRequest @request
        if ($response.StatusCode -notin 200, 201) { throw "GitCode catalog write returned HTTP $($response.StatusCode)." }
        'GitCode catalog updated.'
    }

    if ((Read-PublicCatalog $mirrors.GitHub) -ne $hash) {
        $body.Remove('sha')
        $existing = Invoke-WebRequest -Uri $mirrors.GitHub -SkipHttpErrorCheck -TimeoutSec 20
        switch ($existing.StatusCode) {
            200 { $body.sha = ($existing.Content | ConvertFrom-Json).sha }
            404 {}
            default { throw "GitHub catalog metadata returned HTTP $($existing.StatusCode)." }
        }
        if ($existing.StatusCode -eq 200 -and !$body.sha) { throw 'Missing GitHub blob SHA.' }
        $body | ConvertTo-Json -Compress | gh api $githubApi --method PUT --input - --silent
        if ($LASTEXITCODE -ne 0) { throw 'GitHub catalog write failed.' }
        'GitHub catalog updated.'
    }
}

foreach ($entry in $mirrors.GetEnumerator()) {
    for ($attempt = 0; $attempt -lt 6; $attempt++) {
        if ((Read-PublicCatalog $entry.Value) -eq $hash) { break }
        if (!$Publish -or $attempt -eq 5) { throw "Public $($entry.Key) catalog differs from the local snapshot." }
        Start-Sleep -Seconds 3
    }
    "VERIFIED $($entry.Key) $($bytes.Length) bytes SHA256=$hash"
}
