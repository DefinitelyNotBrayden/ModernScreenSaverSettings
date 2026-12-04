# Builds both installers into dist\:
#   ScreenSaverSettings-Setup-<version>.exe   one file that installs the app (.NET is bundled inside, nothing else needed)
#   ScreenSaverSettings-<version>.msi         the same app as a Windows Installer package (for IT admins and msiexec)
#   SHA256SUMS.txt                            checksums, so downloads can be checked
# Run it from PowerShell:   .\build-setup.ps1

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$publish = Join-Path $dist 'publish'
$project = Join-Path $root 'ScreenSaverSettings\ScreenSaverSettings.csproj'
$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "No <Version> in $project." }

# 1. The app, as one self-contained file.
dotnet publish $project `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -o $publish
if ($LASTEXITCODE -ne 0) { throw "Building the app failed." }

# 2. Setup.exe: the same file, named "...Setup.exe", which makes it open as the installer.
$setup = Join-Path $dist "ScreenSaverSettings-Setup-$version.exe"
Copy-Item (Join-Path $publish 'ScreenSaverSettings.exe') $setup -Force

# 3. The .msi (WiX Toolset; dotnet downloads it the first time).
$msiProject = Join-Path $root 'installer\ScreenSaverSettings.Installer.wixproj'
dotnet build $msiProject -c Release -p:AppVersion=$version
if ($LASTEXITCODE -ne 0) { throw "Building the .msi failed." }
$msi = Join-Path $dist "ScreenSaverSettings-$version.msi"
Copy-Item (Join-Path $root 'installer\bin\Release\ScreenSaverSettings.msi') $msi -Force

Remove-Item $publish -Recurse -Force

# 4. Checksums.
$sums = foreach ($file in $setup, $msi) {
    "{0}  {1}" -f (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path $file -Leaf)
}
Set-Content (Join-Path $dist 'SHA256SUMS.txt') $sums -Encoding ascii

""
"Done (version $version):"
foreach ($file in $setup, $msi) { "  {0}  ({1:N1} MB)" -f $file, ((Get-Item $file).Length / 1MB) }
