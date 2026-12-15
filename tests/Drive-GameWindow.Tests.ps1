$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot '../tools/Drive-GameWindow.ps1'
$tokens = $null
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($source, [ref]$tokens, [ref]$errors)
if ($errors.Count) { throw ($errors -join [Environment]::NewLine) }
$guard = $ast.Find({ param($node)
    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Assert-GameForeground'
}, $true)
if (-not $guard) { throw 'Missing capture foreground check.' }
Invoke-Expression $guard.Extent.Text

# Simulate user32 without changing focus or capturing the desktop.
Add-Type @'
using System;
using System.Text;
public static class NoWindowInput {
    public static IntPtr Foreground;
    public static IntPtr GetForegroundWindow() => Foreground;
    public static int GetWindowText(IntPtr h, StringBuilder text, int count) {
        text.Append("Covering editor");
        return text.Length;
    }
}
'@
$window = [IntPtr]123
[NoWindowInput]::Foreground = $window
Assert-GameForeground
'PASS capture accepts the game in the foreground'
[NoWindowInput]::Foreground = [IntPtr]456
$failure = $null
try { Assert-GameForeground } catch { $failure = $_.Exception.Message }
$expected = "Cannot capture Nuclear Option: foreground window 'Covering editor' (handle 456) covers the game. Bring the game to the front and retry."
if ($failure -ne $expected) { throw "Expected covering window refusal, got: $failure" }
'PASS capture refuses another foreground window and names its title and handle'

$assignment = $ast.Find({ param($node)
    $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and $node.Left.Extent.Text -eq '$path'
}, $true)
Push-Location $PSScriptRoot
try {
    $Out = 'clips/take.mp4'
    Invoke-Expression $assignment.Extent.Text
    $expected = Join-Path $PSScriptRoot 'clips/take.mp4'
    if ($path -ne $expected) { throw "Expected recording path '$expected', got '$path'" }
    'PASS relative -Out follows the PowerShell location'
} finally { Pop-Location }
