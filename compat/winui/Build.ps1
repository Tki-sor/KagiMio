$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.Net.Http
$base = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\bin\compat'))
$deps = Join-Path $base 'deps\winui'
$output = Join-Path $base 'winui'
$compiler = Join-Path $deps 'compiler'
$null = New-Item -ItemType Directory -Force -Path $deps,$output,$compiler

# Only NuGet downloads are used. The installed x64 runtimes stay untouched.
function Import-Component([string]$package, [string]$version, [string]$digest,
                          [string]$match, [string]$destination) {
    $name = "$package.$version.nupkg"
    $path = Join-Path $deps $name
    if (!(Test-Path -LiteralPath $path) -or (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash -ne $digest) {
        Write-Host "Downloading $name from NuGet"
        $url = "https://api.nuget.org/v3-flatcontainer/$package/$version/$name"
        $web = [Net.Http.HttpClient]::new()
        try {
            $web.Timeout = [TimeSpan]::FromSeconds(180)
            [IO.File]::WriteAllBytes($path, $web.GetByteArrayAsync($url).GetAwaiter().GetResult())
        } finally { $web.Dispose() }
        if ((Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash -ne $digest) {
            throw "SHA256 mismatch in $name"
        }
    }
    $archive = [IO.Compression.ZipFile]::OpenRead($path)
    try {
        foreach ($entry in $archive.Entries) {
            if ($entry.FullName -match $match) {
                [IO.Compression.ZipFileExtensions]::ExtractToFile(
                    $entry, (Join-Path $destination $entry.Name), $true)
            }
        }
    } finally { $archive.Dispose() }
}

$runtimes = Join-Path $env:ProgramFiles 'dotnet\shared\Microsoft.NETCore.App'
$runtime = Get-ChildItem -LiteralPath $runtimes -Directory |
    Where-Object { $_.Name -match '^8\.0\.\d+$' } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$runtime) { throw 'This sample requires the installed .NET 8 x64 runtime.' }
Import-Component 'microsoft.net.compilers.toolset' '4.12.0' 'FE24EF31A6FFCB7C49383D2FD362763DEE291AD9B9D98CC0C19EF80203B99EBC' '^tasks/net472/[^/]+\.(dll|exe|config)$' $compiler
Import-Component 'microsoft.net.hostmodel' '3.1.16' 'E36705B5A645CCCF772348198EE0DB7046163393E577E931D8C916BB427AEB0C' '^lib/netstandard2.0/Microsoft.NET.HostModel.dll$' $deps
Import-Component 'microsoft.netcore.app.host.win-x64' '8.0.15' 'EA4784AF1D711B36599B873504AE37108BA0D2FE7DC16A881360BEB31F7BC2C2' '^runtimes/win-x64/native/apphost.exe$' $deps
Import-Component 'microsoft.windows.sdk.net.ref' '10.0.17763.55' '26D08E532C481F50222A53F985C429A82D1B9D64D1081606711177A3519DE06F' '^lib/net6.0/[^/]+\.dll$' $output
Import-Component 'microsoft.web.webview2' '1.0.3179.45' '70BD381C5D67F97A6A80294001CDE125AB5B24B6D36098AD901D8E15EFD752D0' '^lib_manual/net6.0-windows10.0.17763.0/Microsoft.Web.WebView2.Core.Projection.dll$' $output
Import-Component 'microsoft.windowsappsdk.foundation' '1.8.250906002' '77ACB164613B71B55924E22F60DA7C94F78AB9EBD426395F49E79CA3A0BEA77C' '^(lib/net6.0-windows10.0.17763.0/[^/]+Projection.dll|runtimes/win-x64/native/Microsoft.WindowsAppRuntime.Bootstrap.dll)$' $output
Import-Component 'microsoft.windowsappsdk.interactiveexperiences' '1.8.250906004' '454B682994BBBCF3F5029F42FA1AEBFF72B0BB29DDE1CA6E1E99CAE264C74451' '^lib/net6.0-windows10.0.17763.0/Microsoft.InteractiveExperiences.Projection.dll$' $output
Import-Component 'microsoft.windowsappsdk.winui' '1.8.250906003' '5792D98965490E8871B31C9C34ED9C6B0392DA0A444C929ABF93B1F4802B2126' '^lib/net6.0-windows10.0.17763.0/Microsoft.WinUI.dll$' $output

$assemblies = @(Get-ChildItem -LiteralPath $runtime.FullName -Filter 'System*.dll' |
    Where-Object { $_.Name -notlike '*.Native.dll' })
$assemblies += Get-Item -LiteralPath (Join-Path $runtime.FullName 'netstandard.dll')
$assemblies += Get-ChildItem -LiteralPath $output -Filter '*.dll' |
    Where-Object { $_.Name -match '^(Microsoft\.WinUI|Microsoft\.Windows\.SDK\.NET|WinRT\.Runtime|Microsoft\..+\.Projection)\.dll$' }
$references = @($assemblies | ForEach-Object { "/reference:$($_.FullName)" })
& (Join-Path $compiler 'csc.exe') /nologo /noconfig /nostdlib+ /codepage:65001 /optimize+ /target:winexe /platform:x64 "/out:$output\Login.dll" @references (Join-Path $PSScriptRoot 'Login.cs')
if ($LASTEXITCODE -ne 0) { throw 'WinUI compilation failed' }
[IO.File]::WriteAllText((Join-Path $output 'Login.runtimeconfig.json'), '{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}')
$null = [Reflection.Assembly]::LoadFrom((Join-Path $deps 'Microsoft.NET.HostModel.dll'))
[Microsoft.NET.HostModel.AppHost.HostWriter]::CreateAppHost(
    (Join-Path $deps 'apphost.exe'), (Join-Path $output 'Login.exe'), 'Login.dll', $true, (Join-Path $output 'Login.dll'))
Write-Host "Built $output\Login.exe"
