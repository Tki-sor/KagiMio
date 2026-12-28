@echo off
setlocal
call "%~dp0prototype\Build.cmd" || exit /b 1
start "" "%~dp0bin\KagiMio.exe" %*
