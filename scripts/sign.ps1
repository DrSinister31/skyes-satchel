# Copyright (c) 2026 Aporia Nous. See LICENSE.
# Signs release binaries using gitignored local config or environment variables.
# No certificate path, password, or thumbprint is stored in this file.

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$configPath = Join-Path $root "signing.local.json"

$certPath = $env:SIGNING_CERT_PATH
$password = $env:SIGNING_CERT_PASSWORD
$timestampUrl = "http://timestamp.digicert.com"
$files = @(
    (Join-Path $root "SkyesSatchel.exe"),
    (Join-Path $root "skyes_satchel.dll")
)

if (Test-Path $configPath) {
    $cfg = Get-Content -Raw -Path $configPath | ConvertFrom-Json
    if ($cfg.certificatePath) { $certPath = $cfg.certificatePath }
    if ($cfg.timestampUrl) { $timestampUrl = $cfg.timestampUrl }
    if ($cfg.certificatePasswordEnv) {
        $fromEnv = [Environment]::GetEnvironmentVariable($cfg.certificatePasswordEnv)
        if ($fromEnv) { $password = $fromEnv }
    }
    if ($cfg.files) {
        $files = @($cfg.files | ForEach-Object { Join-Path $root $_ })
    }
}

if (-not $certPath) { throw "Set SIGNING_CERT_PATH or certificatePath in signing.local.json." }
if (-not $password) { throw "Set SIGNING_CERT_PASSWORD (or the env var named in signing.local.json)." }
if (-not (Test-Path $certPath)) { throw "Certificate file was not found." }

foreach ($file in $files) {
    if (-not (Test-Path $file)) { throw "Missing binary: $file" }
    & signtool sign /fd SHA256 /td SHA256 /tr $timestampUrl /f $certPath /p $password $file
    if ($LASTEXITCODE -ne 0) { throw "signtool failed for $file" }
}
