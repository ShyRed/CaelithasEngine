using CaelithasEngine.Procedural.Weather;

namespace CaelithasKingdoms.Game;

// A body's weather while a worker makes it, some tenths of a second. The main thread starts it and reads it; the worker only sets it, and _isDone last.
internal sealed class WeatherOnItsWay
{
    private readonly Func<BodyWeather?> _make;
    private volatile bool _isDone;
    private BodyWeather? _weather;
    private Exception? _failure;

    public WeatherOnItsWay(Func<BodyWeather?> make)
    {
        _make = make;
        new Thread(Run) { IsBackground = true, Name = "Weather", Priority = ThreadPriority.BelowNormal }.Start();
    }

    public bool IsDone => _isDone;

    // Null while it isn't there. A failure fails the Frame that asks, not the process.
    public BodyWeather? Weather => !_isDone ? null : _failure is null ? _weather : throw new InvalidOperationException("The weather could not be made.", _failure);

    private void Run()
    {
        try
        {
            _weather = _make();
        }
        catch (Exception e)
        {
            _failure = e;
        }

        _isDone = true;
    }
}
