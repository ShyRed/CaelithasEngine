using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Tests.Meshes;
using CaelithasEngine.Procedural.Vessels;

namespace CaelithasEngine.Procedural.Tests.Vessels;

/// <summary>Clay vessels: hollow, uneven, and standing where they are put.</summary>
public sealed class VesselGeneratorTests
{
    private static readonly VesselGenerator Generator = new();

    // Unlike vessels: a jug with a narrow neck and a handle, a wide bowl, and a storage pot of a game's own with two handles. Each is closed in
    // every Detail Level and within its budget, stands level on the ground, and has a real hollow: it weighs what its wall does. Its collider
    // and mass are Gameplay Output, the same bits on every OS (ADR 0029).
    [Theory]
    [InlineData("jug", 0.26f, 1.2, 1.8, "993c9876c357db5d3f497292cf619663")]
    [InlineData("bowl", 0.095f, 0.8, 1.4, "fb05eed0100da000e1e059f916709e99")]
    [InlineData("pot", 0.5f, 7, 13, "1b565c247eddad4df4e215700fadfe05")]
    public void Unlike_vessels_are_hollow_and_closed(string kind, float height, double light, double heavy, string collider)
    {
        var vessel = Generator.Generate(Recipe(kind), new GenContext(new GenScratch(16 << 20)));
        for (var n = 0; n < MeshBundle.LevelCount; n++)
        {
            Assert.InRange(vessel.Levels[n].Triangles, VesselGenerator.Budgets.Of(n) / 2, VesselGenerator.Budgets.Of(n));
            ClosedMesh.Check(vessel.Levels[n], $"{kind}, level {n}");
        }

        Assert.InRange(vessel.BoundsMin.Y, -0.002f, 0.002f);
        Assert.InRange(vessel.BoundsMax.Y, 0.96f * height, 1.12f * height);
        Assert.InRange(vessel.Physics.Mass, light, heavy);
        using var hash = new GoldenHash();
        Assert.Equal(collider, hash.Add(vessel.Physics.Mass).Add<Vector3>([vessel.Physics.CentreOfMass]).Add(vessel.Physics.Hulls[0].Points).ToString());
    }

    // A dent moves both sides of the wall alike: it changes the form and hardly the clay.
    [Fact]
    [Trait("Category", "Slow")]
    public void A_dent_leaves_the_wall_as_thick_as_it_was()
    {
        var round = Generator.Generate(Recipe("jug") with { Dent = 0, Uneven = 0 }, new GenContext(new GenScratch(16 << 20)));
        var dented = Generator.Generate(Recipe("jug") with { Dent = 0.015f, Uneven = 0 }, new GenContext(new GenScratch(16 << 20)));
        Assert.Equal(round.Physics.Mass, dented.Physics.Mass, 0.03 * round.Physics.Mass);
        var (moved, before) = (0f, round.Levels[0].Vertices.ToArray());
        foreach (ref readonly var vertex in dented.Levels[0].Vertices)
        {
            var at = vertex.Position;
            moved = Math.Max(moved, at.Y is > 0.05f and < 0.12f && (at.X * at.X) + (at.Z * at.Z) > 0.005f ? before.Min(v => Vector3.Distance(v.Position, at)) : 0);
        }

        Assert.InRange(moved, 0.006f, 0.02f);
    }

    [Theory]
    [InlineData("line", "Each lies higher than the one before")]
    [InlineData("wall", "needs a Wall of")]
    [InlineData("hollow", "leaves this vessel no hollow")]
    [InlineData("handle", "A handle leaves the wall below the rim")]
    public void What_is_no_vessel_is_refused(string what, string message)
    {
        var bowl = VesselRecipe.Bowl(Seed.From(1));
        var recipe = what switch
        {
            "line" => bowl with { Line = [new(0, 0.05f), new(0.05f, 0.1f), new(0.04f, 0.1f), new(0.1f, 0.1f)] },
            "wall" => bowl with { Wall = 0.0005f },
            "hollow" => new VesselRecipe(Seed.From(1), [new(0, 0.02f), new(0.05f, 0.02f), new(0.1f, 0.02f), new(0.15f, 0.02f)]) { Wall = 0.019f, Floor = 0.07f },
            _ => bowl with { Handles = [new VesselHandle(0.2f, 0.3f, 0.05f, 0.15f, 0.01f, 0.02f)] },
        };
        Assert.Contains(message, Assert.ThrowsAny<ArgumentException>(() => Generator.Generate(recipe, new GenContext(new GenScratch(16 << 20)))).Message, StringComparison.Ordinal);
    }

    private static VesselRecipe Recipe(string kind) => kind switch
    {
        "jug" => VesselRecipe.Jug(Seed.From(1)),
        "bowl" => VesselRecipe.Bowl(Seed.From(3)),
        _ => new VesselRecipe(Seed.From(4), [new(0, 0.09f), new(0.05f, 0.12f), new(0.18f, 0.18f), new(0.32f, 0.19f), new(0.43f, 0.14f), new(0.47f, 0.11f), new(0.5f, 0.125f)])
        {
            Wall = 0.012f, Floor = 0.02f, Clay = new(0.2f, 0.12f, 0.08f),
            Handles = [new VesselHandle(0.42f, 0.44f, 0.3f, 0.22f, 0.02f, 0.03f), new VesselHandle(0.42f, 0.44f, 0.3f, 0.22f, 0.02f, 0.03f, MathF.PI)],
        },
    };
}
