@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "FX=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FX%\csc.exe" set "FX=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
if not exist "..\bin\layers" mkdir "..\bin\layers" || exit /b 1
set "FLAGS=/nologo /noconfig /langversion:5 /codepage:65001 /warnaserror /optimize+ /target:exe /r:System.dll /r:System.Core.dll"
set "UI=/r:WindowsBase.dll /r:UIAutomationClient.dll /r:UIAutomationTypes.dll"
"%FX%\csc.exe" %FLAGS% /lib:"%FX%\WPF" %UI% /out:..\bin\layers\Runner.exe Runner.cs Observation.cs FocusRows.cs GroupCounts.cs ..\readonly\Policy.cs ..\readonly\FocusPolicy.cs ..\readonly\FocusShape.cs ..\readonly\GroupEvidence.cs ..\readonly\LocalGroup.cs ..\readonly\NativeMetadata.cs
set "result=%errorlevel%"
popd
exit /b %result%
