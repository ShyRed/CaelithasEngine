using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Helms;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Staffs;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms;

/// <summary>A guard before the ruined tower's door, and a comrade's iron hat on the bench by its fire (docs/design/humans.md, docs/design/helms.md).</summary>
/// <param name="Feet">Where they stand, on the ground, in metres from the body's centre.</param>
/// <param name="Heading">Which way they face: whoever comes from the start.</param>
/// <param name="HatAt">The hat's axes: its own origin, y up from the plank.</param>
/// <param name="Strips">The ground trodden where a guard stands and goes in and out, for the grass.</param>
public sealed record HomeGuard(double3 Feet, double3 Heading, HomeSite HatAt, ImmutableArray<GrassStrip> Strips)
{
    // Beside the door towards the corner that still stands, a pace before the wall: off the line from the start through the door to the fire.
    private const double Along = 2.75;
    private const double Before = 4.45;

    // The middle of the tower's door, along its wall.
    private const double Door = 1.35;

    // How far from the bench's middle the hat lies, towards the fire's side.
    private const double HatAside = 0.36;

    /// <summary>The material slot of the collar: the guard's own, after cloth, eyes and leather. It is made for <c>MaterialTemplate.Quilted</c>.</summary>
    public const uint Quilted = 3;

    /// <summary>A collar of quilted linen that stands up into the helm and lies on the shoulders.</summary>
    [VisualOutput]
    public static LooseGarment Collar { get; } = Garment.Cape with
    {
        Name = "quilted collar", Colour = new(0.33f, 0.29f, 0.225f), Material = Quilted,
        Wraps =
        [
            Garment.Cape.Wraps[0] with
            {
                To = 0.76f, Level = 0.72f, FoldCount = 5, Uneven = 0.004f, LinedFrom = 0.55f, Grid = (12, 64),
                Stops = [new(-0.12f, 0.014f), new(0.12f, 0.016f), new(0.45f, 0.015f), new(0.63f, 0.017f, 0.003f), new(0.76f, 0.02f, 0.006f)],
            },
        ],
    };

    /// <summary>Who stands guard: taller and broader than the traveller.</summary>
    public static HumanRecipe Person { get; } = HumanRecipe.From(height: 1.84f, Seed.From(11)) with { Male = 1, Muscle = 0.72f, Weight = 0.55f, Shoulders = 1.04f };

    /// <summary>The helm, before it is fitted to their head.</summary>
    [VisualOutput]
    public static HelmRecipe Helm => HelmRecipe.Guard(Seed.From(5));

    /// <summary>The spear in their right hand.</summary>
    [VisualOutput]
    public static StaffRecipe Spear => StaffRecipe.Spear(Seed.From(7));

    /// <summary>The hat on the bench.</summary>
    [VisualOutput]
    public static HelmRecipe Hat => HelmRecipe.KettleHat(Seed.From(6));

    /// <summary>What they wear: a tunic of red wool with a leather belt, boots and gloves, and a quilted collar on which the helm sits.</summary>
    /// <param name="human">Their bones, for the helm's size.</param>
    [VisualOutput]
    public static HumanLook Look(Human human)
    {
        ArgumentNullException.ThrowIfNull(human);
        var red = new Vector3(0.19f, 0.032f, 0.022f);
        return new HumanLook
        {
            Wears =
            [
                Garment.Shirt with { Colour = new(0.27f, 0.24f, 0.18f), Covers = [.. Garment.Shirt.Covers, new(HumanoidBones.Neck), new(HumanoidBones.Head, To: 0.45f)] }, Garment.Hose with { Colour = new(0.05f, 0.05f, 0.055f) }, Garment.Boots, Garment.Gloves,
                Garment.Tunic with { Colour = red }, Collar,
            ],
            Helm = Helm.Fitting(human.Skeleton, human.Names),
        };
    }

    /// <summary>Guard and hat at the tower.</summary>
    /// <param name="ground">The home's exact ground.</param>
    /// <param name="tower">The tower on it.</param>
    [Deterministic]
    public static HomeGuard On(ISurface ground, HomeTowerPlace tower)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(tower);
        var site = tower.Site;
        var (seat, half) = (tower.Bench.SeatAt, tower.Bench.Seat.Thickness / 2);
        return new HomeGuard(
            site.Ground(ground, Along, -Before), site.Z * -1, seat with { Origin = seat.Origin + (seat.X * HatAside) + (seat.Y * (half + Hat.Foot)) },
            [
                // Trodden about them, along the wall to the door, and out of it the way everybody comes.
                Trodden(Along - 0.3, -Before - 0.3, Along + 0.3, -Before - 0.3, 0.8f, 1.1f), Trodden(Along, -Before - 0.6, Along - 0.4, -Before - 3.5, 0.55f, 1.2f), Trodden(Door, -Before + 0.2, Along, -Before + 0.2, 0.55f, 0.8f), Trodden(Door, -Before + 0.5, Door - 0.6, -Before - 5.5, 0.4f, 1.2f),
            ]);

        GrassStrip Trodden(double x, double z, double toX, double toZ, float halfWidth, float fade) => new(site.Ground(ground, x, z), site.Ground(ground, toX, toZ), halfWidth, fade);
    }
}
