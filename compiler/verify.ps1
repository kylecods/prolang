<#
.SYNOPSIS
    Zero-.NET native verification suite for the self-hosted ProLang compiler (`prolangc`).

.DESCRIPTION
    Strictly uses `artifacts/prolangc/prolangc-native.exe` (never Stage-0 / `dotnet`):
      1. Self-hosting fixpoint build (`compiler/build.ps1`: Stage-A === Stage-B SHA-256)
      2. Native IDE package build (`ide/prolang.json` -> `ide/ide.exe`)
      3. Native pure-ProLang test packages (`tests/edit`, `tests/lsp`, `tests/ide`,
         `tests/debug`, `tests/gfx`, `tests/gui`, `tests/async`, `tests/net`, `tests/http`,
         `tests/xml`, `tests/soap`, `tests/os`, `tests/types`, `tests/json`, `tests/runtime`, `tests/web`,
         `tests/compress`, `tests/switch`, `tests/names`, `tests/time`, `tests/log`, `tests/platforms`,
         `tests/std`), and `tests/gfx` and `tests/gui` again without a screen (`--platform headless`)
      4. All native examples in `examples/` (compile + execute, with interactive-only
         examples reported separately as build-only)
      5. Compiler CLI checks (`--debug --listing`, `disasm --validate`, `format`, `--platform`, MIPS VM)

    Reports executed passes, build-only passes, and failures separately and exits non-zero
    on any failure.
