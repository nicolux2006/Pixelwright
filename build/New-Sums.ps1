# Writes SHA256SUMS (version, then hash and name of every file) and its signature SHA256SUMS.sig.
param([Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Folder, [string]$KeyFile = "$HOME/.pixelwright/update-signing-key.pem", [switch]$Test)
$ErrorActionPreference = 'Stop'
$key = [Security.Cryptography.ECDsa]::Create()
$key.ImportFromPem((Get-Content $KeyFile -Raw))
# The program trusts only this key; anything else would be a release nobody can update to.
$expected = [regex]::Match((Get-Content "$PSScriptRoot/../src/Pixelwright.Agent/Updater.cs" -Raw), 'PublicKey = "([^"]+)"').Groups[1].Value
if (-not $Test -and [Convert]::ToBase64String($key.ExportSubjectPublicKeyInfo()) -ne $expected) { throw 'The signing key does not belong to the public key in Updater.cs' }
$files = @(Get-ChildItem $Folder -File | Where-Object { $_.Name -match '^Pixelwright-(Setup|Portable)-(x64|arm64)\.(exe|zip)$' } | Sort-Object Name)
if (-not $files) { throw "no files in $Folder" }
$lines = @("# Pixelwright $Version") + ($files | ForEach-Object { "$((Get-FileHash $_ -Algorithm SHA256).Hash.ToLower())  $($_.Name)" })
$bytes = [Text.Encoding]::UTF8.GetBytes(($lines -join "`n") + "`n")
$Folder = (Resolve-Path $Folder).Path
[IO.File]::WriteAllBytes("$Folder/SHA256SUMS", $bytes)
[IO.File]::WriteAllText("$Folder/SHA256SUMS.sig", [Convert]::ToBase64String($key.SignData($bytes, 'SHA256')))
"signed SHA256SUMS for $Version with $($files.Count) files"
