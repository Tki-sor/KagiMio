@echo off
setlocal EnableExtensions EnableDelayedExpansion

set "SCRIPT_DIR=%~dp0"
set "PATH=%USERPROFILE%\.cargo\bin;%PATH%"
set "OUT_DIR=%SCRIPT_DIR%dist\KagiMio-win-x64"
set "CORE_DLL=%SCRIPT_DIR%core\target\release\kagimio_core.dll"

pushd "%SCRIPT_DIR%" || exit /b 1

echo [KagiMio] 1/4 Building Release Rust native core (kagimio-ffi)...
cargo build --manifest-path core\Cargo.toml --release -p kagimio-ffi
if errorlevel 1 (
    echo [KagiMio] Rust Release build failed with exit code !errorlevel!.
    popd
    exit /b !errorlevel!
)

if not exist "%CORE_DLL%" (
    echo [KagiMio] Expected native core DLL not found: %CORE_DLL%
    popd
    exit /b 1
)

echo [KagiMio] 2/4 Publishing self-contained ReadyToRun Windows x64 Desktop release...
if exist "%OUT_DIR%" (
    rd /s /q "%OUT_DIR%"
)
dotnet publish desktop\src\KagiMio.Desktop\KagiMio.Desktop.csproj -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -p:DebugType=none -p:DebugSymbols=false -o dist\KagiMio-win-x64
if errorlevel 1 (
    echo [KagiMio] dotnet publish failed with exit code !errorlevel!.
    popd
    exit /b !errorlevel!
)

echo [KagiMio] 3/4 Copying fresh kagimio_core.dll, LICENSE, and NOTICE.md...
copy /y "%CORE_DLL%" "%OUT_DIR%\kagimio_core.dll" >nul
if errorlevel 1 (
    echo [KagiMio] Failed to copy kagimio_core.dll.
    popd
    exit /b 1
)

copy /y "%SCRIPT_DIR%LICENSE" "%OUT_DIR%\LICENSE" >nul
if errorlevel 1 (
    echo [KagiMio] Failed to copy LICENSE.
    popd
    exit /b 1
)

copy /y "%SCRIPT_DIR%core\NOTICE.md" "%OUT_DIR%\NOTICE.md" >nul
if errorlevel 1 (
    echo [KagiMio] Failed to copy core\NOTICE.md.
    popd
    exit /b 1
)

