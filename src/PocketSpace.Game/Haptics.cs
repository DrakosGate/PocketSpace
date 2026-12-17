using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

/// <summary>How hard a haptic pulse is, lightest first.</summary>
public enum HapticStrength
{
    /// <summary>A crisp tick: tapping menu items, Settings rows and cards.</summary>
    Tick,
    Light,
    Medium,
    Strong,
}

/// <summary>The device's haptics (iOS: the Taptic Engine; a gamepad's rumble). The platform implements it; null where there are none.</summary>
public interface IHaptics
{
    void Play(HapticStrength strength);
}

/// <summary>
/// Which moments are felt, and how hard. Most follow the sound they make, so every place that plays the sound is
/// covered; big explosions (Volatile blasts, the Motherlode's segments) come from <see cref="GameEvent.Explosion"/>,
/// the pause button's tick from <see cref="GameEvent.Paused"/>. Every weapon is felt except the Pulse Blaster's
/// small bolts (too frequent); its Charged bolts come from <see cref="GameEvent.HeavyShot"/>.
/// Pulses are thinned out so bursts (a chain of breaking rocks) don't turn into a constant buzz: one within
/// <see cref="Spacing"/> s of an equal or stronger pulse is dropped.
/// </summary>
public sealed class HapticFeedback(IHaptics device, Func<bool> enabled, Func<double> clock)
{
    public const double Spacing = 0.06;

    private double _lastAt = double.NegativeInfinity;
    private HapticStrength _last;

    /// <summary>The strength a sound effect is felt at, or null for none (blaster shots, pickups and the like are too frequent).</summary>
    public static HapticStrength? For(Sfx sfx) =>
        sfx switch
        {
            Sfx.ShipExplode or Sfx.BossDefeated => HapticStrength.Strong,
            Sfx.ShieldHit or Sfx.LevelUpFanfare => HapticStrength.Medium,
            Sfx.Nova => HapticStrength.Medium,
            Sfx.ExplodeLarge or Sfx.CardSelect or Sfx.Purchase or Sfx.SwarmSiren or Sfx.BossSiren => HapticStrength.Light,
            Sfx.Spread or Sfx.Seeker or Sfx.Chain or Sfx.Beam => HapticStrength.Light,
            Sfx.LastLife => HapticStrength.Light,
            Sfx.MenuMove or Sfx.MenuConfirm or Sfx.CardMove => HapticStrength.Tick,
            Sfx.Mine or Sfx.DroneHit => HapticStrength.Tick,
            _ => null,
        };

    /// <summary>The strength a game event is felt at, beyond its sound, or null. Pausing makes no sound but is a tap.</summary>
    public static HapticStrength? For(GameEvent e) =>
        e switch
        {
            GameEvent.Explosion => HapticStrength.Medium,
            GameEvent.Paused => HapticStrength.Tick,
            GameEvent.HeavyShot => HapticStrength.Light,
            _ => null,
        };

    public void Sound(Sfx sfx)
    {
        if (For(sfx) is { } strength)
            Play(strength);
    }

    public void Event(GameEvent e)
    {
        if (For(e) is { } strength)
            Play(strength);
    }

    public void Play(HapticStrength strength)
    {
        if (!enabled())
            return;
        var now = clock();
        if (now - _lastAt < Spacing && strength <= _last)
            return;
        _lastAt = now;
        _last = strength;
        device.Play(strength);
    }
}

/// <summary>
/// A gamepad's rumble motors as <see cref="IHaptics"/>: each strength is a pulse on the low-frequency (heavy) and
/// high-frequency (light) motors for a short time. A new rumble cancels the one playing, so a weaker pulse is dropped
/// while a stronger one is still going (a tick mustn't cut the ship's explosion short).
/// </summary>
/// <param name="rumble">Starts a rumble: low and high motor (0..0xFFFF) and duration (ms); 0, 0, 0 stops it.</param>
public sealed class GamepadRumble(Action<ushort, ushort, uint> rumble, Func<double> clock) : IHaptics
{
    private double _until = double.NegativeInfinity;
    private HapticStrength _playing;

    /// <summary>The motors' strengths and the duration (ms) a pulse plays at.</summary>
    public static (ushort Low, ushort High, uint Ms) Pulse(HapticStrength strength) =>
        strength switch
        {
            HapticStrength.Tick => (0, 0x3000, 30),
            HapticStrength.Light => (0x1800, 0x5000, 70),
            HapticStrength.Medium => (0x6000, 0x9000, 150),
            _ => (0xC000, 0xFFFF, 350),
        };

    public void Play(HapticStrength strength)
    {
        var now = clock();
        if (now < _until && strength < _playing)
            return;
        var (low, high, ms) = Pulse(strength);
        rumble(low, high, ms);
        _until = now + ms / 1000.0;
        _playing = strength;
    }

    /// <summary>Stops the pulse playing, if any (pausing, backgrounding, switching away from the gamepad).</summary>
    public void Stop()
    {
        if (clock() >= _until)
            return;
        rumble(0, 0, 0);
        _until = double.NegativeInfinity;
    }
}

/// <summary>Plays the sound and the haptic pulse that goes with it (<see cref="HapticFeedback.For(Sfx)"/>).</summary>
public sealed class HapticGameAudio(IGameAudio inner, HapticFeedback haptics) : IGameAudio
{
    public void Play(Sfx sfx, float pan = 0f, float pitchJitter = 0f)
    {
        inner.Play(sfx, pan, pitchJitter);
        haptics.Sound(sfx);
    }

    public void SetThrust(float level) => inner.SetThrust(level);

    public void SetDrone(float level) => inner.SetDrone(level);

    public void SetMusic(MusicMode mode, float intensity) => inner.SetMusic(mode, intensity);
}
