@echo off
setlocal
title MicDog Runner

cd /d "%~dp0"
echo ========================================================
echo  Starting MicDog (Tray and HUD Sentinel)...
echo ========================================================

dotnet run --project MicDog.csproj
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] MicDog failed to start.
    pause
)
