using System.Numerics;
using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Effects;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Effects;

// One part of one Effect in one View this Frame (effects.slang's EffectDraw): 144 bytes.
[StructLayout(LayoutKind.Sequential)]
internal struct EffectDrawRecord
{
    public EffectDraw Draw;
    public uint FirstMoment;

    // Rows from the Effect's axes into the View's; w: the tint.
    public Vector4 Row0;
    public Vector4 Row1;
    public Vector4 Row2;
    public uint Part;
    public uint FirstParticle;

    // What each particle that shows stands for: 1 over the share left.
    public float Dense;

    // The flicker's brightness, about 1.
    public float Beat;
}

// What one thread group of the compute shader works out: up to 64 slots of a draw.
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct EffectJob(uint Draw, uint FirstSlot);

// Where a Frame's Views write what the GPU reads, and how far they got.
internal ref struct EffectLists(Span<EffectDrawRecord> draws, Span<EffectMoment> moments, Span<EffectJob> jobs)
{
    public readonly Span<EffectDrawRecord> Draws = draws;
    public readonly Span<EffectMoment> Moments = moments;
    public readonly Span<EffectJob> Jobs = jobs;
    public int DrawCount;
    public int MomentCount;
    public int JobCount;
    public int ParticleCount;
}

// What a View draws of the lists.
internal readonly record struct EffectView(int FirstJob, int Jobs, int FirstParticle, int Particles);

// Every Effect that goes on, on the CPU: takes their places and the wind each Frame, ends and reuses them, and picks for a View what
// it draws, the farthest first, within the fill limit. Owned by the main thread; a burst allocates only until enough of its Recipe
// have been over once.
internal sealed class EffectWorld(ViewContent content)
{
    // Effects at once, and what all Views of a Frame share. Past them the farthest are left out.
    public const int MaxEffects = 1_024;
    public const int MaxParts = 256;
    public const int MaxDraws = 1_024;
    public const int MaxMoments = 8_192;
    public const int MaxParticles = 32_768;
    public const int GroupSize = 64;
    public const int MaxJobs = (MaxParticles / GroupSize) + MaxDraws;

    // Under this many pixels across an Effect isn't seen.
    private const double Smallest = 0.5;

    // How much of the fill limit the particles are thinned out to on the mean.
    private const double Aim = 0.6;

    // The most of the View one particle covers, as those near the eye fade.
    private const double Most = 0.25;

    private readonly List<Running> _running = [];
    private readonly Dictionary<EffectRecipe, Known> _known = new(ReferenceEqualityComparer.Instance);
    private readonly Stack<int> _freeRows = new(Enumerable.Range(0, MaxParts).Reverse());
    private readonly Part[] _rows = new Part[MaxParts];
    private readonly double[] _keys = new double[MaxEffects];
    private readonly int[] _order = new int[MaxEffects];
    private readonly double[] _shares = new double[EffectsPass.MaxViews];
    private double _seconds;
    private long _last = -1;
    private long _frame;
    private ulong _started;

    public int Count => _running.Count;

    // The Recipes in use with their rows in the table, for tests.
    public IEnumerable<(EffectRecipe Recipe, int[] Rows)> Recipes => _known.Values.Select(k => (k.Recipe, k.Rows));

    public Effect Add(EffectRecipe recipe, UniversePosition position)
    {
        if (Know(recipe) is not { } known || _running.Count == MaxEffects)
        {
            throw new InvalidOperationException($"No room for another Effect: at most {MaxEffects} go on at once, of Recipes with {MaxParts} parts together. Keep one Recipe for all alike instead of making it anew.");
        }

        var effect = new Effect(recipe, position);
        _running.Add(Rent(known, effect));
        return effect;
    }

