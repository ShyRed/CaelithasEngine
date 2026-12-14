namespace CaelithasEngine.Preview;

/// <summary>An 8-bit RGBA picture, rows from the top. Every operation is integer, so pictures hash the same everywhere.</summary>
internal sealed class RgbaImage
{
    public RgbaImage(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        Width = width;
        Height = height;
        Pixels = new byte[width * height * 4];
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Pixels { get; }

    public bool IsOpaque
    {
        get
        {
            for (var i = 3; i < Pixels.Length; i += 4)
            {
                if (Pixels[i] != 255)
                {
                    return false;
                }
            }

            return true;
        }
    }

    public void Set(int x, int y, Rgba colour)
    {
        var i = ((y * Width) + x) * 4;
        Pixels[i] = colour.R;
        Pixels[i + 1] = colour.G;
        Pixels[i + 2] = colour.B;
        Pixels[i + 3] = colour.A;
    }

    public Rgba Get(int x, int y)
    {
        var i = ((y * Width) + x) * 4;
        return new Rgba(Pixels[i], Pixels[i + 1], Pixels[i + 2], Pixels[i + 3]);
    }

    /// <summary>Fills a rectangle, clipped to the picture.</summary>
    public void Fill(int x, int y, int width, int height, Rgba colour)
    {
        var x1 = Math.Min(Width, x + width);
        var y1 = Math.Min(Height, y + height);
        for (var row = Math.Max(0, y); row < y1; row++)
        {
            for (var column = Math.Max(0, x); column < x1; column++)
            {
                Set(column, row, colour);
            }
        }
    }

    /// <summary>Draws a rectangle's border, <paramref name="thickness"/> pixels wide inside it.</summary>
    public void Outline(int x, int y, int width, int height, int thickness, Rgba colour)
    {
        Fill(x, y, width, thickness, colour);
        Fill(x, y + height - thickness, width, thickness, colour);
        Fill(x, y, thickness, height, colour);
        Fill(x + width - thickness, y, thickness, height, colour);
    }

    /// <summary>Copies <paramref name="source"/> with its top-left at (<paramref name="x"/>, <paramref name="y"/>), clipped.</summary>
    public void Blit(RgbaImage source, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(source);
        for (var row = 0; row < source.Height; row++)
        {
            var targetY = y + row;
            if (targetY < 0 || targetY >= Height)
            {
                continue;
            }

            for (var column = 0; column < source.Width; column++)
            {
                var targetX = x + column;
                if (targetX >= 0 && targetX < Width)
                {
                    Set(targetX, targetY, source.Get(column, row));
                }
            }
        }
    }

    /// <summary>A box-filtered copy <paramref name="factor"/> times smaller along each side, each mean rounded to nearest.</summary>
    public RgbaImage Shrink(int factor)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(factor, 1);
        if (factor == 1)
        {
            return this;
        }

        var result = new RgbaImage(Math.Max(1, Width / factor), Math.Max(1, Height / factor));
        Span<int> sum = stackalloc int[4];
        for (var y = 0; y < result.Height; y++)
        {
            for (var x = 0; x < result.Width; x++)
            {
                sum.Clear();
                var count = 0;
                for (var dy = 0; dy < factor && (y * factor) + dy < Height; dy++)
                {
                    for (var dx = 0; dx < factor && (x * factor) + dx < Width; dx++)
                    {
                        var i = ((((y * factor) + dy) * Width) + (x * factor) + dx) * 4;
                        sum[0] += Pixels[i];
                        sum[1] += Pixels[i + 1];
                        sum[2] += Pixels[i + 2];
                        sum[3] += Pixels[i + 3];
                        count++;
                    }
                }

                var o = ((y * result.Width) + x) * 4;
                for (var c = 0; c < 4; c++)
                {
                    result.Pixels[o + c] = (byte)((sum[c] + (count / 2)) / count);
                }
            }
        }

        return result;
    }

    /// <summary>A copy <paramref name="factor"/> times larger along each side, each pixel repeated.</summary>
    public RgbaImage Grow(int factor)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(factor, 1);
        if (factor == 1)
        {
            return this;
        }

        var result = new RgbaImage(Width * factor, Height * factor);
        for (var y = 0; y < result.Height; y++)
        {
            for (var x = 0; x < result.Width; x++)
            {
                result.Set(x, y, Get(x / factor, y / factor));
            }
        }

        return result;
    }

    /// <summary>
    /// A copy no larger than <paramref name="size"/> along either side, shrunk or grown by a whole factor and centred on
    /// <paramref name="background"/>.
    /// </summary>
    public RgbaImage Fit(int size, Rgba background)
    {
        var longest = Math.Max(Width, Height);
        var shrunk = longest > size ? Shrink((longest + size - 1) / size) : Grow(size / longest);
        var cell = new RgbaImage(size, size);
        cell.Fill(0, 0, size, size, background);
        cell.Blit(shrunk, (size - shrunk.Width) / 2, (size - shrunk.Height) / 2);
        return cell;
    }

    /// <summary>The RGB samples without alpha, for an opaque picture's PNG.</summary>
    public byte[] ToRgb()
    {
        var rgb = new byte[Width * Height * 3];
        for (int i = 0, o = 0; i < Pixels.Length; i += 4, o += 3)
        {
            rgb[o] = Pixels[i];
            rgb[o + 1] = Pixels[i + 1];
            rgb[o + 2] = Pixels[i + 2];
        }

        return rgb;
    }
}

/// <summary>An 8-bit sRGB colour with straight alpha.</summary>
internal readonly record struct Rgba(byte R, byte G, byte B, byte A = 255)
{
    public static Rgba Background => new(36, 38, 44);

    public static Rgba Outlier => new(230, 40, 40);

    public static Rgba Label => new(240, 240, 240);

    public static Rgba LabelBack => new(0, 0, 0);
}
