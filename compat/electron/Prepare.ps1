# Windows PowerShell 5.1+ or PowerShell 7. No npm install or build hooks.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$version = '45.8.2'
$expected = '995589212d0daceb6e37e828dcc565765c343aba9bf2b7acbc4f912c8b1be3b3'
$out = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\bin\compat\electron'))
$null = New-Item -Type Directory -Force -Path $out
$name = "electron-v$version-win32-x64.zip"
$archive = Join-Path $out $name
if (!(Test-Path -LiteralPath $archive -PathType Leaf)) {
    Invoke-WebRequest -UseBasicParsing -Uri "https://github.com/electron/electron/releases/download/v$version/$name" -OutFile $archive
}
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) {
    throw "Electron SHA-256 mismatch. Check the local archive at $archive"
}
$dest = Join-Path $out 'dist'
Expand-Archive -LiteralPath $archive -DestinationPath $dest -Force
$exe = Join-Path $dest 'electron.exe'
if (!(Test-Path -LiteralPath $exe -PathType Leaf) -or (Get-Content (Join-Path $dest 'version') -Raw).Trim() -ne $version) {
    throw 'Electron extraction failed'
}
Write-Output "Electron $version ready: $exe"
