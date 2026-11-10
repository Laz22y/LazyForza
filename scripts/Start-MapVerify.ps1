#requires -Version 7.0
[CmdletBinding()]
param([switch]$NoBuild)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $root 'tools/LazyForza.MapVerify/LazyForza.MapVerify.csproj'
if (-not $NoBuild) {
    & dotnet restore $project --configfile (Join-Path $root 'NuGet.Config')
    if ($LASTEXITCODE -ne 0) { throw 'Map verification restore failed.' }
    & dotnet build $project --no-restore -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Map verification build failed.' }
}
$executable = Join-Path $root 'tools/LazyForza.MapVerify/bin/Release/net9.0-windows/win-x64/LazyForza.MapVerify.exe'
if (-not (Test-Path -LiteralPath $executable)) { throw '请先构建地图验证工具。' }
& $executable
