using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Core.Tests.Assets;

// Serial: holds an allocation test (docs/design/testing-and-ci.md).
[Collection(SerialTests.Name)]
public sealed class MeshFileTests
{
    // Two triangles in two submeshes, one meshlet each, one textured material: every section in use.
    internal static byte[] Fixture() => MeshFile.Write(new MeshFileContent(
        [Vertex(0, 0), Vertex(1, 0), Vertex(0, 1), Vertex(1, 1)],
        [0, 1, 2, 2, 1, 3],
        [new MeshFileSubmesh(0, 3, 0, 1, 0, 0, 0, 0), new MeshFileSubmesh(3, 3, 1, 1, MeshFileSubmesh.NoMaterial, 0, 0, 0)],
        [Meshlet(0, 0), Meshlet(3, 4)],
        [0, 1, 2, 2, 1, 3],
        [0, 1, 2, 0, 0, 1, 2, 0],
        [new MeshFileMaterial(Vector4.One, new Vector4(0, 0, 0, 1), 0, 1, 1, 1, 0.5f, MeshFileAlphaMode.Opaque, 0, 0, MeshFileTextureSlot.None with { Texture = 0 }, MeshFileTextureSlot.None, MeshFileTextureSlot.None, MeshFileTextureSlot.None, MeshFileTextureSlot.None)],
        [new MeshFileTexture(0, 14, 9729, 9987, 10497, 10497)],
        "props/bark.png"u8,
        Vector3.Zero,
        new Vector3(1, 1, 0),
        new Vector4(0.5f, 0.5f, 0, 0.71f)));

    // What the writer writes, the reader reads back unchanged, section by section, without copying.
    [Fact]
    public void Read_WrittenMesh_GivesBackEverySection()
    {
        var file = Fixture();

        Assert.True(MeshFile.TryRead(file, out var header, out var problem), problem);

        Assert.Equal((4, 6, 2, 2, 6, 8, 1, 1, 14), (header.VertexCount, header.IndexCount, header.SubmeshCount, header.MeshletCount, header.MeshletVertexCount, header.MeshletTriangleBytes, header.MaterialCount, header.TextureCount, header.StringBytes));
        Assert.Equal(new Vector3(1, 1, 0), header.BoundsMax);
        Assert.Equal(new Vector3(1, 1, 0), MeshFile.Vertices(file, header)[3].Position);
        Assert.Equal([0u, 1, 2, 2, 1, 3], MeshFile.Indices(file, header).ToArray());
        Assert.Equal(MeshFileSubmesh.NoMaterial, MeshFile.Submeshes(file, header)[1].Material);
        Assert.Equal(4u, MeshFile.Meshlets(file, header)[1].TriangleOffset);
        Assert.Equal("props/bark.png"u8, MeshFile.TextureName(file, header, MeshFile.Textures(file, header)[0]));
    }

