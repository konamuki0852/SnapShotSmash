# 変更履歴 (Changelog)

本プロジェクトは [Keep a Changelog](https://keepachangelog.com/ja/1.1.0/) に倣います。
公開リリースのバージョンは [セマンティック バージョニング](https://semver.org/lang/ja/)（SemVer）に従います。

> **採番方針**
> - 公開リリースは `MAJOR.MINOR.PATCH`（例: `0.1.0`）。初回公開は **0.1.0**。
> - `1.0.0` 未満は公開初期段階。**MINOR で機能追加**、**PATCH で不具合修正**を行う。
>   互換性を壊す変更は MINOR（1.0.0 以降は MAJOR）で扱う。
> - アプリ内部の `AppInfo.Version`（`Major.Minor.Fix.Debug`）は**開発ビルドの連番**であり、
>   公開タグ（`vX.Y.Z`）とは別管理。リリース時に対応付ける（RELEASE-TODO G3）。

## [Unreleased]

初回公開（**v0.1.0** 予定）に向けて準備中。公開時に下記を `[0.1.0] - YYYY-MM-DD` として確定する。

### Added（初回公開で提供する主な機能）

- スマブラSP の連続対戦録画を、試合間の暗転検出で **1 試合ごとに自動分割**。
- サムネイル付きレビューで対戦シーンを選別し、**無劣化（`-c copy`）で保存**。
- **X 共有用クリップ編集**（140 秒以内・無劣化カット）。
- **ショート動画化**（9:16・複数行タイトル/コメント・対戦カード合成・サムネ指定・BGM・設定プリセット）。
- **対戦カード OCR** によるキャラ名認識とツイート用タグ生成（認識マップはアプリ内編集可）。
- すべて**ローカル完結**（テレメトリ・外部送信なし）。

### Notes

- ライセンス: **MIT**。FFmpeg / ffprobe は**非同梱**（ユーザーが用意。LGPL/GPL）。
- 配布形態: **self-contained**（.NET 同梱、実行側はランタイム不要）。
- 動作環境: Windows 10 / 11（x64）。

[Unreleased]: https://github.com/konamuki0852/SmashSnapShot/commits/main
