using Brutal.Numerics;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>Ground that a game knows better than the Body Map does, for all winds over it: <see cref="BodyWeather.Over"/>.</summary>
/// <remarks>The Body Map's cells are some 40 km wide on Earth, so it knows no single field, wood or hill: without this, thermals are strewn evenly over a region.
/// This is Gameplay Output: pure, the same bits on every
/// peer, callable from any thread, and it allocates nothing. It is asked once a read, and once or twice for each thermal near by.</remarks>
/// <example>
/// <code>
/// sealed class Farmland(ISurface surface) : IWindGround
/// {
///     public WindGround GroundAt(double3 direction) => IsPloughed(direction)
///         ? new WindGround { Heats = 1, Roughness = 0.01 }
///         : new WindGround { Heats = 0.4, Roughness = 1 };
/// }
/// var weather = new BodyWeather(map, body).Over(new Farmland(surface));
/// </code>
/// </example>
public interface IWindGround
{
    /// <summary>The ground at a place.</summary>
    /// <param name="direction">The unit direction from the body's centre, in the body-fixed frame.</param>
    WindGround GroundAt(double3 direction);
}
