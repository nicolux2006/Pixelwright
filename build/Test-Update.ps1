#Requires -Version 7
<#
Updates of real copies between test versions, served by a small web server on this computer. Uses an
installer with its own id, its own data folder and a throwaway key.
-ForAll tests the installation for all users instead; Windows then asks for an administrator
four times.
#>
param([switch]$Build, [switch]$ForAll, [int]$IdleSeconds = 20, [int]$MaxWaitSeconds = 420)
$ErrorActionPreference = 'Stop'
$work = "$PSScriptRoot/../artifacts/update-test"
$arch = 'x64'
if ($Build) {
    if (Test-Path $work) { Remove-Item $work -Recurse -Force }
    New-Item -ItemType Directory $work | Out-Null
    $key = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
    [IO.File]::WriteAllText("$(Resolve-Path $work)/key.pem", $key.ExportPkcs8PrivateKeyPem())
    $public = [Convert]::ToBase64String($key.ExportSubjectPublicKeyInfo())
    foreach ($v in '0.0.1', '0.0.2') {
        & "$PSScriptRoot/Build-App.ps1" -Version $v -UpdateTestKey $public -Output "$work/app-$v"
        if ($LASTEXITCODE) { exit 1 }
    }
    # A version that ends at once instead of starting, but answers the installer.
    Copy-Item "$work/app-0.0.2" "$work/app-0.0.3" -Recurse
    Set-Content "$work/app-0.0.3/Settings/broken" 'x'
    '0.0.1', '0.0.2', '0.0.3' | ForEach-Object -Parallel { & "$using:PSScriptRoot/New-Package.ps1" -Arch $using:arch -Version $_ -Source "$using:work/app-$_" -Output "$using:work/release-$_" -Test } | Out-Null
    foreach ($v in '0.0.1', '0.0.2', '0.0.3') { & "$PSScriptRoot/New-Sums.ps1" -Version $v -Folder "$work/release-$v" -KeyFile "$work/key.pem" -Test }
    return
}
$work = (Resolve-Path $work).Path
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Input {
  [StructLayout(LayoutKind.Sequential)] struct LII { public uint cb, time; }
  [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LII i);
  public static double Idle() { var i = new LII { cb = 8 }; GetLastInputInfo(ref i); return unchecked((uint)Environment.TickCount - i.time) / 1000.0; }
}
'@
$waited = [Diagnostics.Stopwatch]::StartNew()
while ([Input]::Idle() -lt $IdleSeconds) { if ($waited.Elapsed.TotalSeconds -gt $MaxWaitSeconds) { 'SKIPPED: the computer is in use'; exit 2 }; Start-Sleep 1 }

$script:failed = 0
function Assert($ok, $what) { if ($ok) { "  ok    $what" } else { "  FAIL  $what"; $script:failed++ } }
function Until([scriptblock]$check, $seconds) { $end = [DateTime]::UtcNow.AddSeconds($seconds); while ([DateTime]::UtcNow -lt $end) { if (& $check) { return $true }; Start-Sleep -Milliseconds 100 }; $false }

