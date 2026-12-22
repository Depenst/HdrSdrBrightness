$ErrorActionPreference = "Stop"

$ProjectDir = Split-Path -Parent $PSScriptRoot
$ExePath = Join-Path $ProjectDir "HdrSdrBrightness.exe"

if (-not (Test-Path $ExePath)) {
    Write-Error "未找到 HdrSdrBrightness.exe，请先解压完整发布包或运行 build.bat 编译。"
    exit 1
}

$Shell = New-Object -ComObject WScript.Shell
$DesktopDir = [Environment]::GetFolderPath("Desktop")
$StartupDir = [Environment]::GetFolderPath("Startup")
$IconLoc = "$ExePath,0"

$DesktopLnk = Join-Path $DesktopDir "HDR-SDR 亮度调节器.lnk"
$s1 = $Shell.CreateShortcut($DesktopLnk)
$s1.TargetPath = $ExePath
$s1.WorkingDirectory = $ProjectDir
$s1.IconLocation = $IconLoc
$s1.Description = "HDR 模式下快捷调节 SDR 内容亮度"
$s1.Save()

$StartupLnk = Join-Path $StartupDir "HDR-SDR 亮度调节器.lnk"
$s2 = $Shell.CreateShortcut($StartupLnk)
$s2.TargetPath = $ExePath
$s2.Arguments = "--startup"
$s2.WorkingDirectory = $ProjectDir
$s2.IconLocation = $IconLoc
$s2.Description = "开机自动启动 HDR-SDR 亮度调节器到系统托盘"
$s2.Save()

Write-Host "已创建桌面快捷方式: $DesktopLnk" -ForegroundColor Green
Write-Host "已创建开机自启动项: $StartupLnk" -ForegroundColor Green
