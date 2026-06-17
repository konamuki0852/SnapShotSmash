# SmashSnapShot

スマブラSPの連続対戦録画を、1試合ごとに自動カットするWindowsアプリ。

試合間の暗転を検出して自動分割し、対戦シーンだけを選んで保存。X共有用の
140秒以内クリップも無劣化で切り出せる。

## 免責・商標について

- 本ソフトウェアは**非公式のファンメイドツール**です。任天堂株式会社および
  「大乱闘スマッシュブラザーズSPECIAL」とは**一切関係がなく、公認・提携・後援を受けていません**。
- 「大乱闘スマッシュブラザーズ」「Super Smash Bros.」「Nintendo」等の名称・ロゴ・キャラクター名は
  各権利者の商標・著作物です。アプリ内でのファイター名の表示は、ユーザーが録画から作成したクリップを
  整理・識別するための**記述的・名目的な使用**に限られます。
- 本アプリは**ゲームの映像・音声・画像・フォント等のアセットを一切同梱していません**。
  処理対象の録画はユーザー自身が用意したものです。
- 入力する録画、および本アプリで作成したクリップの**権利・利用・公開の責任は利用者にあります**。
  録画・配信に映り込んだ第三者の映像・音声・名前等の扱いにも配慮してください。
- 録画・配信・共有にあたっては、各プラットフォーム（YouTube・X 等）および権利者の規約・
  ガイドラインを、利用者の責任で遵守してください。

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
- プライバシー方針は [PRIVACY.md](PRIVACY.md)（処理はすべてローカル完結／テレメトリ無し）。
- 脆弱性の報告は [SECURITY.md](SECURITY.md)（GitHub の Private Vulnerability Reporting を推奨）。
- **ビルドは `dotnet build -c Release`**（実行中アプリがDebug出力をロックするため）。

## 構成

| プロジェクト | 状態 |
|---|---|
| `SmashSnapShot.Wpf/` | WPF (.NET 9) デスクトップアプリ（本体） |

> 旧ASP.NET Core Web版（移行元）は別リポジトリ [Lg_SmashSnapShot](https://github.com/konamuki0852/Lg_SmashSnapShot) へ退避しました。
