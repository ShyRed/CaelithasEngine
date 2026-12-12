using Brutal.Numerics;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// One Tick of frame conversions for 1,000 entities in a Zone on a planet, written into a Zone on its moon: the longest
/// path inside a Star System (two frames up, three down). Each invoke turns both body-fixed frames to the next Tick's
/// Universe Time first, so no pair transform survives from the last invoke. <c>Universe.ConvertTick1000</c> takes one
/// <see cref="FrameTransform"/> for the Tick and applies it per entity, as the docs show; <c>Universe.ConvertEach1000</c>
/// calls <see cref="ReferenceFrames.Convert"/> per entity, which hits the pair cache after the first.
/// </summary>
internal sealed class FrameConversionTick(bool perEntity) : Benchmark
{
    private const int Entities = 1_000;

    private readonly double3[] _local = new double3[Entities];
    private readonly double3[] _converted = new double3[Entities];
    private ReferenceFrames _frames = new();
    private FrameId _from;
    private FrameId _to;
    private long _time;

    public override string Name => perEntity ? "Universe.ConvertEach1000" : "Universe.ConvertTick1000";

    public override void Setup(BenchContext context)
    {
        var random = context.Random();
        _frames = new ReferenceFrames();
        var galaxy = _frames.Add(FrameKind.Galaxy, _frames.Root, FramePlacement.InSector(default, default));
        var system = _frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(new long3(10, -3, 2), new double3(1e15, 2e15, -3e15)));
        var planet = _frames.Add(FrameKind.BodyInertial, system, FramePlacement.At(new double3(1.5e11, 2e9, 0)));
        var planetFixed = _frames.AddBodyFixed(planet, Spin.FromPole(0.1, 1.2, 0.3, 86_164_090_500, UniverseTime.Epoch));
        var moon = _frames.Add(FrameKind.BodyInertial, planet, FramePlacement.At(new double3(3.8e8, 1e7, 2e7)));
        var moonFixed = _frames.AddBodyFixed(moon, Spin.FromPole(4.7, 1.16, 0.7, 2_360_591_500_000, UniverseTime.Epoch));
        _from = _frames.Add(FrameKind.Zone, planetFixed, FramePlacement.At(new double3(6.4e6, 0, 0)));
        _to = _frames.Add(FrameKind.Zone, moonFixed, FramePlacement.At(new double3(0, 1.7e6, 0)));
        for (var i = 0; i < Entities; i++)
        {
            _local[i] = new double3((random.NextDouble() - 0.5) * 6e3, (random.NextDouble() - 0.5) * 6e3, (random.NextDouble() - 0.5) * 100);
        }
    }

    public override void Invoke()
    {
        _frames.Update(new UniverseTime(_time += 33_333));
        if (perEntity)
        {
            for (var i = 0; i < Entities; i++)
            {
                _converted[i] = _frames.Convert(new UniversePosition(_from, _local[i]), _to).Offset;
            }
        }
        else
        {
            var transform = _frames.Between(_from, _to);
            for (var i = 0; i < Entities; i++)
            {
                _converted[i] = transform.Apply(_local[i]);
            }
        }
    }
}
