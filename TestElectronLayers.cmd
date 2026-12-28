@echo off
setlocal
if not [%1]==[] exit /b 2
call "%~dp0layers\Build.cmd" || exit /b 1
"%~dp0bin\layers\Runner.exe"
exit /b %errorlevel%
