# UAssetAPI 1.1.0, patched

`UAssetAPI.1.1.0-cardinal.1.nupkg` is [UAssetAPI](https://github.com/atenfyr/UAssetAPI) 1.1.0 (commit 7353081, MIT) with one fix from its own upstream, commit dbf735d ("fix atenfyr/UAssetGUI#190"): in unversioned assets, a list of 16-bit numbers is read and written as 2 bytes each, not 8.

Without it, the shop table (`DT_ShopItemList`, whose merchant and blacksmith lists hold recipes as 16-bit numbers) can't be decoded, so shops can't be edited. The fix is on UAssetAPI's master branch, but no released package has it yet: master moved on to an unreleased 2.0.0. Once a release carries it, switch `Cardinal.Core.csproj` back to that and delete this folder and `nuget.config`.

To rebuild it exactly:

```
git clone https://github.com/atenfyr/UAssetAPI
cd UAssetAPI
git checkout -b cardinal-1.1.0 7353081
git cherry-pick dbf735d
dotnet build UAssetAPI/UAssetAPI.csproj -c Release -p:Version=1.1.0-cardinal.1 -p:ContinuousIntegrationBuild=true
```

The package lands in `UAssetAPI/bin/Release/`.
