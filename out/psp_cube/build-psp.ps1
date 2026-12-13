<#
.SYNOPSIS
    Builds the Zero C# ProLang PSP project into EBOOT.PBP via ZeroPsp.Sdk.
#>
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [string]$IlcPath = '',
    [string]$ClangPath = '',
    [string]$LldPath = '',
    [string]$CompilerRt = '',
    [string]$ZeroPspSdkPath = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Resolve-ToolPath {
    param(
        [string]$ExplicitPath,
        [string]$ToolName,
        [string[]]$FallbackDirs
    )

    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath)) {
        return $ExplicitPath
    }

    $cmd = Get-Command $ToolName -ErrorAction SilentlyContinue
    if ($null -ne $cmd) {
        return $cmd.Source
    }

    foreach ($dir in $FallbackDirs) {
        if (-not [string]::IsNullOrWhiteSpace($dir)) {
            $candidate = Join-Path $dir "$ToolName.exe"
            if (Test-Path $candidate) {
                return $candidate
            }
        }
    }

    return ''
}

function Test-ClangSupportsMipsel {
    param([string]$ClangExe)
    if ([string]::IsNullOrWhiteSpace($ClangExe) -or -not (Test-Path $ClangExe)) {
        return $false
    }
    $targets = & $ClangExe --print-targets 2>$null | Out-String
    return $targets -match '\bmipsel\b'
}

$projectPath = Join-Path $PSScriptRoot 'psp_cube.csproj'
if (-not (Test-Path $projectPath)) {
    throw "Project file was not found: '$projectPath'."
}

$llvmDirs = @(
    (Join-Path $env:ProgramFiles 'LLVM\bin'),
    (Join-Path ${env:ProgramFiles(x86)} 'LLVM\bin')
)
$zigDirs = @(
    (Join-Path $env:LOCALAPPDATA 'Microsoft\WinGet\Links')
)

$resolvedClang = Resolve-ToolPath -ExplicitPath $ClangPath -ToolName 'clang' -FallbackDirs $llvmDirs
$resolvedClangSubcommand = ''
$resolvedTargetTriple = ''
$resolvedLld = Resolve-ToolPath -ExplicitPath $LldPath -ToolName 'ld.lld' -FallbackDirs $llvmDirs

if ([string]::IsNullOrWhiteSpace($ClangPath) -and -not (Test-ClangSupportsMipsel -ClangExe $resolvedClang)) {
    $resolvedZig = Resolve-ToolPath -ExplicitPath '' -ToolName 'zig' -FallbackDirs $zigDirs
    if (-not [string]::IsNullOrWhiteSpace($resolvedZig)) {
        $resolvedClang = $resolvedZig
        $resolvedClangSubcommand = 'cc'
        $resolvedTargetTriple = 'mipsel-freestanding-eabi'
    }
}

if ([string]::IsNullOrWhiteSpace($resolvedClang) -or [string]::IsNullOrWhiteSpace($resolvedLld)) {
    throw 'MIPS32 LLVM compiler (clang with mipsel target or zig) and ld.lld were not found.'
}

if ([string]::IsNullOrWhiteSpace($resolvedClangSubcommand) -and -not (Test-ClangSupportsMipsel -ClangExe $resolvedClang)) {
    throw "Found clang at '$resolvedClang', but it was built without the 'mipsel' LLVM target."
}

$resolvedIlc = $IlcPath
if ([string]::IsNullOrWhiteSpace($resolvedIlc)) {
    $ilcCandidates = Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Programs\ZeroPsp\ilc-*\tools\ilc.exe') -ErrorAction SilentlyContinue | Sort-Object FullName -Descending
    if ($null -ne $ilcCandidates) {
        $firstIlc = $ilcCandidates | Select-Object -First 1
        if ($null -ne $firstIlc) {
            $resolvedIlc = $firstIlc.FullName
        }
    }
}

if ([string]::IsNullOrWhiteSpace($resolvedIlc) -or -not (Test-Path $resolvedIlc)) {
    throw 'NativeAOT-LLVM ilc.exe was not found under %LOCALAPPDATA%\Programs\ZeroPsp\ilc-*\tools\ilc.exe.'
}

$resolvedCompilerRt = $CompilerRt
if ([string]::IsNullOrWhiteSpace($resolvedCompilerRt)) {
    $defaultCompilerRt = Join-Path $env:LOCALAPPDATA 'Programs\ZeroPsp\lib\mipsel\libcompiler_rt.a'
    if (Test-Path $defaultCompilerRt) {
        $resolvedCompilerRt = $defaultCompilerRt
    }
}

$dotnetArgs = [System.Collections.Generic.List[string]]::new()
$dotnetArgs.Add('build')
$dotnetArgs.Add($projectPath)
$dotnetArgs.Add('-c')
$dotnetArgs.Add($Configuration)
$dotnetArgs.Add('-p:ZeroTarget=psp')
$dotnetArgs.Add("-p:ZeroPspIlcPath=$resolvedIlc")
$dotnetArgs.Add("-p:ZeroPspClangPath=$resolvedClang")
$dotnetArgs.Add("-p:ZeroPspLldPath=$resolvedLld")

if (-not [string]::IsNullOrWhiteSpace($resolvedClangSubcommand)) {
    $dotnetArgs.Add("-p:ZeroPspClangSubcommand=$resolvedClangSubcommand")
}
if (-not [string]::IsNullOrWhiteSpace($resolvedTargetTriple)) {
    $dotnetArgs.Add("-p:ZeroPspTargetTriple=$resolvedTargetTriple")
}
if (-not [string]::IsNullOrWhiteSpace($resolvedCompilerRt)) {
    $dotnetArgs.Add("-p:ZeroPspCompilerRtPath=$resolvedCompilerRt")
}
if (-not [string]::IsNullOrWhiteSpace($ZeroPspSdkPath)) {
    $dotnetArgs.Add("-p:ZeroPspSdkPath=$ZeroPspSdkPath")
}

& dotnet @dotnetArgs
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$ebootPath = Join-Path $PSScriptRoot "bin\$Configuration\net11.0\psp\EBOOT.PBP"
if (Test-Path $ebootPath) {
    Write-Host "Built PSP package: $ebootPath" -ForegroundColor Green
}