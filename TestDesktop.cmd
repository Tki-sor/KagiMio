@echo off
setlocal enabledelayedexpansion

set "SCRIPT_DIR=%~dp0"
set "SLN_PATH=%SCRIPT_DIR%desktop\KagiMio.Desktop.sln"
set "PATH=%USERPROFILE%\.cargo\bin;%PATH%"

rem The desktop project selects an existing Release DLL before Debug.
set "CORE_PROFILE="
if exist "%SCRIPT_DIR%core\target\release\kagimio_core.dll" set "CORE_PROFILE=--release"
echo [KagiMio] Building native core for desktop tests...
cargo build --manifest-path "%SCRIPT_DIR%core\Cargo.toml" --locked -p kagimio-ffi %CORE_PROFILE%
if errorlevel 1 exit /b !errorlevel!

echo [KagiMio] Building Desktop solution...
dotnet build "%SLN_PATH%" -c Debug --nologo
if errorlevel 1 (
    echo [KagiMio] Build failed with exit code !errorlevel!.
    exit /b !errorlevel!
)

echo [KagiMio] Running Desktop xUnit test suite...
dotnet test "%SLN_PATH%" -c Debug --no-build --nologo --verbosity normal
set "TEST_EXIT=!errorlevel!"
if not "!TEST_EXIT!"=="0" (
    echo [KagiMio] Tests failed with exit code !TEST_EXIT!.
    exit /b !TEST_EXIT!
)

echo [KagiMio] All desktop tests passed.
exit /b 0
