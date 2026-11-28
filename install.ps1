param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\nstart77'),
    [switch]$NoStartMenu,
    [switch]$NoDesktop,
    [switch]$NoAutorun,
    [switch]$NoLaunch
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csproj = Join-Path $root 'host\nstart77.csproj'

Write-Host "1/4 Building React frontend..." -ForegroundColor Cyan
Push-Location (Join-Path $root 'frontend')
try {
    npm run build
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
} finally {
    Pop-Location
}

Write-Host "2/4 Stopping any running nstart77 instance..." -ForegroundColor Cyan
Get-Process -Name 'nstart77', 'RaycastPersonal' -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 350

Write-Host "3/4 Publishing standalone nstart77 to $InstallDir..." -ForegroundColor Cyan
New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
dotnet publish $csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $InstallDir
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$exe = Join-Path $InstallDir 'nstart77.exe'
if (-not (Test-Path $exe)) { throw "Published executable missing: $exe" }

Write-Host "4/4 Creating shortcuts, uninstaller & boot autorun..." -ForegroundColor Cyan
$psUninstall = Join-Path $InstallDir 'Uninstall-nstart77.ps1'
$cmdUninstall = Join-Path $InstallDir 'Uninstall-nstart77.cmd'

@'
param([switch]$Quiet)
$ErrorActionPreference = 'SilentlyContinue'
Get-Process -Name 'nstart77', 'RaycastPersonal' | Stop-Process -Force
Start-Sleep -Milliseconds 400
$smDir = Join-Path ([Environment]::GetFolderPath('Programs')) 'nstart77'
if (Test-Path $smDir) { Remove-Item $smDir -Recurse -Force }
$deskLnk = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'nstart77.lnk'
if (Test-Path $deskLnk) { Remove-Item $deskLnk -Force }
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'nstart77', 'RaycastPersonal'
Remove-Item -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\nstart77' -Recurse -Force
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
Start-Process -FilePath 'cmd.exe' -ArgumentList "/c ping -n 2 127.0.0.1 >nul & rmdir /s /q `"$dir`"" -WindowStyle Hidden
if (-not $Quiet) {
    Add-Type -AssemblyName PresentationFramework
    [System.Windows.MessageBox]::Show('nstart77 has been uninstalled.', 'nstart77 Uninstaller', 'OK', 'Information') | Out-Null
}
'@ | Set-Content -Path $psUninstall -Encoding UTF8

"@echo off`r`npowershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"%~dp0Uninstall-nstart77.ps1`" %*`r`n" | Set-Content -Path $cmdUninstall -Encoding ascii

$shell = New-Object -ComObject WScript.Shell
if (-not $NoStartMenu) {
    $smDir = Join-Path ([Environment]::GetFolderPath('Programs')) 'nstart77'
    New-Item -ItemType Directory -Path $smDir -Force | Out-Null

    $lnk = $shell.CreateShortcut((Join-Path $smDir 'nstart77.lnk'))
    $lnk.TargetPath = $exe
    $lnk.WorkingDirectory = $InstallDir
    $lnk.Description = 'nstart77 — Personal Launcher & Task Switcher'
    $lnk.IconLocation = "$exe,0"
    $lnk.Save()

    $ulnk = $shell.CreateShortcut((Join-Path $smDir 'Uninstall nstart77.lnk'))
    $ulnk.TargetPath = $cmdUninstall
    $ulnk.WorkingDirectory = $InstallDir
    $ulnk.Description = 'Uninstall nstart77'
    $ulnk.IconLocation = "$exe,0"
    $ulnk.Save()
}

if (-not $NoDesktop) {
    $deskLnk = $shell.CreateShortcut((Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'nstart77.lnk'))
    $deskLnk.TargetPath = $exe
    $deskLnk.WorkingDirectory = $InstallDir
    $deskLnk.Description = 'nstart77 — Personal Launcher & Task Switcher'
    $deskLnk.IconLocation = "$exe,0"
    $deskLnk.Save()
}

$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (-not $NoAutorun) {
    Set-ItemProperty -Path $runKey -Name 'nstart77' -Value "`"$exe`" --minimized"
    Remove-ItemProperty -Path $runKey -Name 'RaycastPersonal' -ErrorAction SilentlyContinue
}

$ver = ([xml](Get-Content $csproj)).Project.PropertyGroup.Version | Select-Object -First 1
if (-not $ver) { $ver = '1.7.0' }
$uninstKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\nstart77'
New-Item -Path $uninstKey -Force | Out-Null
Set-ItemProperty -Path $uninstKey -Name 'DisplayName' -Value 'nstart77'
Set-ItemProperty -Path $uninstKey -Name 'DisplayVersion' -Value $ver
Set-ItemProperty -Path $uninstKey -Name 'Publisher' -Value 'nirli-439'
Set-ItemProperty -Path $uninstKey -Name 'DisplayIcon' -Value "$exe,0"
Set-ItemProperty -Path $uninstKey -Name 'InstallLocation' -Value $InstallDir
Set-ItemProperty -Path $uninstKey -Name 'UninstallString' -Value "`"$cmdUninstall`""
Set-ItemProperty -Path $uninstKey -Name 'URLInfoAbout' -Value 'https://github.com/nirli-439/nstart77'
Set-ItemProperty -Path $uninstKey -Name 'NoModify' -Value 1 -Type DWord
Set-ItemProperty -Path $uninstKey -Name 'NoRepair' -Value 1 -Type DWord

if (-not $NoLaunch) {
    Start-Process -FilePath 'explorer.exe' -ArgumentList "`"$exe`""
}

Write-Host "Installed nstart77 ($ver) cleanly to $InstallDir" -ForegroundColor Green
