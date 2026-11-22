@echo off
setlocal
cd /d "%~dp0"

REM Ensure Release binary is built
if not exist "bin\Release\net10.0-windows\MicDog.exe" (
    echo Building MicDog...
    dotnet build MicDog.csproj -c Release --nologo -v q
    if %ERRORLEVEL% NEQ 0 (
        echo [ERROR] Build failed.
        pause
        exit /b %ERRORLEVEL%
    )
)

REM Launch detached GUI process and close terminal immediately
start "" "bin\Release\net10.0-windows\MicDog.exe"
exit
