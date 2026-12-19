using System.Numerics;
using System.Text.Json.Nodes;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game.Tests;

/// <summary>Haptic feedback: which moments are felt and how hard, thinning, the setting.</summary>
[Collection(nameof(TextSizeCollection))]
public class HapticsTests
{
    private sealed class Recorder : IHaptics
    {
        public List<HapticStrength> Played { get; } = new();

        public void Play(HapticStrength strength) => Played.Add(strength);
    }

    [Theory]
    [InlineData(Sfx.ShipExplode, HapticStrength.Strong)]
    [InlineData(Sfx.BossDefeated, HapticStrength.Strong)]
    [InlineData(Sfx.ShieldHit, HapticStrength.Medium)]
    [InlineData(Sfx.LevelUpFanfare, HapticStrength.Medium)]
    [InlineData(Sfx.ExplodeLarge, HapticStrength.Light)]
    [InlineData(Sfx.CardSelect, HapticStrength.Light)]
    [InlineData(Sfx.Purchase, HapticStrength.Light)]
    [InlineData(Sfx.BossSiren, HapticStrength.Light)]
    [InlineData(Sfx.SwarmSiren, HapticStrength.Light)]
    [InlineData(Sfx.MenuMove, HapticStrength.Tick)]
    [InlineData(Sfx.MenuConfirm, HapticStrength.Tick)]
    [InlineData(Sfx.CardMove, HapticStrength.Tick)]
    [InlineData(Sfx.Nova, HapticStrength.Medium)]
    [InlineData(Sfx.Spread, HapticStrength.Light)]
    [InlineData(Sfx.Seeker, HapticStrength.Light)]
    [InlineData(Sfx.Chain, HapticStrength.Light)]
    [InlineData(Sfx.Beam, HapticStrength.Light)]
    [InlineData(Sfx.Mine, HapticStrength.Tick)]
    [InlineData(Sfx.DroneHit, HapticStrength.Tick)]
    [InlineData(Sfx.Airburst, HapticStrength.Tick)]
    [InlineData(Sfx.LastLife, HapticStrength.Light)]
    public void MomentsAreFeltAtTheirStrength(Sfx sfx, HapticStrength strength) => Assert.Equal(strength, HapticFeedback.For(sfx));

    [Theory]
    [InlineData(Sfx.Laser)]
    [InlineData(Sfx.OrePickup)]
    [InlineData(Sfx.XpPickup)]
    [InlineData(Sfx.ExplodeSmall)]
    [InlineData(Sfx.ExplodeMedium)]
    public void FrequentSoundsAreNotFelt(Sfx sfx) => Assert.Null(HapticFeedback.For(sfx));

    [Fact]
    public void BigExplosionsAreFeltAtMedium()
    {
        Assert.Equal(HapticStrength.Medium, HapticFeedback.For(GameEvent.Explosion));
        Assert.Null(HapticFeedback.For(GameEvent.Shot));
    }

