@echo off
setlocal
cd /d "%~dp0"

rem Usage: double-click, or pass a version like 1.2.0
set "VERSION=%~1"

echo ==========================================================
echo   Artk Tools
echo.
echo   [1] Push changes to GitHub + Gitee
echo   [2] Build  (clean old files, then package)
echo ==========================================================
echo.

choice /c 12 /n /m "Select: "
if errorlevel 2 goto :build
if errorlevel 1 goto :push
exit /b 1

rem ----------------------------------------------------------
rem  1) push local changes to GitHub
rem ----------------------------------------------------------
:push
echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\push-github.ps1"
echo.
pause
exit /b 0

rem ----------------------------------------------------------
rem  2) clean old outputs, then build installers
rem ----------------------------------------------------------
:build
echo.
echo [INFO] Cleaning old build files ...
if exist "%~dp0dist\app" rmdir /s /q "%~dp0dist\app"
if exist "%~dp0dist\server" rmdir /s /q "%~dp0dist\server"
if exist "%~dp0dist\setupgen" rmdir /s /q "%~dp0dist\setupgen"
if exist "%~dp0dist\serversetupgen" rmdir /s /q "%~dp0dist\serversetupgen"
if exist "%~dp0dist\release" rmdir /s /q "%~dp0dist\release"
if exist "%~dp0dist\release-server" rmdir /s /q "%~dp0dist\release-server"
for /d %%D in ("%~dp0dist\*-old-*") do rmdir /s /q "%%D"
if exist "%~dp0src\ServerSetup\payload" rmdir /s /q "%~dp0src\ServerSetup\payload"
echo [INFO] Old build files removed.
echo.

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [ERROR] dotnet not found. Please install .NET 10 SDK.
    echo         https://dotnet.microsoft.com/download
    echo.
    pause
    exit /b 1
)

rem vpk is installed under %USERPROFILE%\.dotnet\tools, add it to PATH
set "PATH=%USERPROFILE%\.dotnet\tools;%PATH%"
where vpk >nul 2>nul
if errorlevel 1 (
    echo [INFO] Velopack CLI not found, installing...
    dotnet tool install --global vpk
)

where vpk >nul 2>nul
if errorlevel 1 (
    echo [ERROR] vpk is not available. Run: dotnet tool install --global vpk
    echo.
    pause
    exit /b 1
)

rem Inno Setup 6 is required for the Artk Tools client installer (installer.iss)
if not exist "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" if not exist "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" if not exist "%ProgramFiles%\Inno Setup 6\ISCC.exe" (
    echo [ERROR] Inno Setup 6 not found. Install it first:
    echo         winget install JRSoftware.InnoSetup
    echo.
    pause
    exit /b 1
)

if "%VERSION%"=="" (
    powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\build-installer.ps1"
) else (
    powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\build-installer.ps1" -Version %VERSION%
)
if errorlevel 1 (
    echo.
    echo [FAILED] Build failed. See the output above.
    pause
    exit /b 1
)

echo.
echo [DONE] Build finished
echo.
echo   [1] Publish to GitHub  (Artk Tools auto-update via release)
echo   [2] Finish
echo.
choice /c 12 /n /m "Select: "
if errorlevel 2 goto :finished

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\publish-github-release.ps1"
if errorlevel 1 (
    echo.
    echo [WARN] Publish failed. See the output above.
    pause
)

:finished
echo.
echo         Artk Tools installers: dist\release\
echo         ArtkTools-win-Setup.exe       Inno Setup installer
echo         ArtkTools-win-Portable.zip    portable
echo         Artk Server installer: dist\release-server\
echo         ArtkServer-win-Setup.exe      with background-service option
echo         ArtkServer-win-Portable.zip   portable
echo.
echo         dist keeps only release / release-server / version.txt
echo.
start "" "%~dp0dist\release"
pause
exit /b 0
