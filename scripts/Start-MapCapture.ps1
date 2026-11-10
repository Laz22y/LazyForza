#requires -Version 7.0
[CmdletBinding()]
param([switch]$NoBuild)

$ErrorActionPreference = 'Stop'
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $repositoryRoot 'tools/LazyForza.MapCapture/LazyForza.MapCapture.csproj'
$executable = Join-Path $repositoryRoot 'tools/LazyForza.MapCapture/bin/Release/net9.0-windows/LazyForza.MapCapture.exe'
Push-Location $repositoryRoot
try {
    if (-not $NoBuild) {
        & dotnet restore $project --configfile (Join-Path $repositoryRoot 'NuGet.Config') --verbosity minimal
        if ($LASTEXITCODE -ne 0) { throw 'MapCapture restore failed.' }
        & dotnet build $project -c Release --no-restore --verbosity minimal
        if ($LASTEXITCODE -ne 0) { throw 'MapCapture build failed.' }
    }
    if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) { throw 'Build MapCapture before using -NoBuild.' }
    & $executable
}
finally { Pop-Location }
