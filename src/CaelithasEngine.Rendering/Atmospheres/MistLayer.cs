namespace CaelithasEngine.Rendering.Atmospheres;

/// <summary>A layer of mist over the ground, lit by the sun or moon and the sky, whose shadows show in it as shafts.</summary>
/// <param name="Scattering">The share of light it scatters a metre at its base over open ground, 0 to 1: 0.001 is a haze one sees 4 km through, 0.03 a fog one sees 130 m through.</param>
/// <param name="Depth">Metres above its base over which it thins to 1/e.</param>
/// <param name="Altitude">Its base's altitude above the Atmosphere's ground radius, in metres; below it the mist is as dense as at it.</param>
/// <param name="UnderCanopy">What it scatters a metre more under closed crowns, up to their tops, 0 to 1, where the air stays damp: a forest's mist under a clear sky.</param>
/// <param name="LocalLights">How much of the light of torches and lamps (<see cref="Rendering.LocalLight"/>) it takes: 1 as in nature, 0 none, so that they get no glow; above 1 for a halo in thin mist.</param>
/// <param name="LocalLightsNear">Metres before the camera over which that glow comes in, 0 for all of it at once. A torch in the player's own hand lights the air right before the eye most and would hide what it should light; one that somebody else carries keeps its glow.</param>
public readonly record struct MistLayer(double Scattering, double Depth, double Altitude, double UnderCanopy = 0, double LocalLights = 1, double LocalLightsNear = 4);
