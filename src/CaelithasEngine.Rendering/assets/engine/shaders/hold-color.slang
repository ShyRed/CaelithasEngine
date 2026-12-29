// Fire keeps its colour (docs/design/local-lights.md): what glows or is lit by a local light, seen from the dark, lies many
// stops over middle grey, where the tone curve runs into white and orange is gone. Past a start every stop counts a
// quarter, all channels alike, so the hue stays, near is still brighter than far, and a flame keeps a bright core.
// OutputColor.HoldColor is the CPU twin. start: that luminance, pre-exposed (ViewConstants.localLook.x).
float3 holdColor(float3 color, float start)
{
    float over = dot(color, float3(0.2126, 0.7152, 0.0722)) / start;
    return color * pow(1.0 + (over * over), -0.375);
}
