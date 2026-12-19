using System.Diagnostics;
using Android.Content;
using Android.OS;
using PocketSpace.Game;

namespace PocketSpace.AndroidApp;

/// <summary>
/// The device vibrator as the game's haptics, behind <see cref="DeviceVibrator"/> (which owns the strength mapping
/// and pacing). Predefined effects where the device confirms it supports them (API 30+), else a one-shot at the pulse's
/// amplitude where the vibrator controls amplitude (API 26+), else a plain timed buzz (API 24-25). Needs the VIBRATE
/// permission. Called on SDL's game thread; the vibrator service is thread-safe.
/// </summary>
internal static class AndroidHaptics
{
    /// <summary>The device's vibrator as <see cref="IHaptics"/>, or null if it has none (HAPTICS then follows gamepads only).</summary>
    public static IHaptics? Create(Context context)
    {
        var vibrator = DefaultVibrator(context);
        if (vibrator is not { HasVibrator: true })
            return null;
        var amplitude = OperatingSystem.IsAndroidVersionAtLeast(26) && vibrator.HasAmplitudeControl;
        var supported = new Dictionary<VibratorEffect, EffectSupport>();
        var clock = Stopwatch.StartNew();
        PocketSpace.Platform.HostLog.Write($"[Haptics] vibrator{(amplitude ? " with amplitude control" : "")}");
        return new DeviceVibrator(pulse => Vibrate(vibrator, pulse, amplitude, supported), vibrator.Cancel, () => clock.Elapsed.TotalSeconds);
    }

    private static Vibrator? DefaultVibrator(Context context)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
            return (context.GetSystemService(Context.VibratorManagerService) as VibratorManager)?.DefaultVibrator;
#pragma warning disable CA1422 // the pre-31 way
        return context.GetSystemService(Context.VibratorService) as Vibrator;
#pragma warning restore CA1422
    }

    private static void Vibrate(Vibrator vibrator, VibratorPulse pulse, bool amplitude, Dictionary<VibratorEffect, EffectSupport> supported)
    {
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(30) && DeviceVibrator.UsePredefined(pulse, Support(vibrator, pulse.Effect, supported)))
                vibrator.Vibrate(VibrationEffect.CreatePredefined(EffectId(pulse.Effect)));
            else if (OperatingSystem.IsAndroidVersionAtLeast(26))
                vibrator.Vibrate(VibrationEffect.CreateOneShot(pulse.Ms, amplitude ? pulse.Amplitude : VibrationEffect.DefaultAmplitude));
            else
#pragma warning disable CA1422 // API 24-25: no VibrationEffect, just on for a time
                vibrator.Vibrate(pulse.Ms);
#pragma warning restore CA1422
        }
        catch (Java.Lang.Exception e)
        {
            PocketSpace.Platform.HostLog.Write($"[Haptics] vibrate failed: {e.Message}");
        }
    }

    // Whether the device plays a predefined effect (asked once per effect; only API 30+ can tell)
    [System.Runtime.Versioning.SupportedOSPlatform("android30.0")]
    private static EffectSupport Support(Vibrator vibrator, VibratorEffect effect, Dictionary<VibratorEffect, EffectSupport> supported)
    {
        if (effect == VibratorEffect.None)
            return EffectSupport.No;
        if (!supported.TryGetValue(effect, out var support))
        {
            var answer = vibrator.AreAllEffectsSupported(EffectId(effect));
            support = answer == (int)VibrationEffectSupport.Yes ? EffectSupport.Yes
                : answer == (int)VibrationEffectSupport.No ? EffectSupport.No
                : EffectSupport.Unknown;
            supported[effect] = support;
            PocketSpace.Platform.HostLog.Write($"[Haptics] {effect}: {support} ({(support == EffectSupport.Yes ? "predefined" : "one-shot")})");
        }
        return support;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android29.0")]
    private static int EffectId(VibratorEffect effect) =>
        effect switch
        {
            VibratorEffect.Tick => VibrationEffect.EffectTick,
            VibratorEffect.Click => VibrationEffect.EffectClick,
            _ => VibrationEffect.EffectHeavyClick,
        };

    /// <summary>
    /// Whether the gamepad SDL names is the handheld's own controls: Anbernic's <c>retrogame_joypad</c>, or (API 29+)
    /// an input device of that name that isn't external.
    /// </summary>
    public static bool IsBuiltInGamepad(string name)
    {
        if (name.Equals("retrogame_joypad", StringComparison.OrdinalIgnoreCase))
            return true;
        if (!OperatingSystem.IsAndroidVersionAtLeast(29))
            return false;
        foreach (var id in Android.Views.InputDevice.GetDeviceIds() ?? [])
        {
            using var device = Android.Views.InputDevice.GetDevice(id);
            if (device is { IsVirtual: false } && string.Equals(device.Name, name, StringComparison.OrdinalIgnoreCase)
                && (device.Sources & (Android.Views.InputSourceType.Gamepad | Android.Views.InputSourceType.Joystick)) != 0)
                return !device.IsExternal;
        }
        return false;
    }
}
