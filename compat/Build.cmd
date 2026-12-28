@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "FX=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FX%\csc.exe" set "FX=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
set "OUT=..\bin\compat"
if not exist "%OUT%\win32" mkdir "%OUT%\win32" || goto failed
set "FLAGS=/nologo /warnaserror /langversion:5 /codepage:65001 /optimize+ /win32manifest:..\prototype\app.manifest"
set "UI=/r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:System.Xaml.dll /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:UIAutomationProvider.dll"
set "CLIENT=client\Launcher.cs client\ElectronWindow.cs client\Fields.cs client\Signals.cs client\Session.cs client\NativeEdit.cs ..\prototype\Core.cs ..\prototype\PickerWindow.cs"
"%FX%\csc.exe" %FLAGS% /r:System.Drawing.dll /target:winexe /out:%OUT%\win32\Login.exe win32\SignIn.cs || goto failed
"%FX%\csc.exe" %FLAGS% /lib:"%FX%\WPF" %UI% /target:winexe /out:%OUT%\Compat.exe %CLIENT% || goto failed
if /i "%~1"=="test" (
  "%FX%\csc.exe" %FLAGS% /lib:"%FX%\WPF" %UI% /target:exe /define:VERIFY /out:%OUT%\Checks.exe %CLIENT% client\Checks.cs client\Suite.cs || goto failed
)
popd
exit /b 0
:failed
popd
exit /b 1
