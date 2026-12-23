# Packs built programs as installer and portable ZIP. -Test gives the installer its own id and name.
param([string]$Arch, [Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Output, [switch]$Test)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory $Output -Force | Out-Null
$Output = Resolve-Path $Output
$Source = Resolve-Path $Source
$script = "$PSScriptRoot/Pixelwright.iss"
# The updater finds the installation through the id.
$ids = [regex]::Matches((Get-Content $script -Raw), '#define Id "\{(\{[0-9A-F-]+\})"').ForEach({ $_.Groups[1].Value })
$updater = Get-Content "$PSScriptRoot/../src/Pixelwright.Agent/Updater.cs" -Raw
if ($ids.Count -ne 2 -or $ids.Where({ -not $updater.Contains($_) })) { throw 'the ids in Pixelwright.iss and Updater.cs differ' }

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 is not installed' }
$options = if ($Test) { '/DTest', '/DFast' } else { @() }
& $iscc /Qp @options "/DVersion=$Version" "/DArch=$Arch" "/DSource=$Source" "/DOutput=$Output" $script
if ($LASTEXITCODE) { throw 'building the installer failed' }
$zip = "$Output/Pixelwright-Portable-$Arch.zip"
if (Test-Path $zip) { Remove-Item $zip }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($Source, $zip, $(if ($Test) { 'Fastest' } else { 'Optimal' }), $false)
Get-ChildItem $Output -Filter "*-$Arch.*" | ForEach-Object { '{0}  {1:N1} MB' -f $_.Name, ($_.Length / 1MB) }
