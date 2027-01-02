@echo off
setlocal
cd /d "%~dp0"

if not exist release mkdir release
set "OUT_DIR=release\ModX_HTeam_AutoSKH_v271"
set "OUT_ZIP=release\ModX_HTeam_AutoSKH_v271_Win2012_PureRust.zip"

if exist "%OUT_DIR%" rmdir /s /q "%OUT_DIR%"
if exist "%OUT_ZIP%" del /f /q "%OUT_ZIP%"

mkdir "%OUT_DIR%\game"
if errorlevel 1 exit /b 1
copy /y ModX_HTeam_AutoSKH.exe "%OUT_DIR%\" >nul
if errorlevel 1 exit /b 1
copy /y update.exe "%OUT_DIR%\" >nul
if errorlevel 1 exit /b 1
copy /y game\nro-client.exe "%OUT_DIR%\game\" >nul
if errorlevel 1 exit /b 1
copy /y game\nro-swarm.exe "%OUT_DIR%\game\" >nul
if errorlevel 1 exit /b 1
robocopy game\assets "%OUT_DIR%\game\assets" /E /NFL /NDL /NJH /NJS >nul
if errorlevel 8 exit /b 1
if exist README.md copy /y README.md "%OUT_DIR%\" >nul
if exist HDSD.md copy /y HDSD.md "%OUT_DIR%\" >nul
if exist HDSD.txt copy /y HDSD.txt "%OUT_DIR%\" >nul

powershell -NoProfile -Command "Compress-Archive -Path '%OUT_DIR%\*' -DestinationPath '%OUT_ZIP%' -Force"
if errorlevel 1 exit /b 1
echo [OK] Packed %OUT_ZIP%
exit /b 0
