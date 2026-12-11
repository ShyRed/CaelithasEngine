using Arch.Core;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Entities;
using CaelithasEngine.Core.Hosting;

namespace CaelithasKingdoms;

/// <summary>How many people a Realm rules.</summary>
[Component]
public partial record struct Subjects(int Count);

/// <summary>A Realm's gold.</summary>
[Component]
public partial record struct Treasury(long Gold);

/// <summary>Each Tick every Realm collects its tax: <see cref="Subjects"/> times the gold per subject, added to its <see cref="Treasury"/>.</summary>
/// <remarks>The shared rule the Game and the Dedicated Server both run. It builds its query once and allocates nothing per Tick.</remarks>
public sealed class TaxSystem(World world, int goldPerSubject) : ITickSystem
{
    private readonly Query _realms = world.Query(new QueryDescription().WithAll<Subjects, Treasury>());

    /// <inheritdoc/>
    [HotPath]
    public void Tick(in TickContext tick)
    {
        foreach (ref var chunk in _realms)
        {
            var subjects = chunk.GetSpan<Subjects>();
            var treasuries = chunk.GetSpan<Treasury>();
            for (var i = 0; i < chunk.Count; i++)
            {
                treasuries[i] = new Treasury(treasuries[i].Gold + ((long)subjects[i].Count * goldPerSubject));
            }
        }
    }
}
