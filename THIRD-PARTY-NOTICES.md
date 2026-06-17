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

- **CommunityToolkit.Mvvm** — MIT License — <https://github.com/CommunityToolkit/dotnet>

> Windows OCR 等の WinRT API は、ターゲットフレームワーク `net9.0-windows10.0.19041.0` に付随する
> Windows SDK プロジェクション（Microsoft 提供）を利用します。NuGet 依存の網羅整理は RELEASE-TODO の B3 で実施します。
