@echo off
REM PCStatsMonitor v2 — Build & Run (Windows)
REM Requires: .NET 10 SDK  →  https://aka.ms/dotnet/download

cd /d "%~dp0"

echo Checking .NET SDK...
dotnet --version >nul 2>&1
if errorlevel 1 (
    echo ERROR: .NET 10 SDK not found. Download from https://aka.ms/dotnet/download
    pause
    exit /b 1
)

echo Building solution...
dotnet build PCStatsMonitor.sln -c Release -p:Platform=x64
if errorlevel 1 (
    echo Build FAILED.
    pause
    exit /b 1
)

echo.
echo Build OK. Launching the app...
set "APP=src\PCStatsMonitor.App\bin\x64\Release\net10.0-windows\PCStatsMonitor.exe"
if not exist "%APP%" (
    echo ERROR: Built app not found: %APP%
    pause
    exit /b 1
)

whoami /groups | findstr /I "Administrators" >nul
if errorlevel 1 (
    echo ERROR: This app needs Administrator rights to access hardware sensors and brightness controls.
    echo Right-click this script and choose 'Run as administrator', or run the exe elevated.
    pause
    exit /b 1
)

start "" "%APP%"
