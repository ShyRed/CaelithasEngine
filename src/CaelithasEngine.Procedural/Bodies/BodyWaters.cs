using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>A body's waters that come from the coarse map alone: its large rivers as curves, and where a river, a lake or a shore
/// lies.</summary>
/// <remarks>Made once for a body and then only read, from any thread.</remarks>
[Deterministic]
[GameplayOutput]
internal sealed class BodyWaters
{
    // By HeldWaters.IndexOf.
    private int[] _nodes = [];
    private readonly BodyGrid _grid;
    private readonly MapShape _shape;
    private readonly (Fbm Broad, Fbm Fine) _noise;

    /// <param name="recipe">What the body is made from.</param>
    /// <param name="grid">The whole body's fine cells.</param>
    /// <param name="shape">What its coarse map gives to all ground.</param>
    /// <param name="held">Its waters on fine cells.</param>
    /// <param name="share">The share of its hills that water makes (<see cref="RiverField.Share"/>).</param>
    /// <param name="lakes">Its lakes, where they have water in the ground.</param>
    public BodyWaters(in BodyRecipe recipe, BodyGrid grid, MapShape shape, HeldWaters held, double share, LakeField? lakes = null)
        : this(recipe, grid, shape, held, share)
    {
        foreach (var _ in Steps(recipe, share, new FineGround(shape, grid), lakes))
        {
        }
    }

    // Without its rivers yet.
    private BodyWaters(in BodyRecipe recipe, BodyGrid grid, MapShape shape, HeldWaters held, double share)
    {
        (Held, _grid, _shape, _noise) = (held, grid, shape, shape.Noise(0, RegionHeightStage.Held));
        Shape = new RiverShape(recipe.Seed, recipe.Radius, _grid.Size, HeightLimits.Of(new BodyInput(recipe)).Scale, shape.Strength, recipe.Rivers.Unevenness);
        Foot = new HillsFoot(shape, _grid, share);
        (LandAt, Rivers, Ends, LargeWater) = (null!, null!, null!, []);
    }

    /// <summary>Makes it in steps of up to some 50 ms, each when the next is asked for: null until the last, which gives it. The same as in one go.</summary>
    /// <param name="recipe">What the body is made from.</param>
    /// <param name="ground">Coarse ground on fine cells: the less of it is new to that one, the faster.</param>
    /// <param name="shape">As for the constructor.</param>
    /// <param name="grid">As for the constructor.</param>
    /// <param name="held">As for the constructor.</param>
    /// <param name="share">As for the constructor.</param>
    /// <param name="lakes">As for the constructor.</param>
    public static IEnumerable<BodyWaters?> InSteps(BodyRecipe recipe, FineGround ground, BodyGrid grid, MapShape shape, HeldWaters held, double share, LakeField? lakes)
    {
        var made = new BodyWaters(recipe, grid, shape, held, share);
        foreach (var isLast in made.Steps(recipe, share, ground, lakes))
        {
            yield return isLast ? made : null;
        }
    }

    // One after another, as each reads what those before have made. Whether it was the last.
    private IEnumerable<bool> Steps(BodyRecipe recipe, double share, FineGround ground, LakeField? lakes)
    {
        var (valley, water) = recipe.Narrowest;
        LargeWater = LargeRivers.WaterOf(Held);
        Rivers = LargeRivers.Of(Held, LargeWater, ground, _grid, Shape, Foot, valley);
        yield return false;

        LandAt = LandOf(recipe, _grid, _shape, share, lakes);
        OnLand = HasSea(recipe, share) ? Rivers.MeetSea(LandAt, IsSea) : 0;
        if (lakes is not null)
        {
            yield return false;

            // Those that come to a lake and those that leave one first: at its shore they aren't strangers.
            Rivers.MeetLakes(lakes.At, lakes.IsNear);
            var size = RiverField.SizeOf(recipe.Radius, _grid.Size);
            var gone = LakeField.GivenUp(Rivers, lakes.At, _grid, size, lakes.IsNear);
            yield return false;

            var ofBeds = lakes.Beds is null ? [] : LakeField.GivenUp(Rivers, lakes.At, _grid, size, lakes.Beds.IsNear, ofBeds: true);
            Lakes = lakes.Without(gone, ofBeds);
            Rivers.MeetLakes(Lakes.At, cell => lakes.IsNear(cell) && (LakeField.IsAnyNear(gone, cell, _grid) || LakeField.IsAnyNear(ofBeds, cell, _grid)));
        }

        _nodes = new int[Held.RiverCells];
        Array.Fill(_nodes, -1);
        for (var node = 0; node < Rivers.Nodes; node++)
        {
            if (Held.IndexOf(Rivers.CellOf(node)) is >= 0 and var index)
            {
                _nodes[index] = node;
            }
        }

        if (recipe.Rivers.Arms > 0)
        {
            yield return false;

            Arms = Rivers.Split(new RiverArms(recipe.Rivers.Arms, recipe.Rivers.GrainSize), node => Held.SlopeOf(Held.BlockOf(Rivers.CellOf(node)), recipe.Radius), node => IsFree(node, ground));
        }

        Ends = new RiverEnds(Rivers, recipe.Radius, least: water > valley ? RiverShape.DischargeOf(water) : 0);
        yield return true;
    }

