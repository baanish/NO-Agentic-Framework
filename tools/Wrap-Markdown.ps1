<#
Hard-wraps the prose of the modding skill's Markdown at a column, so an agent harness that cuts long lines
reads all of it. The rendered output stays the same.
  pwsh -File tools/Wrap-Markdown.ps1                           every .md under skills/nuclear-option-modding
  pwsh -File tools/Wrap-Markdown.ps1 -Path <file or folder>    other Markdown
Only a paragraph, list item or block quote line longer than -Width is split, at a space outside a code span, a
link destination or an autolink, and never where the next line would start a new block (a list marker, a
heading, a table row, a fence). Front matter, fenced code, tables, headings, HTML and link reference definitions
are left as they are. Running it again changes nothing.
#>
param(
    [string[]]$Path = @(Join-Path (Split-Path -Parent $PSScriptRoot) 'skills/nuclear-option-modding'),
    [int]$Width = 100
)
$ErrorActionPreference = 'Stop'
$blockStart = '^(?:[-*+](?:[ ]|$)|\d{1,9}[.)](?:[ ]|$)|#|>|\||=+[ ]*$|-+[ ]*$|`{3}|~{3}|<|\[[^\]]*\]:)'
$keep = '^[ ]*(?:#|\||<|\[[^\]]+\]:)'

function Get-BreakPoints([string]$text) {
    $points = [System.Collections.Generic.List[int]]::new()
    $i = 0
    while ($i -lt $text.Length) {
        $c = $text[$i]
        if ($c -eq '\') { $i += 2; continue }
        if ($c -eq '`') {
            $run = 0
            while ($i + $run -lt $text.Length -and $text[$i + $run] -eq '`') { $run++ }
            $close = [regex]::Match($text.Substring($i + $run), '(?<!`)`{' + $run + '}(?!`)')
            $i += $run
            if ($close.Success) { $i += $close.Index + $run }
            continue
        }
        if ($c -eq ']' -and $i + 1 -lt $text.Length -and $text[$i + 1] -eq '(') {
            $end = $text.IndexOf(')', $i)
            if ($end -gt 0) { $i = $end + 1; continue }
        }
        if ($c -eq '<' -and $i + 1 -lt $text.Length -and $text[$i + 1] -ne ' ') {
            $end = $text.IndexOf('>', $i)
            if ($end -gt 0) { $i = $end + 1; continue }
        }
        if ($c -eq ' ' -and $i -gt 0 -and $text[$i - 1] -ne ' ' -and $i + 1 -lt $text.Length -and $text[$i + 1] -ne ' ' -and
            $text.Substring($i + 1) -notmatch $blockStart) {
            $points.Add($i)
        }
        $i++
    }
    $points
}

function Split-ProseLine([string]$line) {
    $m = [regex]::Match($line, '^((?:[ ]*>[ ]?)*)([ ]*(?:(?:[-*+]|\d{1,9}[.)])[ ]+(?:\[[ xX]\][ ]+)?)?)')
    $prefix = $m.Value
    $indent = $m.Groups[1].Value + (' ' * $m.Groups[2].Value.Length)
    $text = $line.Substring($prefix.Length)
    $points = @(Get-BreakPoints $text)
    $start = 0
    $lines = [System.Collections.Generic.List[string]]::new()
    while ($prefix.Length + $text.Length - $start -gt $Width) {
        $later = @($points | Where-Object { $_ -gt $start })
        if (-not $later) { break }
        $fit = @($later | Where-Object { $prefix.Length + $_ - $start -le $Width })
        $at = if ($fit) { $fit[-1] } else { $later[0] }
        $lines.Add($prefix + $text.Substring($start, $at - $start))
        $start = $at + 1
        $prefix = $indent
    }
    $lines.Add($prefix + $text.Substring($start))
    $lines
}

$files = foreach ($p in $Path) {
    if (Test-Path -LiteralPath $p -PathType Container) { Get-ChildItem -LiteralPath $p -Recurse -Filter *.md -File }
    else { Get-Item -LiteralPath $p }
}
foreach ($file in $files) {
    $raw = [IO.File]::ReadAllText($file.FullName)
    $nl = if ($raw.Contains("`r`n")) { "`r`n" } else { "`n" }
    $out = [System.Collections.Generic.List[string]]::new()
    $fence = $null
    $frontMatter = $false
    $n = 0
    foreach ($line in $raw -split '\r?\n') {
        $n++
        if ($n -eq 1 -and $line -eq '---') { $frontMatter = $true; $out.Add($line); continue }
        if ($frontMatter) { if ($line -eq '---') { $frontMatter = $false }; $out.Add($line); continue }
        $f = [regex]::Match($line, '^(?:[ ]*>[ ]?)*[ ]*(`{3,}|~{3,})')
        if ($fence) {
            if ($f.Success -and $f.Groups[1].Value[0] -eq $fence[0] -and $f.Groups[1].Value.Length -ge $fence.Length) { $fence = $null }
            $out.Add($line); continue
        }
        if ($f.Success) { $fence = $f.Groups[1].Value; $out.Add($line); continue }
        if ($line.Length -le $Width -or $line -match $keep) { $out.Add($line); continue }
        $out.AddRange([string[]](Split-ProseLine $line))
    }
    $wrapped = $out -join $nl
    if ($wrapped -ne $raw) {
        [IO.File]::WriteAllText($file.FullName, $wrapped, [Text.UTF8Encoding]::new($false))
        Write-Host "wrapped $($file.FullName)"
    }
}
