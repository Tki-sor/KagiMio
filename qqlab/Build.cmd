@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "FX=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FX%\csc.exe" set "FX=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
if not exist "..\bin\qqlab" mkdir "..\bin\qqlab" || exit /b 1
set "UI=/r:WindowsBase.dll /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:UIAutomationProvider.dll /r:System.Xaml.dll /r:PresentationCore.dll /r:PresentationFramework.dll"
if /i "%~1"=="--demo" (
  if not "%~2"=="" (
    popd
    exit /b 2
  )
  set "DEMO_FLAGS=/nologo /noconfig /langversion:5 /codepage:65001 /warnaserror /optimize+ /target:winexe /win32manifest:..\prototype\app.manifest /r:System.dll /r:System.Core.dll"
  "%FX%\csc.exe" %DEMO_FLAGS% /define:QQLAB_PROBE /lib:"%FX%\WPF" %UI% /out:..\bin\qqlab\QQDemo.exe QQDemo.cs ProtectedAssist.cs ..\readonly\Policy.cs ..\readonly\FocusPolicy.cs ..\readonly\FocusShape.cs ..\readonly\GroupEvidence.cs ..\readonly\LocalGroup.cs ..\readonly\NativeFocus.cs ..\readonly\ProbePolicy.cs ..\readonly\ProbeReader.cs
  set "result=%errorlevel%"
  popd
  exit /b %result%
)
set "FLAGS=/nologo /noconfig /langversion:5 /codepage:65001 /warnaserror /optimize+ /target:exe /r:System.dll /r:System.Core.dll"
"%FX%\csc.exe" %FLAGS% /define:LOCAL_GROUP_TEST;QQLAB_PROBE /lib:"%FX%\WPF" %UI% /out:..\bin\qqlab\QQLab.exe Fixture.cs Lab.cs GroupCases.cs PairCases.cs ProtectedAssist.cs ProbeCases.cs ..\readonly\Policy.cs ..\readonly\FocusPolicy.cs ..\readonly\FocusShape.cs ..\readonly\GroupEvidence.cs ..\readonly\LocalGroup.cs ..\readonly\NativeMetadata.cs ..\readonly\PairPolicy.cs ..\readonly\PairReader.cs ..\readonly\ProbePolicy.cs ..\readonly\ProbeReader.cs
set "result=%errorlevel%"
popd
exit /b %result%
