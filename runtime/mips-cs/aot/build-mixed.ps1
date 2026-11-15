param([string]$Distro = 'Ubuntu-24.04')
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath("$PSScriptRoot/../../..")
$out = "$repo/artifacts/mips-cs/psp"
Push-Location $repo
try {
    & "$repo/runtime/mips-cs/build-psp.ps1" -Distro $Distro -GenerateOnly
    if ($LASTEXITCODE) { throw 'generation failed' }
    & dotnet run --project "$PSScriptRoot/compiler/Aot.csproj" -c Release -- "$repo/runtime/mips-cs/portable/bin/Release/net10.0/Portable.dll" "$out/aot.s"
    if ($LASTEXITCODE) { throw 'AOT generation failed' }
    $file = "$out/runtime.c"
    $src = [IO.File]::ReadAllText($file)
    $needle = 'static uint8_t* Metadata_Image = ((void*)0);'
    if (($src.Split(@($needle), [StringSplitOptions]::None).Length - 1) -ne 1) { throw 'Metadata_Image declaration changed' }
    $src = $src.Replace($needle, 'uint8_t* Metadata_Image = ((void*)0);')
    foreach ($name in @('Arithmetic_MakeInt32','Arithmetic_IsTruthy','Arithmetic_ExpectInt32','Metadata_ReadU8','Arithmetic_Binary')) {
        $pattern = '(?m)^[^\r\n;{}]*\b' + [regex]::Escape($name) + '\([^;\r\n]*\)\{'
        $matches = [regex]::Matches($src,$pattern)
        if ($matches.Count -ne 1) { throw "Expected one definition of $name; found $($matches.Count)" }
        $start = $matches[0].Index; $open = $start + $matches[0].Length - 1; $depth = 0; $end = -1
        for ($i = $open; $i -lt $src.Length; $i++) {
            if ($src[$i] -eq '{') { $depth++ }
            elseif ($src[$i] -eq '}') { $depth--; if ($depth -eq 0) { $end = $i; break } }
        }
        if ($end -lt 0) { throw "Unclosed definition of $name" }
        $src = $src.Remove($start,$end-$start+1)
    }
    [IO.File]::WriteAllText($file,$src,[Text.UTF8Encoding]::new($false))
    New-Item -ItemType Directory -Force "$repo/artifacts/mips-cs/aot-m0-mixed" | Out-Null
    $linuxRepo = (& wsl -d $Distro --exec wslpath -a $repo).Trim()
    & wsl -d $Distro --exec bash -lc 'set -e; export PSPDEV=$HOME/pspdev-tmp/pspdev; export PATH=$PSPDEV/bin:$PATH; cd "$1/artifacts/mips-cs/psp"; psp-gcc -G0 -c aot.s -o aot.o; make -f "$1/runtime/mips-cs/psp/Makefile.psp" RUNTIME_DIR="$1/runtime/mips-cs/psp" "OBJS=runtime.o aot.o"; psp-nm -A aot.o > "$1/runtime/mips-cs/aot/nm.txt"; psp-objdump -d prolang-csharp-runtime.elf > "$1/artifacts/mips-cs/aot-m0-mixed/mixed-objdump.txt"; psp-size prolang-csharp-runtime.elf' _ $linuxRepo
    if ($LASTEXITCODE) { throw 'mixed PSP build failed' }
    & "$PSScriptRoot/write-objdump-excerpt.ps1" -Disassembly "$repo/artifacts/mips-cs/aot-m0-mixed/mixed-objdump.txt" -OutputPath "$PSScriptRoot/objdump-excerpt.txt"
} finally { Pop-Location }

