@echo off
setlocal
call "%~dp0compat\Build.cmd" || exit /b 1
start "" "%~dp0bin\compat\Compat.exe" %*
