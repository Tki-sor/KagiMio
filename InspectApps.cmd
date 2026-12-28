@echo off
setlocal
if /i "%~1"=="--control-test" (
  if not "%~2"=="" exit /b 2
  call "%~dp0readonly\Build.cmd" --control-test || exit /b 1
  "%~dp0bin\readonly\ControlTest.exe" || exit /b 1
  exit /b 0
)
call "%~dp0readonly\Build.cmd" || exit /b 1
if /i "%~1"=="--test" (
  if not "%~2"=="" exit /b 2
  "%~dp0bin\readonly\PolicyTests.exe" || exit /b 1
  exit /b 0
)
"%~dp0bin\readonly\InspectApps.exe" %*
exit /b %errorlevel%
