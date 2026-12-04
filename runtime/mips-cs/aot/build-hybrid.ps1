param(
    [ValidateSet('M4a','M4b')][string]$Stage = 'M4b',
    [string]$Distro = 'Ubuntu-24.04'
)
$ErrorActionPreference = 'Stop'
& "$PSScriptRoot/build-mixed.ps1" -Distro $Distro -PlatformStage $Stage
