param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\nLaunch'),
    [switch]$NoStartMenu,
    [switch]$NoDesktop,
    [switch]$NoAutorun,
    [switch]$NoLaunch
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csproj = Join-Path $root 'host\nstart77.csproj'
$legacyDir = Join-Path $env:LOCALAPPDATA 'Programs\nstart77'
if (!$PSBoundParameters.ContainsKey('InstallDir') -and !(Test-Path -LiteralPath $InstallDir) -and
    (Test-Path -LiteralPath (Join-Path $legacyDir 'nstart77.exe'))) {
    $InstallDir = $legacyDir
}

Write-Host "1/4 Building React frontend..." -ForegroundColor Cyan
Push-Location (Join-Path $root 'frontend')
try {
    npm run build
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
} finally {
    Pop-Location
}

Write-Host "2/4 Stopping any running nLaunch instance..." -ForegroundColor Cyan
Get-Process -Name 'nstart77', 'RaycastPersonal' -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 350

Write-Host "3/4 Publishing standalone nLaunch to $InstallDir..." -ForegroundColor Cyan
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
$shell = New-Object -ComObject WScript.Shell
$programs = [Environment]::GetFolderPath('Programs')
$desktop = [Environment]::GetFolderPath('DesktopDirectory')
function Remove-LauncherShortcut($Path, $Target, $Arguments = '') {
    if (Test-Path -LiteralPath $Path -PathType Leaf) {
        $shortcut = $shell.CreateShortcut($Path)
        if ($shortcut.TargetPath -eq (Join-Path $PSScriptRoot $Target) -and $shortcut.Arguments -eq $Arguments) {
            Remove-Item -LiteralPath $Path -Force
        }
    }
}
foreach ($brand in 'nLaunch', 'nstart77') {
    $smDir = Join-Path $programs $brand
    Remove-LauncherShortcut (Join-Path $smDir ($brand + '.lnk')) 'nstart77.exe'
    Remove-LauncherShortcut (Join-Path $smDir ('Uninstall ' + $brand + '.lnk')) 'Uninstall-nstart77.cmd'
    Remove-LauncherShortcut (Join-Path $desktop ($brand + '.lnk')) 'nstart77.exe'
    Remove-LauncherShortcut (Join-Path $programs ('Task Manager (' + $brand + ').lnk')) 'nstart77.exe' '--addon task-manager'
    Remove-LauncherShortcut (Join-Path $programs ('Clipboard Manager (' + $brand + ').lnk')) 'nstart77.exe' '--addon clipboard-manager'
    if ((Test-Path -LiteralPath $smDir) -and !(Get-ChildItem -LiteralPath $smDir -Force)) {
        [IO.Directory]::Delete($smDir, $false)
    }
}
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'nstart77', 'RaycastPersonal'
Remove-Item -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\nstart77' -Recurse -Force
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
Start-Process -FilePath 'cmd.exe' -ArgumentList "/c ping -n 2 127.0.0.1 >nul & rmdir /s /q `"$dir`"" -WindowStyle Hidden
if (-not $Quiet) {
    Add-Type -AssemblyName PresentationFramework
    [System.Windows.MessageBox]::Show('nLaunch has been uninstalled.', 'nLaunch Uninstaller', 'OK', 'Information') | Out-Null
}
'@ | Set-Content -Path $psUninstall -Encoding UTF8

"@echo off`r`npowershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"%~dp0Uninstall-nstart77.ps1`" %*`r`n" | Set-Content -Path $cmdUninstall -Encoding ascii

$shell = New-Object -ComObject WScript.Shell
function Save-LauncherShortcut($Path, $LegacyPath, $Target, $Description) {
    $link = $shell.CreateShortcut($Path)
    if ((Test-Path -LiteralPath $Path) -and ($link.TargetPath -ne $Target -or $link.Arguments)) { return }
    $link.TargetPath = $Target
    $link.WorkingDirectory = $InstallDir
    $link.Description = $Description
    $link.IconLocation = "$exe,0"
    $link.Save()

    if (Test-Path -LiteralPath $LegacyPath -PathType Leaf) {
        $old = $shell.CreateShortcut($LegacyPath)
        if ($old.TargetPath -eq $Target -and !$old.Arguments) { Remove-Item -LiteralPath $LegacyPath }
    }
}

if (-not $NoStartMenu) {
    $programs = [Environment]::GetFolderPath('Programs')
    $smDir = Join-Path $programs 'nLaunch'
    $legacy = Join-Path $programs 'nstart77'
    New-Item -ItemType Directory -Path $smDir -Force | Out-Null
    Save-LauncherShortcut "$smDir\nLaunch.lnk" "$legacy\nstart77.lnk" $exe 'nLaunch — Personal Launcher & Task Switcher'
    Save-LauncherShortcut "$smDir\Uninstall nLaunch.lnk" "$legacy\Uninstall nstart77.lnk" $cmdUninstall 'Uninstall nLaunch'
    if ((Test-Path -LiteralPath $legacy) -and !(Get-ChildItem -LiteralPath $legacy -Force)) {
        [IO.Directory]::Delete($legacy, $false)
    }
}

if (-not $NoDesktop) {
    $desktop = [Environment]::GetFolderPath('DesktopDirectory')
    Save-LauncherShortcut "$desktop\nLaunch.lnk" "$desktop\nstart77.lnk" $exe 'nLaunch — Personal Launcher & Task Switcher'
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
Set-ItemProperty -Path $uninstKey -Name 'DisplayName' -Value 'nLaunch'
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

Write-Host "Installed nLaunch ($ver) cleanly to $InstallDir" -ForegroundColor Green
