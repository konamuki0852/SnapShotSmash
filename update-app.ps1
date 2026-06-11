# 開発した変更を発行フォルダへ反映する（アプリ停止後に実行）
Set-Location "$PSScriptRoot\SmashSnapShot"
dotnet publish -c Release -o "$PSScriptRoot\publish"
Write-Host ""
Write-Host "更新完了。run-app.ps1 で再起動してください。" -ForegroundColor Green
