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

Write-Host "[1/4] Building Stage-0 ProLang compiler ($Configuration)..."
dotnet build -c $Configuration (Join-Path $repoRoot "src\ProLang\ProLang.csproj") --nologo
if ($LASTEXITCODE -ne 0) {
    throw "Stage-0 build failed with exit code $LASTEXITCODE."
}

$stage0 = Join-Path $repoRoot "src\ProLang\bin\$Configuration\net11.0\ProLang.dll"

Write-Host "[2/4] Compiling Stage-1 self-hosted compiler executable (prolangc)..."
$compilerDll = Join-Path $OutputDir "prolangc.dll"
dotnet $stage0 (Join-Path $repoRoot "compiler\cli.prl") --apphost -o $compilerDll
if ($LASTEXITCODE -ne 0) {
    throw "Failed to compile compiler/cli.prl (exit code $LASTEXITCODE)."
}

Write-Host "[3/4] Compiling standalone MIPS/Allegrex disassembler tool (mips-disasm)..."
$disasmDll = Join-Path $OutputDir "mips-disasm.dll"
dotnet $stage0 (Join-Path $repoRoot "tools\mips-disasm\main.prl") --apphost -o $disasmDll
if ($LASTEXITCODE -ne 0) {
    throw "Failed to compile tools/mips-disasm/main.prl (exit code $LASTEXITCODE)."
}

$exeExt = if ($IsWindows -or $env:OS -eq "Windows_NT") { ".exe" } else { "" }
$prolangcExe = Join-Path $OutputDir ("prolangc" + $exeExt)
$disasmExe = Join-Path $OutputDir ("mips-disasm" + $exeExt)
$nativeExe = Join-Path $OutputDir ("prolangc-native" + $exeExt)

# From here on the compiler is built as a package: compiler\prolang.json names the entry module,
# the target, the standard library it is built against (..\std, with a version constraint) and
# the native library it binds. Stage-1 resolves that manifest to build Stage-2, and Stage-2
# resolves it again to build Stage-3.
Write-Host "[4/4] Bootstrapping 100% native x86-64 Stage-2 compiler (prolangc-native.exe) from compiler\prolang.json..."
$compilerPackage = Join-Path $repoRoot "compiler"
& $prolangcExe build $compilerPackage -o $nativeExe
if ($LASTEXITCODE -ne 0) {
    throw "Failed to bootstrap native Stage-2 prolangc-native.exe (exit code $LASTEXITCODE)."
}

$stage3Tmp = Join-Path $OutputDir ("prolangc-stage3-verify" + $exeExt)
& $nativeExe build $compilerPackage -o $stage3Tmp
if ($LASTEXITCODE -ne 0) {
    throw "Failed to bootstrap Stage-3 verification binary (exit code $LASTEXITCODE)."
}

$h2 = (Get-FileHash $nativeExe -Algorithm SHA256).Hash
$h3 = (Get-FileHash $stage3Tmp -Algorithm SHA256).Hash
Remove-Item -Force $stage3Tmp -ErrorAction SilentlyContinue
if ($h2 -ne $h3) {
    throw "Self-hosting bootstrap fixpoint mismatch: Stage-2 SHA256=$h2 != Stage-3 SHA256=$h3"
}

Write-Host ""
Write-Host "Build complete (Stage-2 === Stage-3 SHA256=$h2):"
Write-Host "  Stage-1 (.NET apphost) : $prolangcExe"
Write-Host "  Stage-2 (100% native)  : $nativeExe ($((Get-Item $nativeExe).Length) bytes, zero .NET/CRT)"
Write-Host "  MIPS disassembler      : $disasmExe"
