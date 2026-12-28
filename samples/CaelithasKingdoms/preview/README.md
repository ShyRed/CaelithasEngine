# Generator previews

Contact sheets, turntables and GLBs of the sample's Generator Recipes, for review. `preview.lock.json` records what made each file, its Generator's Version and Look Revision, and its content hash; PR CI fails when one is stale or a picture drifts past the Drift Bound (docs/design/generator-contract.md, "Preview tool").

```bash
dotnet run --project tools/CaelithasEngine.Preview -- --check --lock samples/CaelithasKingdoms/preview/preview.lock.json
dotnet run --project tools/CaelithasEngine.Preview -- --update --lock samples/CaelithasKingdoms/preview/preview.lock.json   # after a Version or Look Revision bump; review the new files
```

**Size budget:** these files are in plain git, so every regenerated file stays in history. Keep the folder under 6 MB (5.99 MB now) and each contact sheet under 500 KB, and regenerate a file only when its Generator's output changes past the Drift Bound, with its Version or Look Revision.
