# Engine-shipped Assets are embedded resources

Assets the engine itself ships, such as the default font and the BRUTAL logo, travel inside the package's assembly as embedded resources named `assets/<Asset name>`. `EmbeddedAssetSource` reads them, and the package adds that source to `game.Assets` while it starts. The source sits after the game's own sources, so a game replaces an engine Asset by putting a file with the same name in its `assets/` folder.

## Constraints

- A game gets the engine's Assets with no setup: no copy step, no path convention, nothing to forget in a publish profile.
- It works the same in `dotnet run`, `dotnet publish`, single file and NativeAOT on Windows and Linux ([ADR 0009](0009-aot-and-trimming-first.md)). No reflection over types.
- A game can replace any engine Asset, such as the default font, without forking a package.
- Every shipped file has Provenance ([assets.md](../design/assets.md#provenance-and-licences)).

## Options

| Option | How it reaches the game | Fits? |
| --- | --- | --- |
| Embedded resources (`<EmbeddedResource LogicalName="assets/…">`) | Inside the package's DLL, read with `Assembly.GetManifestResourceStream` | Yes |
| NuGet `contentFiles` with `copyToOutput` | Copied beside the executable by the consuming project | No: PackageReference only, `copyToOutput` is off by default, and `contentfiles` is private by default, so it does not flow through a game's own library projects |
| `buildTransitive` targets adding `<None CopyToOutputDirectory>` items | Copied beside the executable in build and publish | Partly: it flows to every consumer, but loose files can go missing beside a moved executable, and single-file guidance recommends embedded resources over loose files |

Sources and details: [research/asset-cache.md](../research/asset-cache.md) section 5.

## Why embedded resources

- **Nothing can go missing.** The bytes are part of the assembly, so if the code that needs the default font is there, so is the font. A copied file can be left behind by a hand-made deploy, an installer or a moved executable, and then a game starts without text.
- **One path for every deployment.** The resource lookup is a constant string, which the trimmer and NativeAOT keep. NativeAOT returns an `UnmanagedMemoryStream` over the image, so reading needs no extra file I/O.
- **Small enough.** A font of a few hundred KB and a logo are small next to a NativeAOT image.
- **Overridable anyway.** Because the embedded source comes last, a loose file of the same name wins, which is what `buildTransitive` copying would have offered.

## Consequences

- An engine package with Assets adds `<EmbeddedResource Include="assets/**" LogicalName="assets/%(RecursiveDir)%(Filename)%(Extension)" />` and one `AddSource(new EmbeddedAssetSource(typeof(…).Assembly))` call in its Feature's `Start`. Its Asset names start with `engine/`, so they never collide with a game's.
- Embedded Assets cost memory in every process that loads the assembly, used or not. Large or optional engine content (sample scenes, test Assets) does not belong in an engine package: it ships beside the game, or through `buildTransitive` copying if one ever needs to.
- `EmbeddedAssetSource` copies a resource into a `byte[]` today, like every other source. If a large embedded Asset shows up in a profile, read the `UnmanagedMemoryStream`'s pointer instead.
- The Provenance manifest covers embedded files like any other shipped file.
- Verified in M1 slice 11: NativeAOT keeps every resource of an assembly that code uses, even when no code names the resource by a literal string. With no reference to the assembly, its resources go with it. The nightly `aot-publish` job checks the bytes of every engine Asset in the published Game ([ADR 0022](0022-notices-ship-as-files-beside-the-game.md)). An engine package whose Assets must ship without its code being used would need a rooting descriptor in its `buildTransitive` targets.
