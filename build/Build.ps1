[CmdletBinding()]
param([string]$GameDir)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$game = & (Join-Path $PSScriptRoot 'Find-NuclearOption.ps1') -GameDir $GameDir

dotnet build (Join-Path $root 'src\NoAgenticFramework\NoAgenticFramework.csproj') -c Release "-p:GameDir=$game"
if ($LASTEXITCODE -ne 0) { throw 'Plugin build failed.' }

# The fixture mod ships only in this repo; the tests lint the fixture examples, which name its build folder.
dotnet build (Join-Path $root 'tests\fixtures\FixtureMod\FixtureMod.csproj') -c Release "-p:GameDir=$game"
if ($LASTEXITCODE -ne 0) { throw 'Fixture mod build failed.' }

dotnet run --project (Join-Path $root 'tests\NoAgenticFramework.Tests') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }

# The runner ships the plugin DLL and the templates inside its tool package, so the plugin builds first.
dotnet pack (Join-Path $root 'src\NoAgenticFramework.Runner\NoAgenticFramework.Runner.csproj') -c Release "-p:GameDir=$game"
if ($LASTEXITCODE -ne 0) { throw 'Runner build failed.' }

Write-Output "Built the plugin, the fixture mod and the runner; tool package in $(Join-Path $root 'artifacts')"
