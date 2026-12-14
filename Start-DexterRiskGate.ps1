#Requires -Version 7.4
param([ValidateRange(1024,65535)][int] $Port = 5077)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$run = Join-Path $PSScriptRoot 'publish/connector'
$exe = Join-Path $run 'DexterRiskGate.exe'
$data = Join-Path $PSScriptRoot 'data'
$logs = Join-Path $PSScriptRoot 'Logs'

$url = "http://127.0.0.1:$port/health"
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Run Build-DexterRiskGate.ps1 first.' }
if (-not (Test-Path -LiteralPath (Join-Path $run 'replay.json') -PathType Leaf)) { throw 'Bundled replay is missing. Rebuild the project.' }
$tcp = [System.Net.Sockets.TcpClient]::new()
try {
    try { $tcp.Connect('127.0.0.1', $port) } catch [System.Net.Sockets.SocketException] {}
    if ($tcp.Connected) {
        $running = Get-Process -Name 'DexterRiskGate' -ErrorAction SilentlyContinue | Where-Object Path -EQ $exe
        if ($running) {
            $existing = Invoke-RestMethod -Uri $url -TimeoutSec 2 -NoProxy
            if ($existing.mode -eq 'replay' -and $existing.policyAvailable) {
                Write-Output 'Dexter RiskGate is already running from this checkout.'
                return
            }
        }
        throw "Port $port is in use or the existing connector is unhealthy. Stop the conflicting process before starting."
    }
} finally { $tcp.Dispose() }

New-Item -ItemType Directory -Force -Path $data,$logs | Out-Null
$policyPath = Join-Path $data 'risk-policy.json'
$keyPath = Join-Path $data 'operator.key'
if (-not (Test-Path -LiteralPath $policyPath)) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'config/risk-policy.example.json') -Destination $policyPath
}
if (-not (Test-Path -LiteralPath $keyPath)) {
    $key = [System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
    $stream = [System.IO.File]::Open($keyPath, [System.IO.FileMode]::CreateNew)
    try {
        $bytes = [System.Text.Encoding]::ASCII.GetBytes([Convert]::ToHexString($key))
        $stream.Write($bytes, 0, $bytes.Length)
    } finally { $stream.Dispose() }
}
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
$process = Start-Process -FilePath $exe -WorkingDirectory $run -Environment @{
    RISKGATE_PORT = "$port"
    RISKGATE_REPLAY = (Join-Path $run 'replay.json')
    RISKGATE_JOURNAL = (Join-Path $data 'audit.jsonl')
    RISKGATE_POLICY = $policyPath
    RISKGATE_OPERATOR = $keyPath
} -PassThru -WindowStyle Hidden -RedirectStandardOutput (Join-Path $logs "$stamp.stdout.log") -RedirectStandardError (Join-Path $logs "$stamp.stderr.log")

$ready = $false
try {
    for ($i = 0; $i -lt 30 -and -not $process.HasExited; $i++) {
        try { $status = Invoke-RestMethod -Uri $url -TimeoutSec 2 -NoProxy }
        catch { Start-Sleep -Milliseconds 300; continue }
        if ($status.mode -ne 'replay' -or -not $status.policyAvailable) {
            throw "Connector did not report a valid replay policy. Check $policyPath and $logs."
        }
        if ($process.HasExited) { break }
        $ready = $true
        Write-Output "Dexter RiskGate ready at http://127.0.0.1:$port (PID $($process.Id))."
        return
    }
    throw "Dexter RiskGate did not start. Check $logs."
} finally {
    if (-not $ready -and -not $process.HasExited) { Stop-Process -InputObject $process }
}

