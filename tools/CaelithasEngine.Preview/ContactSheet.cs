using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Preview;

/// <summary>
/// Contact sheets: one PNG of 256 px cells, at most 6 x 6, each with its Seed burnt in at the top left. Outliers get
/// a red border and failed Seeds a red cell (docs/research/preview-tool.md, section 3).
/// </summary>
internal static class ContactSheet
{
    private const int Border = 3;
    private const int LabelScale = 2;

    /// <summary>
    /// The Seeds a sheet shows, row by row: all in Seed order when they fit; otherwise outliers and failures first,
    /// then the rest, each group in Seed order, until the cells are full.
    /// </summary>
    public static IReadOnlyList<ulong> Cells(PreviewReport report, SheetSize size)
    {
        ArgumentNullException.ThrowIfNull(report);
        var count = new SeedRange(report.Seeds.From, report.Seeds.To).Count;
        var all = new List<ulong>(count);
        for (var k = 0; k < count; k++)
        {
            all.Add(report.Seeds.From + (ulong)k);
        }

        if (all.Count <= size.Cells)
        {
            return all;
        }

        var flagged = Flagged(report);
        return [.. all.Where(flagged.Contains).Concat(all.Where(s => !flagged.Contains(s))).Take(size.Cells)];
    }

    public static RgbaImage Draw(PreviewRecipe recipe, PreviewReport report, SheetSize size)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentNullException.ThrowIfNull(report);
        var cells = report.Sheet ?? Cells(report, size);
        var flagged = Flagged(report);
        var failed = report.Failures.Select(f => f.Seed).ToHashSet();
        var cell = Turntable.Cell;
        var sheet = new RgbaImage(size.Columns * cell, size.Rows * cell);
        sheet.Fill(0, 0, sheet.Width, sheet.Height, Rgba.Background);
        var scratch = new GenScratch(SeedRunner.ScratchBytes);
        for (var i = 0; i < cells.Count; i++)
        {
            var seed = cells[i];
            var x = (i % size.Columns) * cell;
            var y = i / size.Columns * cell;
            SeedRunner.RunOne(recipe, seed, scratch, out var output);
            if (failed.Contains(seed) || output is null)
            {
                sheet.Fill(x, y, cell, cell, new Rgba(90, 20, 20));
            }
            else
            {
                sheet.Blit(Thumbnail(output), x, y);
            }

            if (flagged.Contains(seed))
            {
                sheet.Outline(x, y, cell, cell, Border, Rgba.Outlier);
            }

            DigitFont.DrawLabel(sheet, x + Border + 1, y + Border + 1, seed, LabelScale);
        }

        return sheet;
    }

    private static RgbaImage Thumbnail(PreviewOutput output) =>
        output.Mesh is { } mesh ? Turntable.Thumbnail(mesh, output.Cutout) : output.Image!.Fit(Turntable.Cell, Rgba.Background);

    private static HashSet<ulong> Flagged(PreviewReport report) =>
        [.. report.Outliers.Select(o => o.Seed).Concat(report.Failures.Select(f => f.Seed))];
}
