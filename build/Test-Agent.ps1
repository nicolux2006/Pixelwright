#Requires -Version 7
<#
Integration test of the published agent on the real screen, with short times and its own data
folder. The display turns dark for some seconds several times. Waits until nobody has used the
computer for a while. The test uses the keys F23 and F24, which no program reacts to.
#>
param([string]$Exe = "$PSScriptRoot/../artifacts/x64/Pixelwright.exe", [int]$IdleSeconds = 45, [int]$MaxWaitSeconds = 420)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Native {
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, int data, IntPtr extra);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [StructLayout(LayoutKind.Sequential)] struct LII { public uint cb, time; }
  [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LII i);
  public static double Idle() { var i = new LII { cb = 8 }; GetLastInputInfo(ref i); return unchecked((uint)Environment.TickCount - i.time) / 1000.0; }
  [StructLayout(LayoutKind.Sequential)] struct CI { public int cb, flags; public IntPtr cursor; public int x, y; }
  [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CI i);
  public static bool PointerVisible() { var i = new CI { cb = Marshal.SizeOf<CI>() }; GetCursorInfo(ref i); return i.flags == 1 && i.cursor != IntPtr.Zero; }
}
'@
$waited = [Diagnostics.Stopwatch]::StartNew()
while ([Native]::Idle() -lt $IdleSeconds) {
    if ($waited.Elapsed.TotalSeconds -gt $MaxWaitSeconds) { 'SKIPPED: the computer is in use'; exit 2 }
    Start-Sleep 1
}

$data = Join-Path ([IO.Path]::GetTempPath()) "pixelwright-test-$PID"
New-Item -ItemType Directory $data | Out-Null
$env:PIXELWRIGHT_DATA = $data
$log = Join-Path $data 'pixelwright.log'
$settings = Join-Path $data 'settings.json'
$script:failed = 0
function Assert($ok, $what) { if ($ok) { "  ok    $what" } else { "  FAIL  $what"; $script:failed++ } }
function Get-Log { if (Test-Path $log) { @(Get-Content $log) } else { @() } }
function Wait-Log($pattern, $seconds) {
    $end = [DateTime]::UtcNow.AddSeconds($seconds)
    while ([DateTime]::UtcNow -lt $end) {
        [Windows.Forms.Application]::DoEvents()
        if (@(Get-Log | Select-Object -Skip $script:mark | Select-String $pattern).Count) { return $true }
        Start-Sleep -Milliseconds 40
    }
    $false
}
function Set-Mark { $script:mark = (Get-Log).Count }
function Press($key) { [Native]::keybd_event($key, 0, 0, 0); Start-Sleep -Milliseconds 30; [Native]::keybd_event($key, 0, 2, 0) }
function Pump($ms) { $e = [DateTime]::UtcNow.AddMilliseconds($ms); while ([DateTime]::UtcNow -lt $e) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 10 } }
function Start-Agent([string[]]$arguments) { $script:agent = Start-Process $Exe (@('--background') + $arguments) -PassThru }
function Stop-Agent { (Start-Process $Exe '--quit' -PassThru -Wait).ExitCode }

try {
    Set-Mark
    'Displays'
    Start-Agent
    [void](Wait-Log 'displays:' 5); Start-Sleep -Milliseconds 300
    Assert ((Stop-Agent) -eq 0) 'exits when asked to'
    Assert (-not (Get-Log | Select-String 'stage')) 'nothing happens before the setup is finished'
    $json = Get-Content $settings -Raw | ConvertFrom-Json
    $json.setupDone = $true; $json.notifications = $false
    foreach ($d in $json.displays) { $d.protected = $true }
    $json | ConvertTo-Json -Depth 5 | Set-Content $settings

    # Stands for the program that must not receive the first key.
    $form = [Windows.Forms.Form]@{ Text = 'Pixelwright test'; Width = 260; Height = 120; TopMost = $true; KeyPreview = $true }
    $script:keys = @()
    $form.add_KeyDown({ $script:keys += $_.KeyCode.ToString() })
    # Windows lets only the program that got the last input come to the front.
    Press 0x87
    $form.Show(); $form.Activate(); Pump 300; [void][Native]::SetForegroundWindow($form.Handle)
    Press 0x86; Pump 200
    Assert ($script:keys -contains 'F23') 'test window receives keys'

    'Dim and black'
    Set-Mark
    Start-Agent '--test-timings', '--evidence'
    Assert (Wait-Log 'stage Dim' 12) 'dims'
    Assert (Wait-Log 'stage Black' 14) 'turns black'
    Assert (Wait-Log 'screen check: 0 of' 6) 'every pixel is black'
    Assert (-not [Native]::PointerVisible()) 'mouse pointer is hidden'
    $script:keys = @()
    # A bump against the desk.
    1..6 | ForEach-Object { [Native]::mouse_event(1, 2 * ($_ % 2) - 1, 0, 0, 0); Start-Sleep -Milliseconds 30 }
    Pump 300
    Assert (-not (Get-Log | Select-Object -Skip $script:mark | Select-String 'awake')) 'tiny mouse movements do not wake'
    Press 0x87
    Assert (Wait-Log 'awake after input' 3) 'a key wakes'
    Pump 200
    $line = "$(Get-Log | Select-String 'awake after input' | Select-Object -Last 1)"
    $line -match ', (\d+) ms' | Out-Null
    Assert ([int]$Matches[1] -lt 100) "wakes in less than 100 ms ($($Matches[1]) ms)"
    Assert ($script:keys.Count -eq 0) 'the first key does not reach the program below'
    Assert ([Native]::GetForegroundWindow() -eq $form.Handle) 'the program below has the focus again'
    Press 0x86; Pump 200
    Assert ("$script:keys" -eq 'F23') 'the second key does'

    'Dimmed only'
    Set-Mark
    Assert (Wait-Log 'stage Dim' 12) 'dims again'
    $script:keys = @()
    Pump 300; Press 0x87
    Assert (Wait-Log 'awake after input' 3) 'a key wakes'
    Pump 200
    Assert ("$script:keys" -eq 'F24') 'while dimmed the key arrives'
    Assert ((Stop-Agent) -eq 0) 'exits'

    'Emergency exit'
    Set-Mark
    Start-Agent '--test-timings', '--test-hang', '--black'
    Assert (Wait-Log 'test: hanging now' 5) 'program hangs while black'
    Assert (Wait-Log 'rescue: .* ending the process' 12) 'rescue notices it'
    Assert ($script:agent.WaitForExit(2000)) 'process has ended and the display is free'
    $form.Close()
}
finally {
    if ($script:agent -and -not $script:agent.HasExited) { $script:agent.Kill() }
    $env:PIXELWRIGHT_DATA = $null
    '--- log'; Get-Log | ForEach-Object { $_ }
    Remove-Item $data -Recurse -Force
}
if ($script:failed) { "$script:failed checks failed"; exit 1 } else { 'all checks passed' }
