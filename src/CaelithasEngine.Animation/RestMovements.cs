using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation;

/// <summary>A <see cref="RestPlan"/> at work on one body: begins its movements now and then, and puts them over the pose.</summary>
/// <remarks>
/// <para>
/// It goes over what the gait and a <see cref="Reach"/> make of the pose, and before <see cref="SwingingChains"/>, which take the pose as the place they
/// swing about. When a movement comes and which it is depends on the Seed and the time that went by, so two bodies of one plan never
/// move alike, and one of the same Seed does the same again. For looks alone: nothing of it is Gameplay Output.
/// </para>
/// <para>
/// A plan's breath and weight have a call of their own, <see cref="Stand"/>, right after the gait and before a <see cref="Reach"/>: they move hips and chest, and what reaches for a place starts
/// from there. The feet stay where the gait put them, on whatever ground, and the legs are bent again.
/// </para>
/// <para>Between the movements the pose stays to the bit as it was, and costs nothing. Owned by one thread; <see cref="Apply"/> and <see cref="Stand"/> allocate nothing.</para>
/// </remarks>
/// <example>
/// <code>
/// var rest = new RestMovements(hind.Skeleton, hind.Names, plan, seed);
///
/// // Each Frame, after the gait: restless while she grazes, still while she listens.
/// rest.Apply(driver.Pose, seconds, often: isListening ? 0.3 : 1);
/// </code>
/// </example>
public sealed class RestMovements
{
    private readonly PoseLayers _layers;
    private readonly RestStance? _stance;
    private readonly Going[] _going;

    /// <summary>A plan's movements for one body. All are still at first.</summary>
    /// <param name="skeleton">The body's skeleton.</param>
    /// <param name="names">What its bones are called.</param>
    /// <param name="plan">What it does.</param>
    /// <param name="seed">What its times are drawn from: each body has its own.</param>
    /// <exception cref="ArgumentException">There isn't one name for each bone; or a movement moves the body or a leg, names no bone, has no clip, or a
    /// time that isn't 0 or more; or its weight is to shift and it has no legs, or legs of three bones.</exception>
    public RestMovements(Skeleton skeleton, BoneNames names, RestPlan plan, Seed seed)
    {
        ArgumentNullException.ThrowIfNull(plan);
        _layers = new PoseLayers(skeleton, names);
        _stance = plan.Breath is null && plan.Weight is null ? null : new RestStance(skeleton, names, plan, seed.Derive("stance"));
        var going = new List<Going>();
        for (var i = 0; i < plan.Movements.Length; i++)
        {
            var movement = plan.Movements[i];
            if (movement.Bones.IsDefaultOrEmpty || movement.Clips.IsDefaultOrEmpty || !IsTime(movement.Every) || !IsTime(movement.Hold) || !(movement.Back >= 0 && float.IsFinite(movement.Back)))
            {
                throw new ArgumentException($"Movement {i} needs bones, a clip, and times of 0 seconds or more.", nameof(plan));
            }

            var has = false;
            foreach (var bone in movement.Bones)
            {
                has |= names.IndexOf(bone) >= 0;
            }

            if (has)
            {
                going.Add(new Going(movement, _layers.Add(movement.Bones.AsSpan()), seed.Derive("rest").At((ulong)i)));
            }
        }

        _going = [.. going];

        static bool IsTime(Between seconds) => seconds.From >= 0 && seconds.To >= 0 && float.IsFinite(seconds.From) && float.IsFinite(seconds.To);
    }

