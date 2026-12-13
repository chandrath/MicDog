@echo off
setlocal enabledelayedexpansion
title MicDog Build Tool

echo ========================================================
echo  MicDog Build Script (Appsphinx)
echo ========================================================
cd /d "%~dp0"

echo Reading Version from Config\DevConfig.json (SSOT)...
for /f "usebackq delims=" %%v in (`powershell -NoProfile -Command "(Get-Content 'Config\DevConfig.json' | ConvertFrom-Json).Version"`) do set "APP_VERSION=%%v"
if "%APP_VERSION%"=="" (
    echo [ERROR] Failed to read Version from Config\DevConfig.json.
    exit /b 1
)
echo Target Version: v%APP_VERSION%

echo Stopping any running MicDog instances...
taskkill /F /IM MicDog.exe >nul 2>&1
taskkill /F /IM MicDog.StreamDeck.exe >nul 2>&1

echo [0/4] Synchronizing SSOT Icons from Assets\Icons\Source...
powershell -NoProfile -ExecutionPolicy Bypass -File "Assets\Update-Icons.ps1"
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] Update-Icons.ps1 failed.
    exit /b %ERRORLEVEL%
)

echo [1/4] Restoring and Building Main Application...
dotnet build MicDog.csproj -c Release -p:Version=%APP_VERSION% -p:AssemblyVersion=%APP_VERSION% -p:FileVersion=%APP_VERSION%
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] dotnet build MicDog.csproj failed.
    exit /b %ERRORLEVEL%
)

echo [2/4] Restoring and Building Stream Deck Companion...
dotnet build StreamDeck.Plugin\MicDog.StreamDeck.csproj -c Release
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] dotnet build StreamDeck.Plugin failed.
    exit /b %ERRORLEVEL%
)

echo [3/4] Publishing Release Binaries Dual Editions...
echo -> Publishing Self-Contained edition...
dotnet publish MicDog.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:Version=%APP_VERSION% -p:AssemblyVersion=%APP_VERSION% -p:FileVersion=%APP_VERSION% -o publish\SelfContained
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] dotnet publish SelfContained failed.
    exit /b %ERRORLEVEL%
)

echo -> Publishing Framework-Dependent ReqDotNet10 edition (x64)...
dotnet publish MicDog.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -p:Version=%APP_VERSION% -p:AssemblyVersion=%APP_VERSION% -p:FileVersion=%APP_VERSION% -o publish\FrameworkDependent
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] dotnet publish FrameworkDependent failed.
    exit /b %ERRORLEVEL%
)

echo -> Publishing Self-Contained edition (ARM64 Preview)...
dotnet publish MicDog.csproj -c Release -r win-arm64 --self-contained true -p:PublishSingleFile=true -p:Version=%APP_VERSION% -p:AssemblyVersion=%APP_VERSION% -p:FileVersion=%APP_VERSION% -o publish\SelfContainedArm64
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] dotnet publish SelfContainedArm64 failed.
    exit /b %ERRORLEVEL%
)

echo -> Publishing Framework-Dependent ReqDotNet10 edition (ARM64 Preview)...
dotnet publish MicDog.csproj -c Release -r win-arm64 --no-self-contained -p:PublishSingleFile=true -p:Version=%APP_VERSION% -p:AssemblyVersion=%APP_VERSION% -p:FileVersion=%APP_VERSION% -o publish\FrameworkDependentArm64
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] dotnet publish FrameworkDependentArm64 failed.
    exit /b %ERRORLEVEL%
)

echo -> Publishing Stream Deck Plugin Companion...
dotnet publish StreamDeck.Plugin\MicDog.StreamDeck.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -o StreamDeck.Plugin\com.appsphinx.micdog.sdPlugin
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] dotnet publish StreamDeck plugin failed.
    exit /b %ERRORLEVEL%
)

:: Sync SSOT Status icons into publish dirs and Stream Deck plugin
if not exist "publish\SelfContained\Assets\Icons\Status" mkdir "publish\SelfContained\Assets\Icons\Status"
copy /y "Assets\Icons\Status\*.png" "publish\SelfContained\Assets\Icons\Status\" >nul 2>&1

