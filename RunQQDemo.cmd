@echo off
setlocal
call "%~dp0qqlab\Build.cmd" --demo || exit /b 1
start "" "%~dp0bin\qqlab\QQDemo.exe" %*
