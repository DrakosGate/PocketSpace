using System.Numerics;

namespace PocketSpace.Game;

/// <summary>Shockwave presets (crt.json "shockwave"): bullet hits, small/medium breaks, large breaks and big blasts.</summary>
public enum ShockwaveSize
{
    Tiny,
    Small,
    Medium,
    Large,
}

/// <summary>One space-warp ripple raised by the sim. Units are canvas pixels and seconds.</summary>
public struct Shockwave
{
    public Vector2 Position;
    public float Strength; // peak radial displacement in canvas px
    public float MaxRadius;
    public float Duration;
    public float Age;
    public uint Color; // rim tint, canvas format (0xAABBGGRR)
    public uint Serial; // emission order; the lowest is replaced first when the buffer is full

    public readonly bool Active => Duration > 0f && Age < Duration;
    public readonly float Progress => Duration > 0f ? Math.Clamp(Age / Duration, 0f, 1f) : 1f;
}

/// <summary>
/// Fixed-size store of active shockwaves (no allocation after construction). When all slots are busy the oldest
/// wave is replaced. Purely visual: the renderer reads <see cref="Slots"/>; nothing in the sim depends on it.
/// Wrapping is handled by the shader, which measures distance to the nearest wrapped copy of the centre.
/// </summary>
public sealed class ShockwaveBuffer
{
    public const int Capacity = 16;
    private readonly Shockwave[] _waves = new Shockwave[Capacity];
    private uint _serial;

    /// <summary>Scales the rims' glow and the rings' black lift (Reduce Flashes dims them); the ripple is unchanged.</summary>
    public float Glow { get; set; } = 1f;

    /// <summary>All slots, active or not (check <see cref="Shockwave.Active"/>).</summary>
    public ReadOnlySpan<Shockwave> Slots => _waves;

    /// <summary>Waves raised since construction (including replaced ones); for tests and stats.</summary>
    public int Emitted { get; private set; }

    public int ActiveCount
    {
        get
        {
            var n = 0;
            foreach (ref readonly var w in _waves.AsSpan())
                if (w.Active)
                    n++;
            return n;
        }
    }

    public void Add(Vector2 position, float strength, float maxRadius, float duration, uint color = 0xFFFFFFFFu)
    {
        if (strength <= 0f || maxRadius <= 0f || duration <= 0f)
            return;
        var slot = -1;
        for (var i = 0; i < Capacity; i++)
        {
            if (!_waves[i].Active)
            {
                slot = i;
                break;
            }
            if (slot < 0 || _waves[i].Serial < _waves[slot].Serial)
                slot = i; // full so far: remember the oldest
        }
        _waves[slot] = new Shockwave
        {
            Position = position,
            Strength = strength,
            MaxRadius = maxRadius,
            Duration = duration,
            Color = color,
            Serial = ++_serial,
        };
        Emitted++;
    }

    public void Update(float dt)
    {
        for (var i = 0; i < Capacity; i++)
            if (_waves[i].Active)
                _waves[i].Age += dt;
    }

    public void Clear() => Array.Clear(_waves);

    /// <summary>
    /// Ring state at the wave's current age: radius eases out to MaxRadius, the ring widens slightly, and
    /// <see cref="ShockwaveState.Fade"/> ramps in over the first ring-width of travel and out quadratically over the
    /// lifetime. Displacement, black lift and rim all scale with it.
    /// </summary>
    public static ShockwaveState Evaluate(in Shockwave w, ShockwaveSettings s)
    {
        var t = w.Progress;
        var radius = w.MaxRadius * (1f - (1f - t) * (1f - t));
        var thickness = MathF.Max(1.5f, s.Thickness * w.MaxRadius) * (0.6f + 0.4f * t);
        var fadeIn = Math.Clamp(radius / thickness, 0f, 1f);
        var fade = w.Active ? (1f - t) * (1f - t) * fadeIn : 0f;
        return new ShockwaveState(radius, thickness, w.Strength * s.Amplitude * fade, fade);
    }
}

/// <summary>A wave's ring at one instant (canvas px): ring radius, half-width, peak displacement, and 0..1 fade.</summary>
public readonly record struct ShockwaveState(float Radius, float Thickness, float Amplitude, float Fade);
