using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Structures;

namespace CaelithasEngine.Procedural.Tests.Structures;

public sealed class StoneBuildingGeneratorTests
{
    private const int Scratch = 16 << 20; // the Generation Scheduler's default

    // The colliders are Gameplay Output, pinned on every OS (ADR 0029): they come from the ground plan, the openings and the
    // line up to which the walls stand. The stones and the meshes are Visual Output: the same twice.
    [Fact]
    public void Ruin_FixedSeed_CollidersArePinnedAndMeshesArePure()
    {
        GoldenTest.Check(new StoneBuildingGenerator(), Ruined(StoneBuildings.Watchtower(Seed.From(7))), version: 2, "50d39c4ca21e7461f21bb2861c522130", (building, golden) =>
        {
            foreach (var panel in building.Panels)
            {
                golden.Add<Vector3>([panel.Origin]).Add(panel.Mesh.Physics.Boxes);
                foreach (var hull in panel.Mesh.Physics.Hulls)
                {
                    golden.Add(hull.Points);
                }
            }
        }, Scratch);
        GoldenTest.CheckPure(new StoneBuildingGenerator(), Ruined(StoneBuildings.Cottage(Seed.From(7))), (building, golden) =>
        {
            foreach (var panel in building.Panels)
            {
                foreach (var level in panel.Mesh.Levels)
                {
                    golden.Add(level.Vertices).Add(level.Indices);
                }
            }
        }, Scratch);
    }

    // A whole building of either kind, on every Seed: its faces are full up to their tops, no joint runs up through more
    // than two courses, corner stones are long and short in turn, and its doors and windows are open.
    [Theory]
    [InlineData("tower", 1)]
    [InlineData("tower", 2)]
    [InlineData("cottage", 1)]
    [InlineData("cottage", 2)]
    public void WholeBuilding_IsLaidAsAMasonWould(string kind, ulong seed)
    {
        var recipe = kind == "tower" ? StoneBuildings.Watchtower(Seed.From(seed)) : StoneBuildings.Cottage(Seed.From(seed));
        var building = Generate(recipe);

        Assert.DoesNotContain(building.Stones, s => s.Kind is BuildingStoneKind.Core or BuildingStoneKind.Fallen);
        for (var wall = 0; wall < 4; wall++)
        {
            var outside = building.Stones.Where(s => s.Wall == wall && s.Side == 1).ToArray();
            var face = outside.Where(s => s.Kind == BuildingStoneKind.Face).ToArray();
            Assert.All(face, s => Assert.InRange(s.To - s.From, 0.05f, 1.6f));
            Assert.All(face, s => Assert.InRange(s.Top - s.Bottom, 0.03f, 0.6f));
            Assert.All(face, s => Assert.True(Joint(face, s) <= 0.95f, $"A joint at {s.To} m runs up {Joint(face, s)} m."));

            // Every fourth of a metre of the face has its stone, or an opening.
            var (length, bare) = (wall % 2 == 0 ? recipe.Corners[1].Position.X * 2 : recipe.Corners[2].Position.Y * 2, 0);
            for (var along = 0.7f; along < length - 0.7f; along += 0.25f)
            {
                for (var height = 0.1f; height < recipe.Height - 0.3f; height += 0.25f)
                {
                    var stands = outside.Any(s => s.From <= along && s.To >= along && s.Bottom <= height && s.Top >= height);
                    var opens = recipe.Openings.Any(o => o.Wall == wall && o.Depth == 0 && Math.Abs(o.Along - along) < (o.Width * 0.5f) + 0.1f && height > o.Sill - 0.3f && height < o.Sill + o.Height + 0.45f);
                    bare += stands || opens ? 0 : 1;
                }
            }

            Assert.InRange(bare, 0, 2);
            var corners = outside.Where(s => s.Kind == BuildingStoneKind.Corner && s.From == 0).OrderBy(s => s.Bottom).ToArray();

            // The top is closed between its slabs, to the end of a gable too.
            foreach (var along in (float[])[0.3f, length * 0.5f, length - 0.3f])
            {
                var at = Outside(recipe, wall, along, 0.3f);
                Assert.Contains(Triangles(building, StoneBuildingSlots.Core), t => t.Normal.Y > 0.5f && Over(t, at) && MathF.Abs(t.A.Y - Top(recipe, wall, along)) < 0.5f);
            }

            Assert.All(corners.Zip(corners.Skip(1)), pair => Assert.InRange(Math.Max(pair.First.To, pair.Second.To) / Math.Min(pair.First.To, pair.Second.To), 1.5f, 2.6f));
        }

        foreach (var opening in recipe.Openings.Where(o => o.Depth == 0))
        {
            var middle = Through(recipe, opening);
            Assert.False(Collides(building, middle), $"The opening in wall {opening.Wall} at {opening.Along} m has a collider in it.");
            Assert.True(Collides(building, middle + new Vector3(0, (opening.Height * 0.5f) + 0.15f, 0)), "Nothing stands above the opening.");
            Assert.DoesNotContain(building.Stones, s => s.Wall == opening.Wall && s.Side == 1 && s.Kind != BuildingStoneKind.Slab
                && s.From < opening.Along && s.To > opening.Along && s.Bottom < middle.Y && s.Top > middle.Y);
        }

        // How far up the joint at a stone's end goes on, stone over stone.
        static float Joint(BuildingStone[] face, BuildingStone stone)
        {
            var top = stone.Top;
            while (face.FirstOrDefault(s => MathF.Abs(s.To - stone.To) < 0.015f && s.Bottom >= top - 0.03f && s.Bottom < top + 0.03f) is { Top: > 0 } next && next.Top > top)
            {
                top = next.Top;
            }

            return top - stone.Bottom;
        }
    }

