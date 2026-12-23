@echo off
chcp 65001 >nul
set CSC="C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set WPF_DIR=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF

echo 正在编译 HdrSdrBrightness.exe ...
%CSC% /nologo /optimize+ /target:winexe ^
  /win32icon:"%~dp0app.ico" ^
  /out:"%~dp0HdrSdrBrightness.exe" ^
  /r:"%WPF_DIR%\PresentationFramework.dll" ^
  /r:"%WPF_DIR%\PresentationCore.dll" ^
  /r:"%WPF_DIR%\WindowsBase.dll" ^
  /r:"System.Xaml.dll" ^
  /r:"System.Windows.Forms.dll" ^
  /r:"System.Drawing.dll" ^
  "%~dp0DisplayApi.cs" "%~dp0BrightnessOsdWindow.cs" "%~dp0Program.cs"

if %ERRORLEVEL% EQU 0 (
    echo 编译成功: %~dp0HdrSdrBrightness.exe
) else (
    echo 编译失败，错误码: %ERRORLEVEL%
)
