# Run in an x64 Visual Studio developer shell with the official libwebp 1.6.0 source extracted.
param([Parameter(Mandatory)][string]$LibWebPSource)

$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $LibWebPSource).Path
$libraries = 'output\release-static\x64\lib'
$decoder = Join-Path $libraries 'libwebpdecoder.lib'
$demux = Join-Path $libraries 'libwebpdemux.lib'
$output = Join-Path (Split-Path -Parent $PSScriptRoot) 'WDWebP.dll'

Push-Location -LiteralPath $source
try {
    & nmake.exe /nologo /f Makefile.vc ARCH=x64 CFG=release-static RTLIBCFG=static OBJDIR=output $decoder $demux
    if ($LASTEXITCODE -ne 0) { throw 'libwebp could not be built.' }

    & cl.exe /nologo /std:c11 /O2 /MT /LD /W4 /WX /I src "$PSScriptRoot\WebPDecoder.c" $demux $decoder `
        /link "/OUT:$output" "/IMPLIB:output\WDWebP.lib"
    if ($LASTEXITCODE -ne 0) { throw 'WDWebP.dll could not be built.' }
} finally {
    Pop-Location
}
Get-Item -LiteralPath $output