    // Ruin takes away and never moves: what still stands stood there before, nothing of the faces is higher than the
    // colliders, and one can walk in through the breach. What grows on it changes neither a stone nor a collider.
    [Fact]
    public void Ruin_TakesStonesAwayAndLeavesTheRest()
    {
        var whole = StoneBuildings.Watchtower(Seed.From(5)) with { Footing = 1.4f };
        var ruin = Ruined(whole) with { Growth = null };
        var (built, left) = (Generate(whole), Generate(ruin));

        var faces = left.Stones.Where(s => s is { Kind: BuildingStoneKind.Face, Side: not 0 }).ToArray();
        Assert.InRange(faces.Length, built.Stones.Count(s => s.Kind == BuildingStoneKind.Face) / 5, built.Stones.Count(s => s.Kind == BuildingStoneKind.Face) * 4 / 5);
        Assert.Contains(left.Stones, s => s.Kind == BuildingStoneKind.Core);
        Assert.Contains(left.Stones, s => s.Kind == BuildingStoneKind.Fallen);
        Assert.All(faces, s => Assert.True(s.Top <= 1.3f || Highest(left, ruin, s) >= s.Top - 0.11f, $"A stone at {s.Top} m stands over a collider {Highest(left, ruin, s)} m high."));

        // All but a few: a stone rises into the next course only where that one still stands.
        var before = built.Stones.Select(s => (s.Kind, s.Wall, s.Side, s.From, s.To, s.Bottom, s.Top)).ToHashSet();
        Assert.InRange(faces.Count(s => !before.Contains((s.Kind, s.Wall, s.Side, s.From, s.To, s.Bottom, s.Top))), 0, faces.Length / 50);

        // No stone hangs over an opening that has lost its lintel.
        Assert.All(ruin.Openings.Where(o => o.Depth == 0), o => Assert.True(
            !faces.Any(s => s.Wall == o.Wall && s.Side == 1 && s.From < o.Along && s.To > o.Along && s.Bottom > o.Sill + o.Height - 0.1f)
            || left.Stones.Any(s => s.Wall == o.Wall && s.Side == 1 && s.Kind == BuildingStoneKind.Lintel && s.From < o.Along && s.To > o.Along && s.Bottom > o.Sill), $"Stones hang over the opening in wall {o.Wall} at {o.Along} m."));

        // In the breach's middle the walls are 1 m high; a figure's chest is free there, and at the far corner it isn't.
        Assert.False(Collides(left, new Vector3(3.5f, 2.4f, 2.5f)));
        Assert.True(Collides(left, new Vector3(-3.5f, 2.4f, -2.5f)));

        var grown = Generate(Ruined(whole));
        Assert.Equal(left.Panels.Length, grown.Panels.Length);
        Assert.Equal(faces, grown.Stones.Where(s => s is { Kind: BuildingStoneKind.Face, Side: not 0 }));
        Assert.All(left.Panels.Zip(grown.Panels), pair => Assert.True(pair.First.Mesh.Physics.Boxes.SequenceEqual(pair.Second.Mesh.Physics.Boxes)));
        Assert.All(left.Panels, p => Assert.All(p.Mesh.Levels.ToArray(), l => Assert.All(l.Vertices.ToArray(), v => Assert.Equal(0u, v.Color & 0xFF0000FF))));
        Assert.Contains(grown.Panels, p => p.Mesh.Levels[0].Submeshes.ToArray().Any(s => s.Material == StoneBuildingSlots.Turf));
    }