# --- web server
$port = 8791
$shared = [hashtable]::Synchronized(@{ Version = '0.0.2'; Mode = 'good'; Stop = $false })
$server = Start-ThreadJob -ArgumentList $shared, $port, $work {
    param($shared, $port, $work)
    $listener = [Net.HttpListener]::new(); $listener.Prefixes.Add("http://localhost:$port/"); $listener.Start()
    while (-not $shared.Stop) {
        $task = $listener.GetContextAsync()
        while (-not $task.Wait(200)) { if ($shared.Stop) { $listener.Stop(); return } }
        $context = $task.Result; $response = $context.Response
        try {
            $name = $context.Request.Url.AbsolutePath.Trim('/')
            if ($name -eq 'latest') {
                $assets = Get-ChildItem "$work/release-$($shared.Version)" -File | ForEach-Object { @{ name = $_.Name; browser_download_url = "http://localhost:$port/file/$($_.Name)" } }
                $bytes = [Text.Encoding]::UTF8.GetBytes((@{ tag_name = "v$($shared.Tag ?? $shared.Version)"; draft = $false; prerelease = $false; assets = @($assets) } | ConvertTo-Json -Depth 4))
            }
            elseif ($shared.Mode -eq 'redirect' -and $name -like 'file/*.zip') { $response.Redirect('https://example.com/x.zip'); $response.Close(); continue }
            else {
                $bytes = [IO.File]::ReadAllBytes("$work/release-$($shared.Version)/$($name -replace '^file/')")
                if ($shared.Mode -eq 'tampered' -and $name -like '*.zip') { $bytes[$bytes.Length / 2] = $bytes[$bytes.Length / 2] -bxor 1 }
                if ($shared.Mode -eq 'unsigned' -and $name -like '*.sig') { $bytes = [Text.Encoding]::ASCII.GetBytes('AAAA') }
            }
            $response.ContentLength64 = $bytes.Length
            $response.OutputStream.Write($bytes, 0, $bytes.Length)
            $response.Close()
        }
        catch { try { $response.Abort() } catch { } }
    }
}
$data = Join-Path ([IO.Path]::GetTempPath()) "pixelwright-update-$PID"
$env:PIXELWRIGHT_DATA = $data
$env:PIXELWRIGHT_UPDATE_TEST_SOURCE = "http://localhost:$port/latest"
$log = "$data\pixelwright.log"
function Reset-Data([bool]$protect) {
    if (Test-Path $data) { Remove-Item $data -Recurse -Force }
    New-Item -ItemType Directory $data | Out-Null
    # [array] keeps a single entry a list.
    [array]$displays = if ($protect) { @(@{ id = $script:display; name = 'x'; builtIn = $false; protected = $true }) } else { @() }
    @{ setupDone = $true; notifications = $false; autoUpdate = $true; displays = $displays } | ConvertTo-Json -Depth 4 | Set-Content "$data\settings.json"
}
function Has($pattern) { (Test-Path $log) -and [bool](Select-String $pattern $log -Quiet) }
function VersionOf($exe) { try { ([Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion -split '\.')[0..2] -join '.' } catch { '' } }
function Running($exe) { @(Get-Process Pixelwright -ErrorAction Ignore | Where-Object Path -eq $exe).Count }
# A copy installed for all users waits for the user, so this presses the button on the last page.
function Start-Install($exe) {
    $A = [Windows.Automation.AutomationElement]; $T = [Windows.Automation.TreeScope]
    Start-Process $exe
    $script:root = $null
    [void](Until { $p = Get-Process Pixelwright.Settings -ErrorAction Ignore | Where-Object { $_.Path -like "$(Split-Path $exe)\*" }; if ($p -and $p.MainWindowHandle -ne 0) { $script:root = $A::FromHandle($p.MainWindowHandle) }; $script:root } 10)
    $id = { param($name) $script:root.FindFirst($T::Descendants, [Windows.Automation.PropertyCondition]::new($A::AutomationIdProperty, $name)) }
    [void](Until { $script:items = $script:root.FindAll($T::Descendants, [Windows.Automation.PropertyCondition]::new($A::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem)); $script:items.Count -ge 7 } 5)
    $script:items[$script:items.Count - 1].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    [void](Until { $script:button = & $id 'Install'; $script:button -and -not $script:button.Current.IsOffscreen } 10)
    $script:button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Test-GoodAndBad($exe, $arguments, $seconds = 60) {
    $shared.Version = '0.0.2'
    Start-Process $exe $arguments
    if ($ForAll) { Assert (Until { Has 'update check: Ready 0.0.2' } 20) 'finds the update and waits for the user'; Start-Install $exe }
    Assert (Until { Has 'update: version 0.0.2 runs' } $seconds) 'updates'
    Assert ((VersionOf $exe) -eq '0.0.2' -and (Running $exe) -eq 1) 'the new version runs'
    if ($arguments -contains '--black') { Assert (@(Select-String 'stage Black' $log).Count -ge 2) 'the display is black again' }
    $shared.Version = '0.0.3'
    Start-Process $exe '--quit' -Wait
    Start-Process $exe '--background'
    if ($ForAll) { [void](Until { Has 'update check: Ready 0.0.3' } 20); Start-Install $exe }
    $broken = Join-Path (Split-Path $exe) 'Settings\broken'
    Assert (Until { (Has 'version 0.0.3 did not start in time, going back') -and (Running $exe) -eq 1 -and -not (Test-Path $broken) } $seconds) 'a version that does not start is taken back'
    Assert ((Get-Content "$data\update-failed.txt" -ErrorAction Ignore) -eq '0.0.3') 'the failed version is remembered'
    Assert (Until { Has 'update check: RolledBack' } 15) 'and not tried again by itself'
    Start-Sleep 3
    Assert (@(Select-String 'installing version 0.0.3' $log).Count -eq 1) 'only one attempt'
}

$portable = Join-Path $data '..' "pixelwright-portable-$PID"
$installed = Join-Path $env:LOCALAPPDATA 'Programs\Pixelwright Test'
$programs = Join-Path $env:ProgramFiles 'Pixelwright Test'
try {
    $old = "$work\app-0.0.1\Pixelwright.exe"
    Reset-Data $false
    Start-Process $old '--background'; [void](Until { Has 'displays: ' } 10)
    $script:display = [regex]::Match((Select-String 'displays: (\S+)' $log).Line, 'displays: (\S+)').Groups[1].Value
    Start-Process $old '--quit' -Wait

    'Rejected downloads'
    foreach ($case in @(@('tampered', 'does not match the signed hash'), @('unsigned', 'not signed with the expected key'), @('redirect', 'address not allowed: https://example.com'))) {
        Reset-Data $false; $shared.Mode = $case[0]
        $code = (Start-Process $old '--update-check' -PassThru -Wait).ExitCode
        Assert ($code -eq 12 -and (Has $case[1]) -and -not (Test-Path "$data\update\SHA256SUMS")) $case[0]
    }
    $shared.Mode = 'good'; $shared.Tag = '9.0.0'; Reset-Data $false
    Assert ((Start-Process $old '--update-check' -PassThru -Wait).ExitCode -eq 12 -and (Has 'release 9.0.0 contains 0.0.2')) 'old files under a new number'
    $shared.Tag = $null; $shared.Version = '0.0.1'; Reset-Data $false
    Assert ((Start-Process $old '--update-check' -PassThru -Wait).ExitCode -eq 0) 'the same version is no update'

    if (-not $ForAll) {
        'Portable copy, black during the update'
        Copy-Item "$work\app-0.0.1" $portable -Recurse; $portable = (Resolve-Path $portable).Path
        Set-Content "$portable\my notes.txt" 'x'
        Reset-Data $true
        Test-GoodAndBad "$portable\Pixelwright.exe" @('--background', '--black')
        Assert (Test-Path "$portable\my notes.txt") 'other files in the folder stay'
        Start-Process "$portable\Pixelwright.exe" '--quit' -Wait
        if ($script:failed) { '--- log'; Get-Content $log }

        'Installed for the current user'
        Reset-Data $false
        $code = (Start-Process "$work\release-0.0.1\Pixelwright-Setup-$arch.exe" '/VERYSILENT', '/CURRENTUSER', '/NOSTART=1' -PassThru -Wait).ExitCode
        $exe = "$installed\Pixelwright.exe"
        Assert ($code -eq 0 -and (VersionOf $exe) -eq '0.0.1' -and -not (Running $exe)) 'installs without administrator'
        Test-GoodAndBad $exe @('--background')
        $entry = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{D4C1F7B2-0E6A-4F0D-8B7C-3A9E52C61F48}_is1'
        Assert ($entry.DisplayVersion -eq '0.0.2') 'Windows shows the version that runs'
        $code = (Start-Process "$installed\unins000.exe" '/VERYSILENT' -PassThru -Wait).ExitCode
        Assert ($code -eq 0 -and (Until { -not (Test-Path $exe) } 15) -and -not (Running $exe)) 'uninstalls completely'
        if ($script:failed) { '--- log'; Get-Content $log }
    }
    else {
        'Installed for all users in Program Files'
        Reset-Data $false
        $setup = "$work\release-0.0.1\Pixelwright-Setup-$arch.exe"
        $code = (Start-Process $setup '/VERYSILENT', '/ALLUSERS', '/NOSTART=1' -Verb RunAs -PassThru -Wait).ExitCode
        $exe = "$programs\Pixelwright.exe"
        Assert ($code -eq 0 -and (VersionOf $exe) -eq '0.0.1' -and -not (Running $exe)) 'installs into Program Files'
        Assert (Test-Path "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\Pixelwright Test.lnk") 'start menu entry for all users'
        # Time for the question of Windows.
        Test-GoodAndBad $exe @('--background') 240
        $entry = Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{D4C1F7B2-0E6A-4F0D-8B7C-3A9E52C61F48}_is1'
        Assert ($entry.DisplayVersion -eq '0.0.2') 'Windows shows the version that runs'
        $code = (Start-Process "$programs\unins000.exe" '/VERYSILENT' -Verb RunAs -PassThru -Wait).ExitCode
        Assert ($code -eq 0 -and (Until { -not (Test-Path $programs) } 15) -and -not (Running $exe)) 'uninstalls completely'
        if ($script:failed) { '--- log'; Get-Content $log }
    }
}
catch { "  FAIL  $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))"; $script:failed++; if (Test-Path $log) { Get-Content $log } }
finally {
    $shared.Stop = $true; [void]($server | Wait-Job -Timeout 5); $server | Remove-Job -Force
    Get-Process Pixelwright, PixelwrightUpdate -ErrorAction Ignore | Where-Object { $_.Path -and ($_.Path.StartsWith($portable) -or $_.Path.StartsWith($installed) -or $_.Path.StartsWith($programs) -or $_.Path.StartsWith($work) -or $_.Path.StartsWith($data)) } | Stop-Process -Force
    Start-Sleep 1
    foreach ($folder in $portable, $data) { if (Test-Path $folder) { Remove-Item $folder -Recurse -Force } }
}
if ($script:failed) { "$($script:failed) failed"; exit 1 }
'all passed'
