namespace CaelithasEngine.Core.Generation;

/// <summary>
/// How far one kind of generated content has arrived in a region, on one scale for every kind (ADR 0031,
/// docs/design/progressive-content.md): what tests and Scripted Runs wait on. The Frame never waits on it.
/// </summary>
/// <remarks>Each step includes the ones before it, so <c>readiness &gt;= Readiness.Visible</c> asks for Visible or
/// Settled.</remarks>
/// <example>
/// <code>
/// if (forest.Readiness &gt;= Readiness.Visible) { /* every placed tree shows itself or a Stand-in */ }
/// </code>
/// </example>
public enum Readiness
{
    /// <summary>Not even its Gameplay Output in reach exists yet.</summary>
    None = 0,

    /// <summary>Its Gameplay Output in reach exists, such as ground points, placements, skeletons, colliders or a Body Map.</summary>
    Placed = 1,

    /// <summary>Everything placed shows itself or a Stand-in, at least at its coarse rung.</summary>
    Visible = 2,

    /// <summary>Everything is at the rung and Detail Level its Views want, with Impostors baked.</summary>
    Settled = 3,
}
