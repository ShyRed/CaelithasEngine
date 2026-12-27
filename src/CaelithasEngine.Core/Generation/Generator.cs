using System.Globalization;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Core.Generation;

/// <summary>
/// A pure producer of content from a Recipe: the same Recipe, Version and Look Revision always give the same output
/// (ADR 0006, ADR 0029).
/// </summary>
/// <remarks>
/// <para>
/// A Generator holds no state between calls and may run on any thread, in any order. It reads no clock, no shared
/// random source and no global state: everything comes from the Recipe and the <see cref="GenContext"/>. Mark it
/// <c>[Deterministic]</c> so analyzer <c>CE0003</c> checks it, and use <c>DetMath</c> instead of <see cref="Math.Sin"/>.
/// </para>
/// <para>
/// Its output splits in two (ADR 0029). Gameplay Output, which the simulation reads, saves or sends, is exact on every
/// machine: bump <see cref="Version"/> in the same change that alters it, and update its Golden Tests
/// (<c>GoldenTest.Check</c> in CaelithasEngine.Testing) with it. Visual Output is only drawn: bump
/// <see cref="LookRevision"/> when it changes, and refresh its Preview Contact Sheets. Both join <see cref="Key"/>; only
/// <see cref="Version"/> joins a Session's handshake, so peers whose builds differ only in looks still play together.
/// Mark the types with <c>[GameplayOutput]</c> and <c>[VisualOutput]</c>.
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

    /// <summary>The Gameplay Output version. Bump it whenever the Gameplay Output for some Recipe changes.</summary>
    /// <remarks>It pins a Session at handshake (ADR 0028), and Golden Tests pin it with their hashes.</remarks>
    public abstract int Version { get; }

    /// <summary>The Visual Output revision: bump it whenever only the drawn output for some Recipe changes.</summary>
    /// <remarks>
    /// 0, the default, for a Generator with no Visual Output, or one whose look has not changed since ADR 0029. It joins
    /// <see cref="Key"/>, so the Asset Cache never serves an old look, but not a Session's handshake. A
    /// <see cref="Version"/> bump does not reset it. Never negative.
    /// </remarks>
    public virtual int LookRevision => 0;

    /// <summary>The section of the Asset Cache its output is kept in. Only a body's stages need another than the default.</summary>
    public virtual AssetCacheSection CacheSection => AssetCacheSection.Generated;

    /// <summary>Produces the content for <paramref name="recipe"/>.</summary>
    /// <param name="recipe">The full input.</param>
    /// <param name="context">Cancellation and scratch memory for this call.</param>
    /// <exception cref="OperationCanceledException">The request was cancelled; nothing was produced.</exception>
    public abstract TOutput Generate(in TRecipe recipe, in GenContext context);

    /// <summary>The 128-bit key of the content <paramref name="recipe"/> produces: equal keys mean equal output.</summary>
    /// <remarks>
    /// The first 128 bits of the SHA-256 of <see cref="Id"/>, <see cref="Version"/>, <see cref="LookRevision"/> and the
    /// Recipe's canonical bytes (<see cref="IRecipe.Write"/>). Keys the Asset Cache. Allocates nothing for Recipes up to
    /// 256 bytes. A Look Revision of 0 writes nothing, so keys from before ADR 0029 still hold. Any other revision is
    /// written first, behind a tag that no valid <see cref="Id"/> can spell, so no two inputs share their bytes.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// <see cref="Id"/> is not a valid name, or <see cref="LookRevision"/> is negative.
    /// </exception>
    public UInt128 Key(in TRecipe recipe)
    {
        var id = Id;
        if (!IsValidId(id))
        {
            throw new InvalidOperationException(
                $"The Generator id '{id}' of {GetType().Name} must be 1 to 64 lower-case letters, digits or '-', such as 'star-system'.");
        }

        var look = LookRevision;
        if (look < 0)
        {
            throw new InvalidOperationException(string.Create(
                CultureInfo.InvariantCulture, $"The Look Revision of Generator '{id}' is {look}; it must be 0 or more."));
        }

        var writer = new RecipeWriter(stackalloc byte[256]);
        try
        {
            if (look != 0)
            {
                writer.Write(LookTag);
                writer.Write(look);
            }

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

    // Written before a non-zero Look Revision. '#' is no Id character, so these bytes never start a key without one.
    private const string LookTag = "#look";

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
