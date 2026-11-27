param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,
    [string]$Notes = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$tag = "v$Version"
$stage = Join-Path $env:TEMP "nstart77-release-$Version"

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

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Path $stage -Force | Out-Null

Write-Host "Publishing standalone & net8 win-x64 builds..." -ForegroundColor Cyan
dotnet publish $csprojPath -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o "$stage\standalone\nstart77"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

dotnet publish $csprojPath -c Release -r win-x64 --self-contained false -p:DebugType=None -p:DebugSymbols=false -o "$stage\net8\nstart77"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Smoke-testing standalone nstart77.exe..." -ForegroundColor Cyan
$exeStandalone = "$stage\standalone\nstart77\nstart77.exe"
$errLog = Join-Path $env:LOCALAPPDATA 'nstart77\error.log'
if (Test-Path $errLog) { Remove-Item $errLog -Force }
$p = Start-Process -FilePath $exeStandalone -PassThru
Start-Sleep -Seconds 3
$alive = -not $p.HasExited
$hasErr = Test-Path $errLog
Get-Process -Name 'nstart77' -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 300
if (-not $alive -or $hasErr) { throw "Smoke test failed: ALIVE=$alive ERROR_LOG=$hasErr" }

$zipStandalone = "$stage\nstart77-$tag-win-x64.zip"
$zipNet8 = "$stage\nstart77-$tag-win-x64-net8.zip"
Compress-Archive -Path "$stage\standalone\nstart77\*" -DestinationPath $zipStandalone -CompressionLevel Optimal
Compress-Archive -Path "$stage\net8\nstart77\*" -DestinationPath $zipNet8 -CompressionLevel Optimal

$h1 = (Get-FileHash -Path $zipStandalone -Algorithm SHA256).Hash.ToLowerInvariant()
$h2 = (Get-FileHash -Path $zipNet8 -Algorithm SHA256).Hash.ToLowerInvariant()
@("$h1  nstart77-$tag-win-x64.zip", "$h2  nstart77-$tag-win-x64-net8.zip") | Set-Content -Path "$stage\SHA256SUMS.txt" -Encoding ascii

if ([string]::IsNullOrWhiteSpace($Notes)) {
    $Notes = @"
## Download & Quick Start (Windows 10 / 11 x64)

- **Recommended (Zero dependencies):** Download **``nstart77-$tag-win-x64.zip``**, extract anywhere, and run **``nstart77.exe``**.
- **Lightweight (.NET 8 Desktop Runtime already installed):** Download **``nstart77-$tag-win-x64-net8.zip``**, extract, and run **``nstart77.exe``**.

Existing **nstart77** users can update directly from inside the app via **Check for Updates** or **Settings → About**.
"@
}

Write-Host "Creating GitHub Release $tag on nirli-439/nstart77..." -ForegroundColor Cyan
gh release create $tag $zipStandalone $zipNet8 "$stage\SHA256SUMS.txt" --repo nirli-439/nstart77 --target main --title "nstart77 $tag" --notes $Notes
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "Published $tag successfully!" -ForegroundColor Green
