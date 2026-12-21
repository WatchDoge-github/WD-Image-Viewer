$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$wpf = Join-Path $framework 'WPF'
$output = Join-Path $PSScriptRoot 'Test.exe'

& "$framework\csc.exe" /nologo /target:exe /main:Test /codepage:65001 "/out:$output" `
    "/reference:$wpf\WindowsBase.dll" "/reference:$wpf\PresentationCore.dll" `
    "/reference:$wpf\PresentationFramework.dll" "/reference:$framework\System.Xaml.dll" `
    "$PSScriptRoot\Test.cs" "$root\PictureView.cs" "$root\GifAnimation.cs"
if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
& $output
if ($LASTEXITCODE -ne 0) { throw 'Viewer layout tests failed.' }
