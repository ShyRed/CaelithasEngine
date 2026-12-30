using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Structures;
using CaelithasEngine.Procedural.Vessels;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms;

/// <summary>
/// The ruined watchtower beyond the field wall: one corner still stands 11 m high, the one opposite has come down, and in
/// the lee of the high one is a place for a campfire (docs/design/structures.md). Its place was chosen by the maintainer
/// among those a search found, on gentle ground clear of trees, shrubs and rocks; <c>HomeTowerTests</c> holds it to that.
/// </summary>
/// <param name="Seed">Picks its stones and where it breaks off.</param>
/// <param name="Ahead">Metres from the start to its middle.</param>
/// <param name="Azimuth">Where the middle lies from there, in degrees clockwise from north.</param>
/// <param name="Turn">The way along its door's wall, in degrees clockwise from the line of sight.</param>
[Deterministic]
public readonly record struct HomeTower(Seed Seed, double Ahead, double Azimuth, double Turn)
{
    /// <summary>The steepest ground it stands on, from side to side, as metres per metre.</summary>
    public const double Steepest = 0.27;

    /// <summary>How far trees, shrubs and rocks keep from its walls and its mound, in metres past their own size.</summary>
    public const double Clear = 1.5;

    // Half its sides, and the ground's grid about it: far enough for the mound.
    private const float HalfLength = 4.25f;
    private const float HalfWidth = 3.25f;
    private const int GroundSide = 25;

    // Trodden ground is drawn up to a centimetre above the exact one, and the jug's foot is two high.
    private const double AboveGround = 0.004;

    /// <summary>The sample's tower.</summary>
    public static HomeTower Sample { get; } = new(Seed.From(3), Ahead: 76, Azimuth: 54.3, Turn: -75);

    /// <summary>The tower on its ground.</summary>
    /// <param name="ground">The home's exact ground.</param>
    /// <param name="start">The start's direction from the body's centre.</param>
    /// <returns>Its Recipe, its axes, the campfire's place and what the grass does about it.</returns>
    public HomeTowerPlace On(ISurface ground, double3 start)
    {
        var site = HomeSite.On(ground, start, Ahead, Azimuth, Turn);

        // The mirror image of the starting tower: the door's wall towards the start, its door on the left, the fallen corner
        // on the right and the high one behind on the left.
        ImmutableArray<BuildingCorner> corners =
            [new(new Vector2(HalfLength, -HalfWidth)), new(new Vector2(-HalfLength, -HalfWidth)), new(new Vector2(-HalfLength, HalfWidth)), new(new Vector2(HalfLength, HalfWidth))];
        var whole = StoneBuildings.Watchtower(Seed) with { Corners = corners, Height = 11.8f };

        // The door a little further in than there, so that who comes from the start sees the fire through it.
        var door = whole.Openings[0] with { Along = 2.9f };

        // The floor lies level with the ground before the door.
        site = site with { Origin = site.Origin + (site.Y * Height(HalfLength - door.Along, -HalfWidth - 0.4)) };
        var heights = ImmutableArray.CreateBuilder<float>(GroundSide * GroundSide);
        var lowest = 0f;
        for (var i = 0; i < GroundSide * GroundSide; i++)
        {
            var (x, z) = ((i % GroundSide) - (GroundSide / 2), (i / GroundSide) - (GroundSide / 2));
            var height = (float)Height(x, z);
            heights.Add(height);
            lowest = Math.Abs(x) <= HalfLength + 1 && Math.Abs(z) <= HalfWidth + 1 ? Math.Min(lowest, height) : lowest;
        }

        var recipe = whole with
        {
            Openings = whole.Openings.SetItem(0, door),
            Footing = Math.Clamp(0.4f - lowest, 0.6f, 3),
            Ground = new BuildingGround(1, heights.MoveToImmutable()),

            // Down to a man's height and a half from the fallen corner on, and there to the ground, under its own rubble.
            Ruin = new StoneRuin([new StoneBreach(1, 0, 34, 2.8f), new StoneBreach(1, 0, 9, 0)]) { Wear = 1.2f },
            Growth = new StoneGrowth(Lichen: 0.45f, Moss: 0.4f, Turf: 0.75f),
        };

        var strips = ImmutableArray.CreateBuilder<GrassStrip>(corners.Length + 3);
        for (var i = 0; i < corners.Length; i++)
        {
            // Under the middle of each wall; nobody mows beside it.
            var (a, b) = (Within(corners[i].Position), Within(corners[(i + 1) % corners.Length].Position));
            strips.Add(new GrassStrip(site.Ground(ground, a.X, a.Y), site.Ground(ground, b.X, b.Y), (recipe.Thickness * 0.5f) + 0.05f, 0.3f) { Verge = 0.8f, VergeHeight = 1.3f });
        }

        // Trodden and burnt about the fire. Flowers keep to the field's texels, not to the ramp between them, so they come up to 0.6 m into the
        // bare ground: it is that much wider than the bed of coals.
        var fire = new Vector2(2, 0.4f);
        strips.Add(new GrassStrip(site.Ground(ground, fire.X - 0.2, fire.Y), site.Ground(ground, fire.X + 0.2, fire.Y), 1.15f, 0.5f));
        // Within reach of who sits at the fire, by the back wall; in sight from the door.
        var jug = new Vector2(0.9f, 1.5f);
        strips.Add(new GrassStrip(site.Ground(ground, jug.X - 0.1, jug.Y), site.Ground(ground, jug.X + 0.1, jug.Y), 0.25f, 0.3f));

        // Beside it, behind the fire, a bench along the wall: a plank on two logs, which lie where the ground carries them. On the jug's other side
        // stones have fallen.
        var bench = new Vector2(1.79f, 1.42f);
        strips.Add(new GrassStrip(site.Ground(ground, bench.X - 0.5, bench.Y - 0.05), site.Ground(ground, bench.X + 0.5, bench.Y - 0.05), 0.42f, 0.3f));
        return new HomeTowerPlace(
            recipe, site, site.Ground(ground, fire.X, fire.Y), site.Ground(ground, jug.X, jug.Y) + (site.Y * AboveGround), HomeBench.On(ground, site, bench), strips.MoveToImmutable());

        double Height(double x, double z) => double3.Dot(site.Ground(ground, x, z) - site.Origin, site.Y);

        Vector2 Within(Vector2 corner) => new(corner.X - (Math.Sign(corner.X) * whole.Thickness * 0.5f), corner.Y - (Math.Sign(corner.Y) * whole.Thickness * 0.5f));
    }
}

