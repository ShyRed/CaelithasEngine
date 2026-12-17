# Preview tool research (CaelithasEngine) - 2026-12

Date: 2026-12-14 (section 7 added for slice 6). Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify. Also [calc] = our arithmetic, [A] = analysis.

Scope: the headless `tools/CaelithasEngine.Preview` for **Generators** ([generator-contract.md](../design/generator-contract.md), "Preview tool", once in procedural.md; [editor-and-tools.md](../design/editor-and-tools.md)). Questions: CLI shape of comparable tools, a GPU-free turntable, contact sheets, a minimal glTF writer, statistics over **Seed** ranges, `--check`, report schema, tests. glTF layout and validator codes are settled in [gltf-import.md](gltf-import.md); PNG and goldens in [screenshots.md](screenshots.md). Not repeated here.

## 1. Comparable tools

**Findings**
- [V] SpeedTree Modeler exports with `-export <file>` (VFX), `-export_game <file>` (games), `-export_options <ini>`; any other file is the document to open. The file type on the command line overrides the .ini. https://docs.unity.com/en-us/speedtree-modeler/10/export-from-the-command-line
- [V] The same page documents no console output and no exit codes. On Windows the plain .exe returns at once, so scripts must wait. Same URL.
- [S] The older Compiler has `-export <Exporter>` and a `.com` build that routes messages to the console; some options cannot be passed, so a tool writes an `.scs` file first. Forum users report command-line export far faster than the GUI. Search summary of https://docs.speedtree.com/doku.php?id=compiler_command_line and https://forum.speedtree.com/forum/speedtree-modeler/using-the-speedtree-modeler/4372-speedtree-8-command-line-export
- [S] `sbsrender render --input x.sbsar` writes images named by a pattern (`{inputName}_{outputNodeName}`), `--output-path`, `--output-format` (default png), and prints JSON to stdout unless inhibited. Exit codes not found. https://helpx.adobe.com/substance-3d-sat/command-line-tools/sbsrender/sbsrender-command-line-options.html and https://gist.github.com/harayoki/e42ea7e9f893d8a939292831d6d74302
- [S] Blender `-b` runs headless; arguments run in the order given (setting `-o` before loading the file is overwritten). `--python-exit-code <0-255>` sets the exit code for a Python exception. https://docs.blender.org/manual/en/latest/advanced/command_line/arguments.html (search summary)
- [S] Houdini `hbatch file.hip -c "topcook /tasks/topnet1;quit"` cooks a network; whether a failed work item gives a non-zero exit is not documented, so teams write a `hython` script that calls `sys.exit`. https://www.sidefx.com/docs/houdini/commands/topcook.html (search summary)

