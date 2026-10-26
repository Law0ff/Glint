# TopDock tanıtım videosunu kaydeder: kurulu TopDock'u --demo ile başlatır, ffmpeg ile ekranın üst ortasını
# (1280x720, 60 fps) kaydeder. Çıktı: Videolar\TopDock-tanitim.mp4. Gerekli: ffmpeg (winget install Gyan.FFmpeg)

$ffmpeg = (Get-Command ffmpeg).Source
$exe = Join-Path $env:LOCALAPPDATA 'Programs\TopDock\TopDock.exe'
$folder = Join-Path $env:APPDATA 'TopDock'
$started = Join-Path $folder 'demo-started'
$finished = Join-Path $folder 'demo-finished'
foreach ($m in @($started, $finished)) { if ([IO.File]::Exists($m)) { [IO.File]::Delete($m) } }

$videos = [Environment]::GetFolderPath('MyVideos')
$out = Join-Path $videos 'TopDock-tanitim.mp4'

Add-Type -AssemblyName System.Windows.Forms
$b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$x = [int]($b.Left + ($b.Width - 1280) / 2)

Get-Process TopDock -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
Start-Process $exe -ArgumentList '--demo'

$sw = [Diagnostics.Stopwatch]::StartNew()
while (-not [IO.File]::Exists($started) -and $sw.Elapsed.TotalSeconds -lt 20) { Start-Sleep -Milliseconds 50 }
"demo başladı: $([math]::Round($sw.Elapsed.TotalSeconds,1)) sn"

$psi = New-Object Diagnostics.ProcessStartInfo
$psi.FileName = $ffmpeg
$psi.Arguments = "-y -loglevel error -nostats -f gdigrab -framerate 60 -offset_x $x -offset_y 0 -video_size 1280x720 -draw_mouse 0 -i desktop " +
                 "-c:v libx264 -preset veryfast -crf 18 -pix_fmt yuv420p -movflags +faststart `"$out`""
$psi.UseShellExecute = $false
$psi.RedirectStandardInput = $true
$psi.CreateNoWindow = $true
$ff = [Diagnostics.Process]::Start($psi)

while (-not [IO.File]::Exists($finished) -and $sw.Elapsed.TotalSeconds -lt 120) { Start-Sleep -Milliseconds 50 }
"demo bitti: $([math]::Round($sw.Elapsed.TotalSeconds,1)) sn"
$ff.StandardInput.Write('q')
$ff.StandardInput.Close()
$ff.WaitForExit(30000) | Out-Null
"ffmpeg çıkış: $($ff.ExitCode)"
Get-Item $out | Select-Object FullName, @{n='MB';e={[math]::Round($_.Length/1MB,1)}}