    // A damaged or foreign file is refused with a reason, never an exception: a content error falls back in a running
    // game. Each change is "byte offset=u32 value", little-endian; offsets follow the fixture's layout.
    [Theory]
    [InlineData("0=0", "magic")]
    [InlineData("4=2", "version 2")]
    [InlineData("8=0", "vertex count 0")]
    [InlineData("8=5", "counts make")]
    [InlineData("12=4", "index count 4")]
    [InlineData("12=2147483647", "index count")]
    [InlineData("16=0", "no submeshes")]
    [InlineData("28=6", "not a multiple of 4")]
    [InlineData("88=1", "Reserved")]
    [InlineData("352=4", "names vertex 4")] // the first index
    [InlineData("416=2", "gap")] // the second submesh's first index
    [InlineData("432=5", "missing material")] // its material
    [InlineData("576=7", "meshlet names vertex 7")] // the first meshlet vertex
    [InlineData("608=3", "local vertex 3")] // the first meshlet triangle's first vertex
    [InlineData("456=65", "past its limits")] // the first meshlet's vertex count
    [InlineData("688=1", "missing texture")] // the material's first slot's texture
    [InlineData("848=99", "outside the strings")] // the texture's name offset
    [InlineData("864=1", "not an Asset name")] // "props" becomes "\u0001ops"
    [InlineData("44=1", "Reserved")] // the header's unused word
    [InlineData("72=2143289344", "not finite")] // the sphere centre's x becomes NaN
    [InlineData("684=1", "reserved bytes set")] // the material's reserved word
    [InlineData("716=1", "reserved bytes set")] // its first slot's reserved word
    [InlineData("704=2143289344", "not finite")] // its first slot's rotation becomes NaN
    [InlineData("856=1", "filter or wrap")] // the texture's magFilter becomes 1
    public void Read_DamagedMesh_IsRefusedWithAReason(string change, string reason)
    {
        var file = Fixture();
        var equals = change.IndexOf('=', StringComparison.Ordinal);
        BinaryPrimitives.WriteUInt32LittleEndian(
            file.AsSpan(int.Parse(change[..equals], CultureInfo.InvariantCulture)),
            uint.Parse(change[(equals + 1)..], CultureInfo.InvariantCulture));

        Assert.False(MeshFile.TryRead(file, out _, out var problem));

        Assert.Contains(reason, problem, StringComparison.Ordinal);
    }

    // Submesh ranges are summed in 64 bits: a count near uint.MaxValue that would wrap back into range is refused.
    [Fact]
    public void Read_SubmeshCountThatWrapsPast32Bits_IsRefused()
    {
        var file = MeshFile.Write(new MeshFileContent(
            [Vertex(0, 0), Vertex(1, 0), Vertex(0, 1)],
            [0, 1, 2, 0, 1, 2, 0, 1, 2],
            [
                new MeshFileSubmesh(0, 3, 0, 1, MeshFileSubmesh.NoMaterial, 0, 0, 0),
                new MeshFileSubmesh(3, 3, 1, 1, MeshFileSubmesh.NoMaterial, 0, 0, 0),
                new MeshFileSubmesh(6, 3, 2, 1, MeshFileSubmesh.NoMaterial, 0, 0, 0),
            ],
            [Meshlet(0, 0), Meshlet(0, 0), Meshlet(0, 0)],
            [0, 1, 2],
            [0, 1, 2, 0],
            [],
            [],
            [],
            Vector3.Zero,
            new Vector3(1, 1, 0),
            new Vector4(0.5f, 0.5f, 0, 0.71f)));
        Assert.True(MeshFile.TryRead(file, out _, out var problem), problem);
        var submeshes = file.AsSpan(336); // after the 96-byte header, 3 vertices and 9 indices padded to 16
        BinaryPrimitives.WriteUInt32LittleEndian(submeshes[(32 + 12)..], uint.MaxValue); // 1 + MaxValue wraps to 0
        BinaryPrimitives.WriteUInt32LittleEndian(submeshes[(64 + 8)..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(submeshes[(64 + 12)..], 3);

        Assert.False(MeshFile.TryRead(file, out _, out problem));

        Assert.Contains("runs past", problem, StringComparison.Ordinal);
    }

    // Checking a cooked mesh on a Streaming thread allocates nothing.
    [Fact]
    public void Read_ValidMesh_AllocatesNothing()
    {
        var file = Fixture();

        Allocations.AssertNone(() => MeshFile.TryRead(file, out _, out _));
    }

    private static MeshFileVertex Vertex(float x, float y) =>
        new(new Vector3(x, y, 0), Vector3.UnitZ, new Vector4(1, 0, 0, 1), new Vector2(x, y), Vector2.Zero, uint.MaxValue, 0);

    private static MeshFileMeshlet Meshlet(uint vertexOffset, uint triangleOffset) =>
        new(vertexOffset, triangleOffset, 3, 1, new Vector4(0.5f, 0.5f, 0, 0.71f), Vector4.Zero, new Vector4(0, 0, 1, 0.5f));
}
