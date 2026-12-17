$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $root 'host\bin\Release\net8.0-windows10.0.19041.0\nstart77.exe'

if (-not (Test-Path $exe)) {
    & (Join-Path $root 'build.ps1')
}

$running = Get-Process -Name 'nstart77', 'RaycastPersonal' -ErrorAction SilentlyContinue
if ($running) {
    $running | Stop-Process -Force
    Start-Sleep -Milliseconds 300
}

Start-Process -FilePath $exe
Write-Host "Launched nstart77 ($exe)" -ForegroundColor Green