/// <summary>A <see cref="HomeTower"/> on its ground.</summary>
/// <param name="Recipe">The tower, in the site's axes.</param>
/// <param name="Site">Its axes, their origin on its floor.</param>
/// <param name="Fire">The ground in the lee of the high corner, where a campfire goes, in metres from the body's centre.</param>
/// <param name="Jug">The ground by the back wall where a clay jug stands, near the fire.</param>
/// <param name="Bench">The bench beside it.</param>
/// <param name="Strips">The ground under its walls, about the fire, under the jug and the bench, for the grass.</param>
public sealed record HomeTowerPlace(StoneBuildingRecipe Recipe, HomeSite Site, double3 Fire, double3 Jug, HomeBench Bench, ImmutableArray<GrassStrip> Strips)
{
    /// <summary>The jug that stands there, its handle towards who comes through the door.</summary>
    public static VesselRecipe Vessel => VesselRecipe.Jug(Seed.From(1)) with { Handles = [VesselRecipe.Jug(Seed.From(1)).Handles[0] with { Turn = 0.9f }] };

    /// <summary>The tower's axes with their origin at the top of a banner's mast, in the corner that still stands high.</summary>
    /// <param name="banner">The banner.</param>
    public HomeSite BannerSite(HomeBanner banner)
    {
        var at = banner.Top(Recipe.Corners[3].Position, Recipe.Thickness);
        return Site with { Origin = Site.Origin + (Site.X * at.X) + (Site.Y * at.Y) + (Site.Z * at.Z) };
    }
}
