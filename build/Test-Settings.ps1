#Requires -Version 7
<#
Test of the settings window and the first setup through Windows UI Automation, with its own data
folder. Takes a picture of every page. Waits until nobody has used the computer for a while,
because the window comes to the front and the preview turns the display dark.
#>
param([string]$Exe = "$PSScriptRoot/../artifacts/x64/Pixelwright.exe", [string]$Pictures = "$PSScriptRoot/../artifacts/pictures", [string]$Language = 'de', [ValidateSet('', 'light', 'dark')][string]$Theme = '',
    [int]$IdleSeconds = 20, [int]$MaxWaitSeconds = 420)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Ui {
  [StructLayout(LayoutKind.Sequential)] struct LII { public uint cb, time; }
  [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LII i);
  public static double Idle() { var i = new LII { cb = 8 }; GetLastInputInfo(ref i); return unchecked((uint)Environment.TickCount - i.time) / 1000.0; }
  [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
  [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
  public static void Keys(params byte[] keys) { foreach (var k in keys) keybd_event(k, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(60); Array.Reverse(keys); foreach (var k in keys) keybd_event(k, 0, 2, IntPtr.Zero); }
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr c);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
  public static int[] Size(IntPtr h) { GetWindowRect(h, out var r); return new[] { r.R - r.L, r.B - r.T }; }
}
'@
[void][Ui]::SetProcessDpiAwarenessContext(-4)
$waited = [Diagnostics.Stopwatch]::StartNew()
while ([Ui]::Idle() -lt $IdleSeconds) {
    if ($waited.Elapsed.TotalSeconds -gt $MaxWaitSeconds) { 'SKIPPED: the computer is in use'; exit 2 }
    Start-Sleep 1
}
New-Item -ItemType Directory -Force $Pictures | Out-Null
$data = Join-Path ([IO.Path]::GetTempPath()) "pixelwright-ui-$PID"
New-Item -ItemType Directory $data | Out-Null
$env:PIXELWRIGHT_DATA = $data
@{ language = $Language; theme = $Theme } | ConvertTo-Json | Set-Content "$data\settings.json"
$script:failed = 0
function Assert($ok, $what) { if ($ok) { "  ok    $what" } else { "  FAIL  $what"; $script:failed++ } }
function Until([scriptblock]$check, $seconds = 4) {
    $end = [DateTime]::UtcNow.AddSeconds($seconds)
    while ([DateTime]::UtcNow -lt $end) { if (& $check) { return $true }; Start-Sleep -Milliseconds 50 }
    $false
}
function Read-Settings { try { Get-Content "$data\settings.json" -Raw | ConvertFrom-Json } catch { $null } }
$A = [Windows.Automation.AutomationElement]; $T = [Windows.Automation.TreeScope]
function Find($id) { $script:root.FindFirst($T::Descendants, [Windows.Automation.PropertyCondition]::new($A::AutomationIdProperty, $id)) }
function Get-Of($type) { $script:root.FindAll($T::Descendants, [Windows.Automation.PropertyCondition]::new($A::ControlTypeProperty, [Windows.Automation.ControlType]::$type)) }
function Press($e) { $e.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Switch-It($e) { $e.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle() }
function Save-Picture($name, $window = $script:window) {
    Start-Sleep -Milliseconds 450
    $size = [Ui]::Size($window)
    $bitmap = [Drawing.Bitmap]::new($size[0], $size[1])
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $dc = $graphics.GetHdc()
    [void][Ui]::PrintWindow($window, $dc, 2)
    $graphics.ReleaseHdc($dc); $graphics.Dispose()
    $bitmap.Save((Join-Path (Resolve-Path $Pictures) "$name-$Language.png")); $bitmap.Dispose()
}
function Get-Settings { Get-Process Pixelwright.Settings -ErrorAction Ignore | Where-Object Path -eq (Join-Path (Split-Path $Exe) 'Settings\Pixelwright.Settings.exe') }
# Everything that can be operated needs a name for screen readers.
function Get-Nameless {
    foreach ($type in 'Button', 'ComboBox', 'Slider', 'Edit', 'Hyperlink') { foreach ($e in Get-Of $type) { if (-not $e.Current.Name -and $e.Current.IsKeyboardFocusable -and -not $e.Current.IsOffscreen) { "$type '$($e.Current.AutomationId)'" } } }
}
function Open-Window {
    # Windows lets only the program that got the last input open a window in front.
    [Ui]::Keys(0x87)
    $clock = [Diagnostics.Stopwatch]::StartNew()
    Start-Process $Exe
    $ok = Until { $p = Get-Settings; if ($p) { $p.Refresh(); $script:window = $p.MainWindowHandle }; $p -and $script:window -ne 0 } 10
    if (-not $ok) { throw 'no window' }
    $script:root = $A::FromHandle($script:window)
    [void](Until { (Get-Of 'Button').Count -gt 3 } 5)
    $clock.ElapsedMilliseconds
}

$Exe = (Resolve-Path $Exe).Path
try {
    'Setup'
    "  usable after $(Open-Window) ms (first start, agent included)"
    Assert ($A::FocusedElement.Current.AutomationId -eq 'NextButton') 'Enter continues instead of skipping'
    foreach ($step in 1..5) {
        Save-Picture "setup$step"
        $nameless = @(Get-Nameless); Assert (-not $nameless.Count) "step ${step}: everything has a name $nameless"
        if ($step -eq 2) {
            $switch = @(Get-Of 'Button' | Where-Object { $_.GetSupportedPatterns().Id -contains [Windows.Automation.TogglePattern]::Pattern.Id })[0]
            Switch-It $switch
            Assert (Until { @((Read-Settings).displays | Where-Object protected).Count -gt 0 }) 'the choice of a display is saved'
        }
        if ($step -eq 3) {
            Press (Find 'PreviewButton')
            Assert (Until { Select-String 'stage Black' "$data\pixelwright.log" -Quiet } 6) 'preview turns black before the setup is finished'
            Assert (Until { Select-String 'stage None' "$data\pixelwright.log" -Quiet } 8) 'preview ends by itself'
        }
        if ($step -lt 5) { Press (Find 'NextButton'); Start-Sleep -Milliseconds 200 }
    }
    Assert (-not (Read-Settings).setupDone) 'nothing is protected before the end'
    Press (Find 'NextButton')
    Assert (Until { (Read-Settings).setupDone }) 'setup finishes'
    $now = Read-Settings
    Assert ($now.autoUpdate -and $now.notifications -and (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run').'Pixelwright.Test') 'updates, notifications and autostart are on by default'
    [void](Until { Find 'BlackButton' })

    'Pages'
    foreach ($page in 0..6) {
        $items = @(Get-Of 'ListItem' | Where-Object { $_.Current.ClassName -match 'NavigationViewItem' })
        $items[$page].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Save-Picture "page$($page + 1)"
        $nameless = @(Get-Nameless); Assert (-not $nameless.Count) "page $($page + 1) ($($items[$page].Current.Name)): everything has a name $nameless"
        if ($page -eq 1) {
            (Find 'DimBrightness').GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).SetValue(45)
            Assert (Until { (Read-Settings).protection.dimBrightness -eq 45 }) 'slider is saved'
            Switch-It (Find 'DimEnabled'); Assert (Until { -not (Read-Settings).protection.dimEnabled }) 'switch is saved'
            Assert (Until { -not (Find 'DimSeconds').Current.IsEnabled }) 'its time is disabled as well'
        }
        if ($page -eq 1) {
            # Function key without a key on the keyboard, so nothing else reacts to it.
            $button = Find 'HotkeyButton'
            $button.SetFocus(); Press $button; Start-Sleep -Milliseconds 200
            if ([Ui]::GetForegroundWindow() -eq $script:window) {
                [Ui]::Keys(0x11, 0x12, 0x86)
                Assert (Until { $h = (Read-Settings).blackHotkey; $h.modifiers -eq 3 -and $h.key -eq 0x86 }) 'hotkey is recorded'
                $script:root.FindAll($T::Descendants, [Windows.Automation.PropertyCondition]::new($A::IsScrollPatternAvailableProperty, $true)) |
                    ForEach-Object { $_.GetCurrentPattern([Windows.Automation.ScrollPattern]::Pattern) } | Where-Object { $_.Current.VerticallyScrollable } |
                    ForEach-Object { $_.SetScrollPercent(-1, 55); Save-Picture 'page2-middle'; $_.SetScrollPercent(-1, 100) }
                Save-Picture 'page2-end'
                $before = @(Select-String 'stage Black' "$data\pixelwright.log").Count
                [Ui]::Keys(0x11, 0x12, 0x86)
                Assert (Until { @(Select-String 'stage Black' "$data\pixelwright.log").Count -gt $before }) 'hotkey turns black'
                Start-Sleep -Milliseconds 1500; [Ui]::Keys(0x87)
                Assert (Until { (Get-Content "$data\pixelwright.log" -Tail 6) -match 'awake after' }) 'a key wakes it'
            }
            else { Assert $false 'the window is in front (hotkey not tested)' }
        }
        if ($page -eq 2) {
            Press (@(Get-Of 'Button' | Where-Object { $_.Current.Name -in 'Identifizieren', 'Identify' })[0])
            Assert (Until { $script:sign = [Ui]::FindWindow('PixelwrightNumber', $null); $script:sign -ne 0 }) 'number is shown'
            Save-Picture 'number' $script:sign
            Assert (Until { [Ui]::FindWindow('PixelwrightNumber', $null) -eq 0 } 6) 'number disappears'
        }
        if ($page -eq 5) {
            foreach ($choice in 2, 1) {
                $box = Find 'ThemeBox'
                $box.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); Start-Sleep -Milliseconds 300
                $items = $box.FindAll($T::Descendants, [Windows.Automation.PropertyCondition]::new($A::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem))
                $items[$choice].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
                $wanted = ('', 'light', 'dark')[$choice]
                Assert (Until { (Read-Settings).theme -eq $wanted }) "appearance $wanted is saved"
                Save-Picture "page6-$wanted"
            }
        }
        if ($page -eq 6) {
            Press (Find 'Check')
            Assert (Until { Select-String 'update check: ' "$data\pixelwright.log" -Quiet } 20) 'manual update check answers'
            "        $((Select-String 'update check' "$data\pixelwright.log" | Select-Object -Last 1).Line)"
            Save-Picture 'page7-checked'
        }
        if ($page -eq 3) {
            $edit = @(Get-Of 'Edit')[0]
            $edit.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('C:\Games\Test.exe')
            Press (@(Get-Of 'Button' | Where-Object { $_.Current.Name -in 'Hinzufügen', 'Add' })[0])
            Assert (Until { (Read-Settings).exceptions -contains 'Test.exe' }) 'exception is saved by its file name'
            Save-Picture 'page4-filled'
            $transform = $script:root.GetCurrentPattern([Windows.Automation.TransformPattern]::Pattern)
            $size = [Ui]::Size($script:window)
            $transform.Resize(540, 700); Save-Picture 'page4-narrow'; $transform.Resize($size[0], $size[1])
            Start-Sleep -Milliseconds 300
        }
    }

    'Window and agent'
    $script:root.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    Assert (Until { -not (Get-Settings) } 5) 'the settings program ends with its window'
    $agents = @(Get-Process Pixelwright -ErrorAction Ignore | Where-Object Path -eq $Exe).Count
    # One measurement varies too much with whatever else the computer does.
    $times = foreach ($i in 1..5) {
        if ($i -gt 1) { $script:root.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close(); [void](Until { -not (Get-Settings) } 5) }
        Open-Window
    }
    Assert (($times | Sort-Object)[2] -lt 1000) "usable in less than a second, median of: $times ms (agent running)"
    Assert (@(Get-Process Pixelwright | Where-Object Path -eq $Exe).Count -eq $agents) 'no second agent'
    Assert (Until { Find 'BlackButton' }) 'the finished setup does not come back'
}
catch { "  FAIL  $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))"; $script:failed++ }
finally {
    # Also removes the autostart entry of the test copy.
    $code = (Start-Process $Exe '--uninstall' -PassThru -Wait).ExitCode
    Assert ($code -eq 0 -and (Until { -not (Get-Settings) } 5)) 'agent and window end'
    Assert (-not (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run').'Pixelwright.Test') 'no autostart entry left'
    if (Test-Path "$data\settings-window.log") { Get-Content "$data\settings-window.log" -TotalCount 12; $script:failed++ }
    if ($script:failed) { Get-Content "$data\pixelwright.log" -Tail 25 }
    Remove-Item $data -Recurse -Force
}
if ($script:failed) { "$($script:failed) failed"; exit 1 }
'all passed'