    [HotPath]
    public bool TryBurst(EffectRecipe recipe, UniversePosition position, in EffectBurst burst)
    {
        if (Know(recipe) is not { } known || _running.Count == MaxEffects)
        {
            return false;
        }

        if (known.GoesOn)
        {
            throw new ArgumentException("A burst's particles are all born at once: this Recipe has a part that goes on. Start it with AddEffect.", nameof(recipe));
        }

        if (known.Lights.Length > 0)
        {
            throw new ArgumentException("A burst gives no light yet: only an Effect that goes on has Lights.", nameof(recipe));
        }

        var running = Rent(known, null);
        (running.Position, running.Strength, running.Tint) = (position, burst.Strength, burst.Tint ?? Vector3.One);
        running.Up = burst.Up == default ? double3.UnitY : burst.Up;
        running.Way = burst.Way == default ? running.Up : burst.Way;
        _running.Add(running);
        return true;
    }

    public bool Remove(Effect effect)
    {
        for (var i = 0; i < _running.Count; i++)
        {
            if (_running[i].Effect == effect)
            {
                End(i);
                return true;
            }
        }

        return false;
    }

    // Takes a part's row to the GPU's table if it isn't there yet.
    [HotPath]
    public void WriteParts(Span<EffectPartRecord> table)
    {
        foreach (var known in _known.Values)
        {
            if (!known.Written)
            {
                for (var i = 0; i < known.Rows.Length; i++)
                {
                    table[known.Rows[i]] = new EffectPartRecord(known.Recipe.Parts[i]);
                }

                known.Written = true;
            }
        }
    }

    // Once a Frame, before the Views draw: every Effect goes on by the time that passed on the game's clock, in the wind that blows
    // at this second of its gusts.
    [HotPath]
    public void Advance(double windSeconds)
    {
        _frame++;
        var now = content.Time.GetTimestamp();
        var seconds = _last < 0 ? 0 : content.Time.GetElapsedTime(_last, now).TotalSeconds;
        _last = now;
        _seconds = seconds;
        var speed = content.Wind.Strength * FoliageWind.SpeedUnit * (double)FoliageWind.Gust(content.Wind.GustShare, (float)(windSeconds % FoliageWind.Period), 0);
        for (var i = _running.Count - 1; i >= 0; i--)
        {
            var running = _running[i];
            if (running.Effect is { } effect)
            {
                (running.Position, running.Up, running.Way) = (effect.Position, effect.Up, effect.Way ?? effect.Up);
                (running.Tint, running.Strength) = (effect.Tint ?? Vector3.One, effect.IsStopped ? 0 : effect.Strength);
            }

            var (frame, place) = (running.Position.Frame, running.Position.Offset);
            var wind = WindIn(frame, speed * (running.Effect?.Wind ?? 1));
            if (!running.Started)
            {
                running.Started = true;
                running.Seed = Seed.From(_started++);
                content.Lights.AddRange(running.Lights);
                running.Run.Start(running.Seed, place, running.Up, running.Way, wind, running.Strength);
            }
            else
            {
                if (running.Frame != frame)
                {
                    running.Run.Move(content.ToCamera(running.Frame, frame));
                }

                running.Run.Advance(seconds, place, running.Up, running.Way, wind, running.Strength);
            }

            running.Frame = frame;
            Shine(running);
            if (running.Run.IsOver && (!running.Run.GoesOn || running.Effect!.IsStopped))
            {
                End(i);
            }
        }
    }

    // Moves and dims an Effect's lights: with its strength, and with the flicker its flames have too.
    [HotPath]
    private static void Shine(Running running)
    {
        running.Beat = 1;
        for (var i = 0; i < running.Lights.Length; i++)
        {
            var (light, given) = (running.Lights[i], running.Known.Lights[i]);
            var beat = given.Flicker.At(running.Seed, running.Run.Seconds);
            var shift = given.Flicker.ShiftAt(running.Seed, running.Run.Seconds);
            running.Beat = i == 0 ? beat : running.Beat;
            light.Candela = given.Candela * running.Run.Strength * beat;
            var up = running.Up * (1 / Math.Max(running.Up.Length(), 1e-9));
            light.Position = new UniversePosition(running.Position.Frame, running.Position.Offset + (up * given.Height) + new double3(shift.X, shift.Y, shift.Z));
        }
    }

