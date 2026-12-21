<#
.SYNOPSIS
    Installs the self-hosted native ProLang compiler (`prolangc`) for the current user.

.DESCRIPTION
    Builds the 100% native x86-64 `prolangc` compiler (and native `mips-disasm`) via
    `compiler/build.ps1`, installs them alongside `std\` into a self-contained directory
    (zero .NET runtime, zero CRT dependency), and puts that directory on the user's PATH
    so `prolangc` works from any shell.

    Stage-0 (`.NET` compiler in `src/ProLang/`) is deprecated and is not used here.

.PARAMETER Prefix
    Where to install. Defaults to %LOCALAPPDATA%\Programs\ProLang.

.PARAMETER NoPath
    Install without touching PATH.

.PARAMETER Uninstall
    Remove a previous installation and its PATH entry.

.EXAMPLE
    .\install.ps1

.EXAMPLE
    .\install.ps1 -Prefix D:\tools\prolang

.EXAMPLE
    .\install.ps1 -Uninstall
#>
[CmdletBinding()]
param(
    [string]$Prefix = (Join-Path $env:LOCALAPPDATA 'Programs\ProLang'),
    [switch]$NoPath,
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path

function Resolve-FullPath([string]$path) {
    if ([System.IO.Path]::IsPathRooted($path)) {
        return [System.IO.Path]::GetFullPath($path)
    }
    return [System.IO.Path]::GetFullPath((Join-Path (Get-Location).ProviderPath $path))
}

$Prefix = Resolve-FullPath $Prefix

function Get-UserPathEntries {
    $value = [Environment]::GetEnvironmentVariable('Path', 'User')
    if (-not $value) { return @() }
    return @($value -split ';' | Where-Object { $_ -ne '' })
}

function Set-UserPathEntries([string[]]$Entries) {
    [Environment]::SetEnvironmentVariable('Path', ($Entries -join ';'), 'User')
}

function Test-SamePath([string]$a, [string]$b) {
    try   { return (Resolve-FullPath $a).TrimEnd('\') -ieq (Resolve-FullPath $b).TrimEnd('\') }
    catch { return $false }
}

# ── Uninstall ────────────────────────────────────────────────────────────────

if ($Uninstall) {
    if (Test-Path $Prefix) {
        Write-Host "==> Removing $Prefix" -ForegroundColor Cyan
        Remove-Item $Prefix -Recurse -Force
    } else {
        Write-Host "Nothing installed at $Prefix" -ForegroundColor Yellow
    }

    $kept = @(Get-UserPathEntries | Where-Object { -not (Test-SamePath $_ $Prefix) })

    if ($kept.Count -ne (Get-UserPathEntries).Count) {
        Write-Host "==> Removing it from your PATH" -ForegroundColor Cyan
        Set-UserPathEntries $kept
    }

    Write-Host ""
    Write-Host "ProLang uninstalled. Open a new terminal for the PATH change to take effect." -ForegroundColor Green
    return
}

# ── Native Self-Hosting Build (Zero .NET) ────────────────────────────────────

Write-Host "==> Building native prolangc (self-hosting fixpoint)..." -ForegroundColor Cyan
& (Join-Path $root 'compiler\build.ps1')
if ($LASTEXITCODE -ne 0) { throw 'native compiler build failed' }

$nativeSrc = Join-Path $root 'artifacts\prolangc\prolangc-native.exe'
$disasmSrc = Join-Path $root 'artifacts\prolangc\mips-disasm.exe'
$stdSrc    = Join-Path $root 'std'

if (-not (Test-Path $nativeSrc)) { throw "expected native compiler at $nativeSrc" }

Write-Host "==> Installing native prolangc to $Prefix" -ForegroundColor Cyan

if (Test-Path $Prefix) { Remove-Item $Prefix -Recurse -Force }
New-Item -ItemType Directory -Path $Prefix -Force | Out-Null

Copy-Item $nativeSrc -Destination (Join-Path $Prefix 'prolangc.exe') -Force
if (Test-Path $disasmSrc) {
    Copy-Item $disasmSrc -Destination (Join-Path $Prefix 'mips-disasm.exe') -Force
}

$stdDst = Join-Path $Prefix 'std'
Copy-Item $stdSrc -Destination $stdDst -Recurse -Force
# Remove legacy .NET helper C# projects from the installed native stdlib tree
foreach ($legacyDir in 'GLHelper', 'WinFormsHelper') {
    $legacyPath = Join-Path $stdDst $legacyDir
    if (Test-Path $legacyPath) {
        Remove-Item $legacyPath -Recurse -Force
    }
}

# ── PATH ─────────────────────────────────────────────────────────────────────

if (-not $NoPath) {
    $entries = Get-UserPathEntries

    if ($entries | Where-Object { Test-SamePath $_ $Prefix }) {
        Write-Host "==> Already on your PATH" -ForegroundColor Cyan
    } else {
        Write-Host "==> Adding it to your PATH" -ForegroundColor Cyan
        Set-UserPathEntries ($entries + $Prefix)
    }

    if (-not ($env:Path -split ';' | Where-Object { Test-SamePath $_ $Prefix })) {
        $env:Path = "$env:Path;$Prefix"
    }
}

# ── Verify Installed Native Compiler ─────────────────────────────────────────

$exe = Join-Path $Prefix 'prolangc.exe'
if (-not (Test-Path $exe)) { throw "install did not produce $exe" }

$ver = & $exe version
if ($LASTEXITCODE -ne 0) { throw "installed prolangc failed version check" }

Write-Host ""
Write-Host "Installed: $ver" -ForegroundColor Green
Write-Host "Location : $Prefix" -ForegroundColor Green
Write-Host "Try      : prolangc build examples\01-syntax-types\01_syntax_types.prl --target x86_64 -o hello.exe && .\hello.exe" -ForegroundColor Green
