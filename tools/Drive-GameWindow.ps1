<#
.SYNOPSIS
Clicks, key presses and recordings on a running Nuclear Option window, for checks the runner's own input can't make:
the full map (M), mod hotkeys, map clicks. Use it on a `launch --input` session or a joined client run with `--activate`, and only on a PC
nobody is using: it brings the game to the front and sends real mouse and keyboard input.

Take stills with `no-agentic call screenshot name=<name>`, the game's own frame. A capture of the screen, as `record`
makes, clips the game's highlights to white on a display with Windows HDR on.

.EXAMPLE
pwsh tools/Drive-GameWindow.ps1 -Action key -Key 0x4D            # M: open the full map
pwsh tools/Drive-GameWindow.ps1 -GamePid 1234 -Action key -Key 0x4D   # use the pid from launch when several windows are open
pwsh tools/Drive-GameWindow.ps1 -Action key -Key 0x32 -Shift     # Shift+2
pwsh tools/Drive-GameWindow.ps1 -Action click -X 560 -Y 200      # a click, in pixels from the window's top-left
pwsh tools/Drive-GameWindow.ps1 -Action click -X 560 -Y 200 -Right   # a right-click, such as a leaderboard player's menu
pwsh tools/Drive-GameWindow.ps1 -Action wheel -X 640 -Y 380 -Notches -4   # scroll: down zooms the map out, about its center
pwsh tools/Drive-GameWindow.ps1 -Action drag -X 500 -Y 600 -ToX 800 -ToY 450   # a left drag, which pans the full map
pwsh tools/Drive-GameWindow.ps1 -Action record -Seconds 12 -Out .cache/clips/take.mp4   # a video of the game window (needs ffmpeg)

Recording blocks for -Seconds, so start it in the background and drive the run (spawn, fly) while it captures.

Remote: copy this file to the other PC and run it in that PC's logged-in desktop through a scheduled task with /IT
(SSH sessions can't see a desktop), then scp the clip back. Give the game time to take each input: a click sent right
after a tool key can land before the tool is active.
#>
param(
    [Parameter(Mandatory)] [ValidateSet('click', 'drag', 'key', 'wheel', 'record')] [string]$Action,
    [int]$X = 0, [int]$Y = 0, [int]$ToX = 0, [int]$ToY = 0, [switch]$Right,
    [int]$Key = 0, [switch]$Shift,
    [int]$Notches = -3,
    [int]$Seconds = 10, [int]$Fps = 30,
    [string]$Out = '.cache/clips/take.mp4',
    [ValidateRange(1, 2147483647)] [int]$GamePid
)

Add-Type @'
using System; using System.Runtime.InteropServices;
public static class NoWindowInput {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder text, int count);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, UIntPtr e);
  [DllImport("user32.dll")] public static extern void keybd_event(byte k, byte s, uint f, UIntPtr e);
  [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint c, uint t);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
}
'@
[NoWindowInput]::SetProcessDPIAware() | Out-Null
function Get-GameWindow {
    $games = @(Get-Process NuclearOption -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 -and (!$GamePid -or $_.Id -eq $GamePid) })
    if (!$games.Count) { throw 'No matching Nuclear Option window. Check -GamePid against the pid from launch.' }
    if ($games.Count -gt 1) { throw "Several Nuclear Option windows are open. Pass -GamePid with one of: $($games.Id -join ', ')." }
    $games[0].MainWindowHandle
}
$window = Get-GameWindow
if ([NoWindowInput]::IsIconic($window)) { [NoWindowInput]::ShowWindow($window, 9) | Out-Null; Start-Sleep -Milliseconds 800 }

function Focus {
    # Windows only lets a background process take the foreground right after a key event; an Alt tap supplies one.
    [NoWindowInput]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
    [NoWindowInput]::SetForegroundWindow($window) | Out-Null
    [NoWindowInput]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 300
    if ([NoWindowInput]::GetForegroundWindow() -ne $window) { throw "Nuclear Option did not come to the front, so nothing was sent. A run refuses the game window's activations unless it was started with --activate or as launch --input." }
}

