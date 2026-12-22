#Requires -Version 7
<#
Second integration test of the published agent on the real screen: a moving picture prevents dimming,
and neither windows nor notifications show above the black display. Waits until the computer is idle.
#>
param([string]$Exe = "$PSScriptRoot/../artifacts/x64/Pixelwright.exe", [int]$IdleSeconds = 20, [int]$MaxWaitSeconds = 300)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing.Common, System.Drawing.Primitives, System.Windows.Forms.Primitives, System.ComponentModel.Primitives @'
using System; using System.Drawing; using System.Windows.Forms; using System.Runtime.InteropServices;
public class Noise : Form {
  readonly Random r = new Random(1); readonly Bitmap b = new Bitmap(64, 36);
  public Noise() {
    FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; Location = new Point(200, 60); Size = new Size(640, 360); TopMost = true; ShowInTaskbar = false; DoubleBuffered = true;
    var t = new Timer { Interval = 33 };
    t.Tick += (s, e) => { for (int y = 0; y < 36; y++) for (int x = 0; x < 64; x++) b.SetPixel(x, y, Color.FromArgb(r.Next(256), r.Next(256), r.Next(256))); Invalidate(); };
    t.Start();
  }
  protected override bool ShowWithoutActivation { get { return true; } }
  protected override void OnPaint(PaintEventArgs e) { e.Graphics.DrawImage(b, 0, 0, Width, Height); }
}
public static class Native {
  [StructLayout(LayoutKind.Sequential)] struct LII { public uint cb, time; }
  [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LII i);
  public static double Idle() { var i = new LII { cb = 8 }; GetLastInputInfo(ref i); return unchecked((uint)Environment.TickCount - i.time) / 1000.0; }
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
$script:failed = 0
function Assert($ok, $what) { if ($ok) { "  ok    $what" } else { "  FAIL  $what"; $script:failed++ } }
function Pump($ms) { $e = [DateTime]::UtcNow.AddMilliseconds($ms); while ([DateTime]::UtcNow -lt $e) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 5 } }
function Wait-Log($pattern, $seconds) {
    $end = [DateTime]::UtcNow.AddSeconds($seconds)
    while ([DateTime]::UtcNow -lt $end) { Pump 50; if ((Test-Path $log) -and (Select-String $pattern $log -Quiet)) { return $true } }
    $false
}
# A program in another process that opens a window and sends notifications.
$intruder = @'
$f = New-Object Windows.Forms.Form -Property @{ TopMost = $true; Text = 'Pixelwright test'; BackColor = 'White'; Width = 500; Height = 300 }
$f.Show(); $f.Activate(); $f.TopMost = $false; $f.TopMost = $true; [Windows.Forms.Application]::DoEvents()
[void][Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
[void][Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom, ContentType = WindowsRuntime]
$app = '{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe'
$n = [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($app)
foreach ($s in '', " scenario='reminder'") {
  $x = New-Object Windows.Data.Xml.Dom.XmlDocument
  $x.LoadXml("<toast$s><visual><binding template='ToastGeneric'><text>Pixelwright test</text></binding></visual><actions><action content='OK' arguments='x'/></actions></toast>")
  $n.Show((New-Object Windows.UI.Notifications.ToastNotification $x))
}
$end = (Get-Date).AddSeconds(7); while ((Get-Date) -lt $end) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 20 }
[Windows.UI.Notifications.ToastNotificationManager]::History.Clear($app)
'@
try {
    $p = Start-Process $Exe '--background' -PassThru
    [void](Wait-Log 'displays:' 5); Pump 300
    Start-Process $Exe '--quit' -Wait
    $json = Get-Content "$data/settings.json" -Raw | ConvertFrom-Json
    $json.setupDone = $true; $json.notifications = $false
    foreach ($d in $json.displays) { $d.protected = $true }
    $json | ConvertTo-Json -Depth 5 | Set-Content "$data/settings.json"
    $video = [Noise]::new(); $video.Show()
    $script:agent = Start-Process $Exe '--background', '--test-timings', '--evidence' -PassThru
    'Moving picture'
    Assert (Wait-Log 'picture: motion Strong' 12) 'is recognised'
    Pump 6000
    Assert (-not (Select-String 'stage' $log -Quiet)) 'prevents dimming'
    $video.Close()
    'Still picture'
    Assert (Wait-Log 'stage Black' 26) 'turns black afterwards'
    $seen = @(Select-String 'screen check' $log).Count
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes("Add-Type -AssemblyName System.Windows.Forms`n$intruder"))
    $other = Start-Process powershell.exe '-NoProfile', '-EncodedCommand', $encoded -PassThru -NoNewWindow
    Pump 9500
    Assert (Select-String 'covering window' $log -Quiet) 'a window opening above is noticed'
    $checks = @(Select-String 'screen check: (\d+) of' $log | Select-Object -Skip $seen)
    $lit = @($checks | Where-Object { $_.Matches[0].Groups[1].Value -ne '0' })
    Assert ($checks.Count -ge 2 -and $lit.Count -eq 0) "window and notifications stay invisible ($($checks.Count) checks)"
    Assert ((Start-Process $Exe '--quit' -PassThru -Wait).ExitCode -eq 0) 'exits'
}
finally {
    if ($script:agent -and -not $script:agent.HasExited) { $script:agent.Kill() }
    $env:PIXELWRIGHT_DATA = $null
    '--- log'; Get-Content $log | Where-Object { $_ -notmatch 'probe:' }
    Remove-Item $data -Recurse -Force
}
if ($script:failed) { "$script:failed checks failed"; exit 1 } else { 'all checks passed' }
