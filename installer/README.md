# installer/

MSI 用の **Visual Studio セットアッププロジェクト(`.vdproj`)** をここに作成します（WiX は不使用）。

`.vdproj` 実体はリポジトリに置きません（VS の GUI でのみ正しく作成・ビルドできるため）。
**初回だけ VS で作成**し、以降は基本「ビルド」を押すだけです。作成・ビルド・構成の手順は
**[../docs/インストーラ.md](../docs/インストーラ.md)** を参照してください。

要点:

- 専用コンテナ **[`../SmashSnapShot.Setup.sln`](../SmashSnapShot.Setup.sln)**（WPF 本体だけ）を VS で開き、
  そこへ「セットアップ プロジェクト」を追加 → `installer/` に保存。
- 本体 `SmashSnapShot.sln` には**入れない**こと（`dotnet build`/CI が壊れる）。
- 無償拡張「**Microsoft Visual Studio Installer Projects 2022**」が必要（未導入だと「使用不可」になる）。
- 配布の基本は self-contained **ZIP**（`scripts/publish.ps1` → リリースワークフローが自動添付）。
