namespace CaelithasEngine.Core.Entities;

/// <summary>Gives a component struct a stable <see cref="ComponentId"/>: the same number in every process, build and version.</summary>
/// <remarks>
/// A source generator in Core's package makes the struct implement <see cref="IComponent"/>, so it must be
/// <c>partial</c>, and so must any type it is nested in. The id is a hash of the key: the type's full name, or the
/// <see cref="Key"/> given here. Give a key before renaming or moving a component that saves or Replication already
/// use, so its id stays the same. Two components with one id fail the build (<c>CE0007</c>).
/// </remarks>
/// <example>
/// <code>
/// [Component]
/// public partial record struct Health(int Value);
///
/// [Component("MyGame.Combat.Health")] // renamed from Health; keeps its id
/// public partial record struct HitPoints(int Value);
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
public sealed class ComponentAttribute : Attribute
{
    /// <summary>Uses the type's full name, such as <c>MyGame.Combat.Health</c>, as the key.</summary>
    public ComponentAttribute()
    {
    }

    /// <summary>Uses <paramref name="key"/> as the key, so the id survives renaming or moving the type.</summary>
    public ComponentAttribute(string key) => Key = key;

    /// <summary>The key the id is hashed from, or <see langword="null"/> for the type's full name.</summary>
    public string? Key { get; }
}
