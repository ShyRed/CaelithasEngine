namespace System.Runtime.CompilerServices;

// netstandard2.0 has no SkipLocalsInitAttribute; the compiler accepts any type with this name and namespace.
[AttributeUsage(AttributeTargets.Module | AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Constructor
    | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Event | AttributeTargets.Interface, Inherited = false)]
internal sealed class SkipLocalsInitAttribute : Attribute;
