// Reference Set comparison sheet, in N0a's layout: one row per aspect, a labelled cell per generated render, Contact
// Sheet crop or reference photograph, and a header naming the slice, the commit and the settings. Also a quick grid
// of a folder of images, for reviewing search candidates. See SKILL.md beside this file for usage.
#:package SkiaSharp
#:package SkiaSharp.NativeAssets.Linux
#:property RestorePackagesWithLockFile=false
#:property PublishAot=false

using System.Diagnostics;
using System.Globalization;
using SkiaSharp;

return Sheet.Run(args);

internal static class Sheet
{
    private const string Usage = """
        dotnet run sheet.cs -- [@args.txt] --slice <id> --title <text> --settings <text> [--commit <sha>] [--cell 520]
                               [--out <png>]
                               --row <aspect> --cell-image "<label>|<path>[|fill|fit|crop]" ... --row ...
        dotnet run sheet.cs -- grid --dir <folder> --out <png> [--columns 6] [--cell 256]
        Modes: fill (default) covers the cell, fit letterboxes, crop shows 1:1 pixels; fill@x,y,w,h and
        fit@x,y,w,h use only that pixel rectangle, crop@x,y starts the crop there.
        A photograph with a sources.md beside it gets "Photo: <author>, <licence>" after its label.
        --out defaults to artifacts/approvals/<slice>/<slice>-sheet.png in this checkout.
        """;

    private const int Gap = 8;
    private static readonly SKColor Background = new(24, 24, 24);
    private static readonly SKColor Empty = new(40, 40, 40);
    private static readonly SKColor Text = new(225, 225, 225);
    private static readonly SKColor Muted = new(170, 170, 170);