echo [KagiMio] 4/4 Writing dist\KagiMio-win-x64\README.txt...
set "README_B64=S2FnaU1pbyDCtyDpkqXlrqvmvqogKFdpbmRvd3MgeDY0IFNlbGYtQ29udGFpbmVkIFJlbGVhc2UpCj09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PQoKW+eugOS9k+S4reaWh10KMS4g5ZCv5Yqo5pa55byPCiAgIOebtOaOpeWPjOWHu+i/kOihjCBLYWdpTWlvLkRlc2t0b3AuZXhl77yM5peg6ZyA6aKd5aSW5a6J6KOFIC5ORVQg6L+Q6KGM5pe25oiWIFJ1c3Qg5bel5YW36ZO+44CCCiAgIOivt+S/neaMgeebruW9leWGheeahCBrYWdpbWlvX2NvcmUuZGxsIOS4juWFtuS9mei/kOihjOaXtuaWh+S7tuS9jeS6juWQjOS4gOaWh+S7tuWkueS4reOAggoKMi4g6ZqU56a75pWw5o2u55uu5b2VCiAgIOm7mOiupOaVsOaNruebruW9le+8miVMT0NBTEFQUERBVEElXEthZ2lNaW9cZGVza3RvcC1kYXRhCiAgIOWPr+mAmui/h+eOr+Wig+WPmOmHjyBLQUdJTUlPX0RBVEFfRElSIOaMh+WumueLrOeri+eahOaVsOaNruebruW9le+8jOS4juWFtuS7luWvhueggeeuoeeQhuWZqOWujOWFqOmalOemu+OAggoKMy4g5ZG95Luk6KGM5Y+C5pWwCiAgIEthZ2lNaW8uRGVza3RvcC5leGUgICAgICAgICAgICAgICAgIOato+W4uOWQr+WKqOeZu+W9lSAvIOino+mUgeeql+WPowogICBLYWdpTWlvLkRlc2t0b3AuZXhlIC0tYmFja2dyb3VuZCAgICDlkI7lj7DpqbvnlZnns7vnu5/miZjnm5jlkK/liqgKICAgS2FnaU1pby5EZXNrdG9wLmV4ZSAtLWRlbW8gICAgICAgICAg5ZCv5Yqo6ZqU56a755qE56a757q/5ryU56S65a+G56CB5bqT77yI5LuF5ZCr6Jma5p6E5pWw5o2u77yJCgo0LiDlvIDmupDorrjlj68KICAg5pys6aG555uu5Z+65LqOIEdOVSBHZW5lcmFsIFB1YmxpYyBMaWNlbnNlIHYzLjAgb3IgbGF0ZXIgKEdQTC0zLjAtb3ItbGF0ZXIpIOW8gOa6kOOAggogICDlrozmlbTorrjlj6/kuI7kv67mlLnlo7DmmI7op4HlkIznm67lvZXkuIvnmoQgTElDRU5TRSDkuI4gTk9USUNFLm1k44CCCgotLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0KCltFbmdsaXNoXQoxLiBIb3cgdG8gUnVuCiAgIERvdWJsZS1jbGljayBLYWdpTWlvLkRlc2t0b3AuZXhlIHRvIGxhdW5jaC4gVGhpcyBwYWNrYWdlIGlzIHNlbGYtY29udGFpbmVkCiAgIChXaW5kb3dzIHg2NCBSZWFkeVRvUnVuKSBhbmQgcmVxdWlyZXMgbm8gc2VwYXJhdGUgLk5FVCBvciBSdXN0IGluc3RhbGxhdGlvbi4KICAgS2VlcCBrYWdpbWlvX2NvcmUuZGxsIGFuZCBhbGwgYnVuZGxlZCBydW50aW1lIGZpbGVzIGluIHRoZSBzYW1lIGZvbGRlci4KCjIuIElzb2xhdGVkIERhdGEgRGlyZWN0b3J5CiAgIERlZmF1bHQgZGF0YSBkaXJlY3Rvcnk6ICVMT0NBTEFQUERBVEElXEthZ2lNaW9cZGVza3RvcC1kYXRhCiAgIFNldCB0aGUgS0FHSU1JT19EQVRBX0RJUiBlbnZpcm9ubWVudCB2YXJpYWJsZSB0byBvdmVycmlkZSBpdCB3aXRoIGEgY3VzdG9tCiAgIGlzb2xhdGVkIGRpcmVjdG9yeS4gS2FnaU1pbyBuZXZlciBzaGFyZXMgc3RvcmFnZSB3aXRoIG90aGVyIHBhc3N3b3JkIG1hbmFnZXJzLgoKMy4gQ29tbWFuZC1MaW5lIEZsYWdzCiAgIEthZ2lNaW8uRGVza3RvcC5leGUgICAgICAgICAgICAgICAgIExhdW5jaCB0aGUgc2lnbi1pbiAvIHVubG9jayB3aW5kb3cKICAgS2FnaU1pby5EZXNrdG9wLmV4ZSAtLWJhY2tncm91bmQgICAgU3RhcnQgbWluaW1pemVkIHRvIHRoZSBXaW5kb3dzIHN5c3RlbSB0cmF5CiAgIEthZ2lNaW8uRGVza3RvcC5leGUgLS1kZW1vICAgICAgICAgIExhdW5jaCB3aXRoIGFuIGlzb2xhdGVkIG9mZmxpbmUgZGVtbyB2YXVsdAoKNC4gTGljZW5zZQogICBMaWNlbnNlZCB1bmRlciBHTlUgR2VuZXJhbCBQdWJsaWMgTGljZW5zZSB2My4wIG9yIGxhdGVyIChHUEwtMy4wLW9yLWxhdGVyKS4KICAgU2VlIExJQ0VOU0UgYW5kIE5PVElDRS5tZCBpbiB0aGlzIGZvbGRlciBmb3IgZnVsbCB0ZXJtcyBhbmQgYXR0cmlidXRpb24u"
powershell -NoProfile -Command "[System.IO.File]::WriteAllBytes('%OUT_DIR%\README.txt', [Convert]::FromBase64String($env:README_B64))"
if errorlevel 1 (
    echo [KagiMio] Failed to write README.txt.
    popd
    exit /b 1
)

echo [KagiMio] Release package ready: %OUT_DIR%
popd
exit /b 0