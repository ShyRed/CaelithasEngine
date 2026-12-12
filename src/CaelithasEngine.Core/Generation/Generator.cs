namespace CaelithasEngine.Core.Generation;

/// <summary>A pure producer of content from a Recipe: the same Recipe and Version always give the same output (ADR 0006).</summary>
/// <remarks>
/// <para>
/// A Generator holds no state between calls and may run on any thread, in any order. It reads no clock, no shared
/// random source and no global state: everything comes from the Recipe and the <see cref="GenContext"/>. Mark it
/// <c>[Deterministic]</c> so analyzer <c>CE0003</c> checks it, and use <c>DetMath</c> instead of <see cref="Math.Sin"/>.
/// </para>
/// <para>
/// Bump <see cref="Version"/> in the same change that alters any output, and update its Golden Tests
/// (<c>GoldenTest.Check</c> in CaelithasEngine.Testing) with it.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// [Deterministic]
/// public sealed class CraterGenerator : Generator&lt;CraterRecipe, CraterField&gt;
/// {
///     public override string Id => "crater";
///     public override int Version => 1;
///
///     public override CraterField Generate(in CraterRecipe recipe, in GenContext context)
///     {
///         var radii = context.Scratch.Take&lt;double&gt;(recipe.Count);
///         for (var i = 0; i &lt; radii.Length; i++)
///         {
///             radii[i] = recipe.MaxRadius * recipe.Seed.At((ulong)i).ToUnitDouble();
///         }
///
///         return CraterField.From(radii);
///     }
/// }
/// </code>
/// </example>
/// <typeparam name="TRecipe">The Recipe: a <c>readonly record struct</c> holding the Seed and parameters.</typeparam>
/// <typeparam name="TOutput">The content produced, an immutable value.</typeparam>
public abstract class Generator<TRecipe, TOutput>
    where TRecipe : IRecipe
{
    /// <summary>A short, stable name: lower-case letters, digits and <c>-</c>, such as <c>star-system</c>.</summary>
    public abstract string Id { get; }

    /// <summary>The output version. Bump it whenever the output for some Recipe changes.</summary>
    public abstract int Version { get; }

    /// <summary>Produces the content for <paramref name="recipe"/>.</summary>
    /// <param name="recipe">The full input.</param>
    /// <param name="context">Cancellation and scratch memory for this call.</param>
    /// <exception cref="OperationCanceledException">The request was cancelled; nothing was produced.</exception>
    public abstract TOutput Generate(in TRecipe recipe, in GenContext context);

    /// <summary>The 128-bit key of the content <paramref name="recipe"/> produces: equal keys mean equal output.</summary>
    /// <remarks>
    /// The first 128 bits of the SHA-256 of <see cref="Id"/>, <see cref="Version"/> and the Recipe's canonical bytes
    /// (<see cref="IRecipe.Write"/>). Keys the Asset Cache. Allocates nothing for Recipes up to 256 bytes.
    /// </remarks>
    /// <exception cref="InvalidOperationException"><see cref="Id"/> is not a valid name.</exception>
    public UInt128 Key(in TRecipe recipe)
    {
        var id = Id;
        if (!IsValidId(id))
        {
            throw new InvalidOperationException(
                $"The Generator id '{id}' of {GetType().Name} must be 1 to 64 lower-case letters, digits or '-', such as 'star-system'.");
        }

        var writer = new RecipeWriter(stackalloc byte[256]);
        try
        {
            writer.Write(id);
            writer.Write(Version);
            recipe.Write(ref writer);
            return writer.Hash();
        }
        finally
        {
            writer.Dispose();
        }
    }

    private static bool IsValidId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64)
        {
            return false;
        }

        foreach (var c in id)
        {
            if (c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'))
            {
                return false;
            }
        }

        return true;
    }
}
