param(
    [Parameter(Mandatory)][string]$Disassembly,
    [Parameter(Mandatory)][string]$OutputPath
)
$ErrorActionPreference = 'Stop'
$lines = [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $Disassembly))
$symbols = @('Arithmetic_MakeInt32','Arithmetic_IsTruthy','Arithmetic_ExpectInt32','Metadata_ReadU8','Arithmetic_Binary')
$excerpt = [System.Collections.Generic.List[string]]::new()
$excerpt.Add('# Interpreter_ExecuteResolved calls to AOT symbols')
$inCaller = $false
$callerCalls = 0
foreach ($line in $lines) {
    if ($line -match '^[0-9a-fA-F]+ <([^>]+)>:$') { $inCaller = $Matches[1] -eq 'Interpreter_ExecuteResolved' }
    if ($inCaller -and $line -match '\bjal\s+[^<]*<(Arithmetic_MakeInt32|Arithmetic_IsTruthy|Arithmetic_ExpectInt32|Metadata_ReadU8|Arithmetic_Binary)>') {
        $excerpt.Add($line); $callerCalls++
    }
}
if ($callerCalls -eq 0) { throw 'No AOT calls found in Interpreter_ExecuteResolved' }
$excerpt.Add('')
$excerpt.Add('# All direct Metadata_ReadU8 call sites')
$metadataCalls = 0
foreach ($line in $lines) {
    if ($line -match '\bjal\s+[^<]*<Metadata_ReadU8>') { $excerpt.Add($line); $metadataCalls++ }
}
if ($metadataCalls -eq 0) { throw 'No Metadata_ReadU8 calls found' }
$excerpt.Add('')
$excerpt.Add('# First instructions of the AOT-defined symbols')
foreach ($symbol in $symbols) {
    $heading = '^[0-9a-fA-F]+ <' + [regex]::Escape($symbol) + '>:$'
    $indexes = @(0..($lines.Length - 1) | Where-Object { $lines[$_] -match $heading })
    if ($indexes.Count -ne 1) { throw "Expected one disassembly for $symbol, found $($indexes.Count)" }
    $start = $indexes[0]
    for ($i = $start; $i -lt [Math]::Min($start + 10, $lines.Length); $i++) { $excerpt.Add($lines[$i]) }
    $excerpt.Add('')
}
[IO.File]::WriteAllLines([IO.Path]::GetFullPath($OutputPath), $excerpt, [Text.UTF8Encoding]::new($false))
