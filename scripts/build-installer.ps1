# インストーラ（MSI）を作る。scripts/publish.ps1 で self-contained の出力を作り、WiX（installer/）で MSI にまとめる。
# リリースの CI（.github/workflows/release.yml）もこのスクリプトを使う。FFmpeg は同梱しない。
#
# 使い方:
#   pwsh scripts/build-installer.ps1                  # 版数は SmashSnapShot.Wpf.csproj の <Version>
#   pwsh scripts/build-installer.ps1 -Version 1.3.0   # 版数を指定（CI はタグの v を除いて渡す）
# 出力: publish/SmashSnapShot-v{版数}-win-x64.msi
param(
    [string]$Version = ""
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if (-not $Version) {
    [xml]$csproj = Get-Content "$root/SmashSnapShot.Wpf/SmashSnapShot.Wpf.csproj" -Encoding UTF8
    $Version = ($csproj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    throw "版数は 1.2.3 の形で指定してください: '$Version'"
}

& "$PSScriptRoot/publish.ps1"
if ($LASTEXITCODE -ne 0) { throw "publish に失敗しました" }

$name = "SmashSnapShot-v$Version-win-x64"
dotnet build "$root/installer/SmashSnapShot.Installer.wixproj" -c Release `
    "-p:ProductVersion=$Version" "-p:OutputName=$name" "-p:PublishDir=$root/publish/SmashSnapShot/" -o "$root/publish/installer"
if ($LASTEXITCODE -ne 0) { throw "インストーラのビルドに失敗しました" }

Copy-Item "$root/publish/installer/$name.msi" "$root/publish/$name.msi" -Force
Write-Host "Installer: publish/$name.msi (FFmpeg is NOT bundled; the user provides it)." -ForegroundColor Green
