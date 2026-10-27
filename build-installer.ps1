# Dağıtım için Glint-Setup-<sürüm>.exe üretir (bin\installer).
# Kullanıcının bilgisayarında .NET gerekmez: uygulama kendi çalışma zamanıyla birlikte paketlenir.
# Gerekenler: .NET 9 SDK ve Inno Setup 6 (winget install JRSoftware.InnoSetup --scope user)
#
#   powershell -ExecutionPolicy Bypass -File build-installer.ps1

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'Glint.csproj'
$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 bulunamadı. Kurmak için: winget install JRSoftware.InnoSetup --scope user" }

# Ara dosyalar geçici klasörde (repo OneDrive içindeyse yüzlerce MB eşitlenmesin)
$staging = Join-Path $env:TEMP 'glint-installer\app'
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
$output = Join-Path $root 'bin\installer'
New-Item -ItemType Directory -Force $output | Out-Null

Write-Host "Yayımlanıyor (Glint $version, win-x64, kendi çalışma zamanıyla)..."
dotnet publish $project -c Release -r win-x64 --self-contained true -p:DebugType=none -o $staging --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "Yayımlama başarısız" }

Write-Host "Yükleyici derleniyor..."
& $iscc /Q "/DAppVersion=$version" "/DSourceDir=$staging" "/O$output" (Join-Path $root 'installer\Glint.iss')
if ($LASTEXITCODE -ne 0) { throw "Inno Setup derlemesi başarısız" }

$setup = Join-Path $output "Glint-Setup-$version.exe"
Write-Host ("Hazır: {0} ({1:N1} MB)" -f $setup, ((Get-Item $setup).Length / 1MB))
