#Requires -Version 7
# Renders all icon files in assets/generated from the SVG sources in assets/.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$assets = Join-Path $root 'assets'
$out = New-Item -ItemType Directory -Force (Join-Path $assets 'generated')
$project = Join-Path $PSScriptRoot 'IconBuilder'

dotnet build $project -c Release --nologo -v quiet
if ($LASTEXITCODE) { throw 'IconBuilder did not build' }
$tool = Join-Path $project 'bin/Release/net10.0/IconBuilder.dll'

function Invoke-IconBuilder {
    dotnet $tool @args
    if ($LASTEXITCODE) { throw "IconBuilder $args failed" }
}

$app = foreach ($size in 16, 20, 24, 32, 40, 48, 64, 256) {
    '{0}={1}' -f $size, (Join-Path $assets ($size -le 24 ? 'icon-small.svg' : 'icon.svg'))
}
Invoke-IconBuilder ico (Join-Path $out 'app.ico') @app
Invoke-IconBuilder png (Join-Path $out 'icon-256.png') 256 (Join-Path $assets 'icon.svg')

foreach ($name in 'active-dark', 'active-light', 'paused-dark', 'paused-light') {
    $images = foreach ($size in 16, 20, 24, 32) { '{0}={1}' -f $size, (Join-Path $assets "tray/$name.svg") }
    Invoke-IconBuilder ico (Join-Path $out "tray-$name.ico") @images
}

$sources = 'icon.svg', 'icon-small.svg', 'tray/active-dark.svg', 'tray/paused-dark.svg', 'tray/active-light.svg', 'tray/paused-light.svg'
Invoke-IconBuilder sheet (Join-Path $out 'preview.png') @($sources | ForEach-Object { Join-Path $assets $_ })
