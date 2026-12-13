param(
    [Parameter(Mandatory)][string]$Emulator,
    [Parameter(Mandatory)][string]$Evidence,
    [Parameter(Mandatory)][string]$Pixels
)

$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath("$PSScriptRoot/../../..")
$base = "$repo/artifacts/mips-cs"
New-Item -ItemType Directory -Force $Evidence | Out-Null
$failed = $false
$references = @{ jit=4712; interpreter=40022 }
foreach ($engine in 'jit','interpreter') {
    Start-Sleep -Seconds 3
    & "$repo/runtime/mips-cs/test-psp.ps1" -SkipBuild -Emulator $Emulator -Frames 600 -NoJit:($engine -eq 'interpreter') *>&1 |
        Tee-Object "$Evidence/$engine-cube.log"
    if ($LASTEXITCODE) { throw "Cube run failed on $engine" }
    $actual = "$base/psp-tests/$engine/cube"
    $capture = "$Evidence/$engine"
    New-Item -ItemType Directory -Force $capture | Out-Null
    Copy-Item "$actual/runtime.log","$actual/first-frame.bmp","$actual/last-frame.bmp" $capture -Force
    if ($engine -eq 'jit') { Copy-Item "$actual/jit-mips.bin" $capture -Force }
    foreach ($file in 'first-frame.bmp','last-frame.bmp') {
        $reference = (Get-FileHash "$Pixels/$engine/$file").Hash
        $hash = (Get-FileHash "$capture/$file").Hash
        "$engine $file ${hash}" | Tee-Object "$Evidence/pixels.log" -Append
        if ($reference -ne $hash) {
            Write-Host "FAIL $engine $file differs from the all-C reference"
            $failed = $true
        }
    }
    $work = @(Get-Content "$capture/runtime.log" | ForEach-Object {
        if ($_ -match '^FRAME (\d+) .*work_us=(\d+) ' -and [int]$Matches[1] -in (2..600)) { [int]$Matches[2] }
    } | Sort-Object)
    if ($work.Count -ne 599) { throw "Expected 599 timed frames on $engine" }
    $median = $work[[math]::Floor(($work.Count - 1) * 0.5)]
    $ratio = $median / $references[$engine]
    "$engine p50=${median} us, $($ratio.ToString('P2', [Globalization.CultureInfo]::InvariantCulture)) of all-C" |
        Tee-Object "$Evidence/medians.log" -Append
    if ($ratio -gt 1.01) {
        Write-Host "FAIL $engine p50 exceeds the 1% budget"
        $failed = $true
    }
}
foreach ($engine in 'jit','interpreter') {
    Start-Sleep -Seconds 3
    & "$repo/runtime/mips-cs/test-psp.ps1" -SkipBuild -Emulator $Emulator -Fixtures -NoJit:($engine -eq 'interpreter') *>&1 |
        Tee-Object "$Evidence/$engine-fixtures.log"
    if ($LASTEXITCODE) { throw "Fixtures failed on $engine" }
}
& "$repo/runtime/mips-cs/compare-psp-logs.ps1" -Strict -Baseline "$base/refactor-baseline-v3" *>&1 |
    Tee-Object "$Evidence/strict.log"
if ($LASTEXITCODE -or $failed) { throw 'One or more hybrid PSP gates failed' }
