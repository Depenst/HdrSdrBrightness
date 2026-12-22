$ErrorActionPreference = "Stop"

$DesktopDir = [Environment]::GetFolderPath("Desktop")
$StartupDir = [Environment]::GetFolderPath("Startup")

$Targets = @(
    (Join-Path $DesktopDir "HDR-SDR 亮度调节器.lnk"),
    (Join-Path $StartupDir "HDR-SDR 亮度调节器.lnk")
)

foreach ($Path in $Targets) {
    if (Test-Path $Path) {
        Remove-Item -Path $Path -Force
        Write-Host "已删除: $Path" -ForegroundColor Green
    } else {
        Write-Host "未找到（已跳过）: $Path" -ForegroundColor DarkGray
    }
}