    /// <summary>Moves on what is under way, begins what is due, and puts both over a pose.</summary>
    /// <param name="pose">The pose, as this Frame's gait left it. It is changed.</param>
    /// <param name="seconds">The time since the last call.</param>
    /// <param name="often">How restless the body is now, as a share of what its plan says: 2 for twice as often, 0 to begin nothing new. What is under way comes to
    /// its end either way.</param>
    /// <exception cref="ArgumentException">The pose is another skeleton's.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> or <paramref name="often"/> is negative or not a number.</exception>
    [HotPath]
    public void Apply(Pose pose, double seconds, double often = 1)
    {
        if (!(often >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(often), often, "A body moves by itself 0 times as often as its plan says, or more.");
        }

        if (seconds >= 0)
        {
            foreach (var going in _going)
            {
                going.Advance(seconds, often);
            }
        }

        _layers.Apply(pose, seconds);
    }

    /// <summary>Has it breathe and shift its weight, as its plan says; nothing for a plan with neither.</summary>
    /// <param name="pose">The pose, as this Frame's gait left it, before anything else is done to it. It is changed.</param>
    /// <param name="seconds">The time since the last call.</param>
    /// <param name="often">How restless the body is now, as for <see cref="Apply"/>. At 0 its weight comes back onto all legs alike and stays there, as of somebody who watches.</param>
    /// <exception cref="ArgumentException">The pose is another skeleton's.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> or <paramref name="often"/> is negative or not a number.</exception>
    [HotPath]
    public void Stand(Pose pose, double seconds, double often = 1)
    {
        if (!(seconds >= 0) || !(often >= 0))
        {
            throw new ArgumentOutOfRangeException(seconds >= 0 ? nameof(often) : nameof(seconds), seconds >= 0 ? often : seconds, "Time goes on by 0 seconds or more, and a body is 0 times as restless as its plan says, or more.");
        }

        _stance?.Apply(pose, seconds, often);
    }

    /// <summary>Breaks off what is under way: each movement goes back in its own <see cref="RestMovement.Back"/>, as for somebody who is spoken to. Say 0 for how often afterwards, or the next may begin at once.</summary>
    public void Stop()
    {
        foreach (var going in _going)
        {
            going.Stop();
        }
    }

    /// <summary>On which side its weight is, from −1, all on the right, to 1, all on the left; 0 without a <see cref="RestPlan.Weight"/>.</summary>
    public float Weight => _stance?.Weight ?? 0;

    /// <summary>Whether it stands: true by default. Set it to false while it walks: its gait then says where the hips are, its weight goes no way of its own, and it only breathes. It goes over within half a second.</summary>
    public bool IsStanding
    {
        get;
        set
        {
            field = value;
            _stance?.IsStanding = value;
        }
    } = true;

    // One movement: still for a time, then a clip, then held, then back.
    private sealed class Going
    {
        // How soon a clip takes over from the pose. Short, as a flick is over in a third of a second.
        private const double Fade = 0.08;

        private readonly RestMovement _movement;
        private readonly PoseLayer _layer;
        private readonly Seed _seed;
        private ulong _draws;
        private double _left;

        public Going(RestMovement movement, PoseLayer layer, Seed seed)
        {
            (_movement, _layer, _seed) = (movement, layer, seed);

            // Somewhere within its first wait, or a herd made at once would begin at once.
            _left = movement.Every.At(Draw()) * Draw();
        }

        [HotPath]
        public void Advance(double seconds, double often)
        {
            if (_layer.Clip is not { } clip)
            {
                _left -= seconds * often;
                if (_left <= 0 && often > 0)
                {
                    clip = _movement.Clips[Math.Min((int)(Draw() * _movement.Clips.Length), _movement.Clips.Length - 1)];
                    _layer.Play(clip, Fade);
                    _left = clip.Seconds + _movement.Hold.At(Draw());
                }
            }
            else if ((_left -= seconds) <= 0)
            {
                Stop();
            }
        }

        // One that waits goes on waiting.
        public void Stop()
        {
            if (_layer.Clip is not null)
            {
                _layer.Stop(_movement.Back);
                _left = _movement.Back + _movement.Every.At(Draw());
            }
        }

        private double Draw() => _seed.At(_draws++).ToUnitDouble();
    }
}
