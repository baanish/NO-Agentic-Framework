<#
Copies the modding skill in this repo (skills/nuclear-option-modding) to where a coding agent looks for skills.
  pwsh -File tools/Install-Skill.ps1                          for you, in every project: each agent found on this PC
  pwsh -File tools/Install-Skill.ps1 -Agent claude            only Claude Code (~/.claude/skills)
  pwsh -File tools/Install-Skill.ps1 -Agent agents            only the shared folder (~/.agents/skills: Codex, Gemini CLI, Cursor, OpenCode, Pi and others)
  pwsh -File tools/Install-Skill.ps1 -Project <mod repo>      into one mod's repo instead (.claude/skills and .agents/skills there)
  pwsh -File tools/Install-Skill.ps1 -Path <skills folder>    into a skills folder you name, for an agent this script doesn't know
Each copy holds a .installed-by-no-agentic marker naming this installer and the commit it copied, and no path, since a
-Project copy travels with that repo. Run the script again after pulling this repo to update the copies: it replaces a
nuclear-option-modding folder only when that marker is in it, and refuses any other folder of that name (a copy made by
hand or managed by another tool) unless you pass -Force. It never installs into a checkout of this repo, by a link, a SUBST drive or any other path.
docs/INSTALL-SKILL.md is the guide for a person.
#>
param(
    [ValidateSet('auto', 'claude', 'agents', 'all')][string]$Agent = 'auto',
    [string]$Project,
    [string]$Path,
    [switch]$Force
)
$ErrorActionPreference = 'Stop'
$name = 'nuclear-option-modding'
$marker = '.installed-by-no-agentic'
$root = Split-Path -Parent $PSScriptRoot
$source = Join-Path $root "skills/$name"
if (-not (Test-Path -LiteralPath (Join-Path $source 'SKILL.md'))) { throw "no skill at $source" }
if ($Project -and $Path) { throw 'use -Project or -Path, not both' }
if ($Path -and $PSBoundParameters.ContainsKey('Agent')) { throw 'use -Agent or -Path, not both: -Path names the one folder to install into' }
if ($Path -and (Split-Path -Leaf $Path.TrimEnd('/', '\')) -eq $name) {
    throw "-Path $Path ends in $name, so the skill would land one level too deep; pass the skills folder that will hold it ($(Split-Path -Parent $Path.TrimEnd('/', '\')))"
}
if ($Project -and -not (Test-Path -LiteralPath $Project -PathType Container)) { throw "-Project $Project is not a folder" }

# Claude Code reads only its own folder; Codex, Gemini CLI, Cursor, OpenCode, Pi and others read the shared .agents/skills.
$base = $Project ? (Resolve-Path -LiteralPath $Project).Path : $HOME
$folders = [ordered]@{ claude = (Join-Path $base '.claude/skills'); agents = (Join-Path $base '.agents/skills') }
if ($Path) {
    $targets = @($Path)
} elseif ($Agent -in 'claude', 'agents') {
    $targets = @($folders[$Agent])
} elseif ($Agent -eq 'all' -or $Project) {
    $targets = @($folders.Values)
} else {
    # For you, in every project: only the agents whose own folder is on this PC, so no agent's folder appears from nothing.
    $shared = '.agents', '.codex', '.gemini', '.cursor', '.config/opencode', '.pi' | Where-Object { Test-Path -LiteralPath (Join-Path $HOME $_) }
    $targets = @()
    if (Test-Path -LiteralPath (Join-Path $HOME '.claude')) { $targets += $folders.claude }
    if ($shared) { $targets += $folders.agents }
    if (-not $targets) {
        throw "found no agent folder under $HOME (.claude, .agents, .codex, .gemini, .cursor, .config/opencode, .pi). Name one with -Agent claude or -Agent agents, or pass -Path <your agent's skills folder>; docs/INSTALL-SKILL.md lists where each agent looks."
    }
}

# The folder a path names on disk: walked from its root, each segment that exists and is a link (junction or symbolic link)
# is replaced by its final target, so a link anywhere along the path leads where the files really are.
function Resolve-RealPath([string]$path) {
    $full = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($path))
    $real = [IO.Path]::GetPathRoot($full)
    foreach ($segment in $full.Substring($real.Length).Split([char[]]'/\', [StringSplitOptions]::RemoveEmptyEntries)) {
        $real = Join-Path $real $segment
        $item = (Test-Path -LiteralPath $real) ? (Get-Item -LiteralPath $real -Force) : $null
        if ($item.LinkType) { $real = $item.ResolveLinkTarget($true).FullName }
    }
    # A drive root keeps its separator: D: alone would name the current folder on that drive.
    $real.Length -gt [IO.Path]::GetPathRoot($real).Length ? $real.TrimEnd('/', '\') : $real
}

$commit = $null
try { $commit = git -C $root rev-parse HEAD 2>$null } catch { }
$stamp = 'installer=NO-Agentic-Framework tools/Install-Skill.ps1', "commit=$($commit ?? 'unknown')"
$checkout = Resolve-RealPath $root
foreach ($skills in $targets) {
    # Replacing a copy deletes it first, so a target in this checkout (its own skills folder above all) would delete the source.
    $full = Resolve-RealPath $skills
    if ($full -eq $checkout -or $full.StartsWith($checkout + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "$skills is inside this checkout ($root), where the skill's source lives; install into an agent's skills folder or another repo"
    }
    # A SUBST drive or a network path onto a checkout is no link, so a checkout is also known by its files, by any path.
    for ($dir = $full; $dir; $dir = [IO.Path]::GetDirectoryName($dir)) {
        if ((Test-Path -LiteralPath (Join-Path $dir 'tools/Install-Skill.ps1')) -and (Test-Path -LiteralPath (Join-Path $dir "skills/$name/SKILL.md"))) {
            throw "$skills is inside a checkout of this repo ($dir), where the skill's source lives; install into an agent's skills folder or another repo"
        }
    }
    $to = Join-Path $full $name
    if (Test-Path -LiteralPath $to) {
        if ((Get-Item -LiteralPath $to -Force).LinkType) { throw "$to is a link to another folder, so something else manages it; update it there" }
        if (-not $Force -and -not (Test-Path -LiteralPath (Join-Path $to $marker))) {
            throw "$to was not installed by this script (no $marker in it), so it is left alone. Move it away and run again, or pass -Force to replace it"
        }
        Remove-Item -LiteralPath $to -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $full | Out-Null
    Copy-Item -LiteralPath $source -Destination $to -Recurse
    Set-Content -LiteralPath (Join-Path $to $marker) -Value $stamp
    "installed $to"
}
"Start a new agent session to load it. The skill's entry file is SKILL.md; this repo's checkout is where its scripts and the framework's docs live: $root"
