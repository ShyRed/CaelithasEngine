using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Testing;

/// <summary>Pins a Generator's output for a fixed Recipe, so any change in output is noticed and versioned (rule <c>CE0004</c>).</summary>
/// <remarks>
/// <see cref="Check"/> runs the Generator twice, the second time with dirty stack memory, hashes each output with the
/// writer you give, and compares the hash and the Generator's Version with the pinned ones. Its messages say which to
/// update. Golden hashes must match on every CI OS: that is where determinism is proven (ADR 0006).
/// </remarks>
/// <example>
/// <code>
/// [Fact]
/// public void Crater_Output_IsPinned() => GoldenTest.Check(
///     new CraterGenerator(), new CraterRecipe(Seed: 7, Count: 32, MaxRadius: 40.0),
///     version: 1, hash: "3f0c…",
///     (field, hash) => hash.Add(field.Radii));
/// </code>
/// </example>
public static class GoldenTest
{
    /// <summary>Fails unless <paramref name="generator"/> is at <paramref name="version"/> and its output for <paramref name="recipe"/> hashes to <paramref name="hash"/>.</summary>
    /// <param name="generator">The Generator under test.</param>
    /// <param name="recipe">A fixed Recipe.</param>
    /// <param name="version">The Version the hash was pinned at.</param>
    /// <param name="hash">The pinned hash, 32 hex digits as <see cref="GoldenHash.ToString"/> gives it.</param>
    /// <param name="write">Adds every part of the output that matters to the hash.</param>
    /// <param name="scratchBytes">The scratch budget for each run.</param>
    /// <exception cref="InvalidOperationException">The output or the Version differs from the pinned ones, or two runs differ.</exception>
    public static void Check<TRecipe, TOutput>(
        Generator<TRecipe, TOutput> generator,
        in TRecipe recipe,
        int version,
        string hash,
        Action<TOutput, GoldenHash> write,
        int scratchBytes = 16 << 20)
        where TRecipe : IRecipe
    {
        ArgumentNullException.ThrowIfNull(generator);
        ArgumentNullException.ThrowIfNull(hash);
        ArgumentNullException.ThrowIfNull(write);

        var scratch = new GenScratch(scratchBytes);
        var first = Run(generator, recipe, scratch, write);
        var second = RunOnDirtyStack(generator, recipe, scratch, write);
        var name = $"Generator '{generator.Id}' ({generator.GetType().Name})";
        if (first != second)
        {
            throw new InvalidOperationException(
                $"{name} gave two outputs for one Recipe: {first}, then {second}. It reads something besides its Recipe, such as uninitialised stackalloc memory, a static field, a clock or a random source (ADR 0006).");
        }

        if (generator.Version != version)
        {
            throw new InvalidOperationException(
                $"{name} is at Version {generator.Version}, but this golden pins Version {version}. Update the golden to version: {generator.Version}, hash: \"{first}\" in the same change as the bump.");
        }

        if (!string.Equals(first, hash, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"{name} output changed but its Version is still {version} (CE0004): expected {hash}, got {first}. If the change is intended, bump Version to {version + 1} and pin hash: \"{first}\" in the same change; if not, the change is a bug.");
        }
    }

    /// <summary>
    /// Fails unless <paramref name="generator"/> gives the same output for <paramref name="recipe"/> twice, the second
    /// time with dirty stack memory. For Visual Output, which stays pure on one machine and build but pins no hash
    /// (ADR 0029): its invariants are property tests, and its looks are bounded by the Preview drift check.
    /// </summary>
    /// <param name="generator">The Generator under test.</param>
    /// <param name="recipe">A fixed Recipe.</param>
    /// <param name="write">Adds every part of the output that matters to the hash.</param>
    /// <param name="scratchBytes">The scratch budget for each run.</param>
    /// <exception cref="InvalidOperationException">The two runs differ.</exception>
    public static void CheckPure<TRecipe, TOutput>(
        Generator<TRecipe, TOutput> generator,
        in TRecipe recipe,
        Action<TOutput, GoldenHash> write,
        int scratchBytes = 16 << 20)
        where TRecipe : IRecipe
    {
        ArgumentNullException.ThrowIfNull(generator);
        ArgumentNullException.ThrowIfNull(write);

        var scratch = new GenScratch(scratchBytes);
        var first = Run(generator, recipe, scratch, write);
        var second = RunOnDirtyStack(generator, recipe, scratch, write);
        if (first != second)
        {
            throw new InvalidOperationException(
                $"Generator '{generator.Id}' ({generator.GetType().Name}) gave two outputs for one Recipe: {first}, then {second}. It reads something besides its Recipe, such as uninitialised stackalloc memory, a static field, a clock or a random source (ADR 0006).");
        }
    }

