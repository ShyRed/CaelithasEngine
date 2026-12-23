using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe.Galaxy;
using CaelithasEngine.Universe.Rails;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// A Tick of the Universe allocates nothing: Rails placing frames, refreshing them, converting positions, reading the
/// home sky and the Galaxy's, updating Zones, selecting Detail Levels and streaming Surface Chunks.
/// </summary>
[Collection(SerialTests.Name)]
public sealed class UniverseAllocationTests
{
    [Fact]
    public void RailsFrameUpdateAndConversion_AllocateNothing()
    {
        var chain = TestChain.Build(42, new long3(5, 6, 7), new double3(1e15, 0, 0), new double3(1.5e11, 0, 0));
        var planetOrbit = Orbit.Physical(2e30, 6e24, 1.5e11, new OrbitElements { Eccentricity = 0.0167, Inclination = 0.1 });
        var moonOrbit = Orbit.Pinned(4e7, 2_360_591_500_000, new OrbitElements { Eccentricity = 0.05, Inclination = 0.09 });
        var sky = new HomeSky { Orbit = planetOrbit, Spin = Spin.FromOrbit(planetOrbit, 0.4, 86_164_090_500, 0), Radius = 6.4e6, SunRadius = 7e8, MoonOrbit = moonOrbit, MoonRadius = 1.7e6 };
        var galaxySky = new GalaxySky(new GalaxyRecipe(Seed.From(42), GalaxyShape.MilkyWay));
        var skyObjects = new SkyObject[GalaxySky.GlowTileCount + 16_000];
        var time = 0L;
        var sum = default(double3);

        Allocations.AssertNone(() =>
        {
            var now = new UniverseTime(time += 33_333);
            chain.Frames.Place(chain.Planet, FramePlacement.At(planetOrbit.PositionAt(now)));
            chain.Frames.Place(chain.Moon, FramePlacement.At(moonOrbit.StateAt(now).Position));
            chain.Frames.Update(now);
            sum.X += sky.At(SkyBody.Moon, sky.SurfacePoint(40, 10), now).Altitude + sky.MoonPhaseAngle(now);
            var toCamera = chain.Frames.Between(chain.ZoneA, chain.ZoneB);
            sum += toCamera.Apply(new double3(1, 2, 3));
            sum += chain.Frames.Convert(new UniversePosition(chain.ZoneB, new double3(4, 5, 6)), chain.PlanetFixed).Offset;
            sum += chain.Frames.Convert(new UniversePosition(chain.System, new double3(4e16, 5, 6)), chain.Galaxy).Offset;
            sum.Y += galaxySky.Query(new UniversePosition(chain.Galaxy, new long3(3_343, 0, 10), new double3(time * 1e6, 0, 0)), skyObjects).Stars;
        });

        Assert.True(double.IsFinite(sum.X));
    }

    [Fact]
    public void ZoneUpdate_WithRebases_AllocatesNothing()
    {
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var planet = frames.Add(FrameKind.BodyInertial, system, FramePlacement.At(default));
        var surface = frames.AddBodyFixed(planet, new Spin(doubleQuat.Identity, 86_400_000_000, UniverseTime.Epoch, 0));
        var zones = new Zones(frames, ticksPerSecond: 30);
        for (var i = 0; i < 64; i++)
        {
            zones.Add(i, new UniversePosition(surface, new double3(6.4e6, i * 10, 0)), isPlayer: i == 0);
        }

        // Everyone walks together, 50 m per Tick, so the Zone rebases every 20 Ticks.
        Allocations.AssertNone(() =>
        {
            for (var i = 0; i < 64; i++)
            {
                zones.Move(i, zones.PositionOf(i).Offset + new double3(0, 0, 50));
            }

            zones.Update();
        }, runs: 200);
    }

    [Fact]
    public void DetailSelection_OverTwentyLevels_AllocatesNothing()
    {
        var surface = new SmoothSurface(6.0e6);
        var selector = new DetailSelector(capacity: 8192);
        var step = 0;
        var selected = 0;

        // A camera walking 2 m above the ground, refining to level 20.
        Allocations.AssertNone(() =>
        {
            var camera = new double3(6.0e6 + 2, step++, 0);
            selected += selector.Select(surface, DetailView.Perspective(camera, 1080, Math.PI / 3, pixelError: 4)).Length;
        }, runs: 20);

        Assert.False(selector.Truncated);
        Assert.True(selected > 0);
    }

    [Fact]
    public void SurfaceChunkRequestsCancelsAndIntegration_AllocateNothing()
    {
        using var chunks = new SurfaceChunkScheduler(new SmoothSurface(6.0e6), new SurfaceChunkOptions { Threads = 1, Chunks = 8, Priority = ThreadPriority.Normal });
        var sink = new CountingSink();
        var round = 0;
        Func<bool> arrived = () =>
        {
            chunks.Integrate(sink);
            return sink.Count >= round;
        };

        // Each Frame: two requests, one moved nearer, one cancelled; integrate until the other arrives.
        Allocations.AssertNone(() =>
        {
            var kept = new NodeId(1, 12, round, 3);
            var dropped = new NodeId(1, 12, round, 4);
            round++;
            chunks.Request(kept, 10);
            chunks.Request(dropped, 20);
            chunks.Request(kept, 5);
            chunks.Cancel(dropped);
            Eventually.Until(arrived, "the kept Surface Chunk integrates");
        }, runs: 20);

        Assert.Equal(round, sink.Count);
    }

    private sealed class CountingSink : ISurfaceChunkSink
    {
        public int Count { get; private set; }

        public void Integrate(SurfaceChunk chunk) => Count++;
    }
}
