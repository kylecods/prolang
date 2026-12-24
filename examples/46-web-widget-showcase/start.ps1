param(
    [int]$Port = 8080,
    [switch]$NoOpen,
    [switch]$NoBuild
)

$ErrorActionPreference = "Stop"
$showcaseDir = $PSScriptRoot
$repoRoot = Split-Path -Parent (Split-Path -Parent $showcaseDir)
$prolangc = Join-Path $repoRoot "artifacts\prolangc\prolangc-native.exe"

if (-not (Test-Path $prolangc)) {
    throw "Native compiler not found at $prolangc. Run 'pwsh -NoProfile -File compiler/build.ps1' first."
}

$tmpDir = Join-Path ([IO.Path]::GetTempPath()) "prolang-web-showcase"
New-Item -ItemType Directory -Force -Path $tmpDir | Out-Null
$serverExe = Join-Path $tmpDir "showcase-server.exe"

Write-Host "[1/2] Compiling native ProLang web server (server.prl)..." -ForegroundColor Cyan
& $prolangc build (Join-Path $showcaseDir "server.prl") --target x86_64 -o $serverExe
if ($LASTEXITCODE -ne 0) {
    throw "Failed to compile examples/46-web-widget-showcase/server.prl"
}

$serverArgs = @("--port", "$Port")
if ($NoOpen) { $serverArgs += "--no-open" }
if ($NoBuild) { $serverArgs += "--no-build" }

Write-Host "[2/2] Starting ProLang web server + WebGL showcase (Ctrl+C to stop)..." -ForegroundColor Cyan
& $serverExe @serverArgs
