namespace CaelithasEngine.Core.Entities;

/// <summary>A component with a stable <see cref="Entities.ComponentId"/>. Implemented by the source generator for <see cref="ComponentAttribute"/>; don't implement it by hand.</summary>
public interface IComponent
{
    /// <summary>The component's stable id, the same in every process and build.</summary>
    static abstract ComponentId ComponentId { get; }
}
