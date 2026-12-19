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

/// <summary>The device's haptics (iOS: the Taptic Engine; Android: the vibrator; a gamepad's rumble). The platform implements it; null where there are none.</summary>
public interface IHaptics
{
    void Play(HapticStrength strength);

    /// <summary>Menu and card feedback. Gamepads use a softer tap than they do for weapons.</summary>
    void PlayUi(HapticStrength strength) => Play(strength);

    /// <summary>Stops a pulse still playing (backgrounding, switching to another motor); nothing for one-shot taps.</summary>
    void Stop() { }
}

/// <summary>Which motor a haptic moment is felt on.</summary>
public enum HapticRoute
{
    None,

    /// <summary>The device's own haptics (<see cref="IHaptics"/> from the platform: Taptic Engine, Android vibrator).</summary>
    Device,

    /// <summary>The rumble of the gamepad driving the ship (SDL).</summary>
    Gamepad,
}

/// <summary>
/// Picks the one motor a moment is felt on, so it never fires twice. Touch play uses the device's haptics. With a
/// gamepad: a built-in one (a handheld's own controls, e.g. Android's <c>retrogame_joypad</c>) uses the device's
/// haptics, since SDL's rumble for it would drive the same motor (or none); an external pad uses its rumble, or the
/// device's haptics when it has none (a phone clipped into a pad). Keyboard play is felt nowhere.
/// </summary>
public static class HapticRouting
{
    /// <param name="active">The input device in use.</param>
    /// <param name="deviceHaptics">The device has haptics of its own.</param>
    /// <param name="padBuiltIn">The gamepad driving the ship is the device's built-in controls.</param>
    /// <param name="padRumbles">SDL reports rumble for the gamepad driving the ship.</param>
    public static HapticRoute For(InputDevice active, bool deviceHaptics, bool padBuiltIn, bool padRumbles) =>
        active switch
        {
            InputDevice.Touch => deviceHaptics ? HapticRoute.Device : HapticRoute.None,
            InputDevice.Gamepad when deviceHaptics && (padBuiltIn || !padRumbles) => HapticRoute.Device,
            InputDevice.Gamepad when padRumbles => HapticRoute.Gamepad,
            _ => HapticRoute.None,
        };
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

    /// <summary>Whether this motor can play short menu taps reliably.</summary>
    public bool UiEnabled { get; set; } = true;

    /// <summary>The strength a sound effect is felt at, or null for none (blaster shots, pickups and the like are too frequent).</summary>
    public static HapticStrength? For(Sfx sfx) => UiStrength(sfx) ?? GameplayStrength(sfx);

    private static HapticStrength? UiStrength(Sfx sfx) =>
        sfx switch
        {
            Sfx.MenuMove or Sfx.MenuConfirm or Sfx.CardMove => HapticStrength.Tick,
            Sfx.CardSelect or Sfx.Purchase => HapticStrength.Light,
            _ => null,
        };

    private static HapticStrength? GameplayStrength(Sfx sfx) =>
        sfx switch
        {
            Sfx.ShipExplode or Sfx.BossDefeated => HapticStrength.Strong,
            Sfx.ShieldHit or Sfx.LevelUpFanfare => HapticStrength.Medium,
            Sfx.Nova => HapticStrength.Medium,
            Sfx.ExplodeLarge or Sfx.SwarmSiren or Sfx.BossSiren => HapticStrength.Light,
            Sfx.Spread or Sfx.Seeker or Sfx.Chain or Sfx.Beam => HapticStrength.Light,
            Sfx.LastLife => HapticStrength.Light,
            Sfx.Mine or Sfx.DroneHit or Sfx.Airburst => HapticStrength.Tick,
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
        if (UiStrength(sfx) is { } ui)
            Play(ui, ui: true);
        else if (GameplayStrength(sfx) is { } strength)
            Play(strength);
    }

    public void Event(GameEvent e)
    {
        if (For(e) is { } strength)
            Play(strength, ui: e == GameEvent.Paused);
    }

