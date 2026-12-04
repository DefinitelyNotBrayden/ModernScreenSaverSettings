# Builds  dist\Screen Saver Settings Setup.exe
# One file that runs on any 64-bit Windows 10/11 PC; .NET is bundled inside, nothing else to install.
# Run it from PowerShell:   .\build-setup.ps1

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$publish = Join-Path $dist 'publish'

dotnet publish (Join-Path $root 'ScreenSaverSettings\ScreenSaverSettings.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -o $publish
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

# Naming it "...Setup.exe" makes it open as the installer.
$setup = Join-Path $dist 'Screen Saver Settings Setup.exe'
Copy-Item (Join-Path $publish 'ScreenSaverSettings.exe') $setup -Force
Remove-Item $publish -Recurse -Force

"Done: $setup ({0:N1} MB)" -f ((Get-Item $setup).Length / 1MB)
