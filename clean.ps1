$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $repoRoot

try {
    if (Test-Path .\artifacts) {
        Remove-Item -LiteralPath .\artifacts -Recurse -Force
    }

    Get-ChildItem -LiteralPath . -Directory -Recurse |
        Where-Object { $_.Name -in @('bin', 'obj') } |
        ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force }

    Write-Host "Pulizia completata."
}
finally {
    Pop-Location
}
