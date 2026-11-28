param(
    [string]$Distro = 'Ubuntu-24.04',
    [string[]]$Classes = @('Metadata', 'TypeSystem', 'Decoder', 'Verifier', 'Planner', 'Loader',
                          'Jit', 'MipsAssembler', 'RegisterCache', 'Runtime'),
    [switch]$Optimize,
    [switch]$Profile,
    [switch]$Ir,
    [switch]$IrTune,
    [switch]$IrColor,
    [switch]$IrHot,
    [switch]$IrLoop,
    [ValidateSet('M4a','M4b')][string]$PlatformStage
)

$ErrorActionPreference = 'Stop'
if ($IrTune -and !$Ir) { throw '-IrTune requires -Ir' }
if ($IrColor -and !$IrTune) { throw '-IrColor requires -IrTune' }
if ($IrHot -and !$IrColor) { throw '-IrHot requires -IrColor' }
if ($IrLoop -and !$IrHot) { throw '-IrLoop requires -IrHot' }
$repo = [IO.Path]::GetFullPath("$PSScriptRoot/../../..")
$psp = "$repo/runtime/mips-cs/psp"
$out = "$repo/artifacts/mips-cs/psp"
$workName = if ($PlatformStage) { "aot-m4/$PlatformStage" } elseif ($Profile) { 'aot-m3a-profile' } elseif ($Ir) { 'aot-m3b-ir' } elseif ($Optimize) { 'aot-m3a-hot' } else { 'aot-m2-build' }
$work = "$repo/artifacts/mips-cs/$workName"
$utf8 = [Text.UTF8Encoding]::new($false)

function Read-Source([string]$Path) {
    [IO.File]::ReadAllText($Path).Replace("`r`n", "`n")
}

function Replace-One([string]$Source, [string]$Pattern, [scriptblock]$Replace) {
    $found = [regex]::Matches($Source, $Pattern)
    if ($found.Count -ne 1) { throw "Expected one match for $Pattern, found $($found.Count)" }
    $hit = $found[0]
    $Source.Substring(0, $hit.Index) + (& $Replace $hit) + $Source.Substring($hit.Index + $hit.Length)
}

