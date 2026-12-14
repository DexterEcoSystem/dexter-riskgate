#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
$exe = Join-Path $PSScriptRoot 'publish/connector/DexterRiskGate.exe'
$running = Get-Process -Name 'DexterRiskGate' -ErrorAction SilentlyContinue | Where-Object Path -EQ $exe
if (-not $running) { Write-Output 'No running connector from this checkout.'; return }
foreach ($process in $running) {
    Stop-Process -InputObject $process
    $process.WaitForExit(5000) | Out-Null
}
Write-Output 'Connector stopped.'

