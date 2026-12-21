<#
.SYNOPSIS
    Builds the self-hosted native ProLang compiler (`prolangc-native.exe`) and native tools
    (`mips-disasm.exe`) with zero .NET dependency, verifying a bit-for-bit SHA-256 self-hosting
    fixpoint.

.DESCRIPTION
    Bootstrap order (100% zero-.NET):
      1. If an existing native `prolangc-native.exe` seed is present (or `-SeedCompiler` is passed),
         uses it to compile Stage-A and Stage-B from `compiler/prolang.json`.
      2. On a fresh clone (no native binary on disk) or when `-FromBootstrapC` is passed, compiles
         the checked-in portable C99 bootstrap artifact (`compiler/bootstrap/prolangc_bootstrap.c`)
         using any available C compiler (`zig cc`, `clang`, `gcc`, `cc`, or MSVC `cl.exe`) into a
         temporary seed, then builds Stage-A and Stage-B natively and verifies
         `SHA256(Stage-A) === SHA256(Stage-B)`.
      3. Pass `-UpdateBootstrapC` to regenerate `compiler/bootstrap/prolangc_bootstrap.c` from the
         verified native compiler after making compiler changes.

    Stage-0 (the C#/.NET compiler in `src/ProLang/`) is DEPRECATED and is never invoked unless
    `-FromStage0` is explicitly passed.
#>
param(
    [string]$OutputDir = "",
    [string]$SeedCompiler = "",
    [switch]$FromBootstrapC,
    [switch]$UpdateBootstrapC,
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
$bootstrapC = Join-Path $repoRoot "compiler\bootstrap\prolangc_bootstrap.c"
$nativeExe = Join-Path $OutputDir ("prolangc-native" + $exeExt)
$disasmExe = Join-Path $OutputDir ("mips-disasm" + $exeExt)

function Build-CBootstrapSeed([string]$cSource, [string]$outExe) {
    if (-not (Test-Path $cSource)) {
        throw "Portable C bootstrap artifact not found at '$cSource'."
    }
    if (Get-Command zig -ErrorAction SilentlyContinue) {
        Write-Host "  Compiling portable C99 bootstrap seed with 'zig cc'..."
        & zig cc -std=c99 -O1 $cSource -o $outExe
        if ($LASTEXITCODE -ne 0) { throw "zig cc failed to compile $cSource (exit code $LASTEXITCODE)." }
        return
    }
    foreach ($cc in @("clang", "gcc", "cc")) {
        if (Get-Command $cc -ErrorAction SilentlyContinue) {
            Write-Host "  Compiling portable C99 bootstrap seed with '$cc'..."
            & $cc -std=c99 -O1 $cSource -o $outExe
            if ($LASTEXITCODE -ne 0) { throw "$cc failed to compile $cSource (exit code $LASTEXITCODE)." }
            return
        }
    }
    if (Get-Command cl -ErrorAction SilentlyContinue) {
        Write-Host "  Compiling portable C99 bootstrap seed with MSVC 'cl'..."
        $objPath = $outExe + ".obj"
        & cl /nologo /O1 /std:c11 $cSource "/Fe:$outExe" "/Fo:$objPath"
        Remove-Item -Force $objPath -ErrorAction SilentlyContinue
        if ($LASTEXITCODE -ne 0) { throw "MSVC cl failed to compile $cSource (exit code $LASTEXITCODE)." }
        return
    }
    throw "No C compiler found on PATH (tried: zig cc, clang, gcc, cc, cl). Install Zig, Clang/LLVM, GCC, or Visual Studio Build Tools to bootstrap from $cSource."
}

function Run-FixpointAndTools([string]$seedPath, [string]$label) {
    $stageA = Join-Path $OutputDir ("prolangc-stageA" + $exeExt)
    $stageB = Join-Path $OutputDir ("prolangc-stageB" + $exeExt)
    Remove-Item -Force $stageA, $stageB -ErrorAction SilentlyContinue

    Write-Host "[1/3] Compiling native Stage-A compiler from compiler\prolang.json using $label..."
    & $seedPath build $compilerPackage -o $stageA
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

    if ($UpdateBootstrapC) {
        Write-Host "[+] Updating portable C99 bootstrap artifact ($bootstrapC)..."
        & $nativeExe build $compilerPackage --format c -o $bootstrapC
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to regenerate $bootstrapC (exit code $LASTEXITCODE)."
        }
    }

    Write-Host ""
    Write-Host "Native build complete (Stage-A === Stage-B SHA256=$hA):"
    Write-Host "  Native compiler : $nativeExe ($((Get-Item $nativeExe).Length) bytes, zero .NET/CRT)"
    Write-Host "  MIPS disasm     : $disasmExe ($((Get-Item $disasmExe).Length) bytes, zero .NET/CRT)"
    if ($UpdateBootstrapC) {
        Write-Host "  Bootstrap C99   : $bootstrapC ($((Get-Item $bootstrapC).Length) bytes)"
    }
}

if ($FromStage0) {
    Write-Warning "Using DEPRECATED Stage-0 (.NET) bootstrap (-FromStage0). Prefer the portable C99 bootstrap (-FromBootstrapC) or an existing native seed."

    dotnet build -c $Configuration (Join-Path $repoRoot "src\ProLang\ProLang.csproj") --nologo
    if ($LASTEXITCODE -ne 0) { throw "Stage-0 build failed with exit code $LASTEXITCODE." }

    $stage0 = Join-Path $repoRoot "src\ProLang\bin\$Configuration\net11.0\ProLang.dll"
    $stage1Dll = Join-Path $OutputDir "prolangc-stage1.dll"
    $stage1Exe = Join-Path $OutputDir ("prolangc-stage1" + $exeExt)
    dotnet $stage0 (Join-Path $repoRoot "compiler\cli.prl") --apphost -o $stage1Dll
    if ($LASTEXITCODE -ne 0) { throw "Failed to compile Stage-1 via Stage-0 (exit code $LASTEXITCODE)." }

    Run-FixpointAndTools $stage1Exe "Stage-1 (deprecated Stage-0)"
    return
}

# ── Default: 100% Native Self-Hosting or Cold-Start Portable C99 Bootstrap ───

$useCBootstrap = $FromBootstrapC.IsPresent
if (-not $useCBootstrap -and [string]::IsNullOrWhiteSpace($SeedCompiler)) {
    if (Test-Path $nativeExe) {
        $SeedCompiler = $nativeExe
    } elseif (Test-Path (Join-Path $repoRoot ("compiler\prolangc" + $exeExt))) {
        $SeedCompiler = Join-Path $repoRoot ("compiler\prolangc" + $exeExt)
    } else {
        $useCBootstrap = $true
    }
}

if ($useCBootstrap) {
    $cSeedExe = Join-Path $OutputDir ("prolangc-c-seed" + $exeExt)
    Remove-Item -Force $cSeedExe -ErrorAction SilentlyContinue
    try {
        Write-Host "[0/3] Cold-start bootstrap from portable C99 artifact ($bootstrapC)..."
        Build-CBootstrapSeed $bootstrapC $cSeedExe
        Run-FixpointAndTools $cSeedExe "portable C99 bootstrap seed"
    } finally {
        Remove-Item -Force $cSeedExe -ErrorAction SilentlyContinue
    }
    return
}

if (-not (Test-Path $SeedCompiler)) {
    throw "Seed compiler not found: $SeedCompiler"
}

Run-FixpointAndTools $SeedCompiler "native seed '$SeedCompiler'"