Push-Location $repo
try {
    & "$repo/runtime/mips-cs/build-psp.ps1" -Distro $Distro -GenerateOnly
    if ($LASTEXITCODE) { throw 'C generation failed' }

    New-Item -ItemType Directory -Force $work | Out-Null
    $portable = "$repo/runtime/mips-cs/portable/bin/Release/net10.0/Portable.dll"
    if ($PlatformStage) {
        $legacy = ($PlatformStage -eq 'M4a').ToString().ToLowerInvariant()
        & dotnet build "$PSScriptRoot/platform/Platform.csproj" -c Release "-p:LegacyRenderer=$legacy" --nologo -v quiet
        if ($LASTEXITCODE) { throw 'PSP platform project build failed' }
        $portable = "$PSScriptRoot/platform/bin/Release/net10.0/Platform.dll"
    }
    $aotArgs = @($portable, "$work/aot.s", '--classes', ($Classes -join ','))
    if ($Optimize) { $aotArgs += '--optimize' }
    if ($Profile) { $aotArgs += '--profile' }
    if ($Ir) { $aotArgs += '--ir' }
    if ($IrTune) { $aotArgs += '--ir-tune' }
    if ($IrColor) { $aotArgs += '--ir-color' }
    if ($IrHot) { $aotArgs += '--ir-hot' }
    if ($IrLoop) { $aotArgs += '--ir-loop' }
    & dotnet run --project "$PSScriptRoot/compiler/Aot.csproj" -c Release -- @aotArgs
    if ($LASTEXITCODE) { throw 'AOT generation failed' }

    $manifest = Get-Content "$work/aot.json" -Raw | ConvertFrom-Json -AsHashtable
    $src = Read-Source "$out/runtime.c"
    foreach ($name in $manifest.Methods | Where-Object { $_ -notin $manifest.PlatformMethods }) {
        # The translator emits each function under one #line directive, and the
        # declaration before the bodies remains in place for every C caller.
        $pattern = '(?m)^#line [^\n]*\n[^\n;{}]*\b' + [regex]::Escape($name) + '\([^;\n]*\)\{\n(?s:.*?)(?=^#line |^#include "entry\.h")'
        $src = Replace-One $src $pattern { param($hit) '' }
    }
    if ($manifest.Methods -contains 'Runtime_Fail') {
        # Host_Fail longjmps to main. Preserve what GCC inferred from the old C
        # body so its hot callers can still treat a failure edge as terminal.
        $src = Replace-One $src '(?m)^int32_t Runtime_Fail\([^;\n]*\);$' {
            param($hit) '__attribute__((noreturn)) ' + $hit.Value
        }
    }

    foreach ($name in $manifest.FieldsOwned.Keys | Where-Object { $_ -notin $manifest.PlatformFields }) {
        $pattern = '(?m)^static (?<type>[\w* ]+) ' + [regex]::Escape($name) + '(?: = (?<value>[^;\n]*))?;$'
        $src = Replace-One $src $pattern {
            param($hit)
            $type = $hit.Groups['type'].Value
            $declaration = "extern $type $name;"
            if ($manifest.FieldsOwned[$name]) {
                # This reproduces the C# compiler's literal substitution and
                # lets the remaining C folds depend on these constants.
                $value = $hit.Groups['value'].Value
                if (!$value) { throw "Missing initializer for $name" }
                $declaration += "`n#define $name (($type)($value))"
            }
            $declaration
        }
    }

    foreach ($name in $manifest.FieldsUsed) {
        $pattern = '(?m)^static (?=[\w* ]+ ' + [regex]::Escape($name) + '(?: = [^;\n]*)?;$)'
        $src = Replace-One $src $pattern { param($hit) '' }
    }

    if ($PlatformStage) {
        $src = Replace-One $src '(?m)^#include "host\.h"$' { ' #include "hot-support.h"'.TrimStart() }
        $src = Replace-One $src '(?m)^#include "entry\.h"$' { '' }
        [IO.File]::WriteAllText("$work/runtime.c", $src + "`n#include `"aot.layout.h`"`n", $utf8)
        Copy-Item "$PSScriptRoot/platform/hot-support.h" "$work/hot-support.h" -Force
        $objects = 'runtime.o aot.o'
        if ($PlatformStage -eq 'M4a') {
            Copy-Item "$PSScriptRoot/platform/legacy-renderer.c" "$work/legacy-renderer.c" -Force
            $objects += ' legacy-renderer.o'
        }
        $linuxRepo = (& wsl -d $Distro --exec wslpath -a $repo).Trim()
        if ($LASTEXITCODE) { throw 'Cannot resolve WSL repository path' }
        & wsl -d $Distro --exec bash -lc 'set -e; export PSPDEV=${PSPDEV:-$HOME/pspdev-tmp/pspdev}; export PATH=$PSPDEV/bin:$PATH; cd "$1/artifacts/mips-cs/$2"; psp-gcc -G0 -c aot.s -o aot.o; make -B -o aot.o -f "$1/runtime/mips-cs/aot/platform/Makefile.psp" "OBJS=$3"; set -- $3; for object; do if [ "$object" != aot.o ]; then source=${object%.o}.c; psp-gcc -MM "$source"; fi; done > c-dependencies.txt; wc -l runtime.c hot-support.h aot.layout.h > c-lines.txt; if [ -f legacy-renderer.c ]; then wc -l legacy-renderer.c ../../../../native/prl_psp.h >> c-lines.txt; fi; psp-nm --defined-only --extern-only aot.o > aot.nm; psp-nm -an prolang-csharp-runtime.elf > symbols.txt; psp-objdump -dz prolang-csharp-runtime.elf > mixed-objdump.txt; psp-size -A prolang-csharp-runtime.elf' _ $linuxRepo $workName $objects
        if ($LASTEXITCODE) { throw 'Hybrid PSP build failed' }
        Copy-Item "$work/prolang-csharp-runtime.elf" "$out/prolang-csharp-runtime.elf" -Force
        Copy-Item "$work/EBOOT.PBP" "$out/EBOOT.PBP" -Force
        Write-Host "Hybrid PSP runtime ($PlatformStage): $out/EBOOT.PBP"
        return
    }

    $headers = [ordered]@{
        'host.h' = Read-Source "$psp/host.h"
        'arrays.h' = Read-Source "$psp/arrays.h"
        'entry.h' = Read-Source "$psp/entry.h"
    }
    if ($manifest.FieldsOwned.Contains('Interpreter_Steps') -or $manifest.FieldsUsed -contains 'Interpreter_Steps') {
        # The host declares this before runtime.c so Host_Counter can take its address.
        # The selected C or AOT implementation supplies the only definition.
        $headers['host.h'] = Replace-One $headers['host.h'] '(?m)^static int32_t Interpreter_Steps;$' {
            param($hit) 'extern int32_t Interpreter_Steps;'
        }
    }
    foreach ($name in $manifest.Helpers) {
        $pattern = '(?m)^static (?=[\w* ]*' + [regex]::Escape($name) + '\([^\n]*\)\s*[{;])'
        $definitions = 0
        foreach ($header in @($headers.Keys)) {
            $hits = [regex]::Matches($headers[$header], $pattern)
            $definitions += $hits.Count
            $headers[$header] = [regex]::Replace($headers[$header], $pattern, '')
        }
        if (!$definitions) { throw "No C helper declaration or definition for $name" }
    }

    $headers['host.h'] = $headers['host.h'].Replace('"../../psp-v/host.h"', '"../../../runtime/psp-v/host.h"')
    if ($Profile) {
        if (!$manifest.ProfileBlocks.Count) { throw 'No hot methods selected for profiling' }
        $headers['host.h'] = Replace-One $headers['host.h'] '(?m)^(?:static )?void Host_Present\(' {
            param($hit)
            "#define AOT_PROFILE_BLOCKS $($manifest.ProfileBlocks.Count)`n#include `"aot.profile.h`"`n" + $hit.Value
        }
        # Host_Present may have been made public for assembly callers.
        $headers['host.h'] = Replace-One $headers['host.h'] 'prl_host_swap\(\);' {
            param($hit) $hit.Value + ' aot_profile_present();'
        }
        $headers['entry.h'] = Replace-One $headers['entry.h'] 'prl_host_finish\(status\);' {
            param($hit) 'if (aot_profile_write()) status = 1; ' + $hit.Value
        }
        Copy-Item "$PSScriptRoot/psp-profile.h" "$work/aot.profile.h" -Force
    }
    foreach ($header in $headers.Keys) {
        [IO.File]::WriteAllText("$work/$header", $headers[$header], $utf8)
    }
    [IO.File]::WriteAllText("$work/runtime.c", $src + "`n#include `"aot.layout.h`"`n", $utf8)

    $linuxRepo = (& wsl -d $Distro --exec wslpath -a $repo).Trim()
    if ($LASTEXITCODE) { throw 'Cannot resolve WSL repository path' }
    & wsl -d $Distro --exec bash -lc 'set -e; export PSPDEV=${PSPDEV:-$HOME/pspdev-tmp/pspdev}; export PATH=$PSPDEV/bin:$PATH; cd "$1/artifacts/mips-cs/$2"; psp-gcc -G0 -c aot.s -o aot.o; make -B -o aot.o -f "$1/runtime/mips-cs/psp/Makefile.psp" RUNTIME_DIR="$1/runtime/mips-cs/psp" "OBJS=runtime.o aot.o"; psp-nm --defined-only --extern-only aot.o > aot.nm; psp-objdump -dz prolang-csharp-runtime.elf > mixed-objdump.txt; if [ "$2" = aot-m3a-profile ]; then psp-nm -S --defined-only prolang-csharp-runtime.elf > sizes.txt; fi; psp-size -A prolang-csharp-runtime.elf; psp-size prolang-csharp-runtime.elf' _ $linuxRepo $workName
    if ($LASTEXITCODE) { throw 'Mixed PSP build failed' }

    $symbols = @(Get-Content "$work/aot.nm" | ForEach-Object { ($_ -split '\s+')[-1] })
    $expected = @($manifest.Methods) + @($manifest.FieldsOwned.Keys)
    if ($Profile) { $expected += 'ProLang_AotProfileCounters' }
    $difference = @(Compare-Object ($expected | Sort-Object) ($symbols | Sort-Object))
    if ($difference.Count -ne 0) { throw "AOT symbol mismatch: $($difference | Out-String)" }

    Copy-Item "$work/prolang-csharp-runtime.elf" "$out/prolang-csharp-runtime.elf" -Force
    Copy-Item "$work/EBOOT.PBP" "$out/EBOOT.PBP" -Force
    Write-Host "Mixed PSP runtime: $out/EBOOT.PBP ($($manifest.Methods.Count) methods, $($manifest.FieldsOwned.Count) fields)"
} finally {
    Pop-Location
}
