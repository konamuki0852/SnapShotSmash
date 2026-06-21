# Self-contained publish (bundles the .NET runtime).
# This is the single publish command used by the release workflow (G2) and the installer (H).
# FFmpeg is NOT bundled (the user provides it).
#
# Usage:
#   pwsh scripts/publish.ps1                      # default: publish/SmashSnapShot, win-x64
#   pwsh scripts/publish.ps1 -Output out -Runtime win-x64
param(
    [string]$Output  = "publish/SmashSnapShot",
    [string]$Runtime = "win-x64"
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
# 既定の相対出力 (publish/SmashSnapShot) がリポジトリ直下になるよう、リポジトリルートへ移動。
# （CI や別環境でも同じ場所へ出力されるよう、絶対パスはハードコードしない）
Set-Location $root
dotnet publish "$root/SmashSnapShot.Wpf/SmashSnapShot.Wpf.csproj" `
    -c Release -r $Runtime --self-contained -o $Output

Write-Host "Published to $Output (FFmpeg is NOT bundled; the user provides it)." -ForegroundColor Green
