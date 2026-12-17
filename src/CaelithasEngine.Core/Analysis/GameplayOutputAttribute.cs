namespace CaelithasEngine.Core.Analysis;

/// <summary>
/// Marks a type that is Gameplay Output: the simulation reads it, it is saved or sent, or it feeds another Generator's
/// Gameplay Output (ADR 0029).
/// </summary>
/// <remarks>
/// Gameplay Output is exact on every machine: the code that computes it is <c>[Deterministic]</c>, Golden Tests pin its
/// hashes on Windows and Linux, and any change in it bumps the Generator's
/// <see cref="Generation.Generator{TRecipe,TOutput}.Version"/>. A type with this mark reads no
/// <see cref="VisualOutputAttribute"/> type, through a field, a signature or a method body: an architecture test
/// enforces it, so drawn content never leaks into what peers must agree on. A type holding both kinds, such as a Mesh
/// Bundle with its levels and colliders, carries neither mark. The attribute stays in metadata for that test and has
/// no other run-time effect.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
public sealed class GameplayOutputAttribute : Attribute;
