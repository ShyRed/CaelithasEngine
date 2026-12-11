using Arch.Core;
using CaelithasEngine.Core.Hosting;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>One kept query over 10,000 entities with two components, a chunk at a time, as a Tick System walks them.</summary>
internal sealed class EcsQuery : Benchmark
{
    private const int Entities = 10_000;

    private World? _world;
    private Query? _query;

    public override string Name => "Ecs.Query10k";

    public override void Setup(BenchContext context)
    {
        var random = context.Random();
        _world = World.Create();
        for (var i = 0; i < Entities; i++)
        {
            _world.Create(new Position(random.NextSingle() * 100f), new Velocity(random.NextSingle()));
        }

        _query = _world.Query(new QueryDescription().WithAll<Position, Velocity>());
    }

    public override void Invoke()
    {
        foreach (ref var chunk in _query!)
        {
            var positions = chunk.GetSpan<Position>();
            var velocities = chunk.GetSpan<Velocity>();
            for (var i = 0; i < chunk.Count; i++)
            {
                positions[i].X += velocities[i].X;
            }
        }
    }

    public override void Dispose()
    {
        _world?.Dispose();
        base.Dispose();
    }

    private record struct Position(float X);

    private record struct Velocity(float X);
}

/// <summary>A Tick of an Authority with no Tick Systems: what the Tick itself costs.</summary>
internal sealed class EmptyTick : Benchmark
{
    private EngineApp? _app;
    private Authority? _authority;

    public override string Name => "Tick.Empty";

    public override void Setup(BenchContext context)
    {
        var builder = EngineApp.CreateBuilder([]).UseAuthority();
        builder.Workers = new WorkerOptions { ProcessorCount = 2 };
        builder.ConfigureLogging(static logging => logging.ClearProviders());
        _app = builder.Build();
        _authority = _app.Context.Authority;
    }

    public override void Invoke() => _authority!.RunTicks(1);

    public override void Dispose()
    {
        _app?.Dispose();
        base.Dispose();
    }
}