    // What a View draws, into the lists: the nearest Effects that fit in 1 of `views` parts of the Frame's room, the farthest first and
    // each with its parts in the Recipe's order. Where they would cover more than the Quality's screens, all keep an even share, which
    // the View comes to over some Frames, so that nothing pops when an Effect comes into it.
    [HotPath]
    public EffectView Draw(int view, in CameraView camera, float pixels, EffectQuality quality, int views, ref EffectLists lists)
    {
        var projection = camera.Projection;
        var seen = 0;
        for (var i = 0; i < _running.Count; i++)
        {
            var running = _running[i];
            var toCamera = content.ToCamera(running.Frame, camera.Frame);
            var offset = toCamera.Apply(running.Run.Place) - camera.Origin;
            var (x, y, depth) = (double3.Dot(camera.AxisX, offset), double3.Dot(camera.AxisY, offset), -double3.Dot(camera.AxisZ, offset));
            var reach = 0.0;
            for (var p = 0; p < running.Known.Rows.Length; p++)
            {
                reach = Math.Max(reach, _rows[running.Known.Rows[p]].Reach + running.Run.Reach(p));
            }

            running.Distance = offset.Length();
            running.Reach = reach;
            var outside = depth < -reach || (projection.X * Math.Abs(x)) - depth > reach * Math.Sqrt(1 + (projection.X * projection.X))
                || (projection.Y * Math.Abs(y)) - depth > reach * Math.Sqrt(1 + (projection.Y * projection.Y));
            if (!outside && reach * projection.Y * pixels > Smallest * running.Distance)
            {
                (_keys[seen], _order[seen]) = (running.Distance, i);
                seen++;
            }
        }

        _keys.AsSpan(0, seen).Sort(_order.AsSpan(0, seen));
        var (share, limit) = Of(quality);
        var (draws, moments, particles, screens, taken) = (0, 0, 0, 0.0, 0);
        for (; taken < seen; taken++)
        {
            var running = _running[_order[taken]];
            var (d, m, n) = (draws, moments, particles);
            for (var p = 0; p < running.Known.Rows.Length; p++)
            {
                (d, m, n) = (d + 1, m + running.Run.Moments(p), n + _rows[running.Known.Rows[p]].Slots);
            }

            if (d * views > MaxDraws || m * views > MaxMoments || n * views > MaxParticles)
            {
                break;
            }

            (draws, moments, particles) = (d, m, n);
            screens += Screens(running, camera, projection);
        }

        // Under the limit, as a few large puffs crowd by chance. At once where the View draws for the first time.
        var most = Math.Min(1, Aim * limit / Math.Max(share * screens * (1 + (0.5 * EffectParticles.ShareEdge)), 1e-9));
        ref var eased = ref _shares[view];
        eased = eased > 0 ? eased + ((most - eased) * (1 - Math.Exp(-(most < eased ? 20 : 4) * _seconds))) : most;
        var kept = (float)(share * eased);
        var (firstJob, firstParticle) = (lists.JobCount, lists.ParticleCount);
        for (var k = taken - 1; k >= 0; k--)
        {
            Write(_running[_order[k]], camera, kept, ref lists);
        }

        return new EffectView(firstJob, lists.JobCount - firstJob, firstParticle, lists.ParticleCount - firstParticle);
    }

    // The share of the particles that shows, and the most screens they cover, laid over one another.
    public static (float Share, float Screens) Of(EffectQuality quality) => quality switch
    {
        EffectQuality.Low => (0.4f, 1),
        EffectQuality.Medium => (0.7f, 2),
        _ => (1, 4),
    };

    // How many screens an Effect's particles would cover if all of them were in view: at a few ages, where those are on the mean.
    [HotPath]
    private double Screens(Running running, in CameraView camera, float4 projection)
    {
        var toCamera = content.ToCamera(running.Frame, camera.Frame);
        var screens = 0.0;
        for (var p = 0; p < running.Known.Rows.Length; p++)
        {
            ref readonly var part = ref _rows[running.Known.Rows[p]];
            for (var i = 0; i < Part.Ages; i++)
            {
                var age = part.Once ? running.Run.Seconds : part.Life * (i + 0.5) / Part.Ages;
                var (centre, spread) = running.Run.MeanAt(p, age);
                var away = (toCamera.Apply(centre) - camera.Origin).Length();
                var area = part.Once ? part.AreaAt(age / part.Life) : part.AreaAt((i + 0.5) / Part.Ages);
                screens += part.Living / Part.Ages * Math.Min(area * projection.X * projection.Y * Nearness(away, spread) / 4, Most);
            }
        }

        return screens * running.Run.Strength;
    }

