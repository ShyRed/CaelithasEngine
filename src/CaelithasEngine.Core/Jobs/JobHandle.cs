namespace CaelithasEngine.Core.Jobs;

/// <summary>Names a job in a <see cref="JobGraph"/>, so later jobs can depend on it.</summary>
/// <remarks>Valid until the graph's next <see cref="JobGraph.Clear"/>.</remarks>
public readonly struct JobHandle
{
    internal JobHandle(JobGraph graph, int index, int build)
    {
        Graph = graph;
        Index = index;
        Build = build;
    }

    internal JobGraph? Graph { get; }

    internal int Index { get; }

    internal int Build { get; }
}