if not exist "publish\FrameworkDependent\Assets\Icons\Status" mkdir "publish\FrameworkDependent\Assets\Icons\Status"
copy /y "Assets\Icons\Status\*.png" "publish\FrameworkDependent\Assets\Icons\Status\" >nul 2>&1

if not exist "publish\SelfContainedArm64\Assets\Icons\Status" mkdir "publish\SelfContainedArm64\Assets\Icons\Status"
copy /y "Assets\Icons\Status\*.png" "publish\SelfContainedArm64\Assets\Icons\Status\" >nul 2>&1

if not exist "publish\FrameworkDependentArm64\Assets\Icons\Status" mkdir "publish\FrameworkDependentArm64\Assets\Icons\Status"
copy /y "Assets\Icons\Status\*.png" "publish\FrameworkDependentArm64\Assets\Icons\Status\" >nul 2>&1

if not exist "StreamDeck.Plugin\com.appsphinx.micdog.sdPlugin\images" mkdir "StreamDeck.Plugin\com.appsphinx.micdog.sdPlugin\images"
copy /y "Assets\Icons\Status\*.png" "StreamDeck.Plugin\com.appsphinx.micdog.sdPlugin\images\" >nul 2>&1
copy /y "Assets\Icons\Status\*.png" "StreamDeck.Plugin\com.appsphinx.micdog.sdPlugin\" >nul 2>&1

echo [4/4] Checking for Inno Setup Compiler...
set "ISCC_PATH=C:\Program Files (x86)\Inno Setup 6\iscc.exe"
if not exist "%ISCC_PATH%" (
    echo [INFO] Inno Setup compiler not found at default path. Skipping installer generation.
    goto :build_done
)

echo Compiling Installer 1 of 4: x64 Self-Contained...
"%ISCC_PATH%" "/DTargetArch=x64" "/DAppVersion=%APP_VERSION%" "/DBuildOutputDir=..\publish\SelfContained" "/DOutputBaseFilename=MicDog-v%APP_VERSION%-win-x64-Setup" "Installer\MicDog.iss"
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] Inno Setup compilation for x64 Self-Contained failed.
    exit /b %ERRORLEVEL%
)

echo Compiling Installer 2 of 4: x64 Framework-Dependent ReqDotNet10...
"%ISCC_PATH%" "/DTargetArch=x64" "/DAppVersion=%APP_VERSION%" "/DRequiresDotNet10=1" "/DBuildOutputDir=..\publish\FrameworkDependent" "/DOutputBaseFilename=MicDog-v%APP_VERSION%-win-x64-Setup-ReqDotNet10" "Installer\MicDog.iss"
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] Inno Setup compilation for x64 ReqDotNet10 failed.
    exit /b %ERRORLEVEL%
)

echo Compiling Installer 3 of 4: ARM64 Preview Self-Contained...
"%ISCC_PATH%" "/DTargetArch=arm64" "/DAppVersion=%APP_VERSION%" "/DBuildOutputDir=..\publish\SelfContainedArm64" "/DOutputBaseFilename=MicDog-v%APP_VERSION%-win-arm64-preview-Setup" "Installer\MicDog.iss"
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] Inno Setup compilation for ARM64 Self-Contained failed.
    exit /b %ERRORLEVEL%
)

echo Compiling Installer 4 of 4: ARM64 Preview Framework-Dependent ReqDotNet10...
"%ISCC_PATH%" "/DTargetArch=arm64" "/DAppVersion=%APP_VERSION%" "/DRequiresDotNet10=1" "/DBuildOutputDir=..\publish\FrameworkDependentArm64" "/DOutputBaseFilename=MicDog-v%APP_VERSION%-win-arm64-preview-Setup-ReqDotNet10" "Installer\MicDog.iss"
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] Inno Setup compilation for ARM64 ReqDotNet10 failed.
    exit /b %ERRORLEVEL%
)

echo [SUCCESS] All 4 installers successfully generated in Installer\Output\

:build_done
echo ========================================================
echo  Build Completed Successfully!
echo  Installers available in: Installer\Output\
echo ========================================================
exit /b 0
