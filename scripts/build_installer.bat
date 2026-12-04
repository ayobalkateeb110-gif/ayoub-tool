@echo off
chcp 65001 >nul
echo ========================================================================
echo   Ayoub Tool v2.0.0 — Official Windows Installer Builder
echo   Al-Ayoubi Communications Center (alaeoobe.netlify.app)
echo ========================================================================

cd /d "%~dp0\.."

echo [1/3] Publishing C# .NET 8 WPF application (self-contained win-x64)...
dotnet publish src\AyoubTool\AyoubTool.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o dist\publish
if %errorlevel% neq 0 (
    echo [ERROR] dotnet publish failed! Ensure .NET 8 SDK is installed.
    pause
    exit /b 1
)

echo [2/3] Downloading official Google Android Platform-Tools...
powershell -ExecutionPolicy Bypass -File scripts\download_engines.ps1

echo [3/3] Compiling Official Windows Installer (Inno Setup 6)...
set ISCC="C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
if not exist %ISCC% (
    echo [WARNING] Inno Setup 6 not found at %ISCC%.
    echo Please install Inno Setup 6 from https://jrsoftware.org/isinfo.php
    echo Then run: ISCC.exe installer\AyoubToolSetup.iss
    pause
    exit /b 1
)

%ISCC% installer\AyoubToolSetup.iss
if %errorlevel% neq 0 (
    echo [ERROR] Inno Setup compilation failed!
    pause
    exit /b 1
)

echo ========================================================================
echo   SUCCESS! Official Installer created at:
echo   dist\installer\AyoubTool-Setup-v2.0.0.exe
echo ========================================================================
pause
