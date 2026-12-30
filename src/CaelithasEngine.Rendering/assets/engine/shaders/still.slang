// A piece of a cascade's shadow map drawn into the same texels of another as depth (CaelithasEngine.Rendering.Views.StillMaps):
// the Still Map's into the map that is read, or a whole layer of that one into a new Still Map. Depth is written bit for bit.
[[vk::binding(0, 0)]] Texture2DArray<float> source;

[[vk::push_constant]] cbuffer Piece
{
    int4 piece; // its first texel, then its size
    int side;   // the maps' side in texels
    int layer;
};

[shader("vertex")]
float4 stillVertex(uint vertex : SV_VulkanVertexID) : SV_Position
{
    float2 corner = float2(vertex == 1 || vertex == 2 || vertex == 4 ? 1.0 : 0.0, vertex == 2 || vertex == 4 || vertex == 5 ? 1.0 : 0.0);
    float2 at = (float2(piece.xy) + (corner * float2(piece.zw))) / float(side);
    return float4((at * 2.0) - 1.0, 0.5, 1.0);
}

[shader("fragment")]
float stillFragment(float4 at : SV_Position) : SV_Depth
{
    return source.Load(int4(int2(at.xy), layer, 0));
}
