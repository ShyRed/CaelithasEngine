namespace CaelithasEngine.Core.Analysis;

/// <summary>Marks code whose result may depend only on its inputs, on every machine and thread (analyzer <c>CE0003</c>).</summary>
/// <remarks>
/// Every Generator and every shared gameplay rule is one (ADR 0006). On a type it covers every member and nested type.
/// The analyzer flags clocks, random sources, <c>Guid.NewGuid</c>, transcendental maths, unordered enumeration and
/// process-randomised hash codes. Rule page: <c>docs/analyzers/CE0003.md</c>. Compiled away: it has no run-time effect.
/// </remarks>
[AttributeUsage(
    AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Constructor | AttributeTargets.Method | AttributeTargets.Property,
    AllowMultiple = false,
    Inherited = false)]
public sealed class DeterministicAttribute : Attribute;
