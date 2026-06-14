# SmashSnapShot

スマブラSPの連続対戦録画を、1試合ごとに自動カットするWindowsアプリ。

試合間の暗転を検出して自動分割し、対戦シーンだけを選んで保存。X共有用の
140秒以内クリップも無劣化で切り出せる。

## 必要なもの

- .NET 9 SDK
- FFmpeg / ffprobe（PATHに通っているか、アプリと同じフォルダに配置）

## 使い方（WPF版・現行）

```powershell
cd SmashSnapShot.Wpf
dotnet run
```

録画ファイルをウィンドウにドラッグ＆ドロップ → 自動カット → 対戦シーンを選んで保存。

ユーザー向けの実行用コピーは `app/`（git管理外）にあり、デスクトップのショートカット
または `app\SmashSnapShot.exe` から起動。変更を反映するには `update-exe.bat` を実行。

## 開発

- 開発・引き継ぎの要点は [CLAUDE.md](CLAUDE.md) に集約（セッション開始時に自動読込）。
- 設計の詳細は [docs/設計書.md](docs/設計書.md)、セキュリティは [docs/セキュリティ対策.md](docs/セキュリティ対策.md)。
- **ビルドは `dotnet build -c Release`**（実行中アプリがDebug出力をロックするため）。

## 構成

| プロジェクト | 状態 |
|---|---|
| `SmashSnapShot.Wpf/` | 現行のWPF (.NET 9) デスクトップアプリ |
| `SmashSnapShot/` | 旧ASP.NET Core Web版（移行元・参照用に保持） |
