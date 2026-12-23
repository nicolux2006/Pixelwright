<#
Builds the installer and the portable ZIP into dist/. Needs the .NET SDK, the Visual Studio C++
tools for the architecture and Inno Setup 6.
#>
param([ValidateSet('x64', 'arm64')][string]$Arch = 'x64', [string]$Version, [string]$Output = "$PSScriptRoot/../dist")
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot/.."
if (-not $Version) { $Version = ([xml](Get-Content "$root/Directory.Build.props")).Project.PropertyGroup.Version }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version '$Version' is not of the form 1.2.3" }
$files = "$root/artifacts/release-$Arch"
if (Test-Path $files) { Remove-Item $files -Recurse -Force }
& "$PSScriptRoot/Build-App.ps1" -Arch $Arch -Version $Version -Output $files
if ($LASTEXITCODE) { throw 'building the programs failed' }
$exe = [IO.File]::ReadAllBytes("$files/Pixelwright.exe")
foreach ($encoding in [Text.Encoding]::Unicode, [Text.Encoding]::Latin1) {
    if ([Text.Encoding]::Latin1.GetString($exe).Contains([Text.Encoding]::Latin1.GetString($encoding.GetBytes('PIXELWRIGHT_UPDATE_TEST')))) { throw 'the program contains the test source for updates' }
}
& "$PSScriptRoot/New-Package.ps1" -Arch $Arch -Version $Version -Source $files -Output $Output
