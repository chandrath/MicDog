@echo off
setlocal enabledelayedexpansion
title MicDog Build Tool

echo ========================================================
echo  MicDog Build Script (Appsphinx)
echo ========================================================
cd /d "%~dp0"

echo [1/3] Restoring and Building Project...
dotnet build MicDog.csproj -c Release
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] dotnet build failed.
    pause
    exit /b %ERRORLEVEL%
)

echo [2/3] Publishing Release Binaries (Self-Contained)...
dotnet publish MicDog.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish\win-x64
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] dotnet publish failed.
    pause
    exit /b %ERRORLEVEL%
)

echo [3/3] Checking for Inno Setup Compiler...
set "ISCC_PATH=C:\Program Files (x86)\Inno Setup 6\iscc.exe"
if exist "%ISCC_PATH%" (
    echo Compiling Installer with Inno Setup...
    "%ISCC_PATH%" "/DBuildOutputDir=..\publish\win-x64" "Installer\MicDog.iss"
    if %ERRORLEVEL% NEQ 0 (
        echo [ERROR] Inno Setup compilation encountered an issue.
        pause
        exit /b %ERRORLEVEL%
    )
    echo [SUCCESS] Installer successfully generated in Installer\Output\
) else (
    echo [INFO] Inno Setup compiler not found at default path. Skipping installer generation.
)

echo ========================================================
echo  Build Completed Successfully!
echo  Self-contained binaries: publish\win-x64\
echo ========================================================
exit /b 0
