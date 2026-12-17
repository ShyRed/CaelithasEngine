namespace CaelithasEngine.Core.Analysis;

/// <summary>
/// Marks a type that is Visual Output, or code that computes only Visual Output: it is drawn and nothing in the
/// simulation reads it (ADR 0029).
/// </summary>
/// <remarks>
/// <para>
/// Visual Output stays a pure function of its Recipe on one machine and build, but it may use ordinary float maths and
/// the GPU. So analyzer <c>CE0003</c> does not check code under this mark, even inside a <c>[Deterministic]</c> type.
/// The nearest mark decides: a <c>[Deterministic]</c> member inside a <c>[VisualOutput]</c> type is checked again.
/// The analyzer does not follow calls, so never compute Gameplay Output through code under this mark, such as a
/// collider built from a mesh that opted out.
/// </para>
/// <para>
/// A change in what such code produces bumps the Generator's
/// <see cref="Generation.Generator{TRecipe,TOutput}.LookRevision"/>, not its <c>Version</c>. No
/// <see cref="GameplayOutputAttribute"/> type may read a type with this mark; an architecture test enforces it. The
/// attribute stays in metadata for that test and has no other run-time effect.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// [Deterministic]
/// public sealed class FernGenerator : Generator&lt;FernRecipe, FernBundle&gt;
/// {
///     public override int Version => 3;      // the fronds' skeleton and colliders: exact on every machine
///     public override int LookRevision => 5; // the leaf cards: bump when their look changes
///
///     [VisualOutput]
///     private static float Curl(float t) => MathF.Sin(t * 2.5f); // drawn only: no CE0003 here
/// }
/// </code>
/// </example>
[AttributeUsage(
    AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Constructor | AttributeTargets.Method | AttributeTargets.Property,
    AllowMultiple = false,
    Inherited = false)]
public sealed class VisualOutputAttribute : Attribute;
