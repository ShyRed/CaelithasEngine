using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Streaming;

// Gpu: a cooked Pack streamed through the Staging Ring on the real device (lavapipe under Xvfb in the nightly job, one
// queue family; a desktop GPU with a transfer queue locally), under synchronization validation.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class GpuStreamingTests : IDisposable
{
    private const long Budget = 48L << 20;

    // Both queue paths on any GPU: false is the one lavapipe, with a single queue family, takes in CI.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_Pack_streams_textures_and_meshes_in_and_out_within_the_budgets_meshes_draw_as_created_and_an_idle_Frame_allocates_nothing(bool transferQueue)
    {
        using var folder = new TemporaryFolder();
        WritePack(folder.Combine("packs", "test.cpack"));
        using var host = TestHost.Start(builder => builder
            .ConfigureLogging(logging => logging.AddProvider(_log))
            .UseClient()
            .UsePlatform()
            .UseAssets(new AssetOptions
            {
                AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.Combine("cache"), PacksDirectory = folder.Combine("packs"),
            })
            .UseRendering(new RenderingOptions
            {
                NoBrutalSplash = "Engine test, not distributed",
                MainWindow = new WindowOptions { Title = nameof(GpuStreamingTests), Size = new int2(96, 96) },
                Validation = true,
                StreamingBudgetBytes = Budget,
                TransferQueue = transferQueue,
            }));
        var renderer = host.Game.Rendering;
        var streaming = renderer.Streaming;
        renderer.Hdr = HdrMode.Sdr;
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var zone = frames.Add(FrameKind.Zone, system, FramePlacement.At(default));
        renderer.Frames = frames;
        renderer.Light = new DirectionalLight(zone, new double3(0.5, 1, 0.3), new float3(1.2f, 1.1f, 1f), 0.2f);
        renderer.AddView(new Camera { Position = new UniversePosition(zone, new double3(0.3, 0.4, 2.5)) });

        // Loading: the meshes upload whole and the textures their tails, before anything wants them.
        var meshName = AssetName.Parse("features.mesh");
        var mesh = host.Game.Assets.Load<Mesh>(meshName);
        var quad = host.Game.Assets.Load<Mesh>("quad.mesh");
        var drawn = renderer.AddMesh(mesh, new UniversePosition(zone, default));
        var big = host.Game.Assets.Load<Texture>("big.ktx2");
        Handle<Texture>[] small = [.. Enumerable.Range(0, 3).Select(i => host.Game.Assets.Load<Texture>($"small{i}.ktx2"))];
        Handle<Texture>[] fixtures = [.. Fixtures.Select(name => host.Game.Assets.Load<Texture>(name))];
        Handle<Texture>[] textures = [big, .. small, .. fixtures];
        Run(host, () => mesh.Value.IsResident && quad.Value.IsResident && textures.All(t => t.IsReady && t.Value.IsResident), "the meshes and the textures' tails");
        Assert.All(textures, t => Assert.Equal(t.Value.TailLevel, t.Value.ResidentLevel));
        Assert.All(fixtures, t => Assert.Equal(0, t.Value.ResidentLevel));

        // In: the 4096² texture, whose level 0 alone is 16 MiB, twice the Frame's upload budget.
        Run(host, () => { streaming.Want(big.Value, float.PositiveInfinity); return big.Value.ResidentLevel == 0; }, "big.ktx2 at level 0");

        // Out: the three 2048² textures don't fit the texture budget beside it, so the unwanted one drops to its tail.
        Run(
            host,
            () =>
            {
                foreach (var texture in small)
                {
                    streaming.Want(texture.Value, 2048);
                }

                return small.All(t => t.Value.ResidentLevel == 0);
            },
            "the 2048² textures at level 0");
        var stats = streaming.Stats;
        Assert.Equal(big.Value.TailLevel, big.Value.ResidentLevel);
        Assert.True(stats.Evicted > 0, $"{stats}");
        Assert.True(stats.TextureBytes <= stats.Budget.Textures, $"{stats}");
        Assert.Equal(ResidencyBudget.Split(Budget), stats.Budget);
        Assert.InRange(stats.Uploads.MaxFrameBytes, 1, StagingRing.DefaultBudgetBytes);
        Assert.Equal(0, stats.Failed);
        Assert.True(transferQueue || !stats.Uploads.OnTransferQueue);
        Assert.Equal(renderer.Gpu.HasTransferQueue, stats.Uploads.OnTransferQueue);

        // Meshes out and back in: two large meshes don't fit the mesh share together, so drawing one evicts the other,
        // which reads again from the Pack (stored, then Zstandard) when it is drawn again.
        var behind = new UniversePosition(zone, new double3(0, 0, 50));
        var streamedIn = streaming.Stats.StreamedIn;
        var zstd = host.Game.Assets.Load<Mesh>("large-zstd.mesh");
        var stored = host.Game.Assets.Load<Mesh>("large.mesh");
        var first = renderer.AddMesh(zstd, behind);
        Run(
            host,
            () => streaming.Stats.StreamedIn == streamedIn + 2 && zstd.Value.IsResident && !stored.Value.IsResident,
            "large.mesh uploaded, then evicted beside large-zstd.mesh");
        var evicted = streaming.Stats.Evicted;
        renderer.RemoveMesh(first);
        var second = renderer.AddMesh(stored, behind);
        Run(host, () => stored.Value.IsResident && !zstd.Value.IsResident, "large.mesh read again, large-zstd.mesh evicted");
        renderer.RemoveMesh(second);
        first = renderer.AddMesh(zstd, behind);
        Run(host, () => zstd.Value.IsResident, "large-zstd.mesh read again");
        renderer.RemoveMesh(first);
        stats = streaming.Stats;
        Assert.True(stats.Evicted >= evicted + 1, $"{stats}");
        Assert.Equal(streamedIn + 4, stats.StreamedIn);
        Assert.True(stats.MeshBytes <= stats.Budget.Meshes + stored.Value.DataBytes, $"{stats}");
        Assert.Equal(0, stats.Failed);

        // The loaded mesh draws as the same triangles created from its file, each Submesh with its glTF material.
        var streamed = folder.Combine("out", "streamed.png");
        Screenshot(host, renderer, streamed);
        renderer.RemoveMesh(drawn);
        var file = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "meshes", "features.mesh"));
        Assert.True(MeshFile.TryRead(file, out var header, out var problem), problem);
        var data = new byte[mesh.Value.DataBytes];
        MeshLoader.Convert(file, header, data);
        var vertexBytes = header.VertexCount * PackedVertex.Bytes;
        var vertices = MemoryMarshal.Cast<byte, PackedVertex>(data.AsSpan(0, vertexBytes)).ToArray().Select(v => new MeshVertex(
            v.Position, PackedVertex.Decode(v.Normal), new float4(PackedVertex.Decode(v.Tangent), (v.Tangent & 1) != 0 ? -1 : 1), v.TexCoord, v.Color)).ToArray();
        var indices = MemoryMarshal.Cast<byte, uint>(data.AsSpan(vertexBytes));
        for (var submesh = 0; submesh < mesh.Value.SubmeshCount; submesh++)
        {
            var (start, count) = mesh.Value.Draw(0, submesh);
            var part = renderer.CreateMesh(vertices, indices.Slice(start, count), [], mesh.Value.Materials[submesh]);
            renderer.AddMesh(part, new UniversePosition(zone, default));
        }

        var direct = folder.Combine("out", "created.png");
        Screenshot(host, renderer, direct);
        Goldens.AssertAlike(streamed, direct, "the streamed mesh against the created one");

        // Idle: everything wanted is resident, so nothing streams and the Frame allocates nothing.
        Allocations.AssertNone(host.Client.RunFrame, runs: 20);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    private static readonly string[] Fixtures = ["bc1-8x4-array2.ktx2", "bc5-4x4-cube-zstd.ktx2", "bc7-16x16-zstd.ktx2"];

    private readonly RecordingLoggerProvider _log = new();

    private string ValidationErrors => string.Join('\n', _log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message));

    public void Dispose() => _log.Dispose();

    private static void Run(TestHost host, Func<bool> until, string what) => Eventually.Until(
        () =>
        {
            var done = until();
            host.Client.RunFrame();
            return done;
        },
        what);

    private static void Screenshot(TestHost host, Renderer renderer, string path)
    {
        var shot = renderer.TakeScreenshot(path);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return shot.IsFinished;
            },
            path);
        Assert.True(shot.IsWritten, shot.Failure);
    }

    // Stored generated BC7 textures (read in place from the mapped Pack), libktx's fixtures and the cooked meshes, one
    // of them Zstandard-compressed in the Pack (decoded on each read).
    private static void WritePack(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = File.Create(path);
        var pack = new PackWriter(stream);
        pack.Add(AssetName.Parse("big.ktx2"), Bc7(4096, 1));
        for (var i = 0; i < 3; i++)
        {
            pack.Add(AssetName.Parse($"small{i}.ktx2"), Bc7(2048, (byte)(i + 2)));
        }

        var fixtures = Path.Combine(AppContext.BaseDirectory, "Assets", "ktx2");
        foreach (var name in Fixtures)
        {
            pack.Add(AssetName.Parse(name), File.ReadAllBytes(Path.Combine(fixtures, name)));
        }

        var meshes = Path.Combine(AppContext.BaseDirectory, "Assets", "meshes");
        pack.Add(AssetName.Parse("features.mesh"), File.ReadAllBytes(Path.Combine(meshes, "features.mesh")), PackCompression.Zstandard);
        pack.Add(AssetName.Parse("quad.mesh"), File.ReadAllBytes(Path.Combine(meshes, "quad.mesh")));

        // 5.0 and 3.1 MB on the GPU, against a mesh share of 7.2 MiB.
        pack.Add(AssetName.Parse("large.mesh"), LargeMesh(180_000));
        pack.Add(AssetName.Parse("large-zstd.mesh"), LargeMesh(111_000), PackCompression.Zstandard);
        pack.Finish();
    }

    // A triangle soup of vertexCount vertices (a multiple of 60): a triangle per three, a meshlet per 20 triangles.
    private static byte[] LargeMesh(int vertexCount)
    {
        var vertices = new MeshFileVertex[vertexCount];
        var indices = new uint[vertexCount];
        var triangles = new byte[vertexCount];
        for (var i = 0; i < vertexCount; i++)
        {
            var x = (i % 300) * 0.01f;
            var y = (i / 300) * 0.01f;
            vertices[i] = new MeshFileVertex(new Vector3(x, y, i % 3 == 1 ? 0.01f : 0), Vector3.UnitZ, new Vector4(1, 0, 0, 1), Vector2.Zero, Vector2.Zero, uint.MaxValue, 0);
            indices[i] = (uint)i;
            triangles[i] = (byte)(i % 60);
        }

        var meshlets = new MeshFileMeshlet[vertexCount / 60];
        for (var m = 0; m < meshlets.Length; m++)
        {
            meshlets[m] = new MeshFileMeshlet((uint)(m * 60), (uint)(m * 60), 60, 20, new Vector4(1.5f, 3, 0, 4), Vector4.Zero, new Vector4(0, 0, 1, -1));
        }

        var top = new Vector3(2.99f, (vertexCount - 1) / 300 * 0.01f, 0.01f);
        return MeshFile.Write(new MeshFileContent(
            vertices, indices, [new MeshFileSubmesh(0, (uint)vertexCount, 0, (uint)meshlets.Length, MeshFileSubmesh.NoMaterial, 0, 0, 0)],
            meshlets, indices, triangles, [], [], [], Vector3.Zero, top, new Vector4(top / 2, top.Length())));
    }

    // A square BC7 texture with its full mip chain and no supercompression, every block filled with seed.
    private static byte[] Bc7(int size, byte seed)
    {
        var levels = 1 + (int)Math.Log2(size);
        const int dfdLength = 44;
        var lengths = new long[levels];
        var dataStart = Ktx2File.HeaderLength + (levels * Ktx2File.LevelIndexEntryLength) + dfdLength;
        dataStart = (dataStart + 15) & ~15;
        long total = dataStart;
        for (var level = 0; level < levels; level++)
        {
            var blocks = Math.Max(1, (size >> level) / 4);
            lengths[level] = (long)blocks * blocks * 16;
            total += lengths[level];
        }

        var file = new byte[total];
        var span = file.AsSpan();
        ReadOnlySpan<byte> identifier = [0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A];
        identifier.CopyTo(span);
        ReadOnlySpan<uint> fields = [(uint)Ktx2Format.Bc7Unorm, 1, (uint)size, (uint)size, 0, 0, 1, (uint)levels, 0];
        for (var i = 0; i < fields.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(span[(12 + (4 * i))..], fields[i]);
        }

        var dfdOffset = Ktx2File.HeaderLength + (levels * Ktx2File.LevelIndexEntryLength);
        BinaryPrimitives.WriteUInt32LittleEndian(span[48..], (uint)dfdOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(span[52..], dfdLength);
        BinaryPrimitives.WriteUInt32LittleEndian(span[dfdOffset..], dfdLength);

        // The smallest level first, as Cook writes them.
        long offset = dataStart;
        for (var level = levels - 1; level >= 0; level--)
        {
            var entry = span[(Ktx2File.HeaderLength + (level * Ktx2File.LevelIndexEntryLength))..];
            BinaryPrimitives.WriteUInt64LittleEndian(entry, (ulong)offset);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[8..], (ulong)lengths[level]);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[16..], (ulong)lengths[level]);
            span.Slice((int)offset, (int)lengths[level]).Fill((byte)(seed + level));
            offset += lengths[level];
        }

        return file;
    }
}