    public static int Run(string[] args)
    {
        var list = Expand(args);
        if (list.Count == 0 || list[0] is "-h" or "--help")
        {
            Console.WriteLine(Usage);
            return list.Count == 0 ? 2 : 0;
        }

        try
        {
            return list[0] == "grid" ? Grid(list) : Compose(list);
        }
        catch (InvalidOperationException e)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    /// <summary>Arguments with each <c>@file</c> replaced by its lines (<c>--name value</c> per line, <c>#</c> comments).</summary>
    private static List<string> Expand(string[] args)
    {
        var list = new List<string>();
        foreach (var arg in args)
        {
            if (arg.StartsWith('@') && File.Exists(arg[1..]))
            {
                foreach (var line in File.ReadAllLines(arg[1..]).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')))
                {
                    // "--name value" on one line is two arguments; the value keeps its spaces.
                    var space = line.StartsWith("--", StringComparison.Ordinal) ? line.IndexOf(' ', StringComparison.Ordinal) : -1;
                    list.AddRange(space < 0 ? [line] : [line[..space], line[(space + 1)..].Trim()]);
                }
            }
            else
            {
                list.Add(arg);
            }
        }

        return list;
    }

    private sealed record Cell(string Label, string Path, string Mode);

    private static int Compose(List<string> args)
    {
        string? slice = null, title = null, settings = null, commit = null, output = null;
        var side = 520;
        var rows = new List<(string Name, List<Cell> Cells)>();
        for (var i = 0; i < args.Count; i++)
        {
            string Next() => i + 1 < args.Count ? args[++i] : throw new InvalidOperationException($"{args[i]} needs a value.");
            switch (args[i])
            {
                case "--slice": slice = Next(); break;
                case "--title": title = Next(); break;
                case "--settings": settings = Next(); break;
                case "--commit": commit = Next(); break;
                case "--out": output = Next(); break;
                case "--cell": side = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--row": rows.Add((Next(), [])); break;
                case "--cell-image":
                    if (rows.Count == 0)
                    {
                        throw new InvalidOperationException("--cell-image comes after a --row.");
                    }

                    var parts = Next().Split('|');
                    rows[^1].Cells.Add(new Cell(parts[0].Trim(), parts.Length > 1 ? parts[1].Trim() : "", parts.Length > 2 ? parts[2].Trim() : "fill"));
                    break;
                default: throw new InvalidOperationException($"Unknown argument '{args[i]}'.\n{Usage}");
            }
        }

        if (slice is null || rows.Count == 0)
        {
            throw new InvalidOperationException($"--slice and at least one --row are required.\n{Usage}");
        }

        commit ??= Git("rev-parse --short HEAD") is { Length: > 0 } head ? head : "uncommitted";
        output ??= Path.Combine(Git("rev-parse --show-toplevel") is { Length: > 0 } top ? top : ".",
            "artifacts", "approvals", slice.ToLowerInvariant(), $"{slice.ToLowerInvariant()}-sheet.png");

        using var headFont = new SKFont(SKTypeface.Default, 22);
        using var rowFont = new SKFont(SKTypeface.Default, 20) { Embolden = true };
        using var labelFont = new SKFont(SKTypeface.Default, 16);
        const int header = 74, rowTitle = 30, label = 26;
        var columns = rows.Max(r => r.Cells.Count);
        var width = Gap + columns * (side + Gap);
        var height = header + rows.Count * (rowTitle + label + side + Gap);
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        var canvas = surface.Canvas;
        canvas.Clear(Background);
        using var paint = new SKPaint { Color = Text, IsAntialias = true };
        using var muted = new SKPaint { Color = Muted, IsAntialias = true };
        DrawText(canvas, $"{slice} sheet: {title ?? "comparison"}", Gap, 28, headFont, paint, width - 2 * Gap);
        DrawText(canvas, $"Engine {commit}. {settings ?? "settings not given"}", Gap, 54, labelFont, paint, width - 2 * Gap);
        DrawText(canvas, "Photographs: CC0 or public domain, from the reference library; never committed.", Gap, 70, labelFont, muted, width - 2 * Gap);

        var y = header;
        foreach (var (name, cells) in rows)
        {
            DrawText(canvas, name, Gap, y + 22, rowFont, paint, width - 2 * Gap);
            y += rowTitle;
            for (var c = 0; c < cells.Count; c++)
            {
                var x = Gap + c * (side + Gap);
                var cell = cells[c];
                var credit = Credit(cell.Path);
                var text = cell.Label.Length == 0 ? credit ?? Path.GetFileName(cell.Path)
                    : credit is null ? cell.Label : $"{cell.Label}. {credit}";
                DrawText(canvas, text, x, y + 18, labelFont, paint, side);
                DrawCell(canvas, cell, new SKRectI(x, y + label, x + side, y + label + side));
            }

            y += label + side + Gap;
        }

        Save(surface, output);
        return 0;
    }

    private static int Grid(List<string> args)
    {
        string? folder = null, output = null;
        int columns = 6, side = 256;
        for (var i = 1; i < args.Count; i++)
        {
            string Next() => i + 1 < args.Count ? args[++i] : throw new InvalidOperationException($"{args[i]} needs a value.");
            switch (args[i])
            {
                case "--dir": folder = Next(); break;
                case "--out": output = Next(); break;
                case "--columns": columns = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--cell": side = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                default: throw new InvalidOperationException($"Unknown argument '{args[i]}'.\n{Usage}");
            }
        }

        if (folder is null || output is null || !Directory.Exists(folder))
        {
            throw new InvalidOperationException($"grid needs --dir <an existing folder> and --out.\n{Usage}");
        }

        var files = Directory.GetFiles(folder)
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp")
            .Order(StringComparer.Ordinal).ToList();
        if (files.Count == 0)
        {
            throw new InvalidOperationException($"No images in {folder}.");
        }

        const int label = 22;
        var rows = (files.Count + columns - 1) / columns;
        var width = Gap + Math.Min(columns, files.Count) * (side + Gap);
        using var surface = SKSurface.Create(new SKImageInfo(width, Gap + rows * (label + side + Gap), SKColorType.Rgba8888, SKAlphaType.Opaque));
        surface.Canvas.Clear(Background);
        using var font = new SKFont(SKTypeface.Default, 15);
        using var paint = new SKPaint { Color = Text, IsAntialias = true };
        for (var i = 0; i < files.Count; i++)
        {
            var x = Gap + i % columns * (side + Gap);
            var y = Gap + i / columns * (label + side + Gap);
            DrawText(surface.Canvas, Path.GetFileName(files[i]), x, y + 16, font, paint, side);
            DrawCell(surface.Canvas, new Cell("", files[i], "fit"), new SKRectI(x, y + label, x + side, y + label + side));
        }

        Save(surface, output);
        return 0;
    }

    private static void DrawCell(SKCanvas canvas, Cell cell, SKRectI box)
    {
        using (var fill = new SKPaint { Color = Empty })
        {
            canvas.DrawRect(box, fill);
        }

        if (cell.Path.Length == 0)
        {
            return;
        }

        using var image = Load(cell.Path);
        var mode = cell.Mode.Split('@');
        SKRect source;
        SKRect target = box;
        switch (mode[0])
        {
            case "crop":
                // 1:1 pixels, centred unless @x,y gives the crop's top-left corner.
                var w = Math.Min(box.Width, image.Width);
                var h = Math.Min(box.Height, image.Height);
                var at = mode.Length > 1 ? mode[1].Split(',') : null;
                var left = at is null ? (image.Width - w) / 2 : int.Parse(at[0], CultureInfo.InvariantCulture);
                var top = at is null ? (image.Height - h) / 2 : int.Parse(at[1], CultureInfo.InvariantCulture);
                source = SKRect.Create(left, top, w, h);
                target = SKRect.Create(box.Left + (box.Width - w) / 2f, box.Top + (box.Height - h) / 2f, w, h);
                break;
            case "fit":
                var region = Region(mode, image);
                var fit = Math.Min(box.Width / region.Width, box.Height / region.Height);
                source = region;
                target = SKRect.Create(box.MidX - region.Width * fit / 2, box.MidY - region.Height * fit / 2, region.Width * fit, region.Height * fit);
                break;
            case "fill":
                var area = Region(mode, image);
                var cover = Math.Max(box.Width / area.Width, box.Height / area.Height);
                var sw = box.Width / cover;
                var sh = box.Height / cover;
                source = SKRect.Create(area.MidX - sw / 2, area.MidY - sh / 2, sw, sh);
                break;
            default:
                throw new InvalidOperationException($"Unknown cell mode '{cell.Mode}': use fill, fit (both optionally @x,y,w,h) or crop[@x,y].");
        }

        // Halve until within 2x of the target, then cubic: plain sampling aliases on big photographs.
        var current = image;
        while (source.Width * current.Width / image.Width >= 2 * target.Width && current.Width >= 2 && current.Height >= 2)
        {
            var half = Resize(current, current.Width / 2, current.Height / 2);
            if (current != image)
            {
                current.Dispose();
            }

            current = half;
        }

        float sx = (float)current.Width / image.Width, sy = (float)current.Height / image.Height;
        var scaled = new SKRect(source.Left * sx, source.Top * sy, source.Right * sx, source.Bottom * sy);
        canvas.DrawImage(current, scaled, target, new SKSamplingOptions(SKCubicResampler.Mitchell));
        if (current != image)
        {
            current.Dispose();
        }
    }

    /// <summary>The part of the image a fit or fill cell shows: all of it, or the <c>@x,y,w,h</c> pixel rectangle.</summary>
    private static SKRect Region(string[] mode, SKImage image)
    {
        if (mode.Length < 2)
        {
            return SKRect.Create(image.Width, image.Height);
        }

        var v = mode[1].Split(',').Select(n => float.Parse(n, CultureInfo.InvariantCulture)).ToArray();
        return v.Length == 4 ? SKRect.Create(v[0], v[1], v[2], v[3])
            : throw new InvalidOperationException($"'{string.Join('@', mode)}': a region is @x,y,w,h in pixels.");
    }

    private static SKImage Resize(SKImage image, int width, int height)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.DrawImage(image, SKRect.Create(width, height), new SKSamplingOptions(SKFilterMode.Linear));
        return surface.Snapshot();
    }

    /// <summary>The image upright, as its EXIF orientation says (camera originals are often stored sideways).</summary>
    private static SKImage Load(string path)
    {
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"No image at {path}.");
        }