    [Fact]
    public void OnlyChargedBlasterBoltsAreFelt()
    {
        Assert.Equal(HapticStrength.Light, HapticFeedback.For(GameEvent.HeavyShot));
        int HeavyShots(string? branch)
        {
            var config = GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));
            var game = new PocketSpaceGame(config, 11);
            game.StartRound(countdown: false);
            game.Step(default, 1 / 60f); // release the start latch
            game.Asteroids.Clear();
            var blaster = config.FindWeapon("blaster")!;
            game.Loadout.Weapons.Clear();
            game.Loadout.Weapons.Add(branch == null ? new WeaponInstance(blaster) : new WeaponInstance(blaster, 5, blaster.FindBranch(branch)));
            var (shots, heavy) = (0, 0);
            game.Event += (e, _) =>
            {
                shots += e == GameEvent.Shot ? 1 : 0;
                heavy += e == GameEvent.HeavyShot ? 1 : 0;
            };
            for (var i = 0; i < 60; i++)
            {
                game.Ship.Invulnerable = 1e6f;
                game.Step(new InputState { Fire = true }, 1 / 60f);
            }
            Assert.True(shots + heavy > 0, "the blaster fired");
            return heavy;
        }
        Assert.Equal(0, HeavyShots(null));
        Assert.Equal(0, HeavyShots("twin"));
        Assert.True(HeavyShots("charged") > 0);
    }

    [Fact]
    public void PausingIsATick() => Assert.Equal(HapticStrength.Tick, HapticFeedback.For(GameEvent.Paused));

    [Fact]
    public void BurstsAreThinnedButStrongerPulsesGetThrough()
    {
        var device = new Recorder();
        var now = 0.0;
        var haptics = new HapticFeedback(device, () => true, () => now);
        haptics.Play(HapticStrength.Light);
        haptics.Play(HapticStrength.Light); // same instant: dropped
        now += 0.01;
        haptics.Play(HapticStrength.Strong); // stronger: felt
        now += 0.01;
        haptics.Play(HapticStrength.Medium); // weaker, too soon: dropped
        now += HapticFeedback.Spacing;
        haptics.Play(HapticStrength.Tick);
        Assert.Equal([HapticStrength.Light, HapticStrength.Strong, HapticStrength.Tick], device.Played);
    }

    [Fact]
    public void NothingIsFeltWhenDisabled()
    {
        var device = new Recorder();
        var on = false;
        var haptics = new HapticFeedback(device, () => on, () => 0.0);
        var audio = new HapticGameAudio(NullGameAudio.Instance, haptics);
        audio.Play(Sfx.ShipExplode);
        Assert.Empty(device.Played);
        on = true;
        audio.Play(Sfx.ShipExplode);
        Assert.Equal([HapticStrength.Strong], device.Played);
    }

    [Fact]
    public void RumbleGrowsWithStrength()
    {
        var pulses = Enum.GetValues<HapticStrength>().Select(GamepadRumble.Pulse).ToList();
        for (var i = 1; i < pulses.Count; i++)
        {
            Assert.True(pulses[i].Low >= pulses[i - 1].Low && pulses[i].High > pulses[i - 1].High);
            Assert.True(pulses[i].Ms > pulses[i - 1].Ms);
        }
        Assert.All(pulses, p => Assert.InRange(p.Ms, 1u, 500u)); // pulses, never a long buzz
    }

    [Theory]
    [InlineData(Sfx.MenuMove, HapticStrength.Tick)]
    [InlineData(Sfx.MenuConfirm, HapticStrength.Tick)]
    [InlineData(Sfx.CardMove, HapticStrength.Tick)]
    [InlineData(Sfx.CardSelect, HapticStrength.Light)]
    [InlineData(Sfx.Purchase, HapticStrength.Light)]
    public void UiIsASoftTapOnThePadAndKeepsItsDeviceFeedback(Sfx sfx, HapticStrength deviceStrength)
    {
        var device = new Recorder();
        var played = new List<(ushort Low, ushort High, uint Ms)>();
        var pad = new GamepadRumble((low, high, ms) => played.Add((low, high, ms)), () => 0);
        new HapticFeedback(device, () => true, () => 0).Sound(sfx);
        new HapticFeedback(pad, () => true, () => 0).Sound(sfx);

        Assert.Equal([deviceStrength], device.Played);
        var pulse = Assert.Single(played);
        Assert.Equal(0, pulse.Low);
        Assert.InRange(pulse.High, 1, 0x1800);
        Assert.InRange(pulse.Ms, 1u, 20u);
    }

    [Fact]
    public void UiTapsDoNotReplaceWeaponRumble()
    {
        var played = new List<(ushort Low, ushort High, uint Ms)>();
        var now = 0.0;
        var pad = new GamepadRumble((low, high, ms) => played.Add((low, high, ms)), () => now);
        var feedback = new HapticFeedback(pad, () => true, () => now);
        feedback.Sound(Sfx.Mine);
        now += 0.01;
        feedback.Sound(Sfx.CardSelect); // a light impact on a phone, softer than the mine on a pad
        now += 0.1;
        feedback.Sound(Sfx.Spread);
        now += 0.065; // past the spacing guard but the weapon pulse is still playing
        feedback.Sound(Sfx.CardSelect);
        Assert.Equal([GamepadRumble.Pulse(HapticStrength.Tick), GamepadRumble.Pulse(HapticStrength.Light)], played);
    }

    [Fact]
    public void RumbleDoesNotCutAStrongerPulseShort()
    {
        var played = new List<(ushort Low, ushort High, uint Ms)>();
        var now = 0.0;
        var rumble = new GamepadRumble((low, high, ms) => played.Add((low, high, ms)), () => now);
        rumble.Play(HapticStrength.Strong);
        now += 0.1;
        rumble.Play(HapticStrength.Tick); // the explosion is still going: dropped
        rumble.Play(HapticStrength.Strong); // as strong: restarts it
        now += GamepadRumble.Pulse(HapticStrength.Strong).Ms / 1000.0;
        rumble.Play(HapticStrength.Tick); // over: felt
        Assert.Equal(
            [GamepadRumble.Pulse(HapticStrength.Strong), GamepadRumble.Pulse(HapticStrength.Strong), GamepadRumble.Pulse(HapticStrength.Tick)],
            played);
    }

    [Fact]
    public void FrameUpdatesStopOnlyTheCurrentPulseOnce()
    {
        var played = new List<(ushort Low, ushort High, uint Ms)>();
        var now = 0.0;
        var pad = new GamepadRumble((low, high, ms) => played.Add((low, high, ms)), () => now);
        pad.PlayUi(HapticStrength.Tick);
        now = 0.008;
        pad.Update(enabled: true);
        Assert.Single(played);
        now = 0.017;
        pad.Update(enabled: true);
        pad.Update(enabled: true);
        Assert.Equal(2, played.Count);
        Assert.Equal(((ushort)0, (ushort)0, 0u), played[^1]);

        pad.Play(HapticStrength.Strong);
        now += 0.02;
        pad.Update(enabled: false); // a silent panel opened with flight rumble still playing
        pad.Stop();
        Assert.Equal(4, played.Count);
        Assert.Equal(((ushort)0, (ushort)0, 0u), played[^1]);
    }

    [Fact]
    public void StoppingRumbleSilencesOnlyAPulseInProgress()
    {
        var played = new List<(ushort Low, ushort High, uint Ms)>();
        var now = 0.0;
        var rumble = new GamepadRumble((low, high, ms) => played.Add((low, high, ms)), () => now);
        rumble.Stop(); // nothing playing: no call
        Assert.Empty(played);
        rumble.Play(HapticStrength.Medium);
        now += 0.05;
        rumble.Stop();
        rumble.Stop();
        Assert.Equal([GamepadRumble.Pulse(HapticStrength.Medium), ((ushort)0, (ushort)0, 0u)], played);
        rumble.Play(HapticStrength.Tick); // after a stop any pulse plays
        Assert.Equal(GamepadRumble.Pulse(HapticStrength.Tick), played[^1]);
    }

    // active device, device haptics, pad built in, pad rumbles -> the one motor
    [Theory]
    [InlineData(InputDevice.Touch, true, false, false, HapticRoute.Device)]
    [InlineData(InputDevice.Touch, false, false, false, HapticRoute.None)]
    [InlineData(InputDevice.Touch, true, false, true, HapticRoute.Device)] // a rumble pad lying idle: the touchscreen in hand
    [InlineData(InputDevice.Keyboard, true, false, true, HapticRoute.None)]
    [InlineData(InputDevice.Gamepad, true, true, false, HapticRoute.Device)] // Android handheld: retrogame_joypad
    [InlineData(InputDevice.Gamepad, true, true, true, HapticRoute.Device)] // built-in pad's rumble would be the same motor
    [InlineData(InputDevice.Gamepad, true, false, true, HapticRoute.Gamepad)] // external rumble pad
    [InlineData(InputDevice.Gamepad, true, false, false, HapticRoute.Device)] // external pad without rumble
    [InlineData(InputDevice.Gamepad, false, false, true, HapticRoute.Gamepad)] // desktop
    [InlineData(InputDevice.Gamepad, false, true, true, HapticRoute.Gamepad)] // a desktop handheld's own pad (no device haptics)
    [InlineData(InputDevice.Gamepad, false, false, false, HapticRoute.None)]
    public void EachMomentIsFeltOnOneMotor(InputDevice active, bool deviceHaptics, bool padBuiltIn, bool padRumbles, HapticRoute route) =>
        Assert.Equal(route, HapticRouting.For(active, deviceHaptics, padBuiltIn, padRumbles));

    [Fact]
    public void DeviceAndRumbleNeverBothFireForAMoment()
    {
        // Two feedback paths gated on the route, as the host wires them: every moment reaches exactly one motor
        foreach (var active in Enum.GetValues<InputDevice>())
        foreach (var builtIn in new[] { false, true })
        foreach (var rumbles in new[] { false, true })
        {
            var device = new Recorder();
            var pad = new Recorder();
            var route = HapticRouting.For(active, true, builtIn, rumbles);
            var audio = new HapticGameAudio(
                new HapticGameAudio(NullGameAudio.Instance, new HapticFeedback(device, () => route == HapticRoute.Device, () => 0.0)),
                new HapticFeedback(pad, () => route == HapticRoute.Gamepad, () => 0.0));
            audio.Play(Sfx.ShipExplode);
            Assert.Equal(route == HapticRoute.None ? 0 : 1, device.Played.Count + pad.Played.Count);
        }
    }

    [Fact]
    public void VibratorPulsesFollowTheIosStyles()
    {
        // selection, light / medium impact = Android's tick, click, heavy click; heavy impact = a full one-shot
        Assert.Equal(VibratorEffect.Tick, DeviceVibrator.Pulse(HapticStrength.Tick).Effect);
        Assert.Equal(VibratorEffect.Click, DeviceVibrator.Pulse(HapticStrength.Light).Effect);
        Assert.Equal(VibratorEffect.HeavyClick, DeviceVibrator.Pulse(HapticStrength.Medium).Effect);
        Assert.Equal(new VibratorPulse(VibratorEffect.None, 120, 255), DeviceVibrator.Pulse(HapticStrength.Strong));
        // the one-shot stand-ins (API 24-28, unsupported effects) grow with strength and stay short
        var pulses = Enum.GetValues<HapticStrength>().Select(DeviceVibrator.Pulse).ToList();
        for (var i = 1; i < pulses.Count; i++)
            Assert.True(pulses[i].Ms > pulses[i - 1].Ms && pulses[i].Amplitude > pulses[i - 1].Amplitude);
        Assert.All(pulses, p => Assert.InRange(p.Amplitude, 1, 255));
        Assert.All(pulses, p => Assert.InRange(p.Ms, 1L, GamepadRumble.Pulse(HapticStrength.Strong).Ms));
    }

    [Fact]
    public void VibratorDoesNotCutAStrongerPulseShortAndCancelsOncePerVibration()
    {
        var played = new List<VibratorPulse>();
        var cancels = 0;
        var now = 0.0;
        IHaptics haptics = new DeviceVibrator(played.Add, () => cancels++, () => now);
        haptics.Stop(); // nothing issued
        Assert.Equal(0, cancels);
        haptics.Play(HapticStrength.Strong);
        now += 0.05;
        haptics.Play(HapticStrength.Tick); // the explosion is still going: dropped
        Assert.Equal([DeviceVibrator.Pulse(HapticStrength.Strong)], played);
        haptics.Stop(); // backgrounding mid-pulse: cancelled once
        haptics.Stop();
        Assert.Equal(1, cancels);
        haptics.Play(HapticStrength.Tick); // after a stop any pulse plays
        Assert.Equal(DeviceVibrator.Pulse(HapticStrength.Tick), played[^1]);
    }

    [Fact]
    public void VibratorCancelsAnEffectThatOutlastsItsEstimate()
    {
        // A predefined HEAVY_CLICK can run longer than its pulse's Ms: a stop well after the estimate still cancels
        var cancels = 0;
        var now = 0.0;
        IHaptics haptics = new DeviceVibrator(_ => { }, () => cancels++, () => now);
        haptics.Play(HapticStrength.Medium);
        now += DeviceVibrator.Pulse(HapticStrength.Medium).Ms / 1000.0 * 10;
        haptics.Stop(); // switching to another motor / backgrounding
        Assert.Equal(1, cancels);
        haptics.Stop(); // nothing issued since: no more cancels (it runs every frame off the device)
        now += 5;
        haptics.Stop();
        Assert.Equal(1, cancels);
    }

    [Theory]
    [InlineData(EffectSupport.Yes, true)]
    [InlineData(EffectSupport.No, false)]
    [InlineData(EffectSupport.Unknown, false)] // could play nothing, and routing has already left SDL rumble out
    public void PredefinedEffectsOnlyWhereConfirmed(EffectSupport support, bool predefined)
    {
        foreach (var strength in new[] { HapticStrength.Tick, HapticStrength.Light, HapticStrength.Medium })
            Assert.Equal(predefined, DeviceVibrator.UsePredefined(DeviceVibrator.Pulse(strength), support));
        Assert.False(DeviceVibrator.UsePredefined(DeviceVibrator.Pulse(HapticStrength.Strong), support)); // always a one-shot
    }

    [Fact]
    public void TheSettingIsListedOnlyWithHapticsAndIsSaved()
    {
        var storage = new MemorySaveStorage();
        var config = GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));
        var game = new PocketSpaceGame(config, 1) { Saves = new SaveSystem(storage) };
        game.LoadSave();
        Assert.DoesNotContain(SettingsRow.Haptics, game.SettingsRows);
        game.HapticsAvailable = true;
        Assert.Contains(SettingsRow.Haptics, game.SettingsRows);
        Assert.True(game.Haptics); // on by default

        game.SetPlayfieldSize(480, 270);
        game.TouchUi = true;
        for (var i = 0; i < 30 && game.Phase == GamePhase.Title; i++)
        {
            game.Step(default, 1 / 60f);
            game.Step(new InputState { Tap = true }, 1 / 60f);
        }
        for (var i = 0; i < 30; i++)
            game.Step(default, 1 / 60f);
        game.Pause();
        for (var i = 0; i < 60; i++)
            game.Step(default, 1 / 60f);
        var item = game.PauseMenu.ItemRect(2);
        game.Step(new InputState { Tap = true, TapPosition = new Vector2(item.X + 4, item.Y + 4) }, 1 / 60f);
        for (var i = 0; i < 30; i++)
            game.Step(default, 1 / 60f);
        for (var i = 0; i < 10 && game.SettingsRowRect(SettingsRow.Haptics).W == 0; i++)
            game.Step(new InputState { DragY = -20f }, 1 / 60f);
        var row = game.SettingsRowRect(SettingsRow.Haptics);
        game.Step(new InputState { Tap = true, TapPosition = new Vector2(row.X + 4, row.Y + 4) }, 1 / 60f);
        Assert.False(game.Haptics);
        game.Save();
        Assert.False((bool?)JsonNode.Parse(storage.Read(SaveSystem.FileName)!)!["settings"]!["haptics"]);
    }
}
