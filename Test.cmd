@echo off
setlocal
call "%~dp0prototype\Build.cmd" test || exit /b 1
"%~dp0bin\MioTests.exe" || exit /b 1
"%~dp0bin\MioTests.exe" --en || exit /b 1
exit /b 0
