using Brutal.Numerics;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

/// <summary>The air moving through a Zone, which sways every <see cref="VertexKind.Foliage"/> mesh by its Wind Words.</summary>
/// <remarks>
/// Trees bend from their height by their <see cref="Mesh.WindStiffness"/>, limbs sway and leaves flutter, in the Views
/// and in the near shadow cascades alike. An instance calms to still as it nears its Impostor's switch, so the still
/// Impostor takes over without a jump. The default is still air. The Atmosphere will drive it later; for now the game
/// sets <see cref="Renderer.Wind"/>.
/// </remarks>
/// <param name="Frame">The Reference Frame of <paramref name="Direction"/>, such as the Zone's; the default frame means each camera's own.</param>
/// <param name="Direction">Where the wind blows towards; any length but zero. Only its part across a mesh's up axis bends it.</param>
/// <param name="Speed">The mean speed in m/s: 10 is a fresh breeze, and nothing moves further past 30.</param>
/// <param name="Gusts">How much it gusts, 0 (steady) to 1 (between still air and twice the mean).</param>
public readonly record struct Wind(FrameId Frame, double3 Direction, float Speed, float Gusts)
{
    /// <summary>Still air: nothing sways.</summary>
    public static Wind Still => default;

    // The shader's strength, 0 for still air or a direction of length zero or not finite.
    internal float Strength
    {
        get
        {
            var length = Math.Sqrt((Direction.X * Direction.X) + (Direction.Y * Direction.Y) + (Direction.Z * Direction.Z));
            return length > 0 && double.IsFinite(length) ? FoliageWind.Strength(Speed) : 0;
        }
    }

    internal float GustShare => float.IsFinite(Gusts) ? Math.Clamp(Gusts, 0, 1) : 0;
}