function Assert-GameForeground {
    $foreground = [NoWindowInput]::GetForegroundWindow()
    if ($foreground -ne $window) {
        $title = [System.Text.StringBuilder]::new(1024)
        [NoWindowInput]::GetWindowText($foreground, $title, $title.Capacity) | Out-Null
        throw "Cannot capture Nuclear Option: foreground window '$title' (handle $foreground) covers the game. Bring the game to the front and retry."
    }
}

$rect = New-Object NoWindowInput+RECT
[NoWindowInput]::GetWindowRect($window, [ref]$rect) | Out-Null
if ($Action -eq 'key') {
    Focus
    $scan = [byte][NoWindowInput]::MapVirtualKey($Key, 0)
    if ($Shift) { [NoWindowInput]::keybd_event(0x10, 0x2A, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60 }
    [NoWindowInput]::keybd_event([byte]$Key, $scan, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 120
    [NoWindowInput]::keybd_event([byte]$Key, $scan, 2, [UIntPtr]::Zero)
    if ($Shift) { Start-Sleep -Milliseconds 60; [NoWindowInput]::keybd_event(0x10, 0x2A, 2, [UIntPtr]::Zero) }
    Start-Sleep -Milliseconds 700
}
elseif ($Action -eq 'wheel') {
    Focus
    [NoWindowInput]::SetCursorPos($rect.L + $X, $rect.T + $Y) | Out-Null
    for ($i = 0; $i -lt [Math]::Abs($Notches); $i++) {
        [NoWindowInput]::mouse_event(0x800, 0, 0, [BitConverter]::ToUInt32([BitConverter]::GetBytes([int]([Math]::Sign($Notches) * 120)), 0), [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 120
    }
    Start-Sleep -Milliseconds 600
}
elseif ($Action -eq 'click') {
    Focus
    [NoWindowInput]::SetCursorPos($rect.L + $X, $rect.T + $Y) | Out-Null
    Start-Sleep -Milliseconds 150
    $down, $up = if ($Right) { 0x8, 0x10 } else { 0x2, 0x4 }
    [NoWindowInput]::mouse_event($down, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 80
    [NoWindowInput]::mouse_event($up, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 800
}
elseif ($Action -eq 'drag') {
    Focus
    [NoWindowInput]::SetCursorPos($rect.L + $X, $rect.T + $Y) | Out-Null
    Start-Sleep -Milliseconds 150
    [NoWindowInput]::mouse_event(0x2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 100
    # Relative moves in steps: the map pans on Rewired's mouse delta (DynamicMap.MapControls), which a cursor jump doesn't produce.
    for ($i = 0; $i -lt 20; $i++) {
        $dx = [int](($ToX - $X) * ($i + 1) / 20) - [int](($ToX - $X) * $i / 20)
        $dy = [int](($ToY - $Y) * ($i + 1) / 20) - [int](($ToY - $Y) * $i / 20)
        [NoWindowInput]::mouse_event(0x1, [BitConverter]::ToUInt32([BitConverter]::GetBytes($dx), 0), [BitConverter]::ToUInt32([BitConverter]::GetBytes($dy), 0), 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 30
    }
    [NoWindowInput]::mouse_event(0x4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 600
}
elseif ($Action -eq 'record') {
    if (-not (Get-Command ffmpeg -ErrorAction SilentlyContinue)) { throw 'record needs ffmpeg on PATH.' }
    # A capture of a background window freezes on its last frame, so the game must be in front for the whole take.
    Focus
    # The client area (no title bar or borders) gives the game's own even-sized resolution, which libx264 requires.
    $client = New-Object NoWindowInput+RECT
    [NoWindowInput]::GetClientRect($window, [ref]$client) | Out-Null
    $origin = New-Object NoWindowInput+POINT
    [NoWindowInput]::ClientToScreen($window, [ref]$origin) | Out-Null
    $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
    New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
    # gdigrab's window mode (-i title=...) returned stale frames from the game; a desktop region over the window is live.
    Assert-GameForeground
    ffmpeg -y -loglevel error -f gdigrab -framerate $Fps -offset_x $origin.X -offset_y $origin.Y `
        -video_size "$($client.R)x$($client.B)" -t $Seconds -i desktop `
        -c:v libx264 -preset veryfast -crf 23 -pix_fmt yuv420p $path
    if ($LASTEXITCODE -ne 0) { throw "ffmpeg failed with exit code $LASTEXITCODE." }
    "$path $($client.R)x$($client.B) ${Seconds}s"
}
