using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Assets;
using CsCheck;

namespace CaelithasEngine.Core.Tests.Assets;

// The in-process half of the nightly Fuzz job: random damage to the seed files of its pack, KTX2, Ogg, mesh and clip targets.
// A parser of bytes from disk reports damage (InvalidDataException from a pack, a problem string from KTX2, Ogg and
// cooked meshes) and nothing else escapes it. A crash AFL++ finds becomes a regression test at the highest seam it shows
// at, such as a row of PackSourceTests, Ktx2FileTests or MeshFileTests.
[Trait("Category", "Fuzz")]
public sealed class ParserFuzzTests : IDisposable
{
    // Up to eight byte changes and maybe a cut, anywhere in the file.
    private static readonly Gen<((int Position, byte Value)[] Changes, int Cut)> Damage = Gen.Select(
        Gen.Select(Gen.Int.NonNegative, Gen.Byte).Array[1, 8],
        Gen.Int[0, 3].SelectMany(cut => cut == 0 ? Gen.Int[1, 400] : Gen.Const(0)));

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void OpenPack_RandomDamage_OpensOrThrowsInvalidDataOnly()
    {
        var seed = PackSourceTests.PackFixture();
        Damage.Sample(damage =>
        {
            var path = _folder.Combine($"{Guid.NewGuid():N}.cpack"); // CsCheck samples in parallel
            File.WriteAllBytes(path, Damaged(seed, damage));
            try
            {
                using var pack = new PackSource(path);
                foreach (var name in pack.List())
                {
                    pack.TryRead(name, out _);
                }
            }
            catch (InvalidDataException)
            {
                // Refused: what a damaged pack must do.
            }
        }, iter: 2000);
    }

    [Theory]
    [InlineData("bc7-16x16-zstd.ktx2")]
    [InlineData("bc1-8x4-array2.ktx2")]
    [InlineData("bc5-4x4-cube-zstd.ktx2")]
    public void ReadKtx2_RandomDamage_ReadsOrRefusesWithoutThrowing(string file)
    {
        var seed = Ktx2FileTests.Fixture(file);
        var levels = new Ktx2Level[Ktx2File.MaxLevels];
        Damage.Sample(damage =>
        {
            var bytes = Damaged(seed, damage);
            if (Ktx2File.TryReadHeader(bytes, bytes.Length, out var header, levels, out _))
            {
                for (var i = 0; i < header.Levels; i++)
                {
                    var level = levels[i];
                    Ktx2File.TryDecodeLevel(header, level, bytes.AsSpan((int)level.Offset, (int)level.Length), new byte[level.UncompressedLength], out _);
                }
            }
        }, iter: 2000);
    }

    [Theory]
    [InlineData("mono-22050.ogg")]
    [InlineData("stereo-44100.ogg")]
    public void ReadOgg_RandomDamage_ReadsOrRefusesWithoutThrowing(string file)
    {
        var seed = OggVorbisFileTests.Fixture(file);
        Damage.Sample(damage => { OggVorbisFile.TryReadInfo(Damaged(seed, damage), out _, out _); }, iter: 2000);
    }

    [Theory]
    [InlineData("quad.mesh")]
    [InlineData("features.mesh")]
    public void ReadMesh_RandomDamage_ReadsOrRefusesWithoutThrowing(string file)
    {
        var seed = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "meshes", file));
        Assert.True(MeshFile.TryRead(seed, out _, out var problem), problem);
        Damage.Sample(damage =>
        {
            var bytes = Damaged(seed, damage);
            if (MeshFile.TryRead(bytes, out var header, out _))
            {
                ReadEverySection(bytes, header);
            }
        }, iter: 2000);
    }

    // Undamaged, a clip reads back as it was written, to the bytes it is written as again: a person's, and one of another body, which brings along how that stands.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadClip_RandomDamage_ReadsOrRefusesWithoutThrowing(bool bringsStance)
    {
        ImmutableArray<ClipStance> stance = bringsStance ? [new(-Vector3.UnitY, 1), ClipStance.AtRest] : [];
        var seed = new ClipFile(
            ["hips", "leftFoot"], [Quaternion.Identity, new(0.6f, 0, 0, 0.8f), new(0, 0, 0.6f, 0.8f), Quaternion.Identity, Quaternion.Identity, new(0.6f, 0, 0, 0.8f)],
            [default, new(new Vector2(0, 0.5f), 0.1f, Vector3.UnitY), new(new Vector2(0, 1), 0.2f, default)], seconds: 0.5f, isLoop: true, hipHeight: 0.9f, [new(1, 0.1f, 0.55f)], ["ground"], stance).ToBytes();
        Assert.True(ClipFile.TryRead(seed, out var clip, out var problem), problem);
        Assert.Equal((2, 3, 0.5f, true, 1.8f, 0.4f), (clip.Bones.Length, clip.Keys, clip.Seconds, clip.IsLoop, clip.Speed, clip.TurnRate));
        Assert.Equal(new ClipContact(1, 0.1f, 0.55f), Assert.Single(clip.Contacts));
        Assert.Equal(stance, clip.Stance);
        Assert.Equal(seed, clip.ToBytes());
        Damage.Sample(damage => { ClipFile.TryRead(Damaged(seed, damage), out _, out _); }, iter: 2000);
    }

    // What a loader does with an accepted mesh: every section and texture name, which must all lie inside the file.
    private static void ReadEverySection(ReadOnlySpan<byte> bytes, in MeshFileHeader header)
    {
        _ = MeshFile.Vertices(bytes, header);
        _ = MeshFile.Indices(bytes, header);
        _ = MeshFile.Submeshes(bytes, header);
        _ = MeshFile.Meshlets(bytes, header);
        _ = MeshFile.MeshletVertices(bytes, header);
        _ = MeshFile.MeshletTriangles(bytes, header);
        _ = MeshFile.Materials(bytes, header);
        foreach (var texture in MeshFile.Textures(bytes, header))
        {
            _ = MeshFile.TextureName(bytes, header, texture);
        }
    }

    private static byte[] Damaged(byte[] seed, ((int Position, byte Value)[] Changes, int Cut) damage)
    {
        var bytes = seed[..Math.Max(0, seed.Length - damage.Cut)];
        foreach (var (position, value) in damage.Changes)
        {
            if (bytes.Length > 0)
            {
                bytes[position % bytes.Length] = value;
            }
        }

        return bytes;
    }
}
