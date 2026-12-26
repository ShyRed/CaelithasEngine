using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Bodies;

namespace CaelithasEngine.Rendering.Bodies;

/// <summary>Draws the bodies of <c>game.Bodies</c>. Added by <see cref="BodyDrawingFeatures.UseBodyDrawing"/>.</summary>
public sealed class BodyDrawingFeature : Feature
{
    /// <inheritdoc/>
    public override string UseCall => "UseBodyDrawing()";

    /// <inheritdoc/>
    public override ProcessRoles Roles => ProcessRoles.Client;

    /// <inheritdoc/>
    protected override void Validate(FeatureCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        check.Require<BodiesFeature>("UseBodies()");
        check.Require<RenderingFeature>("UseRendering()");
    }

    /// <inheritdoc/>
    protected override void Start(GameContext game)
    {
        ArgumentNullException.ThrowIfNull(game);
        var drawing = new BodyDrawing(game.Rendering, game.Bodies);
        game.Rendering.Bodies = drawing;
        game.Services.Add(drawing);
    }
}

/// <summary>The <c>Use…</c> call for drawing generated bodies.</summary>
public static class BodyDrawingFeatures
{
    /// <summary>Has the renderer draw the body of <c>game.Bodies</c> that the first View is at, by itself. Without this call a
    /// game draws bodies its own way.</summary>
    /// <example>
    /// <code>
    /// builder.UseBodies().UseRendering().UseBodyDrawing();
    /// // later, in a Feature:
    /// game.BodyDrawing.Look = body => BodyLook.Of(body) with { Material = rock };
    /// game.Bodies.Add(new BodyRecipe { Seed = Seed.From(42) }, place);
    /// </code>
    /// </example>
    public static EngineAppBuilder UseBodyDrawing(this EngineAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Use(new BodyDrawingFeature());
    }
}

/// <summary>The drawing of generated bodies on the <see cref="GameContext"/>.</summary>
public static class BodyDrawingServices
{
    extension(GameContext game)
    {
        /// <summary>What draws the generated Orbital Bodies. Get it in a Feature's <c>Start</c> and keep it.</summary>
        /// <exception cref="InvalidOperationException">The app doesn't use the Feature.</exception>
        public BodyDrawing BodyDrawing => game.Services.TryGet<BodyDrawing>(out var drawing)
            ? drawing
            : throw new InvalidOperationException("The app draws no generated bodies. Call builder.UseBodyDrawing(), and require BodyDrawingFeature in Validate.");
    }
}
