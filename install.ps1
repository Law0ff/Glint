# Glint'u derleyip sabit bir klasöre kurar: %LocalAppData%\Programs\Glint
# Güncellemek için de aynı betiği tekrar çalıştır. Ayarlar (%AppData%\Glint) korunur.
#
#   powershell -ExecutionPolicy Bypass -File install.ps1

$ErrorActionPreference = 'Stop'
$source = $PSScriptRoot
$target = Join-Path $env:LOCALAPPDATA 'Programs\Glint'
$publish = Join-Path $source 'bin\publish'

Write-Host "Derleniyor..."
dotnet publish (Join-Path $source 'Glint.csproj') -c Release -o $publish --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "Derleme başarısız" }

Write-Host "Çalışan Glint kapatılıyor..."
Get-Process Glint -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 600

Write-Host "Kopyalanıyor: $target"
New-Item -ItemType Directory -Force $target | Out-Null
# Yükleyiciyle (Glint-Setup) kurulduysa kaldırıcı dosyaları korunur, "Uygulamalar"daki kayıt bozulmaz
robocopy $publish $target /MIR /XF unins*.* /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Kopyalama başarısız (robocopy $LASTEXITCODE)" }

# Başlat menüsü kısayolu
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Glint.lnk'
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($shortcut)
$link.TargetPath = Join-Path $target 'Glint.exe'
$link.WorkingDirectory = $target
$link.Description = 'Glint - ekranın üstündeki ada'
$link.Save()

Start-Process (Join-Path $target 'Glint.exe')
Write-Host "Glint kuruldu ve başlatıldı: $target"