    // A wall that has come down over or beside an opening leaves it open, whichever Seed broke it and however much of it still lies
    // there: no lime, sod or stone lies across a door or a window, and a person walks in and out through every door.
    [Theory]
    [InlineData("tower", 4, 1.4f, 1, 1)]
    [InlineData("tower", 4, 1.4f, 0.3f, 2)]
    [InlineData("tower", 4, 1.4f, 0.3f, 3)]
    [InlineData("cottage", 4, 0.6f, 1, 1)]
    [InlineData("cottage", 4, 0.6f, 0.3f, 2)]
    [InlineData("cottage", 4, 0.6f, 0.3f, 3)]
    [InlineData("cottage", 4, 1.4f, 1, 1)]
    [InlineData("cottage", 4, 1.4f, 0.3f, 2)]
    [InlineData("cottage", 4, 1.4f, 0.3f, 3)]
    [InlineData("tower", 6, 0, 0.5f, 1)]
    [InlineData("cottage", 6.5f, 0, 1, 1)]
    public void Ruin_LeavesOpeningsOpen(string kind, float along, float left, float rubble, ulong seed)
    {
        var whole = kind == "tower" ? StoneBuildings.Watchtower(Seed.From(seed)) : StoneBuildings.Cottage(Seed.From(seed));
        var recipe = whole with { Ruin = new StoneRuin([new StoneBreach(0, along, 9, left)]) { Rubble = rubble }, Growth = new StoneGrowth(Turf: 1) };
        var building = Generate(recipe);
        foreach (var opening in recipe.Openings.Where(o => o.Depth == 0 && o.Height > 0.5f))
        {
            var middle = Outside(recipe, opening.Wall, opening.Along, recipe.Thickness * 0.4f);
            Assert.DoesNotContain(
                (uint[])[StoneBuildingSlots.Stone, StoneBuildingSlots.Core, StoneBuildingSlots.Turf],
                slot => Triangles(building, slot).Any(t => Over(t, middle) && Math.Min(t.A.Y, Math.Min(t.B.Y, t.C.Y)) > opening.Sill + 0.15f && Math.Max(t.A.Y, Math.Max(t.B.Y, t.C.Y)) < opening.Sill + opening.Height - 0.12f));
        }

        Assert.All(recipe.Openings.Where(o => o.Depth == 0 && o.Sill == 0), door => Assert.Null(DoorwayWalk.Blocked(recipe, building, door)));
    }