    // The mean of one over the distance squared to the points of a ball, from as far away from its middle. Near its rim, where a camera
    // stands before smoke, that is twice what the distance to its middle gives.
    private static double Nearness(double away, double radius)
    {
        away = Math.Max(away, 0.1);
        if (radius < 0.05 * away)
        {
            return 1 / (away * away);
        }

        var gap = Math.Max(Math.Abs(away - radius), 1e-6);
        return 1.5 / (radius * radius) * (1 + (((radius * radius) - (away * away)) / (2 * radius * away) * Math.Log((away + radius) / gap)));
    }

    [HotPath]
    private void Write(Running running, in CameraView camera, float share, ref EffectLists lists)
    {
        var toCamera = content.ToCamera(running.Frame, camera.Frame);
        var eye = toCamera.Inverse().Apply(camera.Origin);
        var (x, y, z) = (toCamera.ApplyDirection(double3.UnitX), toCamera.ApplyDirection(double3.UnitY), toCamera.ApplyDirection(double3.UnitZ));
        var tint = running.Tint;
        for (var p = 0; p < running.Known.Rows.Length; p++)
        {
            var row = running.Known.Rows[p];
            var draw = running.Run.Draw(p, share, eye, lists.Moments[lists.MomentCount..]);
            lists.Draws[lists.DrawCount] = new EffectDrawRecord
            {
                Draw = draw,
                FirstMoment = (uint)lists.MomentCount,
                Row0 = Row(camera.AxisX, x, y, z, tint.X),
                Row1 = Row(camera.AxisY, x, y, z, tint.Y),
                Row2 = Row(camera.AxisZ, x, y, z, tint.Z),
                Part = (uint)row,
                FirstParticle = (uint)lists.ParticleCount,
                Dense = _rows[row].StandsFor(share),
                Beat = running.Beat,
            };
            for (var slot = 0; slot < (int)draw.Slots; slot += GroupSize)
            {
                lists.Jobs[lists.JobCount++] = new EffectJob((uint)lists.DrawCount, (uint)slot);
            }

            lists.DrawCount++;
            lists.MomentCount += (int)draw.Moments;
            lists.ParticleCount += (int)draw.Slots;
        }

        static Vector4 Row(double3 axis, double3 x, double3 y, double3 z, float w) =>
            new((float)double3.Dot(axis, x), (float)double3.Dot(axis, y), (float)double3.Dot(axis, z), w);
    }

    [HotPath]
    private double3 WindIn(FrameId frame, double speed)
    {
        if (!(speed > 0))
        {
            return default;
        }

        var wind = content.Wind;
        var d = wind.Frame == default || wind.Frame == frame ? wind.Direction : content.ToCamera(wind.Frame, frame).ApplyDirection(wind.Direction);
        return d * (speed / d.Length());
    }

    // A Recipe's rows in the table, checked at its first use; null where there is no room for them.
    private Known? Know(EffectRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        if (_known.TryGetValue(recipe, out var known))
        {
            return known;
        }

        var parts = recipe.Parts;
        if (parts.IsDefaultOrEmpty || parts.Length > MaxParts)
        {
            throw new ArgumentException($"An Effect Recipe needs 1 to {MaxParts} parts.", nameof(recipe));
        }

        foreach (var part in parts)
        {
            part.Validate();
        }

        foreach (var light in recipe.Lights.IsDefault ? [] : recipe.Lights)
        {
            light.Validate();
        }

        // Recipes nothing uses any more give their rows back, once no Frame in flight reads them.
        while (_freeRows.Count < parts.Length)
        {
            var unused = _known.Values.FirstOrDefault(k => k.Running == 0 && _frame - k.LastFrame > Swapchain.FramesInFlight);
            if (unused is null)
            {
                return null;
            }

            foreach (var row in unused.Rows)
            {
                _freeRows.Push(row);
            }

            _known.Remove(unused.Recipe);
        }

        var rows = new int[parts.Length];
        for (var i = 0; i < rows.Length; i++)
        {
            rows[i] = _freeRows.Pop();
            _rows[rows[i]] = new Part(parts[i]);
        }

        return _known[recipe] = new Known(recipe, rows);
    }

