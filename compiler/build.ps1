<#
.SYNOPSIS
    Builds the self-hosted native ProLang compiler (`prolangc-native.exe`) and native tools
    (`mips-disasm.exe`) strictly using the native compiler, verifying a bit-for-bit SHA-256
    self-hosting fixpoint (zero .NET dependency).

.DESCRIPTION
    By default this script uses an existing native `prolangc-native.exe` seed to rebuild
    `compiler/prolang.json` twice (Stage-A and Stage-B), checks that SHA-256(Stage-A) ===
    SHA-256(Stage-B), promotes the verified binary to `artifacts/prolangc/prolangc-native.exe`,
    and compiles `tools/mips-disasm/main.prl` natively.

    Stage-0 (the C#/.NET compiler in `src/ProLang/`) is DEPRECATED and is never invoked unless
    `-FromStage0` is explicitly passed for cold-start recovery on a machine without a native seed.
#>
param(
    [string]$OutputDir = "",
    [string]$SeedCompiler = "",
    [switch]$FromStage0,
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "artifacts\prolangc"
}

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

$exeExt = if ($IsWindows -or $env:OS -eq "Windows_NT") { ".exe" } else { "" }
$compilerPackage = Join-Path $repoRoot "compiler"
$nativeExe = Join-Path $OutputDir ("prolangc-native" + $exeExt)
$disasmExe = Join-Path $OutputDir ("mips-disasm" + $exeExt)

if ($FromStage0) {
    Write-Warning "Using DEPRECATED Stage-0 (.NET) cold-start bootstrap (-FromStage0). Normal builds use the native compiler directly without -FromStage0."

    Write-Host "[1/4] Building deprecated Stage-0 compiler ($Configuration)..."
    dotnet build -c $Configuration (Join-Path $repoRoot "src\ProLang\ProLang.csproj") --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "Stage-0 build failed with exit code $LASTEXITCODE."
    }

    $stage0 = Join-Path $repoRoot "src\ProLang\bin\$Configuration\net11.0\ProLang.dll"
    $stage1Dll = Join-Path $OutputDir "prolangc-stage1.dll"
    $stage1Exe = Join-Path $OutputDir ("prolangc-stage1" + $exeExt)

    Write-Host "[2/4] Compiling temporary Stage-1 launcher..."
    dotnet $stage0 (Join-Path $repoRoot "compiler\cli.prl") --apphost -o $stage1Dll
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to compile compiler/cli.prl via Stage-0 (exit code $LASTEXITCODE)."
    }

    $stageA = Join-Path $OutputDir ("prolangc-stageA" + $exeExt)
    $stageB = Join-Path $OutputDir ("prolangc-stageB" + $exeExt)

    Write-Host "[3/4] Bootstrapping native x86-64 compiler from compiler\prolang.json..."
    & $stage1Exe build $compilerPackage -o $stageA
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to bootstrap native Stage-A compiler (exit code $LASTEXITCODE)."
    }

    & $stageA build $compilerPackage -o $stageB
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to bootstrap native Stage-B verification compiler (exit code $LASTEXITCODE)."
    }

    $hA = (Get-FileHash $stageA -Algorithm SHA256).Hash
    $hB = (Get-FileHash $stageB -Algorithm SHA256).Hash
    Remove-Item -Force $stageB -ErrorAction SilentlyContinue
    if ($hA -ne $hB) {
        Remove-Item -Force $stageA -ErrorAction SilentlyContinue
        throw "Self-hosting bootstrap fixpoint mismatch: Stage-A SHA256=$hA != Stage-B SHA256=$hB"
    }

    Move-Item -Force $stageA $nativeExe

    Write-Host "[4/4] Compiling standalone native mips-disasm..."
    & $nativeExe build (Join-Path $repoRoot "tools\mips-disasm\main.prl") --target x86_64 -o $disasmExe
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to compile tools/mips-disasm/main.prl natively (exit code $LASTEXITCODE)."
    }

    Write-Host ""
    Write-Host "Cold-start bootstrap complete (Stage-A === Stage-B SHA256=$hA):"
    Write-Host "  Native compiler : $nativeExe ($((Get-Item $nativeExe).Length) bytes, zero .NET/CRT)"
    Write-Host "  MIPS disasm     : $disasmExe ($((Get-Item $disasmExe).Length) bytes, zero .NET/CRT)"
    return
}

# ── Default: 100% Native Self-Hosting Build (Zero .NET / Zero Stage-0) ───────

if ([string]::IsNullOrWhiteSpace($SeedCompiler)) {
    if (Test-Path $nativeExe) {
        $SeedCompiler = $nativeExe
    } elseif (Test-Path (Join-Path $repoRoot ("compiler\prolangc" + $exeExt))) {
        $SeedCompiler = Join-Path $repoRoot ("compiler\prolangc" + $exeExt)
    } else {
        throw "No native prolangc seed binary found at '$nativeExe' or 'compiler\prolangc$exeExt'. Pass -SeedCompiler <path> or run once with -FromStage0 for cold-start recovery."
    }
}

if (-not (Test-Path $SeedCompiler)) {
    throw "Seed compiler not found: $SeedCompiler"
}

$stageA = Join-Path $OutputDir ("prolangc-stageA" + $exeExt)
$stageB = Join-Path $OutputDir ("prolangc-stageB" + $exeExt)
Remove-Item -Force $stageA, $stageB -ErrorAction SilentlyContinue

Write-Host "[1/3] Compiling native Stage-A compiler from compiler\prolang.json using seed '$SeedCompiler'..."
& $SeedCompiler build $compilerPackage -o $stageA
if ($LASTEXITCODE -ne 0) {
    throw "Native Stage-A build failed (exit code $LASTEXITCODE)."
}

Write-Host "[2/3] Recompiling native Stage-B compiler with Stage-A and verifying fixpoint..."
& $stageA build $compilerPackage -o $stageB
if ($LASTEXITCODE -ne 0) {
    Remove-Item -Force $stageA -ErrorAction SilentlyContinue
    throw "Native Stage-B verification build failed (exit code $LASTEXITCODE)."
}

$hA = (Get-FileHash $stageA -Algorithm SHA256).Hash
$hB = (Get-FileHash $stageB -Algorithm SHA256).Hash
Remove-Item -Force $stageB -ErrorAction SilentlyContinue
if ($hA -ne $hB) {
    Remove-Item -Force $stageA -ErrorAction SilentlyContinue
    throw "Native self-hosting fixpoint mismatch: Stage-A SHA256=$hA != Stage-B SHA256=$hB"
}

Move-Item -Force $stageA $nativeExe

Write-Host "[3/3] Compiling standalone native mips-disasm..."
& $nativeExe build (Join-Path $repoRoot "tools\mips-disasm\main.prl") --target x86_64 -o $disasmExe
if ($LASTEXITCODE -ne 0) {
    throw "Failed to compile tools/mips-disasm/main.prl natively (exit code $LASTEXITCODE)."
}

Write-Host ""
Write-Host "Native build complete (Stage-A === Stage-B SHA256=$hA):"
Write-Host "  Native compiler : $nativeExe ($((Get-Item $nativeExe).Length) bytes, zero .NET/CRT)"
Write-Host "  MIPS disasm     : $disasmExe ($((Get-Item $disasmExe).Length) bytes, zero .NET/CRT)"
