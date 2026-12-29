$ErrorActionPreference = 'Stop'

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$wpf = Join-Path $framework 'WPF'
$output = Join-Path $PSScriptRoot 'WDImageViewer.exe'

& $compiler /nologo /target:winexe /optimize+ /codepage:65001 `
    "/win32manifest:$PSScriptRoot\app.manifest" "/out:$output" `
    "/reference:$wpf\WindowsBase.dll" "/reference:$wpf\PresentationCore.dll" `
    "/reference:$wpf\PresentationFramework.dll" "/reference:$framework\System.Xaml.dll" `
    "/reference:$framework\System.Configuration.dll" `
    "$PSScriptRoot\Viewer.cs" "$PSScriptRoot\WebPCodec.cs" "$PSScriptRoot\PictureView.cs" `
    "$PSScriptRoot\GifAnimation.cs" "$PSScriptRoot\ShellFiles.cs"
if ($LASTEXITCODE -ne 0) { throw 'WD Image Viewer could not be built.' }
Get-Item -LiteralPath $output