    // The ends of what a Recipe may ask for, dry and in the shape of an L among them: every mesh keeps its budgets, its unit
    // normals and tangents and its panel's size, and has no hole of a missing number. Worn walls thicker than their last panel
    // is long, and budgets smaller than the wall has stones, are among them.
    [Theory]
    [InlineData(2.6f, 0.6f, 0.5f, 0, 4, 0, 1)]
    [InlineData(20, 1.5f, 0.12f, 0.02f, 8, 0, 1)]
    [InlineData(0.5f, 0.4f, 0.5f, 0.06f, 2, 0, 1)]
    [InlineData(8, 2.3f, 0.3f, 0.02f, 2, 3, 1)]
    [InlineData(12, 1.5f, 0.3f, 0.02f, 4, 3, 13)]
    public void ExtremeRecipe_KeepsItsBudgets(float height, float thickness, float course, float joint, float panel, float wear, int thrift)
    {
        ImmutableArray<BuildingCorner> ell = [new(new(-6, -5)), new(new(6, -5)), new(new(6, 0)), new(new(0, 0)), new(new(0, 5)), new(new(-6, 5))];
        var recipe = new StoneBuildingRecipe(Seed.From(2), ell)
        {
            Height = height, Thickness = thickness, Panel = panel, Stonework = new Stonework { LowCourse = course, HighCourse = Math.Min(course, 0.12f), Joint = joint },
            Ruin = wear > 0 ? new StoneRuin([new StoneBreach(1, 2, 9, 0.5f)]) { Wear = wear, Rubble = 1 } : null, Details = new DetailBudgets(40_000 / thrift, 14_000 / thrift, 5_000 / thrift, 1_600 / thrift),
        };
        foreach (var shown in Generate(recipe).Panels)
        {
            for (var n = 0; n < MeshBundle.LevelCount; n++)
            {
                var level = shown.Mesh.Levels[n];
                Assert.InRange(level.Triangles, 1, recipe.Details.Of(n));
                foreach (var vertex in level.Vertices)
                {
                    Assert.Equal(1, vertex.Normal.Length(), 0.001f);
                    Assert.Equal(1, new Vector3(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z).Length(), 0.001f);
                    Assert.InRange(vertex.Position.Length(), 0, wear > 0 ? 60 : panel + 2);
                }
            }
        }
    }

    [Theory]
    [InlineData("three corners")]
    [InlineData("a slant")]
    [InlineData("a wall too short")]
    [InlineData("walls that cross")]
    [InlineData("an opening past the end")]
    [InlineData("a door into the next wall")]
    [InlineData("a gable over the next wall")]
    [InlineData("two windows in one place")]
    [InlineData("a niche through the wall")]
    [InlineData("floors the wrong way round")]
    [InlineData("a breach in no wall")]
    [InlineData("ground of five samples")]
    [InlineData("no height")]
    public void BadRecipe_SaysWhatIsWrong(string what)
    {
        var good = StoneBuildings.Watchtower(Seed.From(1));
        var bad = what switch
        {
            "three corners" => good with { Corners = good.Corners[..3] },
            "a slant" => good with { Corners = good.Corners.SetItem(2, new BuildingCorner(new Vector2(6, 3.25f))) },
            "a wall too short" => good with { Corners = StoneBuildings.Rectangle(8, 3) },
            "walls that cross" => good with { Openings = [], Corners = [new(new(0, 0)), new(new(12, 0)), new(new(12, 8)), new(new(6, 8)), new(new(6, -8)), new(new(0, -8))] },
            "two windows in one place" => good with { Openings = [new StoneOpening(0, 4, 1, 0.8f, 1), new StoneOpening(0, 4.6f, 1.5f, 0.8f, 1)] },
            "an opening past the end" => good with { Openings = [new StoneOpening(0, 8.4f, 1, 0.5f, 1)] },
            "a door into the next wall" => good with { Openings = [new StoneOpening(0, 1.8f, 0, 1, 1.9f)] },
            "a gable over the next wall" => good with { Tops = [StoneBuildings.Gable(1, 6.5f, 11.5f, 14)] },
            "a niche through the wall" => good with { Openings = [new StoneOpening(0, 4, 1, 0.5f, 1) { Depth = 1.5f }] },
            "floors the wrong way round" => good with { Floors = [new StoneFloor(6), new StoneFloor(3)] },
            "a breach in no wall" => good with { Ruin = new StoneRuin([new StoneBreach(4, 1, 3, 1)]) },
            "ground of five samples" => good with { Ground = new BuildingGround(1, [0, 0, 0, 0, 0]) },
            _ => good with { Height = float.NaN },
        };
        Assert.ThrowsAny<ArgumentException>(() => Generate(bad));
    }

    // One corner stands, the opposite one has come down to 1 m, on a slope.
    private static StoneBuildingRecipe Ruined(StoneBuildingRecipe whole) => whole with
    {
        Footing = 1.4f,
        Ground = new BuildingGround(2, [.. Enumerable.Range(0, 13 * 13).Select(i => ((i % 13) - 6) * 0.1f)]),
        Ruin = new StoneRuin([new StoneBreach(2, 0, whole.Height > 5 ? 19 : 12, 1)]),
        Growth = new StoneGrowth(0.4f, 0.4f, 0.7f),
    };

