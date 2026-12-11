namespace CaelithasEngine.Core.Analysis;

/// <summary>Marks code that runs per frame, Tick, entity, packet or Surface Chunk and must not allocate (analyzer <c>CE0002</c>).</summary>
/// <remarks>
/// On a type it covers every member and nested type. The analyzer flags <c>new</c> of reference types, LINQ, capturing
/// lambdas, boxing, <c>params</c> arrays, string building and <c>async</c>. Allocations on a <c>throw</c> path are
/// allowed. Rule page: <c>docs/analyzers/CE0002.md</c>. Compiled away: it has no run-time effect.
/// </remarks>
[AttributeUsage(
    AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Constructor | AttributeTargets.Method | AttributeTargets.Property,
    AllowMultiple = false,
    Inherited = false)]
public sealed class HotPathAttribute : Attribute;
