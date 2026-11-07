# サードパーティのお知らせ (THIRD-PARTY NOTICES)

本ソフトウェア (SmashSnapShot) は以下の外部コンポーネントを利用します。

## FFmpeg / ffprobe（実行時依存・**非同梱**）

- **用途**: 動画の解析・カット・書き出し（暗転検出、無劣化カット `-c copy`、ショート動画の合成・エンコードなど）。
- **同梱の有無**: **本アプリには同梱していません。** 利用者が各自でインストールし、PATH に通すか、
  実行ファイルと同じフォルダに `ffmpeg.exe` / `ffprobe.exe` を配置して使用します。
- **ライセンス**: LGPL-2.1-or-later または GPL（FFmpeg のビルド構成により異なる）。
- **入手・ソース**: <https://ffmpeg.org/> / <https://ffmpeg.org/download.html>
- **備考**: 非同梱のため、本リポジトリおよびその配布物・インストーラには FFmpeg のバイナリ／ソースを
  含みません。したがって FFmpeg ライセンス上の同梱（再配布）義務は本プロジェクトには発生しません。
  利用者が用意した FFmpeg のライセンスは、利用者自身が入手元の条件に従って遵守してください。

## NuGet パッケージ

- **CommunityToolkit.Mvvm** 8.4.0 — MIT License — <https://github.com/CommunityToolkit/dotnet>
  （`[ObservableProperty]` / `[RelayCommand]` 等の MVVM ソースジェネレータ）
- **System.Security.Cryptography.ProtectedData** 9.0.0 — MIT License — <https://github.com/dotnet/runtime>
  （YouTube アップロードの認証トークンを DPAPI で暗号化保存するために使用。Microsoft 製）

## 同梱ライブラリ（自作）

- **MaterialControls** 1.0.0 — 本開発者による自作の WPF カスタムコントロールライブラリ（Material Design 3 準拠）。
  `libs/MaterialControls/MaterialControls.dll` として同梱・参照。第三者コード・第三者アセットは含まず、
  外部ライセンスの制約は発生しない。「Material Design」は Google LLC が公開する**デザインガイドライン**であり、
  本ライブラリはそれを参考に独自実装したもの。Google のロゴ・ブランド資産・商標は使用していない。

## .NET / Windows ランタイム（Microsoft）

- **.NET 9 ランタイム** — MIT License — self-contained 配布時にアプリへ同梱 — <https://github.com/dotnet/runtime>
- **Windows App SDK / WinRT プロジェクション**（`Microsoft.Windows.SDK.NET` / `WinRT.Runtime`）— MIT License —
  ターゲットフレームワーク `net9.0-windows10.0.19041.0` に付随。Windows 標準 OCR（`Windows.Media.Ocr`。世界戦闘力の読み取り）等の
  利用に必要 — <https://github.com/microsoft/CsWinRT>

いずれも寛容ライセンス（MIT 等）であり、本アプリ（MIT）との配布上の競合はありません。
アプリのアイコン（`Assets/app.ico`）は本プロジェクトで生成した自作物です（`tools/generate-icon.ps1`）。
