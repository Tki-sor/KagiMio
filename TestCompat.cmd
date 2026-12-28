@echo off
setlocal
call "%~dp0compat\Build.cmd" test || exit /b 1
"%~dp0bin\compat\Checks.exe" %*
exit /b %errorlevel%
