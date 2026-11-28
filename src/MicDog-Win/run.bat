@echo off
setlocal
cd /d "%~dp0"

REM Stop any running instance so the Release binary is not locked
taskkill /F /IM MicDog.exe >nul 2>&1

REM Fast incremental build to ensure latest changes are always included
dotnet build MicDog.csproj -c Release --nologo -v q
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] Build failed.
    pause
    exit /b %ERRORLEVEL%
)

REM Launch detached GUI process and close terminal immediately
start "" /d "%~dp0bin\Release\net10.0-windows" "bin\Release\net10.0-windows\MicDog.exe"
exit
