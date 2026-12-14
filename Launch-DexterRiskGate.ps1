#Requires -Version 7.4
param([switch] $CheckOnly, [ValidateRange(1024,65535)][int] $Port = 5077)
$ErrorActionPreference = 'Stop'
if (-not $CheckOnly -and $Port -ne 5077) { throw 'The WPF desktop requires port 5077. Use another port only with -CheckOnly.' }
$desktop = Join-Path $PSScriptRoot 'publish/desktop/DexterRiskGate.Desktop.exe'
if (-not (Test-Path -LiteralPath $desktop -PathType Leaf)) { throw 'Run Build-DexterRiskGate.ps1 first.' }
& (Join-Path $PSScriptRoot 'Start-DexterRiskGate.ps1') -Port $Port
if (-not $CheckOnly) {
    Start-Process -FilePath $desktop -WorkingDirectory (Split-Path -Parent $desktop)
}

