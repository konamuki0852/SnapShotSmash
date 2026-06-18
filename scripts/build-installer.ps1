# Build the distributable MSI in one command.
# The wixproj's EnsurePublish target runs the self-contained publish first, then WiX builds the MSI.
# Output: installer/bin/<Configuration>/SmashSnapShot-Setup.msi
param([string]$Configuration = "Release")
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

dotnet build "$root/installer/SmashSnapShot.Installer.wixproj" -c $Configuration

$msi = Join-Path $root "installer/bin/$Configuration/SmashSnapShot-Setup.msi"
if (-not (Test-Path $msi)) { throw "MSI not found: $msi" }
Write-Host "MSI built: $msi"
