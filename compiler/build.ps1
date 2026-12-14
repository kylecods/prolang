<#
.SYNOPSIS
    Builds the self-hosted ProLang compiler (`prolangc.exe`) and standalone tools (`mips-disasm.exe`)
    as native executables using Stage-0 ProLang (`--apphost`).
#>
param(
    [string]$Configuration = "Release",
    [string]$OutputDir = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "artifacts\prolangc"
}

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

Write-Host "[1/3] Building Stage-0 ProLang compiler ($Configuration)..."
dotnet build -c $Configuration (Join-Path $repoRoot "src\ProLang\ProLang.csproj") --nologo
if ($LASTEXITCODE -ne 0) {
    throw "Stage-0 build failed with exit code $LASTEXITCODE."
}

$stage0 = Join-Path $repoRoot "src\ProLang\bin\$Configuration\net11.0\ProLang.dll"

Write-Host "[2/3] Compiling unified self-hosted compiler executable (prolangc)..."
$compilerDll = Join-Path $OutputDir "prolangc.dll"
dotnet $stage0 (Join-Path $repoRoot "compiler\cli.prl") --apphost -o $compilerDll
if ($LASTEXITCODE -ne 0) {
    throw "Failed to compile compiler/cli.prl (exit code $LASTEXITCODE)."
}

Write-Host "[3/3] Compiling standalone MIPS/Allegrex disassembler tool (mips-disasm)..."
$disasmDll = Join-Path $OutputDir "mips-disasm.dll"
dotnet $stage0 (Join-Path $repoRoot "tools\mips-disasm\main.prl") --apphost -o $disasmDll
if ($LASTEXITCODE -ne 0) {
    throw "Failed to compile tools/mips-disasm/main.prl (exit code $LASTEXITCODE)."
}

$exeExt = if ($IsWindows -or $env:OS -eq "Windows_NT") { ".exe" } else { "" }
$prolangcExe = Join-Path $OutputDir ("prolangc" + $exeExt)
$disasmExe = Join-Path $OutputDir ("mips-disasm" + $exeExt)

Write-Host ""
Write-Host "Build complete:"
Write-Host "  Compiler + tools : $prolangcExe"
Write-Host "  MIPS disassembler: $disasmExe"
