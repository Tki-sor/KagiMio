@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "FX=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FX%\csc.exe" set "FX=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
if not exist "..\bin\readonly" mkdir "..\bin\readonly"
set "FLAGS=/nologo /noconfig /langversion:5 /codepage:65001 /warnaserror /optimize+ /target:exe /r:System.dll /r:System.Core.dll"
set "UI=/lib:"%FX%\WPF" /r:WindowsBase.dll /r:UIAutomationClient.dll /r:UIAutomationTypes.dll"
set "POLICY=Policy.cs FocusPolicy.cs FocusShape.cs GroupEvidence.cs LocalGroup.cs PairPolicy.cs ProbePolicy.cs"
set "READERS=WindowReader.cs NativeMetadata.cs NativeFocus.cs PairReader.cs ProbeReader.cs"
"%FX%\csc.exe" %FLAGS% %UI% /out:..\bin\readonly\InspectApps.exe %POLICY% %READERS% Identity.cs Observer.cs Program.cs PairConsole.cs ProbeConsole.cs || goto failed
"%FX%\csc.exe" %FLAGS% /out:..\bin\readonly\PolicyTests.exe %POLICY% PairPolicyTests.cs ProbePolicyTests.cs PolicyTests.cs || goto failed
if /i "%~1"=="--control-test" (
  "%FX%\csc.exe" %FLAGS% %UI% /define:NATIVE_FOCUS_TEST /r:System.Xaml.dll /r:PresentationCore.dll /r:PresentationFramework.dll /out:..\bin\readonly\ControlTest.exe %POLICY% %READERS% ControlTest.cs NativeFocusTests.cs || goto failed
)
if /i "%~1"=="--preview" (
  "%FX%\csc.exe" /nologo /noconfig /langversion:5 /codepage:65001 /warnaserror /optimize+ /target:winexe /win32manifest:..\prototype\app.manifest /r:System.dll /r:System.Core.dll %UI% /r:System.Xaml.dll /r:PresentationCore.dll /r:PresentationFramework.dll /out:..\bin\readonly\QQPickerPreview.exe Policy.cs FocusPolicy.cs FocusShape.cs GroupEvidence.cs LocalGroup.cs NativeFocus.cs ProbePolicy.cs ProbeReader.cs Identity.cs QQPickerPreview.cs || goto failed
)
popd
exit /b 0
:failed
popd
exit /b 1
