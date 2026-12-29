namespace CaelithasEngine.Universe.Surfaces;

/// <summary>One change of the ground that is drawn: from what a terrain shows now to the same ground with more of it
/// made.</summary>
/// <remarks>
/// <para>
/// Ground that is made a part at a time is drawn whole from the start and gets better in steps. Both Surfaces answer for
/// every Node, on the same radius and with the same liquid. Nodes are judged by the <see cref="ISurface.LevelError"/> of the
/// ground before until the step is over; a <c>BodyGround</c>'s steps have the same on both sides. Where either ground is rougher
/// than its level's (<see cref="ISurface.NodeError"/>), the larger error counts from the step's start. At every point
/// the ground between the two is <c>before + weight · (after − before)</c> along the way up. With one weight for the whole
/// terrain neighbours never come apart, whatever Nodes they are.
/// </para>
/// <para>
/// Immutable: any thread may use it. Implemented for a <c>BodyGround</c> in <c>CaelithasEngine.Procedural</c>.
/// </para>
/// </remarks>
public interface IGroundStep
{
    /// <summary>The ground as it is drawn until now.</summary>
    ISurface Before { get; }

    /// <summary>The ground it turns into.</summary>
    ISurface After { get; }

    /// <summary>The most any height changes, up or down, in metres. 0 when the step only makes ground final that already
    /// looked so.</summary>
    double Largest { get; }

    /// <summary>Whether anything in a Node's Surface Chunk may change. The others can stay as they are. Everything does where the two have other
    /// <see cref="ISurface.Classes"/>.</summary>
    bool Differs(NodeId node);

    /// <summary>Whether a Node's exact ground is all in <see cref="After"/>: no later step changes it as long as somebody wants
    /// that ground. So once the step has ended, what stands there stands on what is seen.</summary>
    bool IsFinal(NodeId node);

    /// <summary>Builds a Node of <see cref="After"/>, and how it was in <see cref="Before"/>. Costs hardly more than
    /// <see cref="ISurface.Build"/>. <see cref="SurfaceChunk.BuildStep"/> calls it.</summary>
    /// <param name="node">The Node.</param>
    /// <param name="chunk">Gets the ground after the step.</param>
    /// <param name="higher">Gets by how many metres each point is higher than before, by <see cref="SurfaceChunk.IndexOf"/>,
    /// border included.</param>
    /// <param name="normalsBefore">Gets the normals before, packed and in the same order.</param>
    /// <exception cref="ArgumentException">One of them isn't <see cref="SurfaceChunk.TileLength"/> long.</exception>
    void Build(NodeId node, SurfaceChunk chunk, Span<float> higher, Span<uint> normalsBefore);
}
