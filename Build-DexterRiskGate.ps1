#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    foreach ($target in @(
        @{Project = 'src/DexterRiskGate.csproj'; Output = 'publish/connector'},
        @{Project = 'desktop/DexterRiskGate.Desktop.csproj'; Output = 'publish/desktop'}
    )) {
        & dotnet publish $target.Project -c Release --self-contained false -o $target.Output
        if ($LASTEXITCODE -ne 0) { throw "Build failed: $($target.Project)." }
    }
} finally { Pop-Location }

