using System.Globalization;

namespace CaelithasEngine.Core.Entities;

/// <summary>The stable number of a component type, the same in every process, build and version, for saves and Replication.</summary>
/// <remarks>
/// Arch numbers component types by first use, so its own ids differ between processes (ADR 0005). This one is the
/// 32-bit FNV-1a hash of the UTF-8 key from <see cref="ComponentAttribute"/>, computed at compile time.
/// </remarks>
/// <param name="Value">The hash.</param>
/// <example>
/// <code>
/// var id = ComponentId.Of&lt;Health&gt;();
/// </code>
/// </example>
public readonly record struct ComponentId(uint Value)
{
    /// <summary>The stable id of <typeparamref name="T"/>, a struct marked <see cref="ComponentAttribute"/>.</summary>
    public static ComponentId Of<T>()
        where T : struct, IComponent => T.ComponentId;

    /// <summary>The id in hexadecimal, such as <c>0x1f2e3d4c</c>.</summary>
    public override string ToString() => "0x" + Value.ToString("x8", CultureInfo.InvariantCulture);
}
