// Fire keeps its colour (docs/design/local-lights.md): what glows or is lit by a local light, seen from the dark, lies many
// stops over middle grey, where the tone curve runs into white and orange is gone. Past a start every stop counts a
// quarter, all channels alike, so the hue stays, near is still brighter than far, and a flame keeps a bright core.
// OutputColor.HoldColor is the CPU twin. start: that luminance, pre-exposed (ViewConstants.localLook.x).
float3 holdColor(float3 color, float start)
{
    float over = dot(color, float3(0.2126, 0.7152, 0.0722)) / start;
    return color * pow(1.0 + (over * over), -0.375);
}

// How bright what glows by itself shows, for how bright it is as a whole, before its pattern: past the start hardly brighter, a sixteenth
// of its stops and a quarter past 4,000 times, as a photograph is exposed for a flame. Red coals keep their red only up to there. By its
// whole and not point by point, so that its pattern keeps its contrast.
float holdGlow(float whole, float start)
{
    float over = whole / start;
    return over > 1.0 ? start * pow(over, 0.0625) * pow(max(over / 4000.0, 1.0), 0.1875) : whole;
}
