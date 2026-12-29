using Brutal.Numerics;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// --ground swing:2: the home's ground around the start, all that is in view, rises by 60 m and sinks back, step after step of
// that many seconds, for measuring what changing ground costs. Only a trial: trees and grass stay where they are, so high
// ground hides them. It rests while a run settles (DawnScene.IsHeld).
internal sealed class SwingingGround(ISurface home, double3 middle)
{
    private readonly Hill _hill = new(home, middle);

    // Once a Frame.
    public void Frame(TerrainInstance terrain)
    {
        if (!terrain.IsChanging)
        {
            terrain.ChangeTo(ReferenceEquals(terrain.Surface, home) ? new Step(home, _hill, _hill) : new Step(_hill, home, _hill));
        }
    }

    // The ground with the hill on it.
    private sealed class Hill(ISurface ground, double3 middle) : ISurface
    {
        public const double Metres = 60;
        private const double Reach = 20_000;

        private readonly double _cos = Math.Cos(Reach / ground.Radius);

        public double Radius => ground.Radius;

        public bool IsForLookingOnly => true;

        public bool FitsGrid => ground.FitsGrid;

        public bool IsNear(NodeId node)
        {
            var bounds = CubeSphere.Bounds(node, Radius, default);
            return bounds.DistanceTo(middle * Radius) < Reach * 1.1;
        }

        public HeightRange Bounds(NodeId node)
        {
            var bounds = ground.Bounds(node);
            return IsNear(node) ? new HeightRange(bounds.Min, bounds.Max + Metres) : bounds;
        }

        public double LevelError(int level) => ground.LevelError(level);

        public double NodeError(NodeId area, int level) => ground.NodeError(area, level);

        public SurfaceEstimate Estimate(NodeId node) => ground.Estimate(node);

        public SurfaceClass? SampleClass(double3 direction) => ground.SampleClass(direction);

        public IReadOnlyList<SurfaceClass> Classes => ground.Classes;

        public void BuildClasses(SurfaceChunk chunk, Span<ushort> classes) => ground.BuildClasses(chunk, classes);

        public LiquidSample SampleLiquid(double3 direction) => ground.SampleLiquid(direction);

        public HeightRange LiquidBounds(NodeId node) => ground.LiquidBounds(node);

        public void BuildLiquid(NodeId node, Span<LiquidSample> samples) => ground.BuildLiquid(node, samples);

        public SurfaceSample Sample(double3 direction)
        {
            var sample = ground.Sample(direction);
            var rise = Rise(direction, out var slope);
            return new SurfaceSample(sample.Height + rise, Tilted(sample.Normal, direction, slope, Radius + sample.Height + rise));
        }

        public void Build(NodeId node, SurfaceChunk chunk)
        {
            ground.Build(node, chunk);
            for (var n = 0; n < SurfaceChunk.TileLength; n++)
            {
                var distance = chunk.Points[n].Length();
                var up = chunk.Points[n] / distance;
                var rise = Rise(up, out var slope);
                chunk.Heights[n] += (float)rise;
                chunk.Points[n] = up * (distance + rise);
                chunk.Normals[n] = SurfaceChunk.EncodeNormal(Tilted(SurfaceChunk.DecodeNormal(chunk.Normals[n]), up, slope, distance + rise));
            }
        }

        private double Rise(double3 direction, out double3 slope)
        {
            var t = Math.Clamp((double3.Dot(direction, middle) - _cos) / (1 - _cos), 0, 1);
            slope = middle * (Metres * 6 * t * (1 - t) / (1 - _cos));
            return Metres * t * t * (3 - (2 * t));
        }

        private static double3 Tilted(double3 normal, double3 up, double3 slope, double distance)
        {
            var tilted = normal - ((slope - (up * double3.Dot(slope, up))) / distance);
            return tilted / tilted.Length();
        }
    }

    private sealed class Step(ISurface before, ISurface after, Hill hill) : IGroundStep
    {
        [ThreadStatic]
        private static SurfaceChunk? _was;

        public ISurface Before => before;

        public ISurface After => after;

        public double Largest => Hill.Metres;

        public bool Differs(NodeId node) => hill.IsNear(node);

        public bool IsFinal(NodeId node) => false;

        public void Build(NodeId node, SurfaceChunk chunk, Span<float> higher, Span<uint> normalsBefore)
        {
            var was = _was ??= new SurfaceChunk();
            was.GridStep = chunk.GridStep;
            before.Build(node, was);
            after.Build(node, chunk);
            was.Normals.CopyTo(normalsBefore);
            for (var n = 0; n < higher.Length; n++)
            {
                higher[n] = (float)(chunk.Points[n].Length() - was.Points[n].Length());
            }
        }
    }
}
