@echo off
setlocal EnableExtensions
if not [%1]==[] exit /b 2

set "PATH=%USERPROFILE%\.cargo\bin;%PATH%"
set "KM_ISO=%TEMP%\kagimio-core-test-%RANDOM%-%RANDOM%"
mkdir "%KM_ISO%\roaming" "%KM_ISO%\local" "%KM_ISO%\data" >nul 2>&1 || exit /b 1

set "APPDATA=%KM_ISO%\roaming"
set "LOCALAPPDATA=%KM_ISO%\local"
set "KAGIMIO_DATA_DIR=%KM_ISO%\data"

pushd "%~dp0core" || goto :cleanup_fail
cargo test --workspace --offline
set "RC=%ERRORLEVEL%"
if not "%RC%"=="0" goto :cleanup_pop
cargo build -p kagimio-ffi --offline
set "RC=%ERRORLEVEL%"

:cleanup_pop
popd
rd /s /q "%KM_ISO%" >nul 2>&1
exit /b %RC%

:cleanup_fail
rd /s /q "%KM_ISO%" >nul 2>&1
exit /b 1
