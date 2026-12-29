using System.Numerics;
using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Procedural.Trees;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Tests.Fixtures;
using CaelithasEngine.Rendering.Tests.Terrain;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;
using CaelithasEngine.Universe.Tests;
using Microsoft.Extensions.Logging;
using TargetReadback = CaelithasEngine.Rendering.Tests.Views.ViewTests.TargetReadback;

namespace CaelithasEngine.Rendering.Tests.Views;

// Gpu: the depth pre-pass's motion target (ThinGBuffer.MotionOf) on the real device (lavapipe under Xvfb in CI), under
// synchronization validation. A still scene, every vertex path in it, writes exactly 0; a moving camera and MeshInstance,
// a swaying Foliage mesh and morphing terrain write what a CPU twin of the vertex shaders and the rasteriser gives.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class MotionTests : IDisposable
{
    // Impostors switch at a quarter of their usual distance, so a tree drawn as one covers some 20 rows of 64.
    private const float ImpostorBias = 2;

    // The bound on the GPU's motion against the twin's, per component, for a twin motion m and its change g to the next
    // pixel of the same surface:
    //   - the target rounds to half: 2^-11 |m| for a normal half, 2^-25 below 2^-14;
    //   - both sides place vertices in float through the same mirrors, the GPU perhaps with fused operations: a few ulps
    //     of an NDC coordinate within the screen, under 1e-6;
    //   - the GPU interpolates from vertices snapped to its sub-pixel grid, with barycentrics of its own precision, so
    //     its motion is the twin's at a point a fraction of a pixel from the centre: g times that fraction. Vulkan
    //     guarantees only 4 sub-pixel bits, a snap of up to 2^-5 px, and leaves the interpolation's precision to the
    //     implementation. The RTX 5090 came within 2^-7.3 px at its worst pixel, past an 8-bit snap's 2^-8.
    // Relative 1e-3 is twice the half's rounding; 2e-5 is twenty times the float placement's; g / 32 is the spec's snap.
    private const float Relative = 1e-3f;
    private const float Absolute = 2e-5f;
    private const float PerGradient = 1f / 32;

    private readonly RecordingLoggerProvider _log = new();

    private string ValidationErrors => string.Join('\n', _log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message));

    public void Dispose() => _log.Dispose();

    // Every vertex path at rest: a cube MeshInstance, a generated tree near enough to sway in a held wind, the same tree
    // far enough to draw as its Impostor, and terrain, under Photoreal single-sampled and Anime, with its outline hulls,
    // under 4x MSAA. For two Seeds of the layout (the meshes' places, turns and sizes, and the wind's direction) and two
    // camera stops, once nothing has moved for two Frames, every texel of the motion target is +0 or -0. In the same
    // scene, the far tree's Impostor moved sideways writes the move at its surface's depths, and a View left alone when
    // the View before it in the list is removed still writes 0. Anime comes last: on lavapipe under validation, creating the
    // pipelines for a change of MSAA takes 10 s each way, and a multisampled Frame 2 s against 0.1 s (#369).
    [Fact]
    public void A_still_scene_writes_no_motion_across_Seeds_stops_presets_and_a_removed_View_and_a_moved_Impostor_writes_its_surfaces_move()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(MotionTests) + " still", folder, new int2(96, 64));
        var renderer = host.Game.Rendering;
        host.Client.RunFrame();
        var size = renderer.MainSwapchain.Extent;
        var frame = new ReferenceFrames().Root;
        renderer.Light = new DirectionalLight(frame, new double3(-0.5, 0.8, 0.6), new float3(1.4f, 1.35f, 1.3f), 0.2f);
        renderer.Settings = renderer.Settings with { DetailBias = ImpostorBias };
        var (terrain, groundAt) = AddGround(renderer, frame, radius: 20_000, detailHeight: 3, detailOctaves: 2, sea: -0.3);

        var context = new GenContext(new GenScratch(64 << 20));
        var bundle = new TreeGenerator().Generate(TreeSpecies.Broadleaf(Seed.From(3)), context);
        var generator = new MaterialTextureGenerator();
        var bark = renderer.CreateMaterial(generator.Generate(MaterialRecipe.From(MaterialTemplate.Bark, Seed.From(3), 64), context), textureScale: new float2(1, 4));
        var leafMaps = generator.Generate(MaterialRecipe.From(MaterialTemplate.Twig, Seed.From(3), 64), context);
        var leaf = new Material
        {
            BaseColorTexture = renderer.CreateTexture(leafMaps.Albedo),
            NormalTexture = renderer.CreateTexture(leafMaps.Normal),
            AlphaMode = AlphaMode.Mask,
            DoubleSided = true,
            Foliage = true,
        };
        var tree = renderer.CreateMesh(FixtureContent.WithSmallImpostor(bundle.Mesh), [bark, leaf], VertexKind.Foliage);
        tree.WindStiffness = bundle.WindStiffness;
        var (cubeVertices, cubeIndices) = ViewTests.Cube();
        var cube = renderer.CreateMesh(cubeVertices, cubeIndices, [new MeshDetailLevel(0, cubeIndices.Length, 0)], new Material { Roughness = 0.5f });
        var box = renderer.AddMesh(cube, new UniversePosition(frame, default));
        var near = renderer.AddMesh(tree, new UniversePosition(frame, default));
        var far = renderer.AddMesh(tree, new UniversePosition(frame, default));
        var camera = new Camera { VerticalFieldOfView = 1.0 };
        renderer.AddView(camera).SkyColor = new float3(0.5f, 0.6f, 0.75f);
        renderer.ViewPass!.WindSeconds = 10;

        // The cull's measure of a mesh, its sphere's height on screen, is focal * scale * radius / distance against the
        // switch heights, each scaled by 2^-DetailBias: the near tree at 1.5 times the Impostor's switch, where it sways
        // at 44% of the wind (mesh.slang's calm), the far one 30% past it.
        var sphere = bundle.Mesh.Sphere;
        var reach = Math.Pow(2, -ImpostorBias) / Math.Tan(camera.VerticalFieldOfView / 2) * sphere.W / bundle.Mesh.Levels[^1].SwitchScreenHeight;
        void Lay(int seed)
        {
            var random = new Random(seed);
            var (x, z) = (0.6 + (random.NextDouble() * 0.6), -4 - random.NextDouble());
            box.Position = new UniversePosition(frame, new double3(x, groundAt(x, z) + 0.5, z));
            box.Rotation = Rotation.About(Normalize(new double3(random.NextDouble(), 1, random.NextDouble() - 0.5)), random.NextDouble() * 3);
            box.Scale = 0.8 + (random.NextDouble() * 0.4);
            near.Scale = 0.8 + (random.NextDouble() * 0.3);
            var distance = reach * near.Scale / 1.5;
            (x, z) = (-0.5 * distance, -0.85 * distance);
            near.Position = new UniversePosition(frame, new double3(x, groundAt(x, z), z));
            near.Rotation = Rotation.About(double3.UnitY, random.NextDouble() * Math.Tau);
            far.Scale = 0.8 + (random.NextDouble() * 0.3);
            distance = reach * far.Scale * 1.3;
            (x, z) = (0.25 * distance, -0.97 * distance);
            far.Position = new UniversePosition(frame, new double3(x, groundAt(x, z), z));
            far.Rotation = Rotation.About(double3.UnitY, random.NextDouble() * Math.Tau);
            var angle = random.NextDouble() * Math.Tau;
            renderer.Wind = new Wind(frame, new double3(Math.Cos(angle), 0.1, Math.Sin(angle)), 10 + (8 * (float)random.NextDouble()), 0.5f);
        }

        (double3 Position, double Yaw, double Pitch)[] stops = [(new(0, 1.7, 0), 0, 0.03), (new(-1, 1.2, -0.5), -0.06, 0.06)];
        void Stand(int stop)
        {
            var (at, yaw, pitch) = stops[stop];
            camera.Position = new UniversePosition(frame, new double3(at.X, groundAt(at.X, at.Z) + at.Y, at.Z));
            camera.Orientation = Rotation.Compose(Rotation.About(double3.UnitY, yaw), Rotation.About(double3.UnitX, pitch));
        }

        // Streaming settles once: the stops lie within 2 m of each other, so later Nodes that arrive or leave change only
        // which Nodes draw, never where a vertex was, and every Frame drawn from then on has terrain.
        var start = host.Client.FramesRun;
        Lay(1);
        Stand(0);
        Settle(host, terrain);
        var settled = host.Client.FramesRun;
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                Assert.NotEqual(ImpostorState.Failed, tree.Impostor!.State);
                return tree.Impostor.State == ImpostorState.Ready && tree.MaterialSlots.All(m => Whole(m.BaseColorTexture) && Whole(m.NormalTexture));
            },
            "the tree's maps and its Impostor");
        var baked = host.Client.FramesRun;

        using var readbacks = new Readbacks(renderer, size);
        var problems = new List<string>();
        var seen = new int[8];
        var swaying = 0;

        // The readback's Frame, after two Frames in which nothing moved: every texel's motion is +0 or -0. Returns how
        // many pixels in the area drew.
        int Check(string label, ViewArea area)
        {
            readbacks.Run(host);
            var (motion, materials) = (readbacks.Motion.Read<uint>(), readbacks.Materials.Read<ushort>());
            var (moving, drawn) = (0, 0);
            var (offset, extent) = area.Pixels(size);
            for (var i = 0; i < motion.Length; i++)
            {
                var material = materials[i] >> 8;
                var (x, y) = (i % size.X, i / size.X);
                var inside = x >= offset.X && x < offset.X + extent.X && y >= offset.Y && y < offset.Y + extent.Y;
                drawn += material != 0 && inside ? 1 : 0;
                seen[(material >> ThinGBuffer.SurfaceShift) & 7]++;
                swaying += (material & ThinGBuffer.SwaysBit) != 0 ? 1 : 0;
                if ((motion[i] & 0x7FFF7FFF) != 0 && moving++ < 5)
                {
                    problems.Add($"{label}: ({x}, {y}), material {material:X2}, moves {Decode(motion[i])}.");
                }
            }

            if (moving > 5)
            {
                problems.Add($"{label}: {moving} pixels move in all.");
            }

            return drawn;
        }

        void CheckStops(ShadingPreset preset, Msaa msaa)
        {
            renderer.Views[0].ShadingPreset = preset;
            renderer.Settings = renderer.Settings with { Msaa = msaa };
            Array.Clear(seen);
            swaying = 0;
            foreach (var seed in (int[])[1, 2])
            {
                Lay(seed);
                for (var stop = 0; stop < stops.Length; stop++)
                {
                    Stand(stop);
                    host.Client.RunFrame();
                    host.Client.RunFrame();
                    var drawn = Check($"{preset.Name}, {msaa}, Seed {seed}, stop {stop}", ViewArea.Full);
                    Assert.True(drawn > size.X * size.Y / 3, $"{preset.Name}, Seed {seed}, stop {stop}: only {drawn} of {size.X * size.Y} pixels drew.");
                }
            }

            // Each vertex path drew: cut-out leaves swaying in the wind, solid bark and cube, terrain, a sea, the Impostor, and
            // under Anime the outline hulls.
            var surfaces = string.Join(", ", Enum.GetValues<Surface>().Select(s => $"{s} {seen[(int)s]}"));
            TestContext.Current.TestOutputHelper?.WriteLine($"{preset.Name}, {msaa}: {surfaces}, swaying {swaying}");
            Assert.True(
                seen[(int)Surface.Solid] > 0 && seen[(int)Surface.Cutout] > 0 && seen[(int)Surface.Terrain] > 0 && seen[(int)Surface.Water] > 0 && seen[(int)Surface.Impostor] > 0 && swaying > 0
                && (preset != ShadingPreset.Anime || seen[(int)Surface.Outline] > 0),
                $"{preset.Name}, {msaa}: a vertex path drew nothing: {surfaces}, swaying {swaying}.");
        }

        CheckStops(ShadingPreset.Photoreal, Msaa.Off);

        // The far tree's Impostor moved sideways by Step along the camera's +x, the camera still and looking straight at
        // the Impostor sphere's centre, depth away: each Impostor pixel shows a point of the tree's surface within the
        // sphere, from depth - radius to depth + radius, so its motion is the move reprojected at a depth between those,
        // -Step * Projection.X / (2 z), and none across; every other pixel still holds 0.
        // A plain Impostor moves as its card through the centre, within the same bounds, and stays on for the checks below.
        var card = tree.Impostor!.Sphere;
        var radius = card.W * far.Scale;
        var centre = far.Position.Offset + Rotate(far.Rotation, new double3(card.X, card.Y, card.Z) * far.Scale);
        var depth = reach * far.Scale * 1.1;
        camera.Position = new UniversePosition(frame, centre + new double3(0, 0, depth));
        camera.Orientation = doubleQuat.Identity;
        const double Step = 0.5;
        var projection = new CameraView(camera, size.X / (double)size.Y).Projection;
        var (nearest, farthest) = ((float)(-Step * projection.X / (2 * (depth - radius))), (float)(-Step * projection.X / (2 * (depth + radius))));
        foreach (var plain in (bool[])[false, true])
        {
            var kind = plain ? "plain Impostor" : "Impostor";
            renderer.Settings = renderer.Settings with { PlainImpostors = plain };
            host.Client.RunFrame();
            host.Client.RunFrame();
            far.Position = new UniversePosition(frame, far.Position.Offset + new double3(Step, 0, 0));
            readbacks.Run(host);
            var (motions, kinds) = (readbacks.Motion.Read<uint>(), readbacks.Materials.Read<ushort>());
            var impostor = 0;
            for (var i = 0; i < motions.Length; i++)
            {
                var m = Decode(motions[i]);
                if (((kinds[i] >> (8 + ThinGBuffer.SurfaceShift)) & 7) != (int)Surface.Impostor)
                {
                    if ((motions[i] & 0x7FFF7FFF) != 0 && problems.Count < 40)
                    {
                        problems.Add($"The moved {kind}: ({i % size.X}, {i / size.X}), material {kinds[i] >> 8:X2}, not the Impostor, moves {m}.");
                    }

                    continue;
                }

                impostor++;
                var across = (Relative * MathF.Abs(m.X)) + Absolute;
                if (!(m.X >= nearest - ((Relative * -nearest) + Absolute) && m.X <= farthest + ((Relative * -farthest) + Absolute) && MathF.Abs(m.Y) <= across) && problems.Count < 40)
                {
                    problems.Add($"The moved {kind}: ({i % size.X}, {i / size.X}) moves {m}, not from ({nearest}, 0) to ({farthest}, 0).");
                }
            }

            TestContext.Current.TestOutputHelper?.WriteLine($"The moved {kind}: {impostor} pixels, motion from {nearest:G4} to {farthest:G4} across its sphere");
            Assert.True(impostor >= 50 && farthest < -50 * Absolute, $"The moved {kind} covers {impostor} pixels, at least 50 wanted, with motion from {nearest} to {farthest}.");
        }

        // Views are keyed by themselves, not by their index: an inset View at another pose draws two still Frames over the
        // first, then the first is removed and the inset becomes View 0. Its first Frame there has the inset's own last
        // camera or none, never the removed View's, so with nothing moving its motion is still 0 everywhere.
        var inset = new ViewArea(0.5f, 0.5f, 0.5f, 0.5f);
        var other = new Camera { VerticalFieldOfView = 1.0 };
        var (otherAt, otherYaw, otherPitch) = stops[1];
        other.Position = new UniversePosition(frame, new double3(otherAt.X + 1, groundAt(otherAt.X + 1, otherAt.Z) + otherAt.Y + 1, otherAt.Z));
        other.Orientation = Rotation.Compose(Rotation.About(double3.UnitY, otherYaw + 0.2), Rotation.About(double3.UnitX, otherPitch - 0.1));
        renderer.AddView(other, inset).SkyColor = new float3(0.5f, 0.6f, 0.75f);
        host.Client.RunFrame();
        host.Client.RunFrame();
        renderer.RemoveView(renderer.Views[0]);
        var insetDrawn = Check("the inset View, once the View under it is removed", inset);
        var (_, insetSize) = inset.Pixels(size);
        Assert.True(insetDrawn > insetSize.X * insetSize.Y / 3, $"The inset View drew only {insetDrawn} of its {insetSize.X * insetSize.Y} pixels.");

        Allocations.AssertNone(host.Client.RunFrame, runs: 10);

        // The View that is left takes the whole window and the first one's stops, and Lay puts the far tree back.
        renderer.Views[0].Area = ViewArea.Full;
        camera = other;
        CheckStops(ShadingPreset.Anime, Msaa.X4);

        Assert.True(problems.Count == 0, string.Join('\n', problems.Take(30)));
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Frames: {settled - start} to settle the terrain, {baked - settled} for the maps and Impostor, {host.Client.FramesRun - baked} for the rest");
    }

    public const string MovingCamera = "a moving camera and cube";
    public const string SwayingTree = "a swaying tree";
    public const string BendingTube = "a tube that bends on its bones";
    public const string WalkingAnimal = "a four-legged body that walks";
    public const string MorphingTerrain = "morphing terrain Nodes";

    public const string MorphingTrench = "morphing terrain Nodes around a trench";
    public const string MorphingWater = "a sea over morphing terrain Nodes";
    public const string MorphingHalfTerrain = "morphing terrain Nodes on the half grid";
    public const string MorphingHalfWater = "a sea over morphing terrain Nodes on the half grid";
    public const string SlidingRight = "a camera sliding along its +x";
    public const string SlidingUp = "a camera sliding along its +y";

    // Frame A at one pose or wind time, Frame B at the next, read back on B. The twin places every vertex as the
    // pre-pass's vertex shaders do, through their CPU mirrors in float, by B's pose and by A's, then rasterises the
    // triangles at the pixel centres, nearest first, interpolates both clip positions perspective-correct and takes
    // ThinGBuffer.MotionOf. Each pixel whose 5 x 5 neighbourhood sees one surface at a smooth depth holds the twin's
    // motion within the bound above; each pixel with nothing near it holds 0. The motion must be well above the bound,
    // and for terrain the morph's change must matter: a twin keeping B's morph factor in A misses many pixels. The sliding
    // rows hold the motion to its value worked by hand as well.
    [Theory]
    [InlineData(MovingCamera)]
    [InlineData(SwayingTree)]
    [InlineData(BendingTube)]
    [InlineData(WalkingAnimal)]
    [InlineData(MorphingTerrain)]
    [InlineData(MorphingTrench)]
    [InlineData(MorphingWater)]
    [InlineData(MorphingHalfTerrain)]
    [InlineData(MorphingHalfWater)]
    [InlineData(SlidingRight)]
    [InlineData(SlidingUp)]
    public void The_pre_pass_writes_the_motion_a_CPU_twin_of_the_vertex_shaders_gives(string scene)
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(MotionTests) + " twin", folder, new int2(128, 96));
        var renderer = host.Game.Rendering;
        host.Client.RunFrame();
        var size = renderer.MainSwapchain.Extent;
        var frame = new ReferenceFrames().Root;
        using var readbacks = new Readbacks(renderer, size);
        var (twin, least, byHand) = scene switch
        {
            MovingCamera => (MovingCube(host, readbacks, size, frame), 1500, default(float2?)),
            SwayingTree => (Swaying(host, readbacks, size, frame), 300, null),
            BendingTube => (Bending(host, readbacks, size, frame), 700, null),
            WalkingAnimal => (Walking(host, readbacks, size, frame), 700, null),
            MorphingTerrain => (Morphing(host, readbacks, size, frame, sea: null), 6000, null),
            MorphingTrench => (Morphing(host, readbacks, size, frame, sea: null, hasTrench: true), 6000, null),
            MorphingWater => (Morphing(host, readbacks, size, frame, sea: 2, hasLevels: true), 4000, null),
            MorphingHalfTerrain => (Morphing(host, readbacks, size, frame, sea: null, TerrainGrid.Half, hasLevels: true, isBackwards: true), 6000, null),
            MorphingHalfWater => (Morphing(host, readbacks, size, frame, sea: 2, TerrainGrid.Half, hasLevels: true), 4000, null),
            _ => Sliding(host, readbacks, size, frame, up: scene == SlidingUp),
        };

        var motion = readbacks.Motion.Read<uint>();
        var materials = readbacks.Materials.Read<ushort>();
        var problems = new List<string>();
        var magnitudes = new List<float>();
        var (empty, morphed) = (0, 0);
        var (dry, wet) = (0, 0);
        var worst = 0f;
        for (var y = 2; y < size.Y - 2; y++)
        {
            for (var x = 2; x < size.X - 2; x++)
            {
                // The drawn shoreline is the twin's crossing of ground and sea, within a pixel.
                var i = (y * size.X) + x;
                if (scene is MorphingWater or MorphingHalfWater && twin.Id[i] != 0 && twin.Clear(x, y, 1))
                {
                    var water = ((materials[i] >> (8 + ThinGBuffer.SurfaceShift)) & 7) == (int)Surface.Water;
                    dry += twin.Id[i] == 1 ? 1 : 0;
                    wet += twin.Id[i] == Twin.Water ? 1 : 0;
                    if (water != (twin.Id[i] == Twin.Water))
                    {
                        problems.Add($"({x}, {y}): {(water ? "water" : "ground")} is drawn, not what the twin sees.");
                    }
                }

                if (!twin.Clear(x, y, 2))
                {
                    continue;
                }

                var gpu = Decode(motion[i]);
                if (twin.Id[i] == 0)
                {
                    empty++;
                    if (motion[i] != 0 || materials[i] != 0)
                    {
                        problems.Add($"({x}, {y}) sees nothing but holds motion {gpu}, material {materials[i]:X4}.");
                    }

                    continue;
                }

                var want = twin.Motion[i];
                var gradient = twin.Gradient(x, y);
                var bound = new float2(
                    (Relative * MathF.Abs(want.X)) + Absolute + (gradient.X * PerGradient), (Relative * MathF.Abs(want.Y)) + Absolute + (gradient.Y * PerGradient));
                var off = new float2(MathF.Abs(gpu.X - want.X), MathF.Abs(gpu.Y - want.Y));
                worst = MathF.Max(worst, MathF.Max(off.X / bound.X, off.Y / bound.Y));
                if (materials[i] == 0 || !(off.X <= bound.X && off.Y <= bound.Y))
                {
                    problems.Add($"({x}, {y}): motion {gpu} for {want}, off by {off} with a bound of {bound}; material {materials[i]:X4}.");
                }

                if (byHand is { } hand
                    && !(MathF.Abs(gpu.X - hand.X) <= (Relative * MathF.Abs(hand.X)) + Absolute && MathF.Abs(gpu.Y - hand.Y) <= (Relative * MathF.Abs(hand.Y)) + Absolute))
                {
                    problems.Add($"({x}, {y}): motion {gpu}, not {hand} as worked by hand.");
                }

                magnitudes.Add(MathF.Sqrt((want.X * want.X) + (want.Y * want.Y)));
                var same = twin.SameMorph[i];
                morphed += MathF.Abs(same.X - want.X) > bound.X || MathF.Abs(same.Y - want.Y) > bound.Y ? 1 : 0;
            }
        }

        magnitudes.Sort();
        var median = magnitudes.Count > 0 ? magnitudes[magnitudes.Count / 2] : 0;
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{scene}: {magnitudes.Count} pixels compared, {empty} empty, median motion {median:G3}, largest {(magnitudes.Count > 0 ? magnitudes[^1] : 0):G3}, " +
            $"worst error {worst:F3} of the bound, {morphed} pixels the morph's change moves past the bound");
        Assert.True(problems.Count == 0, $"{problems.Count} pixels are off:\n" + string.Join('\n', problems.Take(20)));

        // 50 times the bound's constant: the comparison is of motion, not of rounding.
        Assert.True(magnitudes.Count >= least && median >= 50 * Absolute, $"{scene}: {magnitudes.Count} pixels compared, at least {least} wanted; median motion {median}.");
        Assert.True(morphed >= (scene switch { MorphingTerrain => 500, MorphingHalfTerrain => 300, _ => 0 }), $"Only {morphed} pixels' motion depends on the morph's change.");
        Assert.True(scene is not (MorphingWater or MorphingHalfWater) || (dry >= 1000 && wet >= 1000), $"The shoreline is hardly in view: {dry} pixels of ground, {wet} of water.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // Ground that rises in a fade under a camera that stands still: each pixel's motion is from where its point was a Frame ago,
    // or TAA would smear it.
    [Fact]
    public void Ground_that_fades_from_step_to_step_moves_for_a_camera_that_stands_still()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(MotionTests) + " step", folder, new int2(128, 96));
        var renderer = host.Game.Rendering;
        host.Client.RunFrame();
        var size = renderer.MainSwapchain.Extent;
        var frame = new ReferenceFrames().Root;
        using var readbacks = new Readbacks(renderer, size);
        var land = new TerrainGenerator().Generate(
            new TerrainRecipe { Seed = new Seed(15), Radius = 20_000, BaseHeight = 100, ContinentOctaves = 1, ContinentHeight = 0.01, DetailOctaves = 1, DetailWavelength = 200, DetailHeight = 0.01 },
            new GenContext(new GenScratch(0)));
        const double Rise = 4;
        using var step = new RaisedStep(land, double3.UnitY, 0.02, Rise);
        var top = land.Radius + land.Sample(double3.UnitY).Height;
        var terrain = renderer.AddTerrain(land, new UniversePosition(frame, new double3(0, -top, 0)), new TerrainOptions { PixelError = 2, CanChange = true, ChangeSeconds = 1 });
        var camera = new Camera { Position = new UniversePosition(frame, new double3(0, 40, 0)), Orientation = Rotation.About(double3.UnitX, -0.9) };
        renderer.AddView(camera);
        Settle(host, terrain);
        terrain.ChangeTo(step);
        Eventually.Until(
            () =>
            {
                host.Time.Advance(TimeSpan.FromSeconds(0.02));
                host.Client.RunFrame();
                return terrain.Streamer.ToCome < 0.6;
            },
            "the fade to be on its way");
        var (toCome, before) = (terrain.Streamer.ToCome, terrain.Streamer.ToComeBefore);
        readbacks.Run(host);

        // By hand: the pixel's ray to level ground at its height now, and that point as much lower as it was.
        Assert.InRange(before - toCome, 0.01, 0.05);
        var motion = readbacks.Motion.Read<uint>();
        var view = new CameraView(camera, size.X / (double)size.Y);
        var tan = Math.Tan(camera.VerticalFieldOfView / 2);
        var worst = 0.0;
        for (var y = 8; y < size.Y - 8; y += 4)
        {
            for (var x = 8; x < size.X - 8; x += 4)
            {
                var (right, up) = ((((x + 0.5) / size.X * 2) - 1) * tan * size.X / size.Y, (1 - ((y + 0.5) / size.Y * 2)) * tan);
                var ray = Rotate(camera.Orientation, new double3(right, up, -1));
                var point = ray * ((40 - (Rise * (1 - toCome))) / -ray.Y);
                var want = ThinGBuffer.MotionOf(Clip(view, ToSingle(point)), Clip(view, ToSingle(point - new double3(0, Rise * (before - toCome), 0))));
                var gpu = Decode(motion[(y * size.X) + x]);
                Assert.True(Length(new float3(want.X, want.Y, 0)) > 1e-4f);
                worst = Math.Max(worst, Length(new float3(gpu.X - want.X, gpu.Y - want.Y, 0)) / Length(new float3(want.X, want.Y, 0)));
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{worst:P1} off at worst, {before - toCome:F3} of the rise in the Frame");
        Assert.InRange(worst, 0, 0.05);

        // Nothing moves any more once it is over.
        Eventually.Until(
            () =>
            {
                host.Time.Advance(TimeSpan.FromSeconds(0.05));
                host.Client.RunFrame();
                return !terrain.IsChanging;
            },
            "the step to end");
        Settle(host, terrain);
        readbacks.Run(host);
        Assert.All(readbacks.Motion.Read<uint>().ToArray(), texel => Assert.Equal(0u, texel));
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);

        static float3 ToSingle(double3 v) => new((float)v.X, (float)v.Y, (float)v.Z);
    }

    // A cube turned off every axis seen by a camera turned too, as the pre-pass test's: between A and B the camera steps
    // 16 cm and turns by 1.7 and 0.6 degrees, the cube moves 5 cm and turns 1.1 degrees about another axis.
    private static Twin MovingCube(TestHost host, Readbacks readbacks, int2 size, FrameId frame)
    {
        var renderer = host.Game.Rendering;
        var camera = new Camera
        {
            Position = new UniversePosition(frame, new double3(0.4, 0.3, 4)),
            Orientation = Rotation.Compose(Rotation.About(double3.UnitY, 0.12), Rotation.About(double3.UnitX, -0.08)),
        };
        renderer.AddView(camera);
        var (vertices, indices) = ViewTests.Cube();
        var mesh = renderer.CreateMesh(vertices, indices, [new MeshDetailLevel(0, indices.Length, 0)], new Material { Roughness = 0.4f });
        var cube = renderer.AddMesh(mesh, new UniversePosition(frame, default));
        cube.Scale = 1.6;
        cube.Rotation = Rotation.About(Normalize(new double3(1, 2, 0.5)), 0.8);
        host.Client.RunFrame();
        host.Client.RunFrame();
        var aspect = size.X / (double)size.Y;
        var before = new CameraView(camera, aspect);
        var placedBefore = Group(before, cube);

        camera.Position = new UniversePosition(frame, new double3(0.55, 0.27, 3.9));
        camera.Orientation = Rotation.Compose(Rotation.About(double3.UnitY, 0.15), Rotation.About(double3.UnitX, -0.07));
        cube.Position = new UniversePosition(frame, new double3(0.04, -0.03, 0.02));
        cube.Rotation = Rotation.Compose(Rotation.About(double3.UnitY, 0.02), cube.Rotation);
        readbacks.Run(host);
        var now = new CameraView(camera, aspect);
        var placedNow = Group(now, cube);

        var twin = new Twin(size);
        var corners = vertices.Select(v => Corner.Of(Clip(now, placedNow.Place(Unmoved, v.Position)), Clip(before, placedBefore.Place(Unmoved, v.Position)))).ToArray();
        for (var t = 0; t < indices.Length; t += 3)
        {
            twin.Draw(corners[indices[t]], corners[indices[t + 1]], corners[indices[t + 2]], 1);
        }

        return twin;
    }

    // A tube of eight bones with no legs and no Skeleton that curls while it and the camera move. Held in its pose first, it
    // writes no motion; and seen first from far off, it has only then been bent in the level it shows.
    private static Twin Bending(TestHost host, Readbacks readbacks, int2 size, FrameId frame)
    {
        var renderer = host.Game.Rendering;
        var camera = new Camera { Position = new UniversePosition(frame, new double3(0.3, 0.9, 40)), VerticalFieldOfView = 0.9 };
        renderer.AddView(camera);
        var tube = LimbMesh.Tube(bones: 8, length: 2, radius: 0.3f);
        var mesh = renderer.CreateMesh(tube.Vertices, tube.Indices, tube.Levels, new Material { Roughness = 0.5f }, tube.Bones);
        var instance = renderer.AddMesh(mesh, new UniversePosition(frame, default));
        var axis = new Vector3(0.3f, 0.2f, 1);
        instance.SetPose(LimbMesh.Curl(tube, axis, 0.1f));
        host.Client.RunFrame();

        // The last level for the View, and what the nearest sun cascade and the lamps draw a caster in, however far off.
        Assert.InRange(instance.Shape!.Held, 2, ShadowSettings.LastLevel);
        var coarse = renderer.ViewPass!.BentVertices;
        camera.Position = new UniversePosition(frame, new double3(0.3, 0.9, 3));
        host.Client.RunFrame();
        Assert.Equal(0, instance.Shape.Held);
        Assert.InRange(renderer.ViewPass.BentVertices, 5 * coarse, tube.Vertices.Length);

        // The same pose again is no new pose.
        instance.SetPose(LimbMesh.Curl(tube, axis, 0.1f));
        readbacks.Run(host);
        Assert.Equal(0, renderer.ViewPass.BentVertices);
        Assert.All(readbacks.Motion.Read<uint>().ToArray(), static texel => Assert.Equal(0u, texel & 0x7FFF7FFF));

        // Teleported, turned and curled the other way in one Frame, but cut: no motion either.
        instance.Position = new UniversePosition(frame, new double3(0.6, -0.4, 0.5));
        instance.Rotation = Rotation.About(double3.UnitY, 1);
        instance.SetPose(LimbMesh.Curl(tube, axis, -0.3f));
        instance.Cut();
        readbacks.Run(host);
        Assert.True(renderer.ViewPass.BentVertices > 0);
        Assert.All(readbacks.Motion.Read<uint>().ToArray(), static texel => Assert.Equal(0u, texel & 0x7FFF7FFF));
        instance.Position = new UniversePosition(frame, default);
        instance.Rotation = doubleQuat.Identity;
        instance.SetPose(LimbMesh.Curl(tube, axis, 0.1f));
        host.Client.RunFrame();

        var (before, placedBefore, rowsBefore) = (new CameraView(camera, size.X / (double)size.Y), default(GroupView), instance.Shape.Rows.ToArray());
        placedBefore = Group(before, instance);
        camera.Position = new UniversePosition(frame, new double3(0.34, 0.88, 2.97));
        instance.Position = new UniversePosition(frame, new double3(-0.02, 0.01, 0));
        instance.Rotation = Rotation.About(double3.UnitY, 0.03);
        instance.SetPose(LimbMesh.Curl(tube, axis, 0.13f));
        readbacks.Run(host);
        return Bent(
            [.. tube.Vertices.Select(static v => v.Position)], tube.Bones.Weights.AsSpan(), tube.Indices.AsSpan(tube.Levels[0].FirstIndex, tube.Levels[0].IndexCount), size, instance, before, placedBefore, rowsBefore, new CameraView(camera, size.X / (double)size.Y));
    }

    // A plain four-legged body, handed over as a Generator hands one over (MeshBundle), on the Pose a GaitDriver walks it with, seen from the side by a camera that stands still.
    private static Twin Walking(TestHost host, Readbacks readbacks, int2 size, FrameId frame)
    {
        var renderer = host.Game.Rendering;
        var ground = new LevelGround(6_371_000);
        var (body, skeleton, gait) = LimbMesh.FourLegged();
        var driver = new GaitDriver(skeleton, gait);
        var bundle = body.Bundle();
        var instance = renderer.AddMesh(renderer.CreateMesh(bundle, [new Material { Roughness = 0.6f }]), new UniversePosition(frame, default));
        var camera = new Camera { VerticalFieldOfView = 0.9 };
        renderer.AddView(camera);

        // From the pole, along +z: metres walked, as an angle.
        const double Seconds = 1.0 / 30;
        void Step(int step)
        {
            var angle = step * Seconds * gait.Speed / ground.Radius;
            var motion = new CreatureMotion(new double3(0, Math.Cos(angle), Math.Sin(angle)), new double3(0, -Math.Sin(angle), Math.Cos(angle)), gait.Speed);
            driver.Advance(ground, motion, Seconds);
            instance.Position = new UniversePosition(frame, driver.Pose.Origin);
            instance.Rotation = driver.Pose.Axes;
            instance.SetPose(driver.Pose.Bones);
        }

        for (var step = 0; step < 40; step++)
        {
            Step(step);
        }

        // The body faces +z: from its left, +x, so that it walks across the picture.
        camera.Position = new UniversePosition(frame, driver.Pose.Origin + new double3(2.2, 0.8, 0.1));
        camera.Orientation = Rotation.About(double3.UnitY, Math.PI / 2);
        host.Client.RunFrame();
        host.Client.RunFrame();
        var view = new CameraView(camera, size.X / (double)size.Y);
        var (placedBefore, rowsBefore) = (Group(view, instance), instance.Shape!.Rows.ToArray());
        Step(40);
        readbacks.Run(host);
        var level = bundle.Levels[0];
        return Bent([.. level.Vertices.ToArray().Select(static v => new float3(v.Position.X, v.Position.Y, v.Position.Z))], level.Weights, level.Indices, size, instance, view, placedBefore, rowsBefore, view);
    }

    // The twin of a bent body in its finest level: each vertex where the pose before and the pose now put it (PosedShape.Bent).
    private static Twin Bent(float3[] rest, ReadOnlySpan<BoneWeights> weights, ReadOnlySpan<uint> indices, int2 size, MeshInstance instance, in CameraView before, in GroupView placedBefore, float4[] rowsBefore, in CameraView now)
    {
        var placedNow = Group(now, instance);
        var rows = instance.Shape!.Rows.ToArray();
        var corners = new Corner[rest.Length];
        for (var v = 0; v < corners.Length; v++)
        {
            corners[v] = Corner.Of(
                Clip(now, placedNow.Place(Unmoved, PosedShape.Bent(rows, weights[v], rest[v]))), Clip(before, placedBefore.Place(Unmoved, PosedShape.Bent(rowsBefore, weights[v], rest[v]))));
        }

        var twin = new Twin(size);
        for (var t = 0; t < indices.Length; t += 3)
        {
            twin.Draw(corners[indices[t]], corners[indices[t + 1]], corners[indices[t + 2]], 1);
        }

        return twin;
    }

    // Ground without a slope.
    private sealed class LevelGround(double radius) : ISurface
    {
        public double Radius => radius;

        public bool IsForLookingOnly => false;

        public HeightRange Bounds(NodeId node) => new(0, 0);

        public SurfaceEstimate Estimate(NodeId node) => new(0, 0.3f, 0);

        public void Build(NodeId node, SurfaceChunk chunk) => throw new NotSupportedException();

        public SurfaceSample Sample(double3 direction) => new(0, direction);
    }

    // The sign and units of motion, worked by hand apart from ThinGBuffer.MotionOf: a turned camera slides by Slide along
    // its own +x or +y in front of a wall facing it Depth away, nothing else moving, so every pixel of the wall moves alike.
    // A point at view x, y and depth z is at NDC (Projection.X * x / z, -Projection.Y * y / z), +y down (clip y = -f y).
    // Sliding along +x, the point was at view x + Slide in the last Frame: motion.x = before - now = +Slide * Projection.X
    // / (2 Depth), motion.y = 0. Sliding along +y, it was at view y + Slide, so higher on the screen, a smaller NDC y:
    // motion.y = -Slide * Projection.Y / (2 Depth), motion.x = 0.
    private static (Twin Twin, int Least, float2? ByHand) Sliding(TestHost host, Readbacks readbacks, int2 size, FrameId frame, bool up)
    {
        const double Depth = 4;
        const double Slide = 0.05;
        var renderer = host.Game.Rendering;
        var camera = new Camera
        {
            Position = new UniversePosition(frame, new double3(0.3, 1.2, 2)),
            Orientation = Rotation.Compose(Rotation.About(double3.UnitY, 0.3), Rotation.About(double3.UnitX, -0.2)),
            VerticalFieldOfView = 1.0,
        };
        renderer.AddView(camera);
        var aspect = size.X / (double)size.Y;
        var before = new CameraView(camera, aspect);
        MeshVertex[] vertices =
        [
            new(new float3(-1, -1, 0), float3.UnitZ), new(new float3(1, -1, 0), float3.UnitZ), new(new float3(1, 1, 0), float3.UnitZ), new(new float3(-1, 1, 0), float3.UnitZ),
        ];
        uint[] indices = [0, 1, 2, 0, 2, 3];
        var wall = renderer.AddMesh(renderer.CreateMesh(vertices, indices, [new MeshDetailLevel(0, indices.Length, 0)], new Material { Roughness = 0.5f }), new UniversePosition(frame, before.Origin - (before.AxisZ * Depth)));
        wall.Rotation = camera.Orientation;
        wall.Scale = 5;
        host.Client.RunFrame();
        host.Client.RunFrame();
        var placed = Group(before, wall);

        camera.Position = new UniversePosition(frame, before.Origin + ((up ? before.AxisY : before.AxisX) * Slide));
        readbacks.Run(host);
        var now = new CameraView(camera, aspect);
        var placedNow = Group(now, wall);
        var twin = new Twin(size);
        var corners = vertices.Select(v => Corner.Of(Clip(now, placedNow.Place(Unmoved, v.Position)), Clip(before, placed.Place(Unmoved, v.Position)))).ToArray();
        twin.Draw(corners[0], corners[1], corners[2], 1);
        twin.Draw(corners[0], corners[2], corners[3], 1);
        var projection = now.Projection;
        var hand = up ? new float2(0, (float)(-Slide * projection.Y / (2 * Depth))) : new float2((float)(Slide * projection.X / (2 * Depth)), 0);
        return (twin, 9000, hand);
    }

    // A hand-made Foliage mesh of six leaves, each its own Wind Word per corner, turned and scaled as a MeshInstance and
    // seen by a still camera, in a gusting 14 m/s wind held at 10 s in A and a thirtieth of a second later in B. It has
    // no Impostor, so it sways in the full wind (mesh.slang's calm is 1).
    private static Twin Swaying(TestHost host, Readbacks readbacks, int2 size, FrameId frame)
    {
        var renderer = host.Game.Rendering;
        var camera = new Camera { Position = new UniversePosition(frame, new double3(0, 2.4, 4.2)), Orientation = Rotation.About(double3.UnitX, -0.03), VerticalFieldOfView = 1.0 };
        renderer.AddView(camera);

        // Leaves 0.9 m square in the mesh's x-y plane, facing +z, in two rows at 1.2 m and 2.8 m; the corners' words
        // (lever, phase, flutter, size) differ, so the sway varies across each leaf.
        var vertices = new List<MeshVertex>();
        var indices = new List<uint>();
        for (var leaf = 0; leaf < 6; leaf++)
        {
            var centre = new float3(((leaf % 3) - 1) * 1.4f, 1.2f + ((leaf / 3) * 1.6f), (leaf % 2) * 0.3f);
            var first = (uint)vertices.Count;
            foreach (var (u, v) in ((float, float)[])[(-1, -1), (1, -1), (1, 1), (-1, 1)])
            {
                var corner = vertices.Count;
                var word = Word(60 + ((corner * 37) % 190), (corner * 53) % 256, 90 + ((corner * 29) % 160), 40 + (leaf * 40));
                vertices.Add(new MeshVertex(centre + new float3(u * 0.45f, v * 0.45f, 0), float3.UnitZ, Color: word));
            }

            indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
        }

        var mesh = renderer.CreateMesh([.. vertices], [.. indices], [new MeshDetailLevel(0, indices.Count, 0)], new Material { Roughness = 0.6f, DoubleSided = true }, VertexKind.Foliage);
        var tree = renderer.AddMesh(mesh, new UniversePosition(frame, new double3(0.2, 0, 0)));
        tree.Rotation = Rotation.About(double3.UnitY, 0.5);
        tree.Scale = 1.1;
        var wind = new Wind(frame, new double3(1, 0, 0.3), 14, 0.5f);
        renderer.Wind = wind;
        const double First = 10;
        const double Second = 10 + (1.0 / 30);
        renderer.ViewPass!.WindSeconds = First;
        host.Client.RunFrame();
        host.Client.RunFrame();
        renderer.ViewPass.WindSeconds = Second;
        readbacks.Run(host);

        // The wind as ViewPass.WindIn hands it to the View, and the instance's phase from its slot in the pool.
        var view = new CameraView(camera, size.X / (double)size.Y);
        var group = Group(view, tree);
        var scale = wind.Strength / Math.Sqrt(Dot(wind.Direction, wind.Direction));
        var drive = new float4((float)(wind.Direction.X * scale), (float)(wind.Direction.Y * scale), (float)(wind.Direction.Z * scale), wind.GustShare);
        var phase = FoliageWind.Phase(default, (uint)tree.Slot);
        var response = FoliageWind.Response(mesh.WindStiffness);
        var twin = new Twin(size);
        var corners = vertices.Select(v =>
        {
            var word = Unpack(v.Color);
            var now = Swayed(v.Position, v.Normal, word, group, drive, (float)(Second % FoliageWind.Period), phase, response, mesh.WindHeight);
            var before = Swayed(v.Position, v.Normal, word, group, drive, (float)(First % FoliageWind.Period), phase, response, mesh.WindHeight);
            return Corner.Of(Clip(view, group.Place(Unmoved, now)), Clip(view, group.Place(Unmoved, before)));
        }).ToArray();
        for (var t = 0; t < indices.Count; t += 3)
        {
            twin.Draw(corners[indices[t]], corners[indices[t + 1]], corners[indices[t + 2]], 1 + (t / 6));
        }

        return twin;
    }

    // Hills 60 m high and 200 m across, seen from 40 m above the ground at the origin looking 40 degrees down, so the View
    // spans several levels' morph bands. Between A and B the camera moves 8 m along the ground and 1 m down and
    // turns by about a degree: vertices in a band slide as their distance changes. The twin builds each Node's Surface
    // Chunk, encodes and morphs its 65 x 65 grid by TerrainPosition and TerrainMorph with B's selection, edges and
    // morph ranges, by B's eye and by A's (B's samples shifted by the eye's move, as terrain.slang does), and
    // triangulates each quad along its (i, j) to (i + 1, j + 1) diagonal. Skirts hang under the edges and never show here.
    // With a sea, `sea` metres above the ground under the origin, the same grid is drawn again at its level, lifted and
    // morphed as water.slang does; the drowned Nodes' coarser grid is the same surface to well under a pixel.
    // With levels, each level's ground lies differently, so a vertex is only right on the way to its parent's.
    // With a trench, its Nodes are finer than those beside them, and edges between Nodes of a level take the range both share.
    // Backwards, the camera moves 25 m away from the ground ahead, so some Nodes there have gone all the way to their parent's grid only since the
    // last Frame: drawn without the points between already, those points' motion would be wrong. That ground isn't fitted to
    // its grid, as such ground is never drawn so.
    private static Twin Morphing(TestHost host, Readbacks readbacks, int2 size, FrameId frame, double? sea, TerrainGrid grid = TerrainGrid.Full, bool hasTrench = false, bool hasLevels = false, bool isBackwards = false)
    {
        var renderer = host.Game.Rendering;
        renderer.Settings = renderer.Settings with { TerrainGrid = grid };
        var step = grid == TerrainGrid.Half ? 2 : 1;

        // On the half grid each level shows a quarter of the error, so these hills want more Nodes than 2,048 slots hold.
        var (terrain, _) = AddGround(renderer, frame, radius: 6_371_000, detailHeight: 60, detailOctaves: hasTrench ? 1 : 6, sea, slots: 2048 * step, hasTrench, hasLevels, fitsGrid: !isBackwards);
        var camera = new Camera { Position = new UniversePosition(frame, new double3(0, 40, 0)), Orientation = Rotation.About(double3.UnitX, -0.7), VerticalFieldOfView = 1.0 };
        renderer.AddView(camera);
        Settle(host, terrain);
        var aspect = size.X / (double)size.Y;
        var before = new CameraView(camera, aspect);

        camera.Position = new UniversePosition(frame, isBackwards ? new double3(6, 38, 24) : new double3(0.5, 39, -8));
        camera.Orientation = Rotation.Compose(Rotation.About(double3.UnitY, 0.015), Rotation.About(double3.UnitX, -0.69));
        readbacks.Run(host);
        var now = new CameraView(camera, aspect);

        // TerrainDraw.Prepare's eye, detail and turn into the camera frame's axes, for B and A.
        var surface = terrain.Surface;
        var centre = terrain.Centre.Offset;
        var tanHalfHeight = Math.Tan(camera.VerticalFieldOfView * 0.5);
        var eyeNow = now.Origin - centre;
        var eye = new TerrainEye(eyeNow, now.AxisX, now.AxisY, now.AxisZ, tanHalfHeight * aspect, tanHalfHeight, size.Y);
        var unit = terrain.Pool.Unit;
        var offset = TerrainPosition.Eye(eyeNow, unit);
        var move = eyeNow - (before.Origin - centre);
        var shift = new float3((float)move.X, (float)move.Y, (float)move.Z);
        var turnNow = now.Relative(FrameTransform.Identity, centre, doubleQuat.Identity, 1);
        var turnBefore = before.Relative(FrameTransform.Identity, centre, doubleQuat.Identity, 1);

        var twin = new Twin(size);
        var chunk = new SurfaceChunk { GridStep = step };
        const int length = SurfaceChunk.Stride * SurfaceChunk.Stride;
        var own = (Now: new float3[length], Before: new float3[length], LevelNow: new float3[length], LevelBefore: new float3[length]);
        var parent = (Now: new float3[length], Before: new float3[length], LevelNow: new float3[length], LevelBefore: new float3[length]);
        var corners = new Corner[SurfaceChunk.Samples * SurfaceChunk.Samples];
        var drawn = terrain.Streamer.Select(eye).ToArray(); // the View's own selection again: settled, so the same
        var between = 0;
        foreach (var node in drawn)
        {
            // Its parent's samples too, which it morphs into.
            Place(node.Node.Level > 0 ? node.Node.Parent : node.Node, parent);
            Place(node.Node, own);
            DrawGrid(node, own.Now, own.Before, parent.Now, parent.Before, 1);
            if (chunk.Liquid is not null)
            {
                DrawGrid(node, own.LevelNow, own.LevelBefore, parent.LevelNow, parent.LevelBefore, Twin.Water);
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"Terrain: {drawn.Length} Nodes in view of {terrain.Streamer.Selected.Length} selected, {terrain.Stats}, {between} vertices morphing by an edge's own range");
        Assert.Equal(hasTrench, between > 0);
        return twin;

        void Place(NodeId node, (float3[] Now, float3[] Before, float3[] LevelNow, float3[] LevelBefore) into)
        {
            surface.Build(node, chunk);
            chunk.BuildLiquid(surface);
            for (var n = 0; n < length; n++)
            {
                into.Now[n] = TerrainPosition.Relative(TerrainPosition.Sample(chunk.Points[n], chunk.Normals[n], unit), offset);
                into.Before[n] = into.Now[n] + shift;
                if (!chunk.LiquidDepths.IsEmpty)
                {
                    var up = Normalize(chunk.Points[n]);
                    var lift = new float3((float)up.X, (float)up.Y, (float)up.Z) * chunk.LiquidDepths[n];
                    into.LevelNow[n] = into.Now[n] + lift;
                    into.LevelBefore[n] = into.Before[n] + lift;
                }
            }
        }

        // The morph goes by the ground's distance, for the ground's own grid and for the liquid's above it.
        void DrawGrid(in TerrainNode node, float3[] placedNow, float3[] placedBefore, float3[] coarserNow, float3[] coarserBefore, int id)
        {
            for (var j = 0; j < SurfaceChunk.Samples; j += step)
            {
                for (var i = 0; i < SurfaceChunk.Samples; i += step)
                {
                    var index = SurfaceChunk.IndexOf(i, j);
                    var factorNow = TerrainMorph.Factor(node.Selection, i, j, Length(own.Now[index]));
                    var factorBefore = TerrainMorph.Factor(node.Selection, i, j, Length(own.Before[index]));
                    var isEdge = (i == 0 && node.Selection.MixedEdges.HasFlag(NodeEdges.MinX)) || (i == SurfaceChunk.Quads && node.Selection.MixedEdges.HasFlag(NodeEdges.MaxX))
                        || (j == 0 && node.Selection.MixedEdges.HasFlag(NodeEdges.MinY)) || (j == SurfaceChunk.Quads && node.Selection.MixedEdges.HasFlag(NodeEdges.MaxY));
                    between += isEdge && ((i | j) & step) != 0 && factorNow is > 0 and < 1 ? 1 : 0;
                    corners[(j * SurfaceChunk.Samples) + i] = new Corner(
                        Clip(now, Turn(turnNow, TerrainMorph.Position(node.Node, placedNow, coarserNow, i, j, step, factorNow))),
                        Clip(before, Turn(turnBefore, TerrainMorph.Position(node.Node, placedBefore, coarserBefore, i, j, step, factorBefore))),
                        Clip(before, Turn(turnBefore, TerrainMorph.Position(node.Node, placedBefore, coarserBefore, i, j, step, factorNow))));
                }
            }

            for (var j = 0; j < SurfaceChunk.Quads; j += step)
            {
                for (var i = 0; i < SurfaceChunk.Quads; i += step)
                {
                    var a = (j * SurfaceChunk.Samples) + i;
                    var c = a + (step * (SurfaceChunk.Samples + 1));
                    twin.Draw(corners[a], corners[a + step], corners[c], id);
                    twin.Draw(corners[a], corners[c], corners[c - step], id);
                }
            }
        }
    }

    // mesh.slang's swayed for a MeshInstance with no Impostor: the View's wind turned from the frame's axes into the
    // mesh's by the transpose of its group's rows (its record's turn is none), then FoliageWind.Displaced.
    private static float3 Swayed(float3 local, float3 normal, float4 word, in GroupView group, float4 wind, float time, float phase, float response, float height)
    {
        var w = new float3(wind.X, wind.Y, wind.Z);
        if (Dot(w, w) <= 0)
        {
            return local;
        }

        var inMesh = (Xyz(group.Row0) * w.X) + (Xyz(group.Row1) * w.Y) + (Xyz(group.Row2) * w.Z);
        var across = MathF.Sqrt((inMesh.X * inMesh.X) + (inMesh.Z * inMesh.Z));
        var direction = across > 0 ? new float3(inMesh.X / across, 0, inMesh.Z / across) : default;
        var strength = Length(w) * (across / MathF.Max(Length(inMesh), 1e-12f));
        return FoliageWind.Displaced(local, normal, word, direction, strength, wind.W, time, phase, response, height);
    }

    // A MeshInstance's GroupView as ViewPass.WriteGroupViews makes it, and the record it writes for it: its own group at
    // the group's origin, unturned and unscaled.
    private static GroupView Group(in CameraView camera, MeshInstance instance) =>
        new(camera.Relative(FrameTransform.Identity, instance.Position.Offset, instance.Rotation, instance.Scale), (float)Math.Abs(instance.Scale));

    private static readonly InstanceRecord Unmoved = new(default, doubleQuat.Identity, 1, 0, new float3(1));

    // A camera-relative point's clip x, y and w, as the vertex shaders' clipWith.
    private static float3 Clip(in CameraView camera, float3 relative)
    {
        var clip = camera.Clip(camera.ToView(relative));
        return new float3(clip.X, clip.Y, clip.W);
    }

    // v turned by a unit quaternion.
    private static double3 Rotate(doubleQuat q, double3 v)
    {
        var u = new double3(q.X, q.Y, q.Z);
        var t = Cross(u, v) * 2;
        return v + (t * q.W) + Cross(u, t);
    }

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    // terrain.slang's turned: body axes into the camera frame's.
    private static float3 Turn(in CameraRelative turn, float3 p) => new(Dot(turn.Row0, p), Dot(turn.Row1, p), Dot(turn.Row2, p));

    private static uint Word(int lever, int phase, int flutter, int size) => (uint)lever | ((uint)phase << 8) | ((uint)flutter << 16) | ((uint)size << 24);

    private static float4 Unpack(uint word) => new((word & 0xFF) / 255f, ((word >> 8) & 0xFF) / 255f, ((word >> 16) & 0xFF) / 255f, (word >> 24) / 255f);

    private static float2 Decode(uint texel) => new((float)BitConverter.UInt16BitsToHalf((ushort)(texel & 0xFFFF)), (float)BitConverter.UInt16BitsToHalf((ushort)(texel >> 16)));

    // A body of `radius` with hills `detailHeight` high and 200 m across, centred so the ground below the frame's origin,
    // on its +Y cube face, lies at about y = 0; and the ground's height there at x, z. Streaming splits a level only once
    // the one above is in, so a small body, with few levels down to the ground's detail, settles in fewer Frames. `sea`,
    // when there is one, is its level above the ground under the origin.
    private static (TerrainInstance Terrain, Func<double, double, double> GroundAt) AddGround(Renderer renderer, FrameId frame, double radius, double detailHeight, int detailOctaves, double? sea = null, int slots = 2048, bool hasTrench = false, bool hasLevels = false, bool fitsGrid = true)
    {
        var land = new TerrainGenerator().Generate(
            new TerrainRecipe
            {
                Seed = new Seed(15), Radius = radius, BaseHeight = 100, ContinentOctaves = 1, ContinentHeight = 1, DetailWavelength = 200, DetailOctaves = detailOctaves, DetailHeight = detailHeight,
            },
            new GenContext(new GenScratch(0)));
        var height = land.Sample(double3.UnitY).Height;
        ISurface surface = new SeaSurface(land, sea is { } above ? height + above : double.NegativeInfinity);
        if (hasTrench)
        {
            // Across the way ahead, far enough for the edges between its Nodes and the others to be in view, on their way to the
            // coarser grid.
            surface = new TrenchSurface(surface, new double3(0, radius, -350), double3.UnitX, depth: 60, width: 30, length: 6_000);
        }

        surface = hasLevels ? new LevelledSurface(surface) { FitsGrid = fitsGrid } : surface;

        var top = surface.Radius + height;
        var terrain = renderer.AddTerrain(
            surface, new UniversePosition(frame, new double3(0, -top, 0)), new TerrainOptions
            {
                PixelError = 2, PoolSlots = slots, MaxIntegrations = 64, Chunks = 128,
            });
        return (terrain, (x, z) =>
        {
            var direction = Normalize(new double3(x, top, z));
            return ((surface.Radius + surface.Sample(direction).Height) * direction.Y) - top;
        });
    }

    // Runs Frames until terrain streaming has nothing left to request or integrate for three Frames in a row.
    private static void Settle(TestHost host, TerrainInstance terrain)
    {
        var quiet = 0;
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                var settled = terrain.Stats is { Requested: 0, Integrated: 0 } && terrain.Stats.PixelError == terrain.Options.PixelError && terrain.Pool.PendingCount == 0;
                quiet = settled ? quiet + 1 : 0;
                return quiet >= 3;
            },
            "terrain streaming to settle");
    }

    private static bool Whole(MaterialTexture slot) => !slot.Exists || slot.Current is { ResidentLevel: 0 };

    private static float3 Xyz(float4 v) => new(v.X, v.Y, v.Z);

    private static float Dot(float3 a, float3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static float Length(float3 v) => MathF.Sqrt(Dot(v, v));

    private static double3 Normalize(double3 v) => v * (1 / Math.Sqrt(Dot(v, v)));

    private TestHost Start(string title, TemporaryFolder folder, int2 size)
    {
        var host = TestHost.Start(builder => builder
            .ConfigureLogging(logging => logging.AddProvider(_log))
            .UseClient()
            .UsePlatform()
            .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.GpuCache() })
            .UseRendering(new RenderingOptions
            {
                NoBrutalSplash = "Engine test, not distributed",
                MainWindow = new WindowOptions { Title = title, Size = size },
                Validation = true,
            }));
        host.Game.Rendering.Hdr = HdrMode.Sdr;
        return host;
    }

    // The motion and material targets, copied on the Frame Run records.
    private sealed class Readbacks : IDisposable
    {
        private readonly Renderer _renderer;

        public Readbacks(Renderer renderer, int2 size)
        {
            _renderer = renderer;
            Motion = new TargetReadback(renderer.Gpu, size, sizeof(uint), VkImageAspectFlags.ColorBit, onArm: true);
            Materials = new TargetReadback(renderer.Gpu, size, sizeof(ushort), VkImageAspectFlags.ColorBit, onArm: true);
            renderer.Graph.AddPass("motion readback", RenderPhase.Capture, TargetReadback.Record, Motion)
                .Use(renderer.GBuffer.Motion, ResourceAccess.TransferSource)
                .KeepAlive();
            renderer.Graph.AddPass("material readback", RenderPhase.Capture, TargetReadback.Record, Materials)
                .Use(renderer.GBuffer.Materials, ResourceAccess.TransferSource)
                .KeepAlive();
        }

        public TargetReadback Motion { get; }

        public TargetReadback Materials { get; }

        // Runs one Frame with both copies armed and waits for it.
        public void Run(TestHost host)
        {
            Motion.Arm();
            Materials.Arm();
            host.Client.RunFrame();
            _renderer.Gpu.Device.WaitIdle();
        }

        public void Dispose()
        {
            Motion.Dispose();
            Materials.Dispose();
        }
    }

    // A vertex's clip x, y and w as B placed it and as A did; SameMorph, terrain's as A placed it with B's morph factor.
    private readonly record struct Corner(float3 Now, float3 Before, float3 SameMorph)
    {
        public static Corner Of(float3 now, float3 before) => new(now, before, before);
    }

    // The twin's rasteriser: per pixel centre the nearest triangle, by its perspective-correct depth, with the motion of
    // its interpolated clip positions.
    private sealed class Twin
    {
        private readonly int2 _size;
        private readonly double[] _depth;

        public Twin(int2 size)
        {
            _size = size;
            _depth = new double[size.X * size.Y];
            Array.Fill(_depth, double.PositiveInfinity);
            Id = new int[size.X * size.Y];
            Motion = new float2[size.X * size.Y];
            SameMorph = new float2[size.X * size.Y];
        }

        // The id of a sea's surface.
        public const int Water = 2;

        // Per pixel the surface it sees, 0 for none.
        public int[] Id { get; }

        public float2[] Motion { get; }

        public float2[] SameMorph { get; }

        public void Draw(in Corner a, in Corner b, in Corner c, int id)
        {
            // Nothing here crosses the near plane; a triangle behind the camera is not drawn.
            if (!(a.Now.Z > 1e-3f && b.Now.Z > 1e-3f && c.Now.Z > 1e-3f))
            {
                return;
            }

            var (ax, ay) = Screen(a.Now);
            var (bx, by) = Screen(b.Now);
            var (cx, cy) = Screen(c.Now);
            var area = ((bx - ax) * (cy - ay)) - ((by - ay) * (cx - ax));
            if (Math.Abs(area) < 1e-12)
            {
                return;
            }

            var x0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ax, Math.Min(bx, cx)) - 0.5));
            var x1 = Math.Min(_size.X - 1, (int)Math.Floor(Math.Max(ax, Math.Max(bx, cx)) - 0.5));
            var y0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ay, Math.Min(by, cy)) - 0.5));
            var y1 = Math.Min(_size.Y - 1, (int)Math.Floor(Math.Max(ay, Math.Max(by, cy)) - 0.5));
            for (var py = y0; py <= y1; py++)
            {
                for (var px = x0; px <= x1; px++)
                {
                    var (sx, sy) = (px + 0.5, py + 0.5);
                    var wa = (((bx - sx) * (cy - sy)) - ((by - sy) * (cx - sx))) / area;
                    var wb = (((cx - sx) * (ay - sy)) - ((cy - sy) * (ax - sx))) / area;
                    var wc = 1 - wa - wb;
                    if (wa < 0 || wb < 0 || wc < 0)
                    {
                        continue;
                    }

                    var (qa, qb, qc) = (wa / a.Now.Z, wb / b.Now.Z, wc / c.Now.Z);
                    var depth = 1 / (qa + qb + qc);
                    var i = (py * _size.X) + px;
                    if (depth >= _depth[i])
                    {
                        continue;
                    }

                    var (la, lb, lc) = (qa * depth, qb * depth, qc * depth);
                    var now = Mix(a.Now, b.Now, c.Now, la, lb, lc);
                    _depth[i] = depth;
                    Id[i] = id;
                    Motion[i] = ThinGBuffer.MotionOf(now, Mix(a.Before, b.Before, c.Before, la, lb, lc));
                    SameMorph[i] = ThinGBuffer.MotionOf(now, Mix(a.SameMorph, b.SameMorph, c.SameMorph, la, lb, lc));
                }
            }
        }

        // Whether every pixel within reach sees the pixel's surface, at a depth within a quarter of its own: no silhouette
        // or edge between surfaces, where which triangle is nearest is a matter of rounding.
        public bool Clear(int x, int y, int reach)
        {
            var i = (y * _size.X) + x;
            for (var dy = -reach; dy <= reach; dy++)
            {
                for (var dx = -reach; dx <= reach; dx++)
                {
                    var n = ((y + dy) * _size.X) + x + dx;
                    if (Id[n] != Id[i] || (Id[i] != 0 && !(_depth[n] < _depth[i] * 1.25 && _depth[i] < _depth[n] * 1.25)))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        // The most the twin's motion changes to a neighbouring pixel, per component.
        public float2 Gradient(int x, int y)
        {
            var i = (y * _size.X) + x;
            var (gx, gy) = (0f, 0f);
            foreach (var n in (int[])[i - 1, i + 1, i - _size.X, i + _size.X])
            {
                gx = MathF.Max(gx, MathF.Abs(Motion[n].X - Motion[i].X));
                gy = MathF.Max(gy, MathF.Abs(Motion[n].Y - Motion[i].Y));
            }

            return new float2(gx, gy);
        }

        private (double X, double Y) Screen(float3 clip) => (((clip.X / (double)clip.Z) + 1) * 0.5 * _size.X, ((clip.Y / (double)clip.Z) + 1) * 0.5 * _size.Y);

        private static float3 Mix(float3 a, float3 b, float3 c, double la, double lb, double lc) => new(
            (float)((a.X * la) + (b.X * lb) + (c.X * lc)), (float)((a.Y * la) + (b.Y * lb) + (c.Y * lc)), (float)((a.Z * la) + (b.Z * lb) + (c.Z * lc)));
    }
}
