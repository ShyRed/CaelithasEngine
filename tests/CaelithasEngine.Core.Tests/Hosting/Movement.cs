using Arch.Core;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Entities;
using CaelithasEngine.Core.Hosting;

namespace CaelithasEngine.Core.Tests.Hosting;

[Component]
public partial record struct Position(float X);

[Component]
public partial record struct Velocity(float X);

// A game's Feature with two Tick Systems over the same entities, each with a query built once in Start.
public sealed class MovementFeature : Feature
{
    public override string UseCall => "UseMovement()";

    protected internal override void Validate(FeatureCheck check) => check.Require<AuthorityFeature>("UseAuthority()");

    protected internal override void Start(GameContext game)
    {
        var authority = game.Authority;
        authority.Add(new MoveSystem(authority.World));
        authority.Add(new WrapSystem(authority.World));
    }

    // Moves each entity by its velocity, a chunk at a time.
    private sealed class MoveSystem(World world) : ITickSystem
    {
        private readonly Query _moving = world.Query(new QueryDescription().WithAll<Position, Velocity>());

        [HotPath]
        public void Tick(in TickContext tick)
        {
            var seconds = (float)tick.Duration.TotalSeconds;
            foreach (ref var chunk in _moving)
            {
                var positions = chunk.GetSpan<Position>();
                var velocities = chunk.GetSpan<Velocity>();
                for (var i = 0; i < chunk.Count; i++)
                {
                    positions[i] = new Position(positions[i].X + (velocities[i].X * seconds));
                }
            }
        }
    }

    // Keeps positions inside [0, 100), entity by entity.
    private sealed class WrapSystem(World world) : ITickSystem
    {
        private readonly Query _positioned = world.Query(new QueryDescription().WithAll<Position>());

        [HotPath]
        public void Tick(in TickContext tick) =>
            tick.World.Query(_positioned, static (ref Position position) =>
            {
                if (position.X >= 100f)
                {
                    position = new Position(position.X - 100f);
                }
            });
    }
}