        using var codec = SKCodec.Create(path) ?? throw new InvalidOperationException($"Can't read {path}.");
        using var bitmap = SKBitmap.Decode(codec) ?? throw new InvalidOperationException($"Can't decode {path}.");
        var origin = codec.EncodedOrigin;
        if (origin is SKEncodedOrigin.TopLeft)
        {
            return SKImage.FromBitmap(bitmap);
        }

        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var (w, h) = swap ? (bitmap.Height, bitmap.Width) : (bitmap.Width, bitmap.Height);
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        switch (origin)
        {
            case SKEncodedOrigin.BottomRight: canvas.Translate(w, h); canvas.RotateDegrees(180); break;
            case SKEncodedOrigin.RightTop: canvas.Translate(w, 0); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.LeftBottom: canvas.Translate(0, h); canvas.RotateDegrees(270); break;
            case SKEncodedOrigin.TopRight: canvas.Translate(w, 0); canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.BottomLeft: canvas.Translate(0, h); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.LeftTop: canvas.RotateDegrees(90); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.RightBottom: canvas.Translate(w, h); canvas.RotateDegrees(90); canvas.Scale(-1, 1); break;
            default: break;
        }

        canvas.DrawBitmap(bitmap, 0, 0);
        return surface.Snapshot();
    }

    /// <summary>"Photo: author, licence" from the sources.md beside a library photograph, or null.</summary>
    private static string? Credit(string path)
    {
        if (path.Length == 0)
        {
            return null;
        }

        var name = Path.GetFileName(path);
        var sources = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".", "sources.md");
        if (File.Exists(sources))
        {
            foreach (var line in File.ReadLines(sources))
            {
                var cells = line.Split('|', StringSplitOptions.TrimEntries);
                if (cells.Length >= 6 && cells[1] == name)
                {
                    return $"Photo: {cells[3]}, {cells[4]}";
                }
            }
        }

        return null;
    }

    private static void DrawText(SKCanvas canvas, string text, float x, float y, SKFont font, SKPaint paint, float maxWidth)
    {
        if (font.MeasureText(text) > maxWidth)
        {
            while (text.Length > 1 && font.MeasureText(text + "…") > maxWidth)
            {
                text = text[..^1];
            }

            text += "…";
        }

        canvas.DrawText(text, x, y, SKTextAlign.Left, font, paint);
    }

    private static void Save(SKSurface surface, string output)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)) ?? ".");
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using (var file = File.Create(output))
        {
            data.SaveTo(file);
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"wrote {Path.GetFullPath(output)} ({image.Width}x{image.Height})"));
    }

    private static string Git(string arguments)
    {
        try
        {
            using var git = Process.Start(new ProcessStartInfo("git", arguments) { RedirectStandardOutput = true, RedirectStandardError = true });
            if (git is null)
            {
                return "";
            }

            var output = git.StandardOutput.ReadToEnd().Trim();
            git.WaitForExit();
            return git.ExitCode == 0 ? output : "";
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "";
        }
    }
}
