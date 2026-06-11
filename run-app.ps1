# 発行済みアプリを起動（開発中のビルドと干渉しない）
Set-Location "$PSScriptRoot\publish"
$env:ASPNETCORE_URLS = "http://localhost:5000"
dotnet "$PSScriptRoot\publish\SmashSnapShot.dll"
