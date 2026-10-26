# コントリビューションガイド

SmashSnapShot への貢献を歓迎します。以下はビルド・コーディング規約・ブランチ/コミット・PR の手順です。
（メンテナ向けの内部運用は [docs/開発メモ.md](docs/開発メモ.md) を参照）

## 開発環境

- **Windows 10 / 11**＋**.NET 9 SDK**。
- 実行時のみ **FFmpeg / ffprobe** が必要（ビルド・単体テストには不要）。導入は [README](README.md) を参照。

## ビルドとテスト

```powershell
dotnet build SmashSnapShot.sln -c Release
dotnet test  SmashSnapShot.Tests/SmashSnapShot.Tests.csproj -c Release
dotnet run   --project SmashSnapShot.Wpf
```

- ビルドは **`-c Release`** を使う（実行中アプリが Debug 出力をロックすることがあるため）。
- **警告ゼロが必須**。`TreatWarningsAsErrors` を有効化しており、未使用 using（IDE0005）や
  未使用 private メンバー（IDE0051/0052）もビルドで弾かれる。
- 変更前に既存テストが通ること、ロジック変更には**単体テストを追加**することを確認する。
- 動作確認・テストで使える環境変数:
  - `SMASHSNAPSHOT_DATA_DIR` … 設定・試合データ・ログの置き場所（既定 `%APPDATA%\SmashSnapShot`）を差し替える。
    普段使いの設定や試合データに触れずに起動を確かめたいときに使う。
  - `SMASHSNAPSHOT_SAMPLE_VIDEO` … 実録画を使う結合テスト（解析→保存→判定し直す）を有効にする（録画ファイルのパス）。
- リリース前は [docs/手動テスト手順.md](docs/手動テスト手順.md) の手動スモークテストも実施する。

## コーディング規約

- 整形・命名は `.editorconfig` に従う（保存時整形を推奨）。
- **名前空間はフォルダと一対一**（`SmashSnapShot.Wpf.<Folder>`）。新規ファイルもこの規約に合わせる。
- 各ファイルの `using` は**実際に使うものだけ**（未使用はビルドエラー）。
- UI から切り離せる**純粋ロジックは静的ヘルパへ抽出**してテスト可能にする
  （例: `KeepRangeCalculator` / `ExportFileName` / `BgmRange` / `SliderValueConversion`）。
- ユーザー向け例外は `FriendlyError`、技術詳細は `AppLog`（ローカルのみ・外部送信なし）。
- 設計の背景は [docs/設計書.md](docs/設計書.md) を参照。

## ブランチ

- `main` へ直接 push しない。**機能/修正ごとにブランチを切る**（例: `feat/short-bgm-loop`、`fix/ocr-luigi`）。
- 1 ブランチ = 1 つの目的にまとめる。

## コミット

- **Conventional Commits** 形式: `type(scope): 要約`。要約は日本語で可。
  - 例: `feat(short): BGMのループ再生に対応` / `fix(ocr): LUIGIの誤認識を修正` / `docs: READMEのインストール手順を更新`
- `type` は `feat` / `fix` / `refactor` / `test` / `docs` / `build` / `ci` / `style` / `chore` など。
- コード変更時は `SmashSnapShot.Wpf/SmashSnapShot.Wpf.csproj` の **`FileVersion` の末尾（Debug）を +1**
  （`Major.Minor.Fix.Debug`。表示用の `AppInfo.Version` はこれを実行時に読む）。ドキュメント/設定のみの変更では上げない。
- 1 コミット = 1 つの意味のある単位にする。

## プルリクエスト

1. フォーク/ブランチで作業し、`dotnet build -c Release`（0 警告）と `dotnet test`（全合格）を通す。
2. PR を作成し、**目的・変更点・確認方法**を記載する。関連 Issue があればリンクする。
3. **CI（GitHub Actions）がグリーン**であることを確認する。
4. レビュー後にマージ。

## ライセンス

本リポジトリへの貢献は、プロジェクトと同じ **MIT License**（[LICENSE](LICENSE)）の下で提供されるものとします。
脆弱性は公開 Issue ではなく [SECURITY.md](SECURITY.md) の手順で報告してください。
