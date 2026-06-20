# installer/

MSI を作る場合の **Visual Studio セットアッププロジェクト(`.vdproj`)** をここに置きます。
WiX は使いません。作成・ビルド手順は [../docs/インストーラ.md](../docs/インストーラ.md) を参照してください。

ポイント:

- `.vdproj` は **Visual Studio でのみビルド可能**（`dotnet`/CI 不可）。MSI は手動ビルド。
- `.vdproj` は `SmashSnapShot.sln` に**入れない**こと（`dotnet build` が壊れる）。インストーラ用の別ソリューションで開く。
- 配布の基本は self-contained **ZIP**（`scripts/publish.ps1` → リリースワークフローが自動添付）。