    /// <summary>The ground without any river, in metres above the sea: what is sea stays sea where a river comes to it. Infinity where a lake has a say or
    /// the land keeps the sea out.</summary>
    public Func<double3, double> LandAt { get; private set; }

    /// <summary><see cref="LandAt"/> for a body whose waters aren't laid out yet.</summary>
    public static Func<double3, double> LandOf(in BodyRecipe recipe, BodyGrid grid, MapShape shape, double share, LakeField? lakes)
    {
        var land = new MapGround(shape, new RiverField(recipe.Seed, recipe.Radius, grid.Size, null, share, lakes, BodyNature.Of(recipe).OceanShare is not 0));
        return place => land.Height(place, 0, null, null, isSparse: true, grid: 0, out var water) is var height && water is { Lake: null, Sea: null } ? height : double.PositiveInfinity;
    }

    /// <summary>Whether a body's rivers can come to a sea in the ground.</summary>
    public static bool HasSea(in BodyRecipe recipe, double share) => BodyNature.Of(recipe).OceanShare is not 0 && share > 0;

    /// <summary>How many large rivers end on land, too far from the sea that they were to run into.</summary>
    public int OnLand { get; private set; }

    /// <summary>How many side arms large rivers have.</summary>
    public int Arms { get; private set; }

    // Whether no lake, no sea and no large river of another way is in the cells of a reach or beside them: an arm leads aside by less than a cell. The ground
    // remembers most of these cells from when the rivers were laid.
    private bool IsFree(int node, FineGround ground)
    {
        foreach (var at in (ReadOnlySpan<int>)[node, Rivers.DownOf(node)])
        {
            var cell = Rivers.CellOf(at);
            if (Lakes?.IsNear(cell) == true)
            {
                return false;
            }

            for (var slot = -1; slot < BodyGrid.Slots; slot++)
            {
                if ((slot < 0 ? cell : _grid.Neighbour(cell, slot)) is >= 0 and var other
                    && ((NodeIn(other) is >= 0 and var found && IsStranger(Rivers.RiverOf(found))) || Held.At(other, ground.At(other), out _) == Water.Sea))
                {
                    return false;
                }
            }
        }

        return true;

        // Its own side rivers end where they first touch it, or its arm.
        bool IsStranger(int river) => river != Rivers.RiverOf(node) && !(Rivers.Rivers[river].Joins is >= 0 and var joins && Rivers.RiverOf(joins) == Rivers.RiverOf(node));
    }

    /// <summary>Whether a fine cell is the sea's.</summary>
    public bool IsSea(int cell) => Held.At(cell, FineGround.At(_shape, _grid.Direction(cell), _noise.Broad, _noise.Fine), out _) == Water.Sea;

    /// <summary>The lakes with water in the ground that every region holds; null for none.</summary>
    public LakeField? Lakes { get; private set; }

    /// <summary>The waters on fine cells.</summary>
    public HeldWaters Held { get; }

    /// <summary>What its rivers come down to.</summary>
    public HillsFoot Foot { get; }

    /// <summary>How all the body's rivers look.</summary>
    public RiverShape Shape { get; }

    /// <summary>What leaves each cell a large river holds (<see cref="LargeRivers.WaterOf"/>), also those narrower than any the Recipe asks for.</summary>
    public long[] LargeWater { get; private set; }

    /// <summary>The large rivers, those of them that are as wide as the Recipe's smallest, and those of which it leaves a dry valley.</summary>
    public RiverNetwork Rivers { get; private set; }

    /// <summary>Where they end. Not found yet when this is made: whoever reads them calls <see cref="RiverEnds.Go"/> before.</summary>
    public RiverEnds Ends { get; private set; }

    /// <summary>The node of <see cref="Rivers"/> in a fine cell of a large river; −1 for none.</summary>
    public int NodeIn(int cell) => Held.IndexOf(cell) is >= 0 and var index ? _nodes[index] : -1;

    /// <summary>Whether a large river, a lake or the sea is in a place's fine cell or in one beside it, so that on dry ground a shore is
    /// near. What would change the ground there has to stay away or let the water through.</summary>
    /// <remarks>Some microseconds. It knows no smaller rivers and lakes: those are each Bake Region's. A river the ground holds counts, even one
    /// narrower than the Recipe's smallest.</remarks>
    /// <param name="direction">A unit direction.</param>
    /// <returns>The first of river, lake and sea that is there, <see cref="Water.None"/> where all is land.</returns>
    public Water Near(double3 direction)
    {
        var cell = _grid.CellAt(direction);
        var nearest = At(cell);
        for (var slot = 0; slot < BodyGrid.Slots && nearest != Water.River; slot++)
        {
            if (_grid.Neighbour(cell, slot) is >= 0 and var beside && At(beside) is not Water.None and var water)
            {
                nearest = nearest == Water.None || water < nearest ? water : nearest;
            }
        }

        return nearest;
    }

    // Ponds on a river's way count as lakes: it runs through them.
    private Water At(int cell)
    {
        var height = FineGround.At(_shape, _grid.Direction(cell), _noise.Broad, _noise.Fine);
        return Held.At(cell, height, out _) is not Water.None and var water ? water : height < 0 ? Water.Lake : Water.None;
    }
}
