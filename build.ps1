param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$Test,
    [switch]$Publish
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $repoRoot

try {
    dotnet restore .\GP32.Link.sln
    if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed (exit code $LASTEXITCODE)." }

    dotnet build .\GP32.Link.sln -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed (exit code $LASTEXITCODE)." }

    if ($Test) {
        dotnet test .\tests\GP32.Link.Tests\GP32.Link.Tests.csproj -c $Configuration --no-build
        if ($LASTEXITCODE -ne 0) { throw "dotnet test failed (exit code $LASTEXITCODE)." }
    }

    if ($Publish) {
        dotnet publish .\src\GP32.Link.WinUI\GP32.Link.WinUI.csproj -c $Configuration -r win-x64 --self-contained true -p:Platform=x64 -p:WindowsAppSDKSelfContained=true -o artifacts\publish\GP32.Link.WinUI
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit code $LASTEXITCODE)." }

        Write-Host "Publish output:" (Join-Path $repoRoot "artifacts\publish\GP32.Link.WinUI")
        Write-Warning "The -Publish packaging path has not yet been verified on a clean machine."
    }

    $winUiOutputPath = Join-Path $repoRoot "artifacts\bin\GP32.Link.WinUI\x64\$Configuration\net11.0-windows10.0.22621.0"
    Write-Host "Build completata."
    Write-Host "Output WinUI:" $winUiOutputPath
}
finally {
    Pop-Location
}
