#Requires -Version 7.4
$ErrorActionPreference = 'Stop'
$dll = Join-Path $PSScriptRoot 'publish/connector/DexterRiskGate.dll'
if (-not (Test-Path -LiteralPath $dll -PathType Leaf)) { throw 'Run Build-DexterRiskGate.ps1 first.' }
$python = (Get-Command python -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$keys = @('RISKGATE_PORT','RISKGATE_REPLAY','RISKGATE_JOURNAL','RISKGATE_POLICY','RISKGATE_OPERATOR','DOTNET_EXE')
$before = @{}
try {
    foreach ($key in $keys) {
        $before[$key] = [Environment]::GetEnvironmentVariable($key)
        Remove-Item -LiteralPath "Env:$key" -ErrorAction SilentlyContinue
    }
    foreach ($test in @('smoke','risk_settings','portfolio_rules','dashboard_control','market_replay')) {
        & $python (Join-Path $PSScriptRoot "tests/$test.py") $dll
        if ($LASTEXITCODE -ne 0) { throw "Failed: $test." }
    }
} finally {
    foreach ($key in $keys) { if ($null -ne $before[$key]) { [Environment]::SetEnvironmentVariable($key, $before[$key]) } }
}