    private static Running Rent(Known known, Effect? effect)
    {
        var running = known.Free.TryPop(out var free) ? free : new Running(known);
        (running.Effect, running.Started) = (effect, false);
        known.Running++;
        return running;
    }

    private void End(int index)
    {
        var running = _running[index];
        _running.RemoveAt(index);
        foreach (var light in running.Lights)
        {
            content.Lights.Remove(light);
        }

        if (running.Effect is { } effect)
        {
            effect.IsOver = true;
        }

        running.Effect = null;
        running.Known.Running--;
        running.Known.LastFrame = _frame;
        running.Known.Free.Push(running);
    }

    // What the CPU asks of a part: how far its particles get by themselves with half their size, its slots, how many live at once and
    // for how long, and what one covers at a share of its life, in m².
    private readonly struct Part
    {
        // At how many ages the particles are reckoned.
        public const int Ages = 4;

        public readonly double Reach;
        public readonly int Slots;
        public readonly double Living;
        public readonly double Life;
        public readonly bool Once;
        private readonly bool _lasting;
        private readonly EffectCurve _width;
        private readonly EffectCurve _height;

        public Part(EffectPart part)
        {
            (_width, _height) = (part.Width, part.Height ?? part.Width);
            Slots = part.Alive;
            Once = part.Births.Kind == BirthKind.Once;
            _lasting = part.Births.Kind == BirthKind.Lasting;
            Life = part.Births.Kind == BirthKind.Lasting ? 0 : 0.5 * (part.Life.From + part.Life.To);
            Living = part.Births.Kind == BirthKind.PerSecond ? part.Births.Number * Life : part.Births.Number;
            Reach = EffectParticles.Reach(part) + (0.5 * Math.Sqrt((_width.Max * _width.Max) + (_height.Max * _height.Max)))
                + (part.Image == EffectImage.Flame ? 0.5 * _height.Max : 0);
        }

        // How many of its particles each that shows stands for at a share. A few that last are counted: a candle's one flame shows
        // at every share.
        [HotPath]
        public float StandsFor(float share)
        {
            if (!_lasting || Slots > 32)
            {
                return 1 / share;
            }

            var shown = 0f;
            for (var i = 0; i < Slots; i++)
            {
                shown += Math.Clamp(((share * (1 + EffectParticles.ShareEdge)) - (i / (float)Slots)) / EffectParticles.ShareEdge, 0, 1);
            }

            return Slots / Math.Max(shown, 1e-3f);
        }

        public double AreaAt(double life) => _width.At((float)life) * _height.At((float)life);
    }

    private sealed class Known(EffectRecipe recipe, int[] rows)
    {
        public readonly EffectRecipe Recipe = recipe;
        public readonly int[] Rows = rows;
        public readonly EffectLight[] Lights = recipe.Lights.IsDefault ? [] : [.. recipe.Lights];
        public readonly bool GoesOn = recipe.Parts.Any(p => p.Births.Kind != BirthKind.Once);
        public readonly Stack<Running> Free = [];
        public int Running;
        public long LastFrame;
        public bool Written;
    }

    private sealed class Running(Known known)
    {
        public readonly Known Known = known;
        public readonly EffectRun Run = new(known.Recipe);
        public readonly LocalLight[] Lights = [.. known.Lights.Select(LightOf)];
        public Seed Seed;
        public float Beat = 1;
        public Effect? Effect;
        public bool Started;
        public UniversePosition Position;
        public FrameId Frame;
        public double3 Up;
        public double3 Way;
        public Vector3 Tint;
        public double Strength;
        public double Distance;
        public double Reach;

        private static LocalLight LightOf(EffectLight light) => new(default)
        {
            Candela = light.Candela, Color = LocalLight.ColorOf(light.Kelvin), Reach = light.Reach, SourceRadius = light.SourceRadius,
            CastsShadows = light.CastsShadows,
        };
    }
}
