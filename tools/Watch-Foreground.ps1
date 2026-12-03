<#
.SYNOPSIS
Prints every change of the Windows foreground window with its process, for a set time, and says at the end whether
Nuclear Option ever held it. It only reads the foreground and never sets it, so a person can check that a run left
their window in front the whole time.

.EXAMPLE
pwsh tools/Watch-Foreground.ps1 -Seconds 180     # start it, click into the window to keep in front, then start the run

Exit code 1 when a poll saw Nuclear Option in the foreground, else 0. A poll can miss a grab shorter than its interval;
run.json's focus.foreground lists every change Windows reports, however short.
#>
param(
    [int]$Seconds = 180,
    [int]$PollMs = 5
)

Add-Type @'
using System; using System.Runtime.InteropServices;
public static class ForegroundRead {
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
}
'@

$clock = [Diagnostics.Stopwatch]::StartNew()
$last = $null
$gameHeld = $false
while ($clock.Elapsed.TotalSeconds -lt $Seconds) {
    $window = [ForegroundRead]::GetForegroundWindow()
    if ($window -ne $last) {
        $last = $window
        [uint32]$processId = 0
        [ForegroundRead]::GetWindowThreadProcessId($window, [ref]$processId) | Out-Null
        $name = if ($processId -eq 0) { 'none' } else { (Get-Process -Id $processId -ErrorAction SilentlyContinue).ProcessName }
        if ($name -eq 'NuclearOption') { $gameHeld = $true }
        '{0,8:N3} s  {1}  pid {2}' -f $clock.Elapsed.TotalSeconds, $name, $processId
    }

    Start-Sleep -Milliseconds $PollMs
}

if ($gameHeld) {
    'A poll saw Nuclear Option in the foreground'
    exit 1
}

"No poll (every $PollMs ms) saw Nuclear Option in the foreground; run.json's focus.foreground has every change"
