#requires -Version 7.0
[CmdletBinding(DefaultParameterSetName = 'Verify')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Publish')][switch]$Publish,
    [Parameter(Mandatory, ParameterSetName = 'Local')][switch]$ValidateOnly
)

$ErrorActionPreference = 'Stop'
$repository = 'Laz22y/LazyForza.Components'
$catalogFile = Join-Path $PSScriptRoot '../src/LazyForza.App/Seasonal/catalog.json'
$coverFolder = Join-Path $PSScriptRoot '../datasets/seasonal/covers'

function Get-Sha256([byte[]]$Bytes) {
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Bytes)).ToLowerInvariant()
}

function Read-PublicAsset([string]$Uri) {
    $response = Invoke-WebRequest -Uri $Uri -SkipHttpErrorCheck -TimeoutSec 20 -Headers @{'Cache-Control' = 'no-cache'}
    if ($response.StatusCode -eq 404) { return $null }
    if ($response.StatusCode -ne 200) { throw "Seasonal data read failed with HTTP $($response.StatusCode) at $Uri" }
    $file = $response.Content | ConvertFrom-Json
    if ($file.encoding -ne 'base64') { throw "Expected inline seasonal data from $Uri" }
    $download = [Convert]::FromBase64String($file.content)
    if ($download.Length -ne $file.size) { throw "Seasonal asset size mismatch at $Uri" }
    [pscustomobject]@{ Hash = Get-Sha256 $download; Blob = $file.sha }
}

function Write-Asset($Asset, [string]$Mirror, [string]$Api, [string]$PublicUri) {
    $existing = Read-PublicAsset $PublicUri
    if ($existing.Hash -eq $Asset.Hash) { return }
    $body = @{
        branch = 'main'
        message = "Update FH6 $($Asset.Path)"
        content = [Convert]::ToBase64String($Asset.Bytes)
    }
    if ($null -ne $existing) {
        if ([string]::IsNullOrWhiteSpace($existing.Blob)) { throw "Missing $Mirror blob SHA for $($Asset.Path)." }
        $body.sha = $existing.Blob
    }
    if ($Mirror -eq 'GitCode') {
        $request = @{
            Uri = $Api
            Method = if ($null -eq $existing) { 'Post' } else { 'Put' }
            Authentication = 'Bearer'
            Token = $token
            TimeoutSec = 30
            ContentType = 'application/json'
            Body = ($body | ConvertTo-Json -Compress)
            SkipHttpErrorCheck = $true
        }
        $response = Invoke-WebRequest @request
        if ($response.StatusCode -notin 200, 201) { throw "GitCode write for $($Asset.Path) returned HTTP $($response.StatusCode)." }
    }
    else {
        $body | ConvertTo-Json -Compress | gh api $Api --method PUT --input - --silent
        if ($LASTEXITCODE -ne 0) { throw "GitHub write failed for $($Asset.Path)." }
    }
    "$Mirror updated $($Asset.Path)."
}

$catalogBytes = [IO.File]::ReadAllBytes($catalogFile)
$document = [Text.Encoding]::UTF8.GetString($catalogBytes) | ConvertFrom-Json -AsHashtable
if ($document.schemaVersion -ne 1 -or $document.series.Count -eq 0 -or $catalogBytes.Length -gt 1MB) {
    throw 'Expected a nonempty v1 catalog within the 1 MiB inline Contents API limit.'
}

$assets = [Collections.Generic.List[object]]::new()
foreach ($series in $document.series) {
    if (!$series.Contains('coverSha256')) { continue }
    $number = [int]$series.number
    $hash = $series.coverSha256
    if ($number -le 0 -or $hash -isnot [string] -or $hash -notmatch '\A[0-9a-fA-F]{64}\z') {
        throw "Invalid coverSha256 for series $($series.number)."
    }
    $hash = $hash.ToLowerInvariant()
    $name = 'S{0:00}' -f $number
    $file = Join-Path $coverFolder "$name.jpg"
    $bytes = [IO.File]::ReadAllBytes($file)
    if ($bytes.Length -eq 0 -or $bytes.Length -gt 256KB -or (Get-Sha256 $bytes) -ne $hash) {
        throw "Invalid cover size or SHA-256 for $file."
    }
    Add-Type -AssemblyName System.Drawing.Common
    $stream = [IO.MemoryStream]::new($bytes)
    try {
        $image = [Drawing.Image]::FromStream($stream, $false, $true)
        try {
            if ($image.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Jpeg.Guid -or $image.Width -ne 768 -or $image.Height -ne 432) {
                throw "Expected a 768 × 432 JPEG at $file."
            }
        }
        finally { $image.Dispose() }
    }
    finally { $stream.Dispose() }
    $assets.Add([pscustomobject]@{ Path = "covers/$name-$hash.jpg"; Bytes = $bytes; Hash = $hash })
}
$assets.Add([pscustomobject]@{ Path = 'catalog.json'; Bytes = $catalogBytes; Hash = Get-Sha256 $catalogBytes })

if ($ValidateOnly) {
    foreach ($asset in $assets) { "VALIDATED $($asset.Path) $($asset.Bytes.Length) bytes SHA256=$($asset.Hash)" }
    return
}
if ($Publish) {
    if ([string]::IsNullOrWhiteSpace($env:LAZYFORZA_GITCODE_TOKEN)) { throw 'Provide the GitCode token in LAZYFORZA_GITCODE_TOKEN.' }
    $token = ConvertTo-SecureString $env:LAZYFORZA_GITCODE_TOKEN -AsPlainText -Force
}

# Verify covers on both mirrors before updating either catalog.
foreach ($asset in $assets) {
    $path = "repos/$repository/contents/seasonal/v1/$($asset.Path)"
    $mirrors = @(
        @{ Name = 'GitCode'; Api = "https://api.gitcode.com/api/v5/$path"; Public = "https://api.gitcode.com/api/v5/${path}?ref=main" },
        @{ Name = 'GitHub'; Api = $path; Public = "https://api.github.com/${path}?ref=main" }
    )
    foreach ($mirror in $mirrors) {
        if ($Publish) { Write-Asset $asset $mirror.Name $mirror.Api $mirror.Public }
        for ($attempt = 0; $attempt -lt 6; $attempt++) {
            if ((Read-PublicAsset $mirror.Public).Hash -eq $asset.Hash) { break }
            if (!$Publish -or $attempt -eq 5) { throw "Public $($mirror.Name) $($asset.Path) differs from the local snapshot." }
            Start-Sleep -Seconds 3
        }
        "VERIFIED $($mirror.Name) $($asset.Path) $($asset.Bytes.Length) bytes SHA256=$($asset.Hash)"
    }
}
