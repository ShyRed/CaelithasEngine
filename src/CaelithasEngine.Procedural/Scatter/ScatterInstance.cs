using System.Runtime.InteropServices;
using Brutal.Numerics;

namespace CaelithasEngine.Procedural.Scatter;

/// <summary>
/// One placed instance, 16 bytes as the renderer uploads it: its point from its <see cref="ScatterChunk"/>'s
/// origin, its variant, its turn about its axis and its uniform scale. How it stands as a whole is
/// <see cref="ScatterChunk.TurnOf"/>.
/// </summary>
/// <remarks>
/// <see cref="Packed"/> holds the variant in bits 0 to 5, the turn in 1,024 steps in bits 6 to 15, and the scale as a
/// half-precision float in bits 16 to 31. The layer is the run of <see cref="ScatterChunk.Instances"/> it sits in
/// (<see cref="ScatterChunk.Layer"/>).
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
public readonly struct ScatterInstance
{
    /// <summary>Its point in metres from <see cref="ScatterChunk.Origin"/>, in the body-fixed axes: on the ground, or
    /// below it by the layer's <see cref="ScatterLayer.Sink"/> and <see cref="ScatterLayer.Footprints"/>.</summary>
    public readonly float3 Position;

    /// <summary>The variant, turn and scale, packed.</summary>
    public readonly uint Packed;

    internal ScatterInstance(float3 position, int variant, int turn, float scale)
    {
        Position = position;
        Packed = (uint)variant | ((uint)turn << 6) | ((uint)BitConverter.HalfToUInt16Bits((Half)scale) << 16);
    }

    /// <summary>Which of the layer's <see cref="ScatterLayer.Weights"/> it is, such as a species.</summary>
    public int Variant => (int)(Packed & 0x3F);

    /// <summary>Its turn about <see cref="ScatterChunk.Up"/>, or the axis it leans to, from <see cref="ScatterChunk.East"/> towards north, as a
    /// fraction of a full turn in [0, 1).</summary>
    public float Turn => ((Packed >> 6) & 0x3FF) * (1f / 1024);

    /// <summary>Its uniform scale, from the layer's <see cref="ScatterLayer.MinScale"/> to
    /// <see cref="ScatterLayer.MaxScale"/>, to half precision.</summary>
    public float Scale => (float)BitConverter.UInt16BitsToHalf((ushort)(Packed >> 16));
}