    public void Play(HapticStrength strength, bool ui = false)
    {
        if (!enabled() || (ui && !UiEnabled))
            return;
        var now = clock();
        if (now - _lastAt < Spacing && strength <= _last)
            return;
        _lastAt = now;
        _last = strength;
        if (ui)
            device.PlayUi(strength);
        else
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

    // Both UI taps use only the light motor, below even a weapon tick.
    private static (ushort Low, ushort High, uint Ms) UiPulse(HapticStrength strength) =>
        strength switch
        {
            HapticStrength.Tick => (0, 0x1000, 12),
            _ => (0, 0x1800, 18),
        };

    public void PlayUi(HapticStrength strength) => Play(strength, ui: true);

    public void Play(HapticStrength strength) => Play(strength, ui: false);

    private void Play(HapticStrength strength, bool ui)
    {
        var now = clock();
        if (now < _until && (ui || strength < _playing))
            return;
        var (low, high, ms) = ui ? UiPulse(strength) : Pulse(strength);
        rumble(low, high, ms);
        _until = now + ms / 1000.0;
        _playing = ui ? HapticStrength.Tick : strength;
    }

    /// <summary>Send an explicit stop once when a pulse expires or rumble is disabled. A pad may outlast the requested duration.</summary>
    public void Update(bool enabled)
    {
        if (_until == double.NegativeInfinity || (enabled && clock() < _until))
            return;
        rumble(0, 0, 0);
        _until = double.NegativeInfinity;
    }

    public void Stop() => Update(enabled: false);
}

/// <summary>A predefined vibration (Android's <c>VibrationEffect.EFFECT_*</c>, API 29+), tuned by the device's maker.</summary>
public enum VibratorEffect
{
    None,
    Tick,
    Click,
    HeavyClick,
}

/// <summary>
/// One pulse of a device vibrator: the predefined effect that fits (if any), else a one-shot of this length (ms) and
/// amplitude (1..255, where the vibrator controls amplitude; otherwise it runs at its default strength).
/// </summary>
public readonly record struct VibratorPulse(VibratorEffect Effect, long Ms, int Amplitude);

/// <summary>
/// A device vibrator (Android) as <see cref="IHaptics"/>. The iOS feedback styles map here, in one place: selection
/// (Tick) = EFFECT_TICK, light impact = EFFECT_CLICK, medium impact = EFFECT_HEAVY_CLICK, heavy impact (Strong) = a
/// full-strength one-shot. Like <see cref="GamepadRumble"/>, a new vibration cancels the one playing, so a weaker
/// pulse is dropped while a stronger one is still going.
/// </summary>
/// <param name="vibrate">Starts a pulse on the vibrator.</param>
/// <param name="cancel">Stops the vibrator.</param>
public sealed class DeviceVibrator(Action<VibratorPulse> vibrate, Action cancel, Func<double> clock) : IHaptics
{
    private double _until = double.NegativeInfinity;
    private HapticStrength _playing;
    private bool _issued;

    /// <summary>The pulse a strength plays as; the one-shot also stands in where the effect is missing (API 24-28, or unsupported).</summary>
    public static VibratorPulse Pulse(HapticStrength strength) =>
        strength switch
        {
            HapticStrength.Tick => new(VibratorEffect.Tick, 12, 70),
            HapticStrength.Light => new(VibratorEffect.Click, 20, 120),
            HapticStrength.Medium => new(VibratorEffect.HeavyClick, 40, 190),
            _ => new(VibratorEffect.None, 120, 255),
        };

    public void Play(HapticStrength strength)
    {
        var now = clock();
        if (now < _until && strength < _playing)
            return;
        var pulse = Pulse(strength);
        vibrate(pulse);
        _until = now + pulse.Ms / 1000.0;
        _playing = strength;
        _issued = true;
    }

    /// <summary>
    /// Cancels once after any vibration since the last cancel, whatever its estimated length: a predefined effect
    /// can outlast <see cref="VibratorPulse.Ms"/>.
    /// </summary>
    public void Stop()
    {
        if (!_issued)
            return;
        cancel();
        _issued = false;
        _until = double.NegativeInfinity;
    }

    /// <summary>
    /// Whether a pulse plays as its predefined effect: only where the device confirms it supports it (Android 30+
    /// says so); Unknown (API 29, or the device can't tell) and No take the one-shot, which every vibrator plays.
    /// </summary>
    public static bool UsePredefined(VibratorPulse pulse, EffectSupport support) => pulse.Effect != VibratorEffect.None && support == EffectSupport.Yes;
}

/// <summary>Whether the device plays a predefined effect (Android's <c>Vibrator.VIBRATION_EFFECT_SUPPORT_*</c>).</summary>
public enum EffectSupport
{
    Unknown,
    Yes,
    No,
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
