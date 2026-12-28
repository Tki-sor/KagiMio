@echo off
setlocal
if not [%1]==[] (
  echo InspectQQ.cmd accepts no arguments. For options, use InspectApps.cmd.
  exit /b 2
)
call "%~dp0InspectApps.cmd" --qq-diagnose
set "result=%errorlevel%"
pause
exit /b %result%