#>
param(
    [switch]$SkipBuild,
    [switch]$SkipIde,
    [switch]$SkipTests,
    [switch]$SkipExamples
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$prolangc = Join-Path $repoRoot "artifacts\prolangc\prolangc-native.exe"
$mipsDisasm = Join-Path $repoRoot "artifacts\prolangc\mips-disasm.exe"
$workDir = Join-Path $repoRoot "artifacts\verify-tmp"

$executedPassed = 0
$buildOnlyPassed = 0
$failed = 0
$failures = [System.Collections.Generic.List[string]]::new()

function Record-Fail([string]$name, [string]$reason) {
    $script:failed++
    $script:failures.Add("$name :: $reason")
    Write-Host "  [FAIL] $name :: $reason" -ForegroundColor Red
}

function Invoke-NativeExe([string]$exePath, [string[]]$exeArgs) {
    # Use System.Diagnostics.Process directly (avoids PowerShell's StandardOutputEncoding error
    # on native processes) and retry briefly if Windows Defender is scanning a freshly emitted PE.
    for ($attempt = 0; $attempt -lt 6; $attempt++) {
        try {
            $psi = [System.Diagnostics.ProcessStartInfo]::new()
            $psi.FileName = $exePath
            $psi.WorkingDirectory = $repoRoot
            $psi.UseShellExecute = $false
            $psi.RedirectStandardOutput = $true
            $psi.RedirectStandardError = $true
            foreach ($a in $exeArgs) {
                [void]$psi.ArgumentList.Add($a)
            }
            $proc = [System.Diagnostics.Process]::Start($psi)
            $stdoutTask = $proc.StandardOutput.ReadToEndAsync()
            $stderrTask = $proc.StandardError.ReadToEndAsync()
            if (-not $proc.WaitForExit(60000)) {
                try { $proc.Kill($true) } catch {}
                return @{ Ok = $false; ExitCode = -1; Output = "timed out after 60s" }
            }
            $stdout = $stdoutTask.GetAwaiter().GetResult()
            $stderr = $stderrTask.GetAwaiter().GetResult()
            $combined = if ([string]::IsNullOrWhiteSpace($stderr)) { $stdout } elseif ([string]::IsNullOrWhiteSpace($stdout)) { $stderr } else { "$stdout`n$stderr" }
            return @{ Ok = ($proc.ExitCode -eq 0); ExitCode = $proc.ExitCode; Output = $combined }
        } catch {
            if ($attempt -eq 5) {
                return @{ Ok = $false; ExitCode = -1; Output = $_.Exception.Message }
            }
            Start-Sleep -Milliseconds 350
        }
    }
}

try {
    if (Test-Path $workDir) { Remove-Item -Recurse -Force $workDir }
    New-Item -ItemType Directory -Path $workDir -Force | Out-Null

    # ── 1. Self-Hosting Native Fixpoint Build ────────────────────────────────
    if (-not $SkipBuild) {
        Write-Host "`n[1/5] Native self-hosting fixpoint build (compiler/build.ps1)..." -ForegroundColor Cyan
        & (Join-Path $repoRoot "compiler\build.ps1")
        if ($LASTEXITCODE -ne 0) {
            throw "compiler/build.ps1 failed with exit code $LASTEXITCODE"
        }
        $executedPassed++
    }

    if (-not (Test-Path $prolangc)) {
        throw "Native compiler not found at $prolangc"
    }

    $verOut = & $prolangc version 2>&1
    if ($LASTEXITCODE -ne 0) {
        Record-Fail "prolangc version" ($verOut -join " ")
    } else {
        Write-Host "  [PASS] prolangc version => $($verOut -join ' ')" -ForegroundColor Green
        $executedPassed++
    }

    if (Test-Path $mipsDisasm) {
        $mdRes = Invoke-NativeExe $mipsDisasm @("--demo")
        if ($mdRes.Ok -and $mdRes.Output -match "validation: 0 error\(s\)") {
            Write-Host "  [PASS] mips-disasm --demo" -ForegroundColor Green
            $executedPassed++
        } else {
            Record-Fail "mips-disasm --demo" "exit=$($mdRes.ExitCode) $($mdRes.Output)"
        }
    }

    # ── 2. Native IDE Build ──────────────────────────────────────────────────
    if (-not $SkipIde) {
        Write-Host "`n[2/5] Building native IDE package (ide/prolang.json)..." -ForegroundColor Cyan
        $ideOut = & $prolangc build (Join-Path $repoRoot "ide") 2>&1
        if ($LASTEXITCODE -ne 0) {
            Record-Fail "ide package build" ($ideOut -join " | ")
        } else {
            Write-Host "  [BUILD-ONLY] ide/ide.exe (interactive GUI; 0 validation errors)" -ForegroundColor DarkGreen
            $buildOnlyPassed++
        }
    }

    # ── 3. Native Pure-ProLang Test Suites ───────────────────────────────────
    if (-not $SkipTests) {
        Write-Host "`n[3/5] Running native ProLang test packages..." -ForegroundColor Cyan
        $testPkgs = @(
            "tests\edit",
            "tests\lsp",
            "tests\ide",
            "tests\debug",
            "tests\gfx",
            "tests\gui",
            "tests\async",
            "tests\net",
            "tests\http",
            "tests\xml",
            "tests\soap",
            "tests\os",
            "tests\console",
            "tests\types",
            "tests\json",
            "tests\markdown",
            "tests\profile",
            "tests\runtime",
            "tests\web",
            "tests\compress",
            "tests\switch",
            "tests\names",
            "tests\time",
            "tests\log",
            "tests\platforms",
            "tests\wasm",
            "tests\std"
        )
        # The drawing and widget tests also run without a screen: nothing of them may depend on Windows
        $testRuns = @($testPkgs | ForEach-Object { @{ Package = $_; Platform = "windows" } })
        $testRuns += @{ Package = "tests\gfx"; Platform = "headless" }
        $testRuns += @{ Package = "tests\gui"; Platform = "headless" }
        $testRuns += @{ Package = "tests\profile"; Platform = "headless" }
        foreach ($run in $testRuns) {
            $pkgPath = Join-Path $repoRoot $run.Package
            $pkg = $run.Package
            if ($run.Platform -ne "windows") { $pkg = "$pkg --platform $($run.Platform)" }
            $binName = ($pkg -replace "[^A-Za-z0-9]+", "_") + ".exe"
            $outExe = Join-Path $workDir $binName
            $extraBuildFlags = @()
            if ($run.Package -eq "tests\profile" -and $run.Platform -eq "windows") { $extraBuildFlags = @("--listing") }
            $buildOut = & $prolangc build $pkgPath --platform $run.Platform @extraBuildFlags -o $outExe 2>&1
            if ($LASTEXITCODE -ne 0) {
                Record-Fail "$pkg (build)" (($buildOut | Select-Object -First 4) -join " | ")
                continue
            }
            $runArgs = @()
            if ($pkg -eq "tests\debug") {
                $dbgTargetsDir = Join-Path $workDir "debug_targets"
                New-Item -ItemType Directory -Path $dbgTargetsDir -Force | Out-Null
                $dbgTargetNames = @("flow", "values", "split", "crash", "exit_code", "spin", "failures", "arms", "async_flow", "async_main")
                $targetFail = $false
                foreach ($tn in $dbgTargetNames) {
                    $tsrc = Join-Path $repoRoot "tests\debug\targets\$tn.prl"
                    $tout = Join-Path $dbgTargetsDir "$tn.exe"
                    $tb = & $prolangc build $tsrc --target x86_64 --debug -o $tout 2>&1
                    if ($LASTEXITCODE -ne 0) {
                        Record-Fail "tests\debug target $tn (build)" ($tb -join " | ")
                        $targetFail = $true
                        break
                    }
                }
                if (-not $targetFail) {
                    $lsrc = Join-Path $repoRoot "tests\debug\targets\listed.prl"
                    $lout = Join-Path $dbgTargetsDir "listed.exe"
                    $lb = & $prolangc build $lsrc --target x86_64 --listing -o $lout 2>&1
                    if ($LASTEXITCODE -ne 0) {
                        Record-Fail "tests\debug target listed (build)" ($lb -join " | ")
                        $targetFail = $true
                    }
                }
                if (-not $targetFail) {
                    $wflowSrc = Join-Path $repoRoot "tests\debug\targets\flow.prl"
                    $wflowOut = Join-Path $dbgTargetsDir "flow.wasm"
                    $wfb = & $prolangc build $wflowSrc --target wasm --debug --listing -o $wflowOut 2>&1
                    if ($LASTEXITCODE -ne 0) {
                        Record-Fail "tests\debug target flow.wasm (build)" ($wfb -join " | ")
                        $targetFail = $true
                    }
                }
                if (-not $targetFail) {
                    $wshowDir = Join-Path $repoRoot "examples\46-web-widget-showcase"
                    $wshowOut = Join-Path $dbgTargetsDir "showcase.wasm"
                    $wsb = & $prolangc build $wshowDir --target wasm --debug --listing -o $wshowOut 2>&1
                    if ($LASTEXITCODE -ne 0) {
                        Record-Fail "tests\debug target showcase.wasm (build)" ($wsb -join " | ")
                        $targetFail = $true
                    }
                }
                if ($targetFail) { continue }
                $runArgs = @($dbgTargetsDir)
            }
            $runRes = Invoke-NativeExe $outExe $runArgs
            if ($runRes.Ok) {
                $summaryLine = ($runRes.Output -split "`n" | Where-Object { $_.Trim() -ne "" } | Select-Object -Last 1)
                Write-Host "  [PASS] $pkg => $summaryLine" -ForegroundColor Green
                $executedPassed++
            } else {
                # The checks that failed, or how it ended when it did not get that far
                $lines = @($runRes.Output -split "`r?`n" | Where-Object { $_.Trim() -ne "" })
                $shown = @($lines | Where-Object { $_ -match "^\s*FAIL " } | Select-Object -First 12) + @($lines | Select-Object -Last 3)
                Record-Fail "$pkg (run)" "exit=$($runRes.ExitCode)`n      $($shown -join "`n      ")"
            }
        }
    }

    # ── 4. Native Examples (Compile + Run) ───────────────────────────────────
    if (-not $SkipExamples) {
        Write-Host "`n[4/5] Building and running native examples..." -ForegroundColor Cyan

        $fileExamples = @(
            @{ Path = "examples\01-syntax-types\01_syntax_types.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\02-operators\02_operators.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\03-control-flow\03_control_flow.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\04-functions\04_functions.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\06-structs\structs.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\07-strings\strings.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\08-ring-buffer\ring-buffer.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\09-json-parser\json-parser.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\09-json-parser\json-parser-tests.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\09-json-parser\json-file-utils.prl"; Args = @("compiler/prolang.json"); Interactive = $false },
            @{ Path = "examples\10-lox\lox.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\11-std\dynarray_demo.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\12-snake\snake.prl"; Args = @(); Interactive = $true },
            @{ Path = "examples\14-chip-8\chip-8.prl"; Args = @("--self-test"); Interactive = $false },
            @{ Path = "examples\19-args\args-demo.prl"; Args = @("src.txt", "dst.txt", "--jobs", "4", "--force"); Interactive = $false },
            @{ Path = "examples\22-attributes\attributes.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\22-attributes\generic_attributes.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\23-arrays-and-slices\arrays_and_slices.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\24-generics-and-hashing\generics_and_hashing.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\25-ffi-pointers-allegrex\ffi_pointers_allegrex.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\26-collections\collections_demo.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\27-mips-disasm\mips_disasm_demo.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\28-self-hosted-mips-compiler\self_hosted_mips_demo.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\29-floats-and-callbacks\floats_and_callbacks.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\30-async-await\async_await.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\31-memory-gc-and-regions\memory_gc_regions.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\34-tcp-sockets\tcp_sockets.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\35-http-server\http_server.prl"; Args = @("--self-test"); Interactive = $false },
            @{ Path = "examples\36-xml-reader\xml_reader.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\37-xml-writer\xml_writer.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\38-soap-server\soap_server.prl"; Args = @("--self-test"); Interactive = $false },
            @{ Path = "examples\39-http-streaming\http_streaming.prl"; Args = @("--self-test"); Interactive = $false },
            @{ Path = "examples\40-http-files\http_files.prl"; Args = @("--self-test"); Interactive = $false },
            @{ Path = "examples\41-json\json.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\42-web-api\web_api.prl"; Args = @("--self-test"); Interactive = $false },
            @{ Path = "examples\43-web-workers\web_workers.prl"; Args = @("--self-test"); Interactive = $false },
            @{ Path = "examples\44-switch-and-namespaces\main.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\45-logging-and-time\logging_and_time.prl"; Args = @(); Interactive = $false },
            @{ Path = "examples\46-web-widget-showcase\server.prl"; Args = @("--self-test"); Interactive = $false },
            @{ Path = "examples\48-markdown\markdown_demo.prl"; Args = @(); Interactive = $false }
        )

        $idx = 0
        foreach ($ex in $fileExamples) {
            $idx++
            $srcPath = Join-Path $repoRoot $ex.Path
            $outExe = Join-Path $workDir ("ex_" + $idx + "_" + [IO.Path]::GetFileNameWithoutExtension($srcPath) + ".exe")
            $buildOut = & $prolangc build $srcPath --target x86_64 -o $outExe 2>&1
            if ($LASTEXITCODE -ne 0) {
                Record-Fail "$($ex.Path) (build)" (($buildOut | Select-Object -First 4) -join " | ")
                continue
            }
            if ($ex.Interactive) {
                Write-Host "  [BUILD-ONLY] $($ex.Path) (interactive; 0 validation errors)" -ForegroundColor DarkGreen
                $buildOnlyPassed++
                continue
            }
            $runRes = Invoke-NativeExe $outExe $ex.Args
            if ($runRes.Ok) {
                $firstLine = ($runRes.Output -split "`n" | Where-Object { $_.Trim() -ne "" } | Select-Object -First 1)
                Write-Host "  [PASS] $($ex.Path) => $firstLine" -ForegroundColor Green
                $executedPassed++
            } else {
                Record-Fail "$($ex.Path) (run)" "exit=$($runRes.ExitCode) $(($runRes.Output -split "`n" | Select-Object -Last 3) -join ' | ')"
            }
        }

        # Package examples (`32-packages/app` and `33-native-gui`)
        $depsOut = & $prolangc deps (Join-Path $repoRoot "examples\32-packages\app") 2>&1
        if ($LASTEXITCODE -ne 0) {
            Record-Fail "examples\32-packages\app (deps)" ($depsOut -join " | ")
        } else {
            Write-Host "  [PASS] examples\32-packages\app (deps)" -ForegroundColor Green
            $executedPassed++
        }

        $pkgExamples = @(
            @{ Path = "examples\32-packages\app"; Name = "ex_32_pkg.exe"; Args = @() },
            @{ Path = "examples\33-native-gui"; Name = "ex_33_gui.exe"; Args = @("--self-test") },
            @{ Path = "examples\33-native-gui"; Name = "ex_33_gui_headless.exe"; Args = @("--self-test"); Platform = "headless" },
            @{ Path = "examples\46-web-widget-showcase"; Name = "ex_46_showcase.exe"; Args = @("--self-test") },
            @{ Path = "examples\46-web-widget-showcase"; Name = "ex_46_showcase_headless.exe"; Args = @("--self-test"); Platform = "headless" },
            @{ Path = "examples\49-profiler-jank-demo"; Name = "ex_49_prof.exe"; Args = @("--self-test") },
            @{ Path = "examples\49-profiler-jank-demo"; Name = "ex_49_prof_headless.exe"; Args = @("--self-test"); Platform = "headless" }
        )
        foreach ($pe in $pkgExamples) {
            $outExe = Join-Path $workDir $pe.Name
            $platform = if ($pe.Platform) { $pe.Platform } else { "windows" }
            $buildOut = & $prolangc build (Join-Path $repoRoot $pe.Path) --platform $platform -o $outExe 2>&1
            if ($LASTEXITCODE -ne 0) {
                Record-Fail "$($pe.Path) (build)" (($buildOut | Select-Object -First 4) -join " | ")
                continue
            }
            $runRes = Invoke-NativeExe $outExe $pe.Args
            if ($runRes.Ok) {
                $firstLine = ($runRes.Output -split "`n" | Where-Object { $_.Trim() -ne "" } | Select-Object -First 1)
                Write-Host "  [PASS] $($pe.Path) => $firstLine" -ForegroundColor Green
                $executedPassed++
            } else {
                Record-Fail "$($pe.Path) (run)" "exit=$($runRes.ExitCode) $(($runRes.Output -split "`n" | Select-Object -Last 3) -join ' | ')"
            }
        }
    }

    # ── 5. Compiler CLI Feature Checks (--debug, --listing, disasm, format, MIPS VM) ──
    Write-Host "`n[5/5] Verifying native compiler CLI features (--debug, --listing, disasm, format, MIPS VM)..." -ForegroundColor Cyan

    $dbgExe = Join-Path $workDir "cli_dbg.exe"
    $dbgBuild = & $prolangc build (Join-Path $repoRoot "examples\04-functions\04_functions.prl") --target x86_64 --debug --listing -o $dbgExe 2>&1
    if ($LASTEXITCODE -eq 0 -and (Test-Path "$dbgExe.prldbg") -and (Test-Path "$dbgExe.prlir")) {
        $disOut = & $prolangc disasm $dbgExe --validate 2>&1
        if ($LASTEXITCODE -eq 0 -and (($disOut -join "`n") -match "OK: 0 validation errors")) {
            Write-Host "  [PASS] --debug --listing + disasm --validate" -ForegroundColor Green
            $executedPassed++
        } else {
            Record-Fail "disasm --validate" (($disOut | Select-Object -Last 3) -join " | ")
        }
    } else {
        Record-Fail "--debug --listing" ($dbgBuild -join " | ")
    }

    $fmtOut = & $prolangc format --stdout (Join-Path $repoRoot "examples\01-syntax-types\01_syntax_types.prl") 2>&1
    if ($LASTEXITCODE -eq 0 -and (($fmtOut -join "`n") -match "func main\(\)")) {
        Write-Host "  [PASS] prolangc format --stdout" -ForegroundColor Green
        $executedPassed++
    } else {
        Record-Fail "prolangc format --stdout" ($fmtOut -join " | ")
    }

    # Without --platform the target decides: an ELF object is for linux, which the module door is not made for
    $platformApp = Join-Path $repoRoot "tests\platforms\modules\app.prl"
    $webOut = & $prolangc build $platformApp --target x86_64 --platform web -o (Join-Path $workDir "platform_web.obj") 2>&1
    $webOk = $LASTEXITCODE -eq 0
    $linuxOut = & $prolangc build $platformApp --target x86_64-linux -o (Join-Path $workDir "platform_linux.o") 2>&1
    if ($webOk -and $LASTEXITCODE -ne 0 -and (($linuxOut -join "`n") -match "nor door\.linux\.prl, for the platform 'linux'")) {
        Write-Host "  [PASS] --platform, and the platform of a target" -ForegroundColor Green
        $executedPassed++
    } else {
        Record-Fail "--platform" "web: $($webOut -join ' | ') linux: $($linuxOut -join ' | ')"
    }

    $mipsSrc = Join-Path $workDir "mips_smoke.prl"
    Set-Content $mipsSrc "func main() : int { let a: int = 20`n let b: int = 22`n return allegrex_max(a, b) + a }"
    $mipsOut = & $prolangc build $mipsSrc --target mips --run 2>&1
    if ($LASTEXITCODE -eq 0 -and (($mipsOut -join "`n") -match 'vm result: \$v0=42')) {
        Write-Host "  [PASS] MIPS32/Allegrex build + VM run (`$v0=42)" -ForegroundColor Green
        $executedPassed++
    } else {
        Record-Fail "MIPS32/Allegrex --run" ($mipsOut -join " | ")
    }

    # Full-stack "type": "web" app (Example 47) + `prolangc new` scaffolding + `--target wasm` bypass
    $ex47Dir = Join-Path $repoRoot "examples\47-fullstack-web-app"
    $ex47Dist = Join-Path $workDir "ex47_dist"
    $ex47Build = & $prolangc build $ex47Dir -o $ex47Dist 2>&1
    $ex47Exe = Join-Path $ex47Dist "fullstack-taskboard.exe"
    $ex47Ok = ($LASTEXITCODE -eq 0 -and (Test-Path $ex47Exe))
    if ($ex47Ok) {
        $ex47Res = Invoke-NativeExe $ex47Exe @("--self-test")
        $ex47Ok = ($ex47Res.Ok -and $ex47Res.Output -match "fullstack-taskboard self-test OK")
        if (-not $ex47Ok) { Record-Fail "examples\47-fullstack-web-app" "exit=$($ex47Res.ExitCode) $($ex47Res.Output)" }
    } else {
        Record-Fail "examples\47-fullstack-web-app" (($ex47Build | Select-Object -Last 6) -join " | ")
    }
    if ($ex47Ok) {
        Write-Host "  [PASS] examples\47-fullstack-web-app (web bundle build + --self-test)" -ForegroundColor Green
        $executedPassed++
    }

    $scaffDir = Join-Path $workDir "scaffold_wasm"
    $newOut = & $prolangc new $scaffDir --template wasm --std (Join-Path $repoRoot "std") 2>&1
    $newOk = ($LASTEXITCODE -eq 0)
    if ($newOk) { $runOut = & $prolangc run $scaffDir --self-test 2>&1; $newOk = ($LASTEXITCODE -eq 0 -and (($runOut -join "`n") -match "client-only web bundle self-test OK")) }
    $rawWasm = Join-Path $workDir "ex47_raw_only.wasm"
    if ($newOk) { $rawOut = & $prolangc build $ex47Dir --target wasm -o $rawWasm 2>&1; $newOk = ($LASTEXITCODE -eq 0 -and (Test-Path $rawWasm)) }
    if ($newOk) {
        Write-Host "  [PASS] prolangc new/build/run (type=web client-only + --target wasm raw bypass)" -ForegroundColor Green
        $executedPassed++
    } else {
        Record-Fail "prolangc new/build/run web" "new=$($newOut -join ' | ') run=$($runOut -join ' | ') raw=$($rawOut -join ' | ')"
    }

    # Native WebAssembly 1.0 backend + WebGL showcase module validation & Node.js execution
    $nodeCmd = Get-Command node -ErrorAction SilentlyContinue
    $wasmShowcase = Join-Path $workDir "showcase_web.wasm"
    $wasmShowOut = & $prolangc build (Join-Path $repoRoot "examples\46-web-widget-showcase") --target wasm -o $wasmShowcase 2>&1
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $wasmShowcase)) {
        Record-Fail "WebAssembly WebGL showcase (build)" ($wasmShowOut -join " | ")
    } elseif ($nodeCmd) {
        $valOut = & $nodeCmd.Source -e "
const fs = require('fs');
const b = fs.readFileSync(process.argv[1]);
const m = new WebAssembly.Module(b);
const exps = WebAssembly.Module.exports(m).map(e => e.name);
const imps = WebAssembly.Module.imports(m).map(i => i.module + '.' + i.name);
if (!exps.includes('_start') || !exps.includes('prolang_tick') || !exps.includes('prolang_push_event')) process.exit(2);
if (!imps.includes('web.gl_draw') || !imps.includes('web.font_rasterize')) process.exit(3);
console.log('valid wasm32 (' + b.length + ' bytes, ' + imps.length + ' imports, ' + exps.length + ' exports)');
" $wasmShowcase 2>&1
        if ($LASTEXITCODE -eq 0) {
            Write-Host "  [PASS] examples\46-web-widget-showcase (--target wasm --platform web) => $($valOut -join ' ')" -ForegroundColor Green
            $executedPassed++
        } else {
            Record-Fail "WebAssembly WebGL showcase (validate)" ($valOut -join " | ")
        }
    } else {
        Write-Host "  [BUILD-ONLY] examples\46-web-widget-showcase (--target wasm; node not found)" -ForegroundColor DarkGreen
        $buildOnlyPassed++
    }

    if ($nodeCmd) {
        $wasmRunner = Join-Path $workDir "wasm_run.js"
        Set-Content $wasmRunner @'
const fs = require("fs");
const bytes = fs.readFileSync(process.argv[2]);
const mode = process.argv[3] || "";
let mem = null;
const dec = new TextDecoder("utf-8");
const imports = {
  env: {
    prolang_write(ptr, len) { process.stdout.write(dec.decode(new Uint8Array(mem.buffer, ptr >>> 0, len >>> 0))); },
    prolang_abort(ptr, len) { process.stderr.write("ABORT: " + dec.decode(new Uint8Array(mem.buffer, ptr >>> 0, len >>> 0)) + "\n"); process.exit(3); }
  }
};
WebAssembly.instantiate(bytes, imports).then(({ instance }) => {
  mem = instance.exports.memory;
  instance.exports._start();
  if (mode === "gc-check") {
    const startBytes = mem.buffer.byteLength;
    if (instance.exports.wasm_test_add(19, 23) !== 42) process.exit(4);
    for (let i = 0; i < 160; i++) {
      instance.exports.wasm_test_churn(32);
      if ((i & 3) === 3) instance.exports.wasm_test_gc();
    }
    instance.exports.wasm_test_gc();
    if (instance.exports.wasm_test_root_ok() !== 1) process.exit(5);
    if (mem.buffer.byteLength > startBytes + 2 * 1024 * 1024) process.exit(6);
  }
}).catch(err => { console.error(err); process.exit(1); });
'@
        $wasmSuites = @(
            @{ Package = "tests\wasm"; Platform = "headless"; Mode = "gc-check" },
            @{ Package = "tests\markdown"; Platform = "headless"; Mode = "" },
            @{ Package = "tests\profile"; Platform = "headless"; Mode = "" },
            @{ Package = "tests\edit"; Platform = "headless"; Mode = "" },
            @{ Package = "tests\gfx"; Platform = "headless"; Mode = "" },
            @{ Package = "tests\gui"; Platform = "headless"; Mode = "" }
        )
        foreach ($ws in $wasmSuites) {
            $wFile = Join-Path $workDir (($ws.Package -replace "[^A-Za-z0-9]+", "_") + ".wasm")
            $wb = & $prolangc build (Join-Path $repoRoot $ws.Package) --target wasm --platform $ws.Platform -o $wFile 2>&1
            if ($LASTEXITCODE -ne 0) {
                Record-Fail "$($ws.Package) --target wasm (build)" (($wb | Select-Object -First 4) -join " | ")
                continue
            }
            $wr = & $nodeCmd.Source $wasmRunner $wFile $ws.Mode 2>&1
            if ($LASTEXITCODE -eq 0) {
                $lastLine = (($wr -join "`n") -split "`n" | Where-Object { $_.Trim() -ne "" } | Select-Object -Last 1)
                Write-Host "  [PASS] $($ws.Package) --target wasm (Node) => $lastLine" -ForegroundColor Green
                $executedPassed++
            } else {
                Record-Fail "$($ws.Package) --target wasm (Node)" (($wr | Select-Object -Last 4) -join " | ")
            }
        }
    }

    Write-Host "`n============================================================" -ForegroundColor Cyan
    Write-Host "Native Verification Summary (Zero .NET / Zero Stage-0):" -ForegroundColor Cyan
    Write-Host "  Executed Passed : $executedPassed" -ForegroundColor Green
    Write-Host "  Build-Only      : $buildOnlyPassed" -ForegroundColor DarkGreen
    Write-Host "  Failed          : $failed" -ForegroundColor $(if ($failed -eq 0) { "Green" } else { "Red" })
    Write-Host "============================================================" -ForegroundColor Cyan

    if ($failed -gt 0) {
        Write-Host "`nFailures:" -ForegroundColor Red
        foreach ($f in $failures) {
            Write-Host "  - $f" -ForegroundColor Red
        }
        exit 1
    }
} finally {
    if (Test-Path $workDir) {
        Remove-Item -Recurse -Force $workDir -ErrorAction SilentlyContinue
    }
}
