@echo off
setlocal
if not [%1]==[] exit /b 2
call "%~dp0qqlab\Build.cmd" || exit /b 1
"%~dp0bin\qqlab\QQLab.exe"
exit /b %errorlevel%
