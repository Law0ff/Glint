# TopDock'u derleyip sabit bir klasöre kurar: %LocalAppData%\Programs\TopDock
# Güncellemek için de aynı betiği tekrar çalıştır. Ayarlar (%AppData%\TopDock) korunur.
#
#   powershell -ExecutionPolicy Bypass -File install.ps1

$ErrorActionPreference = 'Stop'
$source = $PSScriptRoot
$target = Join-Path $env:LOCALAPPDATA 'Programs\TopDock'
$publish = Join-Path $source 'bin\publish'

Write-Host "Derleniyor..."
dotnet publish (Join-Path $source 'TopDock.csproj') -c Release -o $publish --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "Derleme başarısız" }

Write-Host "Çalışan TopDock kapatılıyor..."
Get-Process TopDock -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 600

Write-Host "Kopyalanıyor: $target"
New-Item -ItemType Directory -Force $target | Out-Null
robocopy $publish $target /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Kopyalama başarısız (robocopy $LASTEXITCODE)" }

# Başlat menüsü kısayolu
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'TopDock.lnk'
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($shortcut)
$link.TargetPath = Join-Path $target 'TopDock.exe'
$link.WorkingDirectory = $target
$link.Description = 'TopDock - ekranın üstündeki ada'
$link.Save()

Start-Process (Join-Path $target 'TopDock.exe')
Write-Host "TopDock kuruldu ve başlatıldı: $target"
