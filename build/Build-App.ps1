# Builds agent and settings window into one folder, as they are delivered.
param([ValidateSet('x64', 'arm64')][string]$Arch = 'x64', [string]$Output = "$PSScriptRoot\..\artifacts\$Arch")
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot\..").Path
$Output = [IO.Path]::GetFullPath($Output)
# Native AOT looks for vswhere here.
$env:PATH += ";${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"

# Both programs use the core library; built once, they can be published at the same time.
dotnet build "$root\src\Pixelwright.Core" -c Release -v q --nologo
if ($LASTEXITCODE) { throw 'Core failed' }
$jobs = @(@('Agent', $Output), @('Settings', "$Output\Settings")) | ForEach-Object {
    Start-ThreadJob -ArgumentList $_[0], $_[1], $root, $Arch {
        param($name, $target, $root, $arch)
        $text = dotnet publish "$root\src\Pixelwright.$name" -c Release -r "win-$arch" -o $target -v q --nologo -p:BuildProjectReferences=false 2>&1 | Out-String
        [pscustomobject]@{ Name = $name; Failed = $LASTEXITCODE -ne 0; Text = $text }
    }
}
$results = $jobs | Receive-Job -Wait -AutoRemoveJob
$results | Where-Object Failed | ForEach-Object { Write-Host "$($_.Name) failed`n$($_.Text)" }
if ($results.Failed -contains $true) { exit 1 }
Get-ChildItem $Output -Recurse -Filter *.pdb | Remove-Item
"$Output, {0:0} MB" -f ((Get-ChildItem $Output -Recurse -File | Measure-Object Length -Sum).Sum / 1MB)
