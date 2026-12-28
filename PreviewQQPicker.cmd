@echo off
setlocal
call "%~dp0readonly\Build.cmd" --preview || exit /b 1
"%~dp0bin\readonly\QQPickerPreview.exe" %*
exit /b %errorlevel%
