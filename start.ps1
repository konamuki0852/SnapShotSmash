# SmashSnapShot 起動スクリプト
Set-Location "$PSScriptRoot\SmashSnapShot"

# FFmpeg の確認
if (-not (Get-Command ffmpeg -ErrorAction SilentlyContinue)) {
    Write-Host "警告: FFmpegが見つかりません。" -ForegroundColor Yellow
    Write-Host "FFmpegをインストールし、PATHに追加してください。" -ForegroundColor Yellow
    Write-Host "ダウンロード: https://ffmpeg.org/download.html" -ForegroundColor Cyan
    Write-Host ""
}

Write-Host "SmashSnapShot を起動しています..." -ForegroundColor Green
Write-Host "ブラウザで http://localhost:5000 を開いてください" -ForegroundColor Cyan
Write-Host ""

dotnet run --urls "http://localhost:5000"
