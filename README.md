# SmashSnapShot

スマブラSPの連続対戦録画を、1試合ごとに自動カットするWindowsアプリ。

試合間の暗転を検出して自動分割し、対戦シーンだけを選んで保存。X共有用の
140秒以内クリップも無劣化で切り出せる。

## 必要なもの

- **FFmpeg / ffprobe**（**本アプリには同梱していません**。各自でインストールし、PATHを通すか、
  `SmashSnapShot.exe` と同じフォルダに `ffmpeg.exe` / `ffprobe.exe` を配置してください）。
  入手: <https://ffmpeg.org/download.html>（FFmpegは LGPL/GPL ライセンス。詳細は
  [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)）。未導入時はアプリ起動時に案内が出ます。
- 開発する場合は .NET 9 SDK。配布版（self-contained）は .NET ランタイムのインストール不要。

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
| `SmashSnapShot.Wpf/` | WPF (.NET 9) デスクトップアプリ（本体） |

> 旧ASP.NET Core Web版（移行元）は別リポジトリ [Lg_SmashSnapShot](https://github.com/konamuki0852/Lg_SmashSnapShot) へ退避しました。
