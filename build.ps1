$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

Write-Host "1/2 Building React frontend -> host/wwwroot ..." -ForegroundColor Cyan
Push-Location (Join-Path $root 'frontend')
try {
    npm run build
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
} finally {
    Pop-Location
}

Write-Host "2/2 Building .NET 8 WPF + WebView2 host (Release) ..." -ForegroundColor Cyan
dotnet build (Join-Path $root 'host\nstart77.csproj') -c Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Build succeeded!" -ForegroundColor Green
