using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What <see cref="SurfaceClassStage"/> reads besides the maps.</summary>
/// <param name="Table">The kinds of ground. All of it is in the key, the default table too.</param>
/// <param name="Lapse">Colder by this with each metre of height.</param>
/// <param name="Pressure">In bar.</param>
/// <param name="Beds">How far over a dry basin's water its flat bed reaches, in metres; 0 where the ground has no beds.</param>
/// <param name="Ice">The ice on its water that is ground.</param>
internal readonly record struct SurfaceClassParameters(SurfaceClasses Table, double Lapse, double Pressure, double Beds, LastingIce Ice) : IRecipe
{
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Lapse);
        writer.Write(Pressure);
        writer.Write(Beds);
        Ice.Write(ref writer);
        Table.Write(ref writer);
    }
}

/// <summary>The Bake's last stage: layer <c>class</c>, the row of the Recipe's <see cref="SurfaceClasses"/> that covers each cell.</summary>
/// <remarks>
/// <para>
/// Nothing in the Bake reads it, so another table remakes this stage alone. Bake Regions don't either: exact ground asks the same
/// table about its own places.
/// </para>
/// <para>
/// A hollow counts as a lake only where rain falls. The routing finds as many on dry worlds, and there they are half of the land.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class SurfaceClassStage : BodyStage<SurfaceClassParameters>
{
    /// <summary>The layer of rows, or <see cref="NoClass"/>. A body with an empty table has none.</summary>
    public const string Layer = "class";

    /// <summary>In <see cref="Layer"/>: no row fits.</summary>
    public const byte NoClass = 255;

    public override string Id => "body-surface-classes";

    // Bump it when what a row is asked changes, and with every change of the default table: a Recipe that names none doesn't show it.
    public override int Version => 14;

    protected override SurfaceClassParameters Read(BodyInput body) => new(
        body.Recipe.SurfaceClasses, body.Nature.Lapse, body.Nature.Pressure, body.Recipe.Lakes is { HaveWater: true, WetTimes: > 1 } ? DryBasins.Filled * HeightLimits.Of(body).Scale : 0, body.Recipe.Ice);

    protected override BodyMap Run(SurfaceClassParameters parameters, BodyStageInput input, GenContext context)
    {
        var (grid, before) = (input.Grid, input.Before);
        if (parameters.Table.Count == 0)
        {
            return new BodyMap(grid);
        }

        var (height, rain, lake) = (before.Layer<float>(HeightStage.Layer), before.Layer<float>(RainStage.Rain), before.Layer<int>(DrainageStage.Lake));
        var (mean, cosine, sine) = (before.Layer<float>(ClimateStage.Temperature), before.Layer<float>(ClimateStage.Cosine), before.Layer<float>(ClimateStage.Sine));
        var (young, level) = (before.Find<byte>(Volcanoes.Young), before.Find<float>(LakeStage.Level));
        var rows = new byte[grid.Count];
        context.For(grid.Count, 4096, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                double ground = height[cell];

                // A hollow without rain is no lake. And of a dry basin's bed this may lie above today's water: that is its floor as far up as the ground has
                // one, and beyond land like any other.
                var isIn = lake[cell] >= 0 && rain[cell] > 0;
                var isWet = isIn && !(level is not null && ground > level[cell]);
                var isBed = isWet || (isIn && ground < level![cell] + parameters.Beds);
                var (c, s) = ((double)cosine[cell], (double)sine[cell]);
                var swing = Math.Sqrt((c * c) + (s * s));
                var isSea = ground < 0 && !isWet && !isBed;
                var stands = isSea ? 0 : level is not null && isWet ? level[cell] : ground;
                var isIce = (isWet || isSea) && parameters.Ice.Growth > 0 && parameters.Ice.ThicknessAt(mean[cell] - LiquidKind.Water.FreezingPoint - (parameters.Lapse * Math.Max(0, stands)), swing) >= parameters.Ice.Thinnest;
                var row = parameters.Table.At(new SurfacePlace(
                    Math.Max(BodyClimate.Least, mean[cell] - (parameters.Lapse * Math.Max(0, ground))),
                    swing,
                    rain[cell],
                    ground,
                    parameters.Pressure,
                    young is null ? 0 : young[cell] / 255.0,
                    isIce ? SurfaceLiquid.Ice : isWet ? SurfaceLiquid.Lake : isSea ? SurfaceLiquid.Sea : SurfaceLiquid.None,
                    lakeBed: isBed ? 1 : double.NaN));
                rows[cell] = row < 0 ? NoClass : (byte)row;
            }
        });
        return new BodyMap(grid, [new BodyLayer<byte>(Layer, rows)]);
    }
}
