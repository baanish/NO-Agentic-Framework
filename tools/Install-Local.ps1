<#
Builds the framework and installs the no-agentic tool into this repo's .cache/tools, the copy the repo's MCP
registrations (.mcp.json for Claude Code, .codex/config.toml for Codex) run. Nothing is installed globally.
Checks the installed plugin is the one just built: a same-version reinstall once left the previous plugin in the
tool store.
  pwsh -File tools/Install-Local.ps1 [-SkipBuild] [-GameDir '<game folder>'] [-AllowUncapturedSamplePaths:$false]
The catalog test reports uncaptured paths as SKIP so you can install the build that records them.
Pass -AllowUncapturedSamplePaths:$false to require the captures (docs/REFERENCE.md, "A new sample path").
Connected MCP servers may keep running: they keep the copy they started on, and new processes get the new build.
#>
param([switch]$SkipBuild, [string]$GameDir, [switch]$AllowUncapturedSamplePaths = $true)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$tools = Join-Path $root '.cache/tools'
if (Get-Process NuclearOption -ErrorAction SilentlyContinue) { throw 'Nuclear Option is running; close it first' }
if (-not $SkipBuild) {
    $buildArgs = @('-File', (Join-Path $root 'build/Build.ps1')) + ($GameDir ? @('-GameDir', $GameDir) : @()) + ($AllowUncapturedSamplePaths ? @('-AllowUncapturedSamplePaths') : @())
    pwsh @buildArgs
    if ($LASTEXITCODE -ne 0) { throw 'build failed' }
}

# A running MCP server holds the installed exe and DLLs, which Windows won't overwrite or delete but will rename: each held
# file moves aside into .old-<stamp> (the server keeps running on it), and a later install sweeps those once nothing holds them.
Get-ChildItem $tools -Directory -Filter '.old-*' -ErrorAction SilentlyContinue | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }
$aside = Join-Path $tools ".old-$(Get-Date -Format yyyyMMddHHmmss)"
foreach ($file in Get-ChildItem $tools -Recurse -File -ErrorAction SilentlyContinue) {
    $relative = [IO.Path]::GetRelativePath($tools, $file.FullName)
    if ($relative -like '.old-*') { continue }
    try { [IO.File]::Open($file.FullName, 'Open', 'ReadWrite', 'None').Dispose() }
    catch {
        $to = Join-Path $aside $relative
        New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
        Move-Item -LiteralPath $file.FullName -Destination $to
    }
}
dotnet tool uninstall --tool-path $tools NoAgenticFramework.Runner 2>&1 | Out-Null
if (Test-Path (Join-Path $tools '.store/noagenticframework.runner')) { throw 'the tool store survived the uninstall (is an MCP server holding it?)' }
# Only the package just built may be installed: the artifacts folder is the one source, at this version, so no other feed
# that carries a package of this name is asked.
$artifacts = Join-Path $root 'artifacts'
$version = (Select-Xml -LiteralPath (Join-Path $root 'src/NoAgenticFramework.Runner/NoAgenticFramework.Runner.csproj') -XPath '//Version').Node.InnerText
$config = Join-Path $artifacts 'local.nuget.config'
Set-Content -LiteralPath $config -Value "<configuration><packageSources><clear /><add key=`"local`" value=`"$([Security.SecurityElement]::Escape($artifacts))`" /></packageSources></configuration>"
dotnet tool install --tool-path $tools NoAgenticFramework.Runner --version $version --configfile $config | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'install failed' }
$built = (Get-FileHash (Join-Path $root 'src/NoAgenticFramework/bin/Release/netstandard2.1/NoAgenticFramework.dll')).Hash
$installed = (Get-ChildItem -Recurse (Join-Path $tools '.store') -Filter NoAgenticFramework.dll | Get-FileHash).Hash
if ($built -ne $installed) { throw "installed plugin $installed is not the built $built" }
"installed .cache/tools/no-agentic, plugin $($built.Substring(0, 12))"
