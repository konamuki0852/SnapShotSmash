# installer/

MSI を作るための **Visual Studio セットアッププロジェクト** `SmashSnapShot.Setup.vdproj` を置いています。
WiX は使いません。開く・ビルドする手順は [../docs/インストーラ.md](../docs/インストーラ.md) を参照してください。

ポイント:

- 専用ソリューション **[`../SmashSnapShot.Setup.sln`](../SmashSnapShot.Setup.sln)** を Visual Studio で開き、Release で `SmashSnapShot.Setup` をビルド → `installer/Release/SmashSnapShot.Setup.msi`。
- `.vdproj` は **Visual Studio でのみビルド可能**（`dotnet`/CI 不可）。MSI は手動ビルド。
- `.vdproj` を `SmashSnapShot.sln`（本体）に**入れない**こと（`dotnet build` が壊れる）。
- できる MSI は framework-dependent（.NET 9 デスクトップ ランタイムが必要）。self-contained 化は手順書を参照。
- 配布の基本は self-contained **ZIP**（`scripts/publish.ps1` → リリースワークフローが自動添付）。
