# SmashSnapShot

スマブラSPの連続対戦録画を、1試合ごとに自動カットするWebアプリ。

## 必要なもの

- .NET 9 SDK
- FFmpeg（PATHに通っていること）

## 使い方

```powershell
# アプリ起動（発行済みコピーを実行）
powershell -ExecutionPolicy Bypass -File run-app.ps1
```

ブラウザで http://localhost:5000 を開き、録画ファイルをドラッグ＆ドロップ。
処理完了後、全試合をまとめたzipをダウンロードできる。

## 開発

```powershell
cd SmashSnapShot
dotnet run --urls "http://localhost:5000"   # 開発実行

# 変更を発行コピーへ反映（アプリ停止後）
powershell -ExecutionPolicy Bypass -File update-app.ps1
```

詳細は [docs/設計書.md](docs/設計書.md) を参照。