**For us**
- [A] None of these documents exit codes well, and two depend on argument order. We document ours and make order irrelevant.
- [A] Take from them: a subcommand per Generator kind, output type from the file extension (SpeedTree, Substance), a JSON report on stdout (Substance), a stable exit code per failure class (Blender's idea, done properly).

## 2. Turntable without a GPU

**Findings**
- [V] An edge-function rasteriser tests a pixel with three `orient2d` values over the triangle's bounding box. The top-left rule uses a per-edge bias of 0 or -1 with a `>= 0` test, no branch. Sub-pixel coordinates are fixed point (say 8 fractional bits), and 32-bit ints limit the range, so large triangles must be clipped. https://fgiesen.wordpress.com/2013/02/08/triangle-rasterization-in-practice/
- [S] Lavapipe is Mesa's CPU Vulkan driver on llvmpipe, which JIT-compiles shaders with LLVM. A 2025 talk says it conforms to Vulkan 1.3. It is an ICD shipped with Mesa on Linux; on Windows it needs mesa-dist-win or a source build. https://www.vulkan.org/user/pages/09.events/vulkanised-2025/T5-Lucas-Fryzek-Igalia.pdf (search summary)
- [A] Our nightly already uses lavapipe for screenshot goldens ([testing-and-ci.md](../design/testing-and-ci.md)). Those goldens are per renderer and need a tolerance ([screenshots.md](screenshots.md)).
- [calc] A 512 x 512 turntable of 24 views with a 50k-triangle tree: about 1.2M triangles, tiny after the bounds test. A single-threaded C# rasteriser does this in well under a second [A, unmeasured].

**For us**
- [A] Use a small CPU rasteriser. Preview must stay headless and NativeAOT-safe (AGENTS.md hard rules): lavapipe means Vulkan, a native ICD, LLVM and a runtime dependency that Windows lacks. It also cannot give one hash on every machine.
- [A] Use integer edge functions with 8 fractional bits, top-left rule, a 32-bit depth buffer, flat or smooth Lambert plus one fill light, albedo from vertex colour, no textures, no AA (render at 2x and box-filter to 1x). All integer or `DetMath`, so the image is bit-exact on Windows and Linux and a hash works. Clip to the near plane and reject triangles outside 16-bit-safe range.
- [A] It is a review aid, not the renderer. Do not grow it into shading Presets, shadows or foliage alpha. Impostor and material looks are judged in the real renderer and its goldens.

## 3. Contact sheets

**Findings**
- [V] Claude downsizes images past a long-edge and visual-token limit: 1,568 px / 1,568 tokens (standard) or 2,576 px / 4,784 tokens (Claude 4.7 and later). https://platform.claude.com/docs/en/build-with-claude/vision
- [A] Anything bigger is resized, so labels become unreadable. Humans view full size.

**For us**
- [A] `--sheet cols x rows` makes one PNG: cells 256 x 256, at most 6 x 6 = 1,536 px square, under the standard limit. More seeds give more sheets (`oak.sheet0.png`). Each cell gets its Seed number as a 5 x 7 pixel digit label burnt in at the top left (a tiny bitmap font, ~100 bytes), and cells for outliers get a red border.
- [A] Sheets sort by Seed, not by score. The report names the outliers; `--sheet-outliers` shows only those.
- [A] Cell order and Seeds are in the JSON report, so an agent needs no OCR.

## 4. glTF writer

**Findings**
- [V] Layout, accessor, extension and validator rules are in [gltf-import.md](gltf-import.md), sections 1-3 and 5. A writer follows the same rules in reverse.
- [V] The validator CLI is `gltf_validator <file>`; it writes `<file>.report.json`, and its return code is non-zero when at least one error was found. Apache-2.0. https://github.com/KhronosGroup/glTF-Validator

**For us**
- [A] Write one GLB: JSON chunk, one BIN chunk, buffer 0 without `uri`. Chunks 4-aligned (JSON padded with spaces, BIN with zeros), so output is byte-exact and hashable.
- [A] One mesh per **Detail Level**, one primitive each, uint32 or uint16 indices, float `POSITION` (with `min` and `max`), `NORMAL`, `TEXCOORD_0`, optional `COLOR_0`. No Draco, no meshopt, no quantisation: files are for review and not for shipping. Cook compresses.
- [A] Material: `pbrMetallicRoughness` with embedded PNG images (`bufferView`, `mimeType`) for textures from material Generators. Normals use the default tangent rule, so no tangents. `KHR_materials_emissive_strength` only if a Recipe uses emissive above 1.
- [A] Name nodes `lod0..n` and add the switch distance and bounds in `extras` of each node, so a viewer shows the **Detail Level** set.
- [A] Tests: the writer's output goes through our reader (positions and indices equal after a round trip), and nightly runs Khronos `gltf_validator` on every golden GLB and fails on any error. The validator is a CI tool only and is never shipped.

## 5. Statistics over Seed ranges

**Findings**
- [A] Bench's report is a versioned record with `schema`, `label`, runtime and OS facts, and a list of results; medians and a MAD-based noise ([editor-and-tools.md](../design/editor-and-tools.md)). Reuse the shape and `schema` rule.
- [A] A run of 1,000 **Seeds** is cheap to keep in memory (a few hundred bytes each). Timings are noisy; sizes, counts and hashes are exact.

**For us**
- [A] Per metric: min, median, p95, max, and the median absolute deviation as Bench does. Metrics: triangles per **Detail Level**, vertices, output bytes, generate ms, peak scratch bytes, audit failures.
- [A] Outliers are Seeds whose metric exceeds the median by more than 5 x MAD, or any budget violation (a **Detail Level** over its `DetailBudgets` triangle cap, a sound over -23 LUFS +/- tolerance). Each outlier lists Seed, metric, value and limit.
- [A] Timings are informational and never fail a run; counts, budgets and audits do.

## 6. `--check`

**Findings**
- [V] Cook's `--check` recomputes keys, writes nothing and fails when a committed lock is stale (see `tools/CaelithasEngine.Cook`, `CookCommand`).
- [V] Screenshot goldens take a hash fast path, then a pixel tolerance ([screenshots.md](screenshots.md)). [A] A zlib stream may differ between runtimes, so a PNG file hash is fragile.

**For us**
- [A] A checked-in preview is `oak.png` plus a `preview.lock.json` listing `{recipeFile, seed, generatorId, generatorVersion, kind, outputHash}` per output. `--check` regenerates, hashes, writes nothing and compares.
- [A] Hash the content, not the file: PNG pixels (RGBA8), GLB bytes (ours, deterministic), WAV PCM samples. Never hash a compressed PNG, as `ZLibStream` output may change with the runtime.
- [A] A stale lock fails with the Generator **Version** and Recipe key (`Generator.Key`) in the message, so the fix is "regenerate and review".

## 7. Contact-sheet label font (slice 6)

Question: label sheet cells with an OFL font ([ADR 0021](../adr/0021-ofl-fonts-allowed.md)) or with digits from a built-in bitmap?

**Findings**
- [V] The UI kit's font is Noto Sans Regular (OFL 1.1), drawn through Dear ImGui. ADR 0021 allows OFL for fonts that ship inside a package, with Provenance. `src/CaelithasEngine.UI/assets/provenance.json`, ADR 0021.
- [V] stb_truetype rasterises with `float` transforms and coverage and lets the build swap `STBTT_sqrt`, `STBTT_pow` and `STBTT_ifloor`. https://github.com/nothings/stb/blob/master/stb_truetype.h
- [A] So its anti-aliased coverage may differ with the compiler and libm; nothing promises bit-exact output on two OSes.
- [V] .NET has no portable TrueType rasteriser in the box. `System.Drawing.Common` is Windows-only since .NET 6. https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/6.0/system-drawing-common-windows-only
- [A] A sheet label is a Seed: digits only. Ten 5 x 7 glyphs are 70 bytes, drawn at 2x (10 x 14 px), readable in a 256 px cell and under the vision limit of section 3.

**For us**
- [A] Draw our own 5 x 7 digits (`DigitFont` in the tool), not copied from any font. They need no file, no Provenance and no native rasteriser, and they are integer, so a sheet's pixel hash holds on Windows and Linux. An OFL font would bring a rasteriser whose output we could not hash, and a font file into a tool that ships nothing.
- [A] Labels sit on a black box at the cell's top left, inside the outlier border.

## Choices this drives

- **CLI:** `preview <generator> --recipe <file> --seed <n> --out <file>` and `--seeds a..b` (inclusive); kind from the extension: `.png`, `.glb`, `.wav`. Flags are order-independent. `--stats [--json] [--report <file>]`, `--sheet <cols>x<rows>`, `--check [--lock <file>]`, `--list`. `Generator` is its `Id`, so `preview --list` prints the ids.
- **Exit codes:** 0 done, 1 `--check` stale or a budget or audit failure, 2 bad usage, 3 failure (as Bench), 4 a Recipe that does not parse. Say so in `--help` text, as Bench does.
- **Rasteriser:** a CPU integer rasteriser in the tool (about 300 lines), turntable of 8 or 24 views, 512 px, hashable. No lavapipe, no Vulkan, no `Rendering` reference.
- **PNG:** Preview needs a PNG writer, but `Png` in `Rendering` is internal and Rendering may not be referenced. Move a shared writer to `Core` (or `Procedural`, the Editor's preview panel reuses it); both call sites use one deterministic encoder. [A] Decide in the slice.
- **Report schema 1:** `{schema, tool, generator, generatorVersion, recipeKey, seeds:{from,to}, metrics:{name:{min,median,p95,max,mad}}, outliers:[{seed,metric,value,limit}], failures:[{seed,code,message}], outputs:[{seed,kind,bytes,hash}]}`. Hashes are 32 lower-case hex digits (128 bits). Same casing and source-generated JSON as Bench.
- **glTF:** one GLB, core only plus optional `KHR_materials_emissive_strength`, textures embedded as PNG, validator in nightly.
- **Sheets:** 256 px cells, at most 6 x 6, burnt-in Seed numbers, outliers boxed, cell order in the JSON.
- **Tests (about five):** (1) golden hash of the turntable pixels for one fixed Recipe and Seed, on both OSes; (2) GLB round trip through the reader for a fixed mesh; (3) `--check` exit codes 0, 1 (edit the Recipe), 2 (bad flag), 4 (bad JSON) in one theory; (4) one property test that `--seeds` stats are independent of Seed order and thread count; (5) nightly: validator on goldens.
- **Design doc change:** [procedural.md](../design/procedural.md) "Preview tool" and [editor-and-tools.md](../design/editor-and-tools.md) `tools/CaelithasEngine.Preview`: add exit codes, `preview.lock.json`, content hashing, the sheet and the shared PNG writer.
