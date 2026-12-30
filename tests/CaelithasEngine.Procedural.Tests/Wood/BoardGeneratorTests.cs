using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Tests.Meshes;
using CaelithasEngine.Procedural.Wood;

namespace CaelithasEngine.Procedural.Tests.Wood;

/// <summary>Sawn timber: closed, as large as asked, and with its ends apart from its faces.</summary>
public sealed class BoardGeneratorTests
{
    // Unlike timber: a bench's worn seat that sags, a heavy beam, a thin new board. At every level each is closed over its two materials, faces
    // outwards, and is as large as asked, less what it is worn; its ends look along it. Its collider is that size to the bit.
    [Theory]
    [InlineData(1.3, 0.29, 0.072, 0.012, 0.024)]
    [InlineData(4.0, 0.2, 0.26, 0.008, -0.03)]
    [InlineData(2.0, 0.18, 0.022, 0.002, 0.0)]
    public void Unlike_boards_are_closed_and_as_large_as_asked(double length, double width, double thickness, double worn, double sag)
    {
        var recipe = new BoardRecipe(Seed.From(3)) { Length = length, Width = width, Thickness = thickness, Worn = worn, Sag = sag };
        var board = new BoardGenerator().Generate(recipe, new GenContext(new GenScratch(16 << 20)));
        for (var n = 0; n < MeshBundle.LevelCount; n++)
        {
            var level = board.Levels[n];
            ClosedMesh.Check(level, $"{recipe}, level {n}");
            Assert.Equal(2, level.Submeshes.Length);
            var (min, max) = (level.BoundsMin, level.BoundsMax);
            Assert.Equal(length, max.X - min.X, 1e-4);
            Assert.InRange(max.Z - min.Z, width - (4 * worn), width + 1e-4);
            Assert.InRange(max.Y - min.Y, thickness - (4 * worn), thickness + Math.Abs(sag) + (0.01 * length));
            var ends = level.Submeshes[1];
            Assert.Equal((uint)BoardGenerator.End, ends.Material);
            for (var i = ends.FirstIndex; i < ends.FirstIndex + ends.IndexCount; i++)
            {
                var vertex = level.Vertices[(int)level.Indices[(int)i]];
                Assert.True(vertex.Normal.X * vertex.Position.X > 0 && Math.Abs(vertex.Normal.X) > 0.9f, $"level {n}: an end at {vertex.Position} looks {vertex.Normal}");
            }
        }

        var box = Assert.Single(board.Physics.Boxes.ToArray());
        Assert.Equal(new Vector3((float)(length / 2), (float)(thickness / 2), (float)(width / 2)), box.HalfExtents);
        Assert.Equal(600 * length * width * thickness, board.Physics.Mass, 1e-3);
    }

    [Theory]
    [InlineData(0.01, 0.2, 0.05, 0.002, 0)]
    [InlineData(1, 0.2, 0.05, 0.03, 0)]
    [InlineData(1, 0.2, 0.05, 0.002, 0.2)]
    public void What_is_no_board_is_refused(double length, double width, double thickness, double worn, double sag)
        => Assert.Throws<ArgumentException>(() => new BoardRecipe(Seed.From(1)) { Length = length, Width = width, Thickness = thickness, Worn = worn, Sag = sag }.Validate());
}
