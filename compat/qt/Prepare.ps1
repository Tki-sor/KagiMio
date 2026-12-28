# Windows PowerShell 5.1+ or PowerShell 7. Use a normal x64 CPython installation.
param([string]$PythonPath = "$env:USERPROFILE\.dsh\dsh-runtimes\dsh-primary-runtime\dependencies\python\python.exe")
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$py = (Resolve-Path -LiteralPath $PythonPath).Path
$pyw = Join-Path (Split-Path -Parent $py) 'pythonw.exe'
if (!(Test-Path -LiteralPath $pyw -PathType Leaf)) { throw "Missing pythonw.exe next to $py" }
& $py -I -B -c "import platform, sys; assert platform.machine() == 'AMD64' and sys.prefix == sys.base_prefix and (3,10) <= sys.version_info < (3,15)"
if ($LASTEXITCODE) { throw 'Expected non-venv CPython 3.10-3.14 x64' }
$out = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\bin\compat\qt'))
$null = New-Item -Type Directory -Force -Path $out
$wheels = @(
    @{ Path = '6f/f0/8db372b4730d9a847edd7c1007f23a468e5ee529a322a2e7d26fc788186f/pyside6_essentials-6.12.1-cp310-abi3-win_amd64.whl'
       Hash = 'b5b31abbf2d5c64e8b756d81b198744ef62b0a3c47f0e33ca87523fdd369a9ea' }
    @{ Path = 'd7/6e/afda9ab9c5a148af65ac154815b1a857407e35c3b9a629bf08bceb308ff2/shiboken6-6.12.1-cp310-abi3-win_amd64.whl'
       Hash = '2f1946526681a6b18c5cb9bc3dd40c30d1eb1e074d5ae092ab05ecdd9b50b8ff' }
)
$files = foreach ($wheel in $wheels) {
    $file = Join-Path $out ([IO.Path]::GetFileName($wheel.Path))
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) {
        Invoke-WebRequest -UseBasicParsing -Uri "https://files.pythonhosted.org/packages/$($wheel.Path)" -OutFile $file
    }
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $wheel.Hash) {
        throw "Qt SHA-256 mismatch. Check the local wheel at $file"
    }
    $file
}
$lib = Join-Path $out 'packages'
& $py -I -B -m pip --isolated --disable-pip-version-check install --no-index --no-deps --no-compile --no-cache-dir --target $lib --upgrade @files
if ($LASTEXITCODE) { throw 'PySide6 installation failed' }
& $py -I -B -c "import sys;sys.path.insert(0,sys.argv[1]);from PySide6 import QtCore, QtWidgets;assert QtCore.qVersion() == '6.12.1'" $lib
if ($LASTEXITCODE) { throw 'Qt library import failed' }
[IO.File]::WriteAllText((Join-Path $out 'pythonw.txt'), $pyw)
Write-Output "Qt 6.12.1 ready: $pyw"
