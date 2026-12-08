param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$Test
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $repoRoot

try {
    dotnet restore .\GP32.Link.sln
    dotnet build .\GP32.Link.sln -c $Configuration

    if ($Test) {
        dotnet test .\tests\GP32.Link.Tests\GP32.Link.Tests.csproj -c $Configuration --no-build
    }

    $winUiOutputPath = Join-Path $repoRoot "artifacts\bin\GP32.Link.WinUI\x64\$Configuration\net11.0-windows10.0.22621.0"
    Write-Host "Build completata."
    Write-Host "Output WinUI:" $winUiOutputPath
}
finally {
    Pop-Location
}