    private static string Run<TRecipe, TOutput>(Generator<TRecipe, TOutput> generator, in TRecipe recipe, GenScratch scratch, Action<TOutput, GoldenHash> write)
        where TRecipe : IRecipe
    {
        scratch.Reset();
        var output = generator.Generate(recipe, new GenContext(scratch));
        using var hash = new GoldenHash();
        write(output, hash);
        return hash.ToString();
    }

    // Leaves a page of non-zero bytes below the caller's frame, so a Generator that reads stackalloc memory before
    // writing it (SkipLocalsInit) sees different garbage than on the first run.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string RunOnDirtyStack<TRecipe, TOutput>(Generator<TRecipe, TOutput> generator, in TRecipe recipe, GenScratch scratch, Action<TOutput, GoldenHash> write)
        where TRecipe : IRecipe
    {
        Dirty();
        return Run(generator, recipe, scratch, write);
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
    private static void Dirty()
    {
        Span<byte> page = stackalloc byte[4096];
        page.Fill(0xA5);
    }
}

/// <summary>Hashes a Generator's output for a Golden Test: values by their exact bits, little-endian, into 128 bits of SHA-256.</summary>
public sealed class GoldenHash : IDisposable
{
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly byte[] _buffer = new byte[4096];
    private int _length;

    /// <summary>Adds an integer.</summary>
    public GoldenHash Add(long value)
    {
        BinaryPrimitives.WriteInt64LittleEndian(Reserve(8), value);
        return this;
    }

    /// <summary>Adds a double's raw bits.</summary>
    public GoldenHash Add(double value) => Add(BitConverter.DoubleToInt64Bits(value));

    /// <summary>Adds a float's raw bits.</summary>
    public GoldenHash Add(float value) => Add((long)BitConverter.SingleToInt32Bits(value));

    /// <summary>Adds text as UTF-8, with its length.</summary>
    public GoldenHash Add(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var bytes = Encoding.UTF8.GetBytes(value);
        Add(bytes.Length);
        return Add<byte>(bytes);
    }

    /// <summary>
    /// Adds the bytes of unmanaged values, such as vertices or a height map, with their count. Use types without padding,
    /// such as <c>float</c>, <c>Vector3</c> or a struct of same-sized fields: padding bytes are hashed too, and a struct
    /// copied through uncleared stack memory (<c>SkipLocalsInit</c>) can carry garbage there, which reads as an impure
    /// Generator.
    /// </summary>
    public GoldenHash Add<T>(ReadOnlySpan<T> values)
        where T : unmanaged
    {
        Add(values.Length);
        Flush();
        _hash.AppendData(MemoryMarshal.AsBytes(values));
        return this;
    }

    /// <summary>The first 128 bits of the SHA-256 of everything added, as 32 lower-case hex digits.</summary>
    public override string ToString()
    {
        Flush();
        Span<byte> digest = stackalloc byte[32];
        _hash.GetCurrentHash(digest);
        return BinaryPrimitives.ReadUInt128BigEndian(digest).ToString("x32", CultureInfo.InvariantCulture);
    }

    /// <inheritdoc/>
    public void Dispose() => _hash.Dispose();

    private Span<byte> Reserve(int count)
    {
        if (_length + count > _buffer.Length)
        {
            Flush();
        }

        var span = _buffer.AsSpan(_length, count);
        _length += count;
        return span;
    }

    private void Flush()
    {
        _hash.AppendData(_buffer, 0, _length);
        _length = 0;
    }
}
