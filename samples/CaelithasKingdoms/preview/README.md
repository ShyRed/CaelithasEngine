# Generator previews

Contact sheets, turntables and GLBs of the sample's Generator Recipes, for review. `preview.lock.json` records what made each file and its content hash; PR CI fails when one is stale (docs/design/procedural.md, "Preview tool").

```bash
dotnet run --project tools/CaelithasEngine.Preview -- --check --lock samples/CaelithasKingdoms/preview/preview.lock.json
dotnet run --project tools/CaelithasEngine.Preview -- --update --lock samples/CaelithasKingdoms/preview/preview.lock.json   # after a Generator Version bump; review the new files
```
