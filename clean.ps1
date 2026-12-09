$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $repoRoot

try {
    if (Test-Path .\artifacts) {
        Remove-Item -LiteralPath .\artifacts -Recurse -Force
    }

    Get-ChildItem -LiteralPath . -Filter '*.csproj' -File -Recurse |
        ForEach-Object {
            $projectDirectory = $_.DirectoryName
            foreach ($name in @('bin', 'obj')) {
                $projectArtifactPath = Join-Path $projectDirectory $name
                if (Test-Path -LiteralPath $projectArtifactPath -PathType Container) {
                    Remove-Item -LiteralPath $projectArtifactPath -Recurse -Force
                }
            }
        }

    Write-Host "Pulizia completata."
}
finally {
    Pop-Location
}
