@echo off
setlocal enabledelayedexpansion

set "SCRIPT_DIR=%~dp0"
set "PROJ_PATH=%SCRIPT_DIR%desktop\src\KagiMio.Desktop\KagiMio.Desktop.csproj"
set "EXE_RELEASE=%SCRIPT_DIR%desktop\src\KagiMio.Desktop\bin\Release\net8.0-windows10.0.19041.0\KagiMio.Desktop.exe"
set "EXE_DEBUG=%SCRIPT_DIR%desktop\src\KagiMio.Desktop\bin\Debug\net8.0-windows10.0.19041.0\KagiMio.Desktop.exe"

if exist "%EXE_RELEASE%" (
    "%EXE_RELEASE%" %*
    exit /b !errorlevel!
)

if exist "%EXE_DEBUG%" (
    "%EXE_DEBUG%" %*
    exit /b !errorlevel!
)

if not exist "%SCRIPT_DIR%core\target\release\kagimio_core.dll" if not exist "%SCRIPT_DIR%core\target\debug\kagimio_core.dll" (
    set "PATH=%USERPROFILE%\.cargo\bin;!PATH!"
    cargo build --manifest-path "%SCRIPT_DIR%core\Cargo.toml" --locked -p kagimio-ffi
    if errorlevel 1 exit /b !errorlevel!
)
dotnet run --project "%PROJ_PATH%" -c Debug -- %*
exit /b !errorlevel!
