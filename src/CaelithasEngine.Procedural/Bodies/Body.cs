using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>A generated Orbital Body in the game: what it is made from, how far it is, its ground and its place. From
/// <see cref="BodyList.Add"/>.</summary>
/// <remarks>It never changes into another body: <see cref="BodyList.Replace"/> puts a new one in its place. It belongs to its
/// list's thread. The maps and the ground in it are immutable, so any thread may read those.</remarks>
public sealed class Body
{
    private readonly FrameId _inertial;
    private readonly FrameId _frame;

    internal Body(BodyBake bake, in BodyRecipe recipe, BodyPlace? place, FrameId inertial, FrameId frame)
    {
        (Bake, Recipe, Place) = (bake, recipe, place);
        (_inertial, _frame) = (inertial, frame);
        Pressure = BodyNature.Of(bake.Recipe).Pressure;
    }

    /// <summary>What it is made from: what was asked for, or the nearest there is (<see cref="BodyReport.Made"/>). Light, days
    /// and seasons that come from its <see cref="Place"/> aren't in it, so it can be used again elsewhere;
    /// <see cref="BodyBake.Recipe"/> has them.</summary>
    public BodyRecipe Recipe { get; }

    /// <summary>Where it is; null for a body that was given no place.</summary>
    public BodyPlace? Place { get; }

    /// <summary>Its air's pressure at the ground, in bar: the Recipe's, or what follows from its mass, light and Seed.</summary>
    public double Pressure { get; }

    /// <summary>Its maps as they arrive, and how far they are. Null once it was removed.</summary>
    public BodyBake? Bake { get; private set; }

    /// <summary>Its exact ground, to be asked for Node by Node. Null until the coarse map is there, and once it was
    /// removed.</summary>
    public BodyGround? Ground { get; internal set; }

    /// <summary>How far it is for looking at; exact ground has an answer for each Node (<see cref="BodyGround.StateOf"/>).</summary>
    public Readiness Readiness => Bake?.Readiness ?? Readiness.None;

    /// <summary>Whether it is no longer in the list, because it was removed or replaced.</summary>
    public bool IsRemoved => Bake is null;

    /// <summary>The body that is to take its place, while that is being made.</summary>
    public Body? Replacement { get; internal set; }

    /// <summary>The frame that turns with its ground: what stands on it lies in there, and so does its centre, at 0.</summary>
    /// <exception cref="InvalidOperationException">It has no place.</exception>
    public FrameId Frame => Place is null ? throw NoPlace() : _frame;

    /// <summary>The frame that moves with it and doesn't turn, for a moon's orbit or a ship's.</summary>
    /// <exception cref="InvalidOperationException">It has no place.</exception>
    public FrameId InertialFrame => Place is null ? throw NoPlace() : _inertial;

    /// <summary>Lets go of everything large, in case the game keeps the handle.</summary>
    internal void Clear() => (Bake, Ground, Replacement) = (null, null, null);

    private static InvalidOperationException NoPlace() => new("This body was given no place, so it has no frames: name a BodyPlace in BodyList.Add.");
}
