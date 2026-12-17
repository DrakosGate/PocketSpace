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
