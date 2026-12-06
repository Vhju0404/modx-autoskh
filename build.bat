@echo off
setlocal
cd /d "%~dp0"

echo [1/3] Build .NET 10 Clean-Room Client (game\NroClient250.exe)...
call client\build.bat publish
if errorlevel 1 exit /b 1
if not exist game mkdir game
copy /y client\dist\NroClient250.exe game\NroClient250.exe >nul
if errorlevel 1 exit /b 1

echo [2/3] Build Rust IOCP Multi-Session Swarm (game\nro-swarm.exe)...
set "PATH=%USERPROFILE%\.cargo\bin;C:\Tools\mingw64\bin;%PATH%"
set "RUSTFLAGS=--remap-path-prefix=%USERPROFILE%=/u --remap-path-prefix=%CD%\swarm-rs=/src"
pushd swarm-rs
cargo build --release
if errorlevel 1 (popd & exit /b 1)
popd
copy /y swarm-rs\target\release\nro-swarm.exe game\nro-swarm.exe >nul
if errorlevel 1 exit /b 1

echo [3/3] Build Go QLTK (ModX_HTeam_AutoSKH.exe)...
go build -trimpath -ldflags="-s -w -H=windowsgui" -o ModX_HTeam_AutoSKH.exe .
if errorlevel 1 exit /b 1

echo [OK] Build hoan tat: ModX_HTeam_AutoSKH.exe + game\NroClient250.exe + game\nro-swarm.exe
exit /b 0
