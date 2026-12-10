[CmdletBinding()]
param([string]$GameDir, [switch]$AllowUncapturedSamplePaths)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$game = & (Join-Path $PSScriptRoot 'Find-NuclearOption.ps1') -GameDir $GameDir

dotnet build (Join-Path $root 'src\NoAgenticFramework\NoAgenticFramework.csproj') -c Release "-p:GameDir=$game"
if ($LASTEXITCODE -ne 0) { throw 'Plugin build failed.' }

# The fixture mod ships only in this repo; the tests lint the fixture examples, which name its build folder.
dotnet build (Join-Path $root 'tests\fixtures\FixtureMod\FixtureMod.csproj') -c Release "-p:GameDir=$game"
if ($LASTEXITCODE -ne 0) { throw 'Fixture mod build failed.' }

# -AllowUncapturedSamplePaths lets a sample path no recorded fixture holds yet read as SKIP, for the run that captures it (docs/REFERENCE.md).
$testArgs = $AllowUncapturedSamplePaths ? @('--', '--allow-uncaptured-sample-paths') : @()
# The plugin build test compiles against the same game folder as the builds above.
$previousGameDir = $env:NUCLEAR_OPTION_DIR
$env:NUCLEAR_OPTION_DIR = $game
try { dotnet run --project (Join-Path $root 'tests\NoAgenticFramework.Tests') -c Release @testArgs }
finally { $env:NUCLEAR_OPTION_DIR = $previousGameDir }
if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }

# The runner ships the plugin DLL and the templates inside its tool package, so the plugin builds first.
dotnet pack (Join-Path $root 'src\NoAgenticFramework.Runner\NoAgenticFramework.Runner.csproj') -c Release "-p:GameDir=$game"
if ($LASTEXITCODE -ne 0) { throw 'Runner build failed.' }

Write-Output "Built the plugin, the fixture mod and the runner; tool package in $(Join-Path $root 'artifacts')"