    private static StoneBuildingBundle Generate(StoneBuildingRecipe recipe) => new StoneBuildingGenerator().Generate(recipe, new GenContext(new GenScratch(Scratch)));

    // A point of a rectangle's wall: along its outside, and into it.
    private static Vector3 Outside(StoneBuildingRecipe recipe, int wall, float along, float inward)
    {
        var (start, end) = (recipe.Corners[wall].Position, recipe.Corners[(wall + 1) % 4].Position);
        var forward = Vector2.Normalize(end - start);
        var at = start + (forward * along) + (new Vector2(-forward.Y, forward.X) * inward);
        return new Vector3(at.X, 0, at.Y);
    }

    // The height a wall was built to at a place.
    private static float Top(StoneBuildingRecipe recipe, int wall, float along)
    {
        foreach (var top in recipe.Tops.Where(t => t.Wall == wall))
        {
            var (eaves, ridge) = (top.Points[0], top.Points[1]);
            return eaves.Y + ((ridge.Y - eaves.Y) * (1 - (MathF.Abs(along - ridge.X) / ridge.X)));
        }

        return recipe.Height;
    }

    private static IEnumerable<(Vector3 A, Vector3 B, Vector3 C, Vector3 Normal)> Triangles(StoneBuildingBundle building, uint slot)
    {
        foreach (var panel in building.Panels)
        {
            var level = panel.Mesh.Levels[0];
            foreach (var part in level.Submeshes.ToArray().Where(s => s.Material == slot))
            {
                for (var i = (int)part.FirstIndex; i < part.FirstIndex + part.IndexCount; i += 3)
                {
                    var (a, b, c) = (At(i), At(i + 1), At(i + 2));
                    yield return (a, b, c, Vector3.Normalize(Vector3.Cross(b - a, c - a)));
                }
            }

            Vector3 At(int i) => level.Vertices[(int)level.Indices[i]].Position + panel.Origin;
        }
    }

    // Whether a triangle lies over or under a point.
    private static bool Over((Vector3 A, Vector3 B, Vector3 C, Vector3 Normal) t, Vector3 at)
    {
        var (a, b, c) = (Side(t.A, t.B), Side(t.B, t.C), Side(t.C, t.A));
        return (a >= 0 && b >= 0 && c >= 0) || (a <= 0 && b <= 0 && c <= 0);

        float Side(Vector3 from, Vector3 to) => ((to.X - from.X) * (at.Z - from.Z)) - ((to.Z - from.Z) * (at.X - from.X));
    }

    // The point in the middle of an opening and of the wall, in a rectangle's axes.
    private static Vector3 Through(StoneBuildingRecipe recipe, StoneOpening opening)
    {
        var (start, end) = (recipe.Corners[opening.Wall].Position, recipe.Corners[(opening.Wall + 1) % 4].Position);
        var forward = Vector2.Normalize(end - start);
        var at = start + (forward * (opening.Along + 0.02f)) + (new Vector2(-forward.Y, forward.X) * 0.3f);
        return new Vector3(at.X, opening.Sill + (opening.Height * 0.5f), at.Y);
    }

    private static bool Collides(StoneBuildingBundle building, Vector3 at) => building.Panels.Any(p => p.Mesh.Physics.Boxes.ToArray().Any(b =>
    {
        var local = Vector3.Abs(Vector3.Transform(at - p.Origin - b.Centre, Quaternion.Conjugate(b.Rotation)));
        return local.X <= b.HalfExtents.X && local.Y <= b.HalfExtents.Y && local.Z <= b.HalfExtents.Z;
    }));

    private static float Highest(StoneBuildingBundle building, StoneBuildingRecipe recipe, BuildingStone stone)
    {
        // On both sides of the stone's middle, which may lie on the seam of two boxes.
        var middle = Math.Clamp((stone.From + stone.To) * 0.5f, 0.1f, 8.4f);
        var top = 0f;
        foreach (var along in (float[])[middle - 0.03f, middle])
        {
            var at = Through(recipe, new StoneOpening(stone.Wall, along, 0, 0, 0));
            for (var height = 0.1f; height < recipe.Height; height += 0.1f)
            {
                top = Collides(building, at with { Y = height }) ? Math.Max(top, height) : top;
            }
        }

        return top;
    }
}
