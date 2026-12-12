# SmashSnapShot

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![CI](https://github.com/konamuki0852/SmashSnapShot/actions/workflows/ci.yml/badge.svg)](https://github.com/konamuki0852/SmashSnapShot/actions/workflows/ci.yml)

**スマブラSPの連続対戦録画を、1試合ごとに自動カットする Windows アプリ。**

試合間の暗転を検出して動画を自動分割し、対戦シーンだけを選んで保存できます。
保存した試合から 9:16 のショート動画も作成できます。処理はすべて
**手元の PC で完結**し、録画やクリップを外部に送信しません。

> 非公式のファンメイドツールです（任天堂とは無関係）。詳細は[免責・商標について](#免責商標について)を参照。

## スクリーンショット

> 準備中。
>
> 画面: ホーム（ファイル選択）→ レビュー（対戦シーン選別）→ ショート動画化エディタ。

## 主な機能

- **自動分割** — 試合間の暗転を FFmpeg の `blackdetect` で検出し、1 試合ごとにカット。
- **対戦シーンの選別** — サムネイル付き一覧から保存する試合を選択（一定長以上の対戦は既定で選択）。
- **無劣化保存** — 再エンコードなし（`-c copy`）でそのままの画質で書き出し。
- **ショート動画化** — 9:16 レイアウトに整え、タイトル/コメント（複数行・色・縁取り）、
  対戦カード合成、サムネイル指定、BGM、設定プリセットの保存/読込に対応。
- **キャラ名の自動認識** — 対戦カード（VS 画面）のキャラ名を、表示フォントの字の見本と照合して読み取り、
  試合ライブラリの自分/相手キャラや X 投稿用タグに使う（認識マップはアプリ内で編集可能）。
- **ローカル完結** — 動画処理・OCR は端末内で実行。テレメトリ・外部送信なし
  （[PRIVACY.md](PRIVACY.md)）。

## 動作環境

- **Windows 10 / 11**（x64）。
- **FFmpeg / ffprobe** — 本アプリには**同梱していません**。各自で用意してください（下記）。
- 配布版（self-contained）は **.NET ランタイムのインストール不要**。

## インストール

1. **本体を入手**
   GitHub の **Releases** から最新版を入手します。どちらも .NET の導入は不要です。
   - **インストーラ（おすすめ）**: `SmashSnapShot-v{版}-win-x64.msi` をダブルクリックし、画面に沿って進めます。
     管理者権限は不要で、スタートメニューとデスクトップに SmashSnapShot ができます。
     新しい版の MSI を実行すると、古い版を置き換えます。消すときは Windows の「設定 › アプリ」からアンインストールします。
   - **zip 版**: `SmashSnapShot-v{版}-win-x64.zip` を任意のフォルダへ展開します（インストールせずに使えます）。

2. **FFmpeg を用意**（必須・別途）
   動画の切り出しに使う無料のソフトです。次の **方法 A** をおすすめします。

   **方法 A: コマンド 1 行で入れる（おすすめ）**
   1. スタート ボタンを右クリックし、「ターミナル」（または「Windows PowerShell」）を開きます。
   2. 次の 1 行を貼り付けて Enter を押します。

      ```powershell
      winget install --id Gyan.FFmpeg -e
      ```

      利用規約への同意を求められたら `Y` を入力して Enter を押します。
      「インストールが完了しました」と出れば完了です。
   3. SmashSnapShot を開いていた場合は、いったん閉じてから起動し直します。

   **方法 B: 方法 A がうまくいかないとき（手作業で置く）**
   1. [ffmpeg.org/download.html](https://ffmpeg.org/download.html) から Windows 版の zip を入手して展開します。
   2. 展開したフォルダの中の `bin` フォルダにある **`ffmpeg.exe` と `ffprobe.exe`** を、
      **`SmashSnapShot.exe` と同じフォルダ**にコピーします。
      インストーラで入れた場合、そのフォルダはエクスプローラーのアドレス欄に
      `%LOCALAPPDATA%\Programs\SmashSnapShot` と入力して Enter を押すと開けます。

   FFmpeg が無いまま起動すると、アプリが用意のしかたを案内します。
   （FFmpeg のライセンスは LGPL/GPL。詳細は [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)）

3. **起動**
   スタートメニューかデスクトップの SmashSnapShot（zip 版は展開したフォルダの `SmashSnapShot.exe`）を実行します。

> 署名なしのため、インストーラの実行時や初回起動時に SmartScreen の警告が出る場合があります
> （「詳細情報」→「実行」で進めます）。

## 使い方

1. 録画ファイルをウィンドウに**ドラッグ&ドロップ**（または「録画ファイルを選択」）。
2. **「開始」**で自動分割。進捗が表示されます。
3. 一覧から保存したい**対戦シーンを選択**し、**保存先フォルダ**を選んでコピー。
4. 必要に応じて、保存済み動画から **「X 用にカット編集」** や **「ショート動画化」** を実行。

## YouTube へのアップロード（任意）

ファイル管理 → ショート化動画一覧の各行「YouTube」から、作成した動画を YouTube へアップロードできます。**利用者ご自身の Google 認証設定が必要**です（プライバシー保護のため、アプリに認証情報は同梱していません）。

1. [Google Cloud Console](https://console.cloud.google.com/) でプロジェクトを作成し、**YouTube Data API v3** を有効化。
2. 「OAuth 同意画面」を設定し、**OAuth クライアント ID（種類＝デスクトップ アプリ）** を作成 → JSON をダウンロード。
3. その JSON を `%APPDATA%\SmashSnapShot\youtube_client.json` という名前で配置（アップロード画面の「設定フォルダを開く」ボタンからフォルダを開けます）。
4. 「アップロード」を押すとブラウザで Google の認可を求められます。許可すると以降はアプリから直接アップロードできます。

> **制約**（YouTube 側の仕様）:
> - `youtube.upload` は制限付きスコープです。Google の審査を通すまでは、アップロードした動画は**「限定公開」に制限**され、テストユーザーに限定されます。
> - 無料枠のクォータでは **1 日あたり約 6 本**までです。
> - 認証トークンは Windows の DPAPI で暗号化してローカル保存します（`youtube_token.dat`）。動画のアップロード以外の外部送信は行いません。

## ビルド（開発者向け）

```powershell
git clone https://github.com/konamuki0852/SnapShotSmash.git
cd SnapShotSmash

dotnet build SmashSnapShot.sln -c Release   # ビルド（警告ゼロを強制）
dotnet test SmashSnapShot.Tests/SmashSnapShot.Tests.csproj -c Release   # テスト
dotnet run --project SmashSnapShot.Wpf      # 実行
```

- 必要: **.NET 9 SDK**（Windows）。
- ビルドは `-c Release` を使用（実行中アプリが Debug 出力をロックするため）。
- UI の一部は自作の Material Design 3 コントロール（`libs/MaterialControls/MaterialControls.dll`）を参照します。
  DLL はリポジトリに同梱済みのため追加の取得は不要です。
- セキュリティ方針は [SECURITY.md](SECURITY.md)。

## ライセンス

- 本ソフトウェアは **MIT License**（[LICENSE](LICENSE)）。
- 利用する外部コンポーネント（FFmpeg=LGPL/GPL、CommunityToolkit.Mvvm=MIT 等）は
  [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) を参照。

## 免責・商標について

- 本ソフトウェアは**非公式のファンメイドツール**です。任天堂株式会社および
  「大乱闘スマッシュブラザーズSPECIAL」とは**一切関係がなく、公認・提携・後援を受けていません**。
- 「大乱闘スマッシュブラザーズ」「Super Smash Bros.」「Nintendo」等の名称・ロゴ・キャラクター名は
  各権利者の商標・著作物です。アプリ内でのファイター名の表示は、ユーザーが録画から作成したクリップを
  整理・識別するための**記述的・名目的な使用**に限られます。
- 「YouTube」は Google LLC の商標です。アプリ内の「YouTube」の表示はアップロード先サービスを示す
  **記述的・名目的な使用**であり、Google / YouTube による公認・提携・後援を意味しません。
  ロゴ・アイコン等のブランド資産は使用していません。
- 本アプリは**ゲームの映像・音声・画像・フォント等のアセットを一切同梱していません**。
  処理対象の録画はユーザー自身が用意したものです。
- 入力する録画、および本アプリで作成したクリップの**権利・利用・公開の責任は利用者にあります**。
  録画・配信に映り込んだ第三者の映像・音声・名前等の扱いにも配慮してください。
- 録画・配信・共有にあたっては、各プラットフォーム（YouTube・X 等）および権利者の規約・
  ガイドラインを、利用者の責任で遵守してください。

## 謝辞

- [FFmpeg](https://ffmpeg.org/) — 動画の解析・カット・エンコード。
- [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) — MVVM ソースジェネレータ。
- [.NET](https://github.com/dotnet/runtime) / WPF・[CsWinRT](https://github.com/microsoft/CsWinRT)（Windows 標準 OCR。世界戦闘力の読み取りに使用）。

## リンク

- 変更履歴: [CHANGELOG.md](CHANGELOG.md)
- コントリビュート: [CONTRIBUTING.md](CONTRIBUTING.md)
- プライバシー方針: [PRIVACY.md](PRIVACY.md)
- 脆弱性の報告: [SECURITY.md](SECURITY.md)
- サードパーティ表記: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)

---

> 旧 ASP.NET Core Web 版（移行元）は別リポジトリ
> [Lg_SmashSnapShot](https://github.com/konamuki0852/Lg_SmashSnapShot) へ退避しました。
