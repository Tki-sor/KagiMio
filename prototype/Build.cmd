@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "FX=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FX%\csc.exe" set "FX=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%FX%\csc.exe" (
  echo Cannot find the .NET Framework C# compiler. Windows with .NET Framework 4.8 is required.
  goto failed
)
if not exist "..\bin" mkdir "..\bin"
set "FLAGS=/nologo /warnaserror /langversion:5 /codepage:65001 /optimize+ /win32manifest:app.manifest /r:System.Xaml.dll /r:System.Windows.Forms.dll"
set "UI=/r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:UIAutomationProvider.dll"
set "CLIENT=Program.cs Core.cs WindowsTarget.cs PickerWindow.cs"
"%FX%\csc.exe" %FLAGS% /lib:"%FX%\WPF" %UI% /target:winexe /out:..\bin\MioFixture.exe Fixture.cs || goto failed
"%FX%\csc.exe" %FLAGS% /lib:"%FX%\WPF" %UI% /target:winexe /out:..\bin\KagiMio.exe %CLIENT% || goto failed
if /i "%~1"=="test" (
  "%FX%\csc.exe" %FLAGS% /lib:"%FX%\WPF" %UI% /target:exe /define:SELF_TEST /out:..\bin\MioTests.exe %CLIENT% SelfTest.cs || goto failed
)
popd
exit /b 0
:failed
popd
exit /b 1
