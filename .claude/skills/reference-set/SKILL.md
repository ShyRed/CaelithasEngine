---
name: reference-set
description: Reference Set for a Generator or look slice. Use in research, to gather CC0/public-domain photographs, measured numbers and targets, and again at the done-check, to compose the side-by-side sheet of generated output against the photographs.
---

# Reference Set

The rule, and why it exists, is `docs/research/README.md`, "Reference Sets". This skill makes it cheap: two .NET file-based apps beside this file, run from the repository root. `--help` on either prints every option.

- `refs.cs`: finds the reference library, searches Wikimedia Commons, fetches photographs with their `sources.md`, and scaffolds the write-up section.
- `sheet.cs`: composes the comparison sheet, and a `grid` of a folder for reviewing candidates.

## Steps

1. **Library.** `dotnet run .claude/skills/reference-set/refs.cs -- library` prints the folder: `--library`, then `CAELITHAS_REFERENCES`, then `CLAUDE.local.md` name it. Subjects live in `<area>/<subject>/`, such as `flora/beech/`. Read the subject's `sources.md` first: earlier slices may already hold photographs.
2. **Search** each subject. The Commons category is the precise route; the structured-data CC0 filter widens it:
   ```
   dotnet run .claude/skills/reference-set/refs.cs -- search --category "Fagus sylvatica (bark)" --thumbs <scratch>/beech
   dotnet run .claude/skills/reference-set/refs.cs -- search --query "Picea abies haswbstatement:P275=Q6938433" --thumbs <scratch>/spruce
   dotnet run .claude/skills/reference-set/sheet.cs -- grid --dir <scratch>/beech --out <scratch>/beech-grid.png
   ```
   Only CC0 and public-domain files survive the search, read from each file's own licence metadata. View the grid and choose 5 to 10 per subject: several distances, the ones the game shows included; young and old; healthy and damaged.
3. **Fetch** the chosen files, each with what it shows, written after viewing it:
   ```
   dotnet run .claude/skills/reference-set/refs.cs -- fetch --subject flora/beech --what bark "File:Beech Bark nodules.JPG :: Close-up, smooth bark with nodules"
   ```
   Each lands as `<subject>_<what>_<author>.<ext>` (a 1920 px Commons thumbnail) with a row in `sources.md`. Fetch re-checks the licence, skips files already listed, and paces its requests.
4. **Numbers.** Measure from primary sources (floras, standards, surveys) with the `research` skill. Then scaffold the write-up section and fill it:
   ```
   dotnet run .claude/skills/reference-set/refs.cs -- scaffold --slice N5c --subject flora/beech --subject flora/birch --what bark --stat "Plate size" > <scratch>/reference-set.md
   ```
   Done when every photograph row is in the write-up, every measured value carries a tag and a source, and every target names the test or Preview statistic that checks it.
5. **Sheet**, at the start (today's output) and at the done-check (the slice's output). Write the arguments to `artifacts/approvals/<slice>/<slice>.args`, one per line, and run `sheet.cs -- @<that file>`:
   ```
   --slice N5c
   --title Bark of beech, birch and Norway spruce
   --settings Close stop: Photoreal, High, 1 m, 65 deg FOV
   --row Beech
   --cell-image Walk: High, 1080p, 1:1 crop|artifacts/approvals/n5c/inputs/walk-beech-bark.png|crop
   --cell-image Preview: Bark albedo, one tile|artifacts/approvals/n5c/inputs/bark-1.png|fit@0,0,1024,1024
   --cell-image Close-up|<library>/flora/beech/beech_bark_Jugru.jpg
   ```
   Rows are aspects; cells are renders, Contact Sheet crops and photographs, labelled, with each photograph's author and licence added from its `sources.md`. The header names the slice, the commit (`git rev-parse --short HEAD` unless `--commit` says otherwise) and the settings. Output goes to `artifacts/approvals/<slice>/`, which git ignores. View the sheet and judge the output against it before the maintainer sees it.

## Limits

- **CC0 or public domain only**, as the file's own page states. Photographs only: renders and screenshots from games never enter the library. Openverse (`search --openverse --query ...`) only finds candidates; take a file through its Commons page.
- **Vehicles and buildings:** photographs of many makers guide proportions and construction; the Generator copies no single maker's design.
- **Photographs stay in the library.** The repository holds only their sources, in the write-up.
- **Scale comes from primary sources.** A photograph rarely shows scale, so the numbers set sizes and the photographs set the look.
- **Outside services** get the tool's generic User-Agent and the search terms, nothing about the user or the machine. `REFERENCE_SET_USER_AGENT` overrides the User-Agent.
