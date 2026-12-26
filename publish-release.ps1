param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,
    [string]$Notes = '',
    [switch]$BuildOnly
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$tag = "v$Version"
$stage = Join-Path $env:TEMP "nLaunch-release-$Version-$([guid]::NewGuid().ToString('N'))"

Write-Host "Updating version to $Version in csproj & package.json..." -ForegroundColor Cyan
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$csprojPath = Join-Path $root 'host\nstart77.csproj'
$csproj = Get-Content $csprojPath -Raw
$csproj = [regex]::Replace($csproj, '<Version>[^<]+</Version>', "<Version>$Version</Version>")
[System.IO.File]::WriteAllText($csprojPath, $csproj, $utf8NoBom)

$pkgPath = Join-Path $root 'frontend\package.json'
$pkg = Get-Content $pkgPath -Raw
$pkg = [regex]::Replace($pkg, '"version":\s*"[^"]+"', "`"version`": `"$Version`"")
[System.IO.File]::WriteAllText($pkgPath, $pkg, $utf8NoBom)

Write-Host "Building React frontend..." -ForegroundColor Cyan
Push-Location (Join-Path $root 'frontend')
try {
    npm run build
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
} finally {
    Pop-Location
}

New-Item -ItemType Directory -Path $stage | Out-Null

Write-Host "Publishing standalone & net8 win-x64 builds..." -ForegroundColor Cyan
dotnet publish $csprojPath -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o "$stage\standalone\nstart77"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

dotnet publish $csprojPath -c Release -r win-x64 --self-contained false -p:DebugType=None -p:DebugSymbols=false -o "$stage\net8\nstart77"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Smoke-testing standalone nstart77.exe..." -ForegroundColor Cyan
$exeStandalone = "$stage\standalone\nstart77\nstart77.exe"
# Isolated instance with its own data folder: never touches the real data or an nstart77 that is already running.
$smokeData = Join-Path $stage 'smoke-data'
$env:NSTART77_DATA_DIR = $smokeData
try { $p = Start-Process -FilePath $exeStandalone -ArgumentList '--minimized' -WindowStyle Hidden -PassThru } finally { Remove-Item Env:NSTART77_DATA_DIR }
$readyLog = Join-Path $smokeData 'ready.log' # written once the launcher UI has loaded
for ($i = 0; $i -lt 60 -and -not $p.HasExited -and -not (Test-Path $readyLog); $i++) { Start-Sleep -Milliseconds 500 }
Start-Sleep -Seconds 2
$alive = -not $p.HasExited
$ready = Test-Path $readyLog
$hasErr = Test-Path (Join-Path $smokeData 'error.log')
if ($alive) { & taskkill.exe /PID $p.Id /T /F | Out-Null }
if (-not $alive -or -not $ready -or $hasErr) { throw "Smoke test failed: ALIVE=$alive READY=$ready ERROR_LOG=$hasErr" }

$zipStandalone = "$stage\nLaunch-$tag-win-x64.zip"
$zipNet8 = "$stage\nLaunch-$tag-win-x64-net8.zip"
Compress-Archive -Path "$stage\standalone\nstart77\*" -DestinationPath $zipStandalone -CompressionLevel Optimal
Compress-Archive -Path "$stage\net8\nstart77\*" -DestinationPath $zipNet8 -CompressionLevel Optimal

Write-Host "Building native GUI Windows Setup installer..." -ForegroundColor Cyan
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$setupExe = "$stage\nLaunch-$tag-Setup.exe"
$setupSrc = Join-Path $root 'installer\SetupProgram.cs'
$setupVerCs = "$stage\SetupVersion.cs"
$icoPath = Join-Path $root 'host\app.ico'
$fxDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'

@"
using System.Reflection;
[assembly: AssemblyVersion("$Version.0")]
[assembly: AssemblyFileVersion("$Version.0")]
[assembly: AssemblyTitle("nLaunch Setup")]
[assembly: AssemblyProduct("nLaunch")]
"@ | Set-Content -Path $setupVerCs -Encoding UTF8

& $csc /nologo /target:winexe /optimize+ /out:$setupExe /win32icon:$icoPath `
    "/resource:$zipStandalone,nstart77.payload.zip" `
    "/r:$fxDir\System.Windows.Forms.dll" `
    "/r:$fxDir\System.Drawing.dll" `
    "/r:$fxDir\System.IO.Compression.dll" `
    "/r:$fxDir\System.IO.Compression.FileSystem.dll" `
    "/r:$fxDir\Microsoft.CSharp.dll" `
    $setupSrc $setupVerCs
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $setupExe)) { throw 'Failed to compile nLaunch Setup.exe' }

$hSetup = (Get-FileHash -Path $setupExe -Algorithm SHA256).Hash.ToLowerInvariant()
$h1 = (Get-FileHash -Path $zipStandalone -Algorithm SHA256).Hash.ToLowerInvariant()
$h2 = (Get-FileHash -Path $zipNet8 -Algorithm SHA256).Hash.ToLowerInvariant()
@(
    "$hSetup  nLaunch-$tag-Setup.exe",
    "$h1  nLaunch-$tag-win-x64.zip",
    "$h2  nLaunch-$tag-win-x64-net8.zip"
) | Set-Content -Path "$stage\SHA256SUMS.txt" -Encoding ascii

if ([string]::IsNullOrWhiteSpace($Notes)) {
    $Notes = @"
## Install nLaunch on Windows 10 or 11 (x64)

**nstart77 is now nLaunch.** Existing installations keep their settings, executable and install folder.

- **Recommended — Windows Installer:** Download and run **``nLaunch-$tag-Setup.exe``**
  - New installations use ``%LOCALAPPDATA%\Programs\nLaunch`` and include the .NET runtime
  - Creates **Start Menu** & **Desktop** shortcuts
  - Enables **Autorun on Windows boot** (minimized in tray)
  - Registers **nLaunch** in Windows *Installed Apps* with a clean uninstaller
- **Portable Standalone ZIP:** Download **``nLaunch-$tag-win-x64.zip``**, extract anywhere, and run **``nstart77.exe``**.
- **Lightweight (.NET 8 Desktop Runtime installed):** Download **``nLaunch-$tag-win-x64-net8.zip``**.

To update an existing installation, use **Check for Updates** or **Settings → About**.
"@
}

# A file, not an argument: Windows PowerShell mangles quotes in native arguments.
$notesFile = Join-Path $stage 'notes.md'
[System.IO.File]::WriteAllText($notesFile, $Notes, $utf8NoBom)
if ($BuildOnly) {
    Write-Host "Built and smoke-tested nLaunch $tag in $stage" -ForegroundColor Green
    return
}
Write-Host "Creating GitHub Release $tag on nirli-439/nstart77..." -ForegroundColor Cyan
gh release create $tag $setupExe $zipStandalone $zipNet8 "$stage\SHA256SUMS.txt" --repo nirli-439/nstart77 --target main --title "nLaunch $tag" --notes-file $notesFile
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "Published $tag successfully!" -ForegroundColor Green
