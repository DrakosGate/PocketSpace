using System.Numerics;
using System.Text.Json.Nodes;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game.Tests;

/// <summary>Phase 5 (GDD 10.2 / 13.5 / 15): Workshop purchases, upgrade effects, save.json, settings, Workshop UI.</summary>
public class MetaTests : IDisposable
{
    private const float Dt = 1 / 60f;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pocketspace-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static GameConfig Config() => GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));

    private static int Res(GameConfig c, string id) => c.Resources.Resources.FindIndex(r => r.Id == id);

    private PocketSpaceGame NewGame(int seed = 5, bool withSave = true)
    {
        var game = new PocketSpaceGame(Config(), seed);
        if (withSave)
        {
            game.Saves = new SaveSystem(new FileSaveStorage(_dir));
            game.LoadSave();
        }
        return game;
    }

    private static void ToHub(PocketSpaceGame game)
    {
        for (var i = 0; i < 30 && game.Phase == GamePhase.Title; i++)
        {
            game.Step(default, Dt);
            game.Step(new InputState { Fire = true }, Dt);
        }
        Assert.Equal(GamePhase.Home, game.Phase);
    }

    private static void Give(PocketSpaceGame game, string id, int amount) => game.Bank.Amounts[Res(game.Config, id)] += amount;

    private sealed class RecordingAudio : IGameAudio
    {
        public List<Sfx> Played { get; } = new();

        public void Play(Sfx sfx, float pan = 0f, float pitchJitter = 0f) => Played.Add(sfx);

        public void SetThrust(float level) { }

        public void SetMusic(MusicMode mode, float intensity) { }
    }

    // ---------------------------------------------------------------- data and purchase rules

    [Fact]
    public void UpgradesJsonLoadsTheTreeWithFourBranches()
    {
        var tree = Config().Upgrades;
        Assert.Equal(["survival", "engines", "weapons", "mining"], tree.Branches.Select(b => b.Id));
        Assert.True(tree.Upgrades.Count >= 16);
        foreach (var u in tree.Upgrades)
        {
            Assert.True(u.BaseCost.Sum() > 0, u.Id);
            Assert.True(u.Effects.Count + u.FirstLevel.Count > 0, u.Id);
        }
    }

    [Fact]
    public void PurchaseDeductsTheExactCostAndScalesByLevel()
    {
        var game = NewGame(withSave: false);
        var tree = game.Config.Upgrades;
        var ion = tree.Find("ionThrusters")!;
        var iron = Res(game.Config, "iron");
        var l1 = ion.Cost["iron"];
        Assert.Equal(l1, UpgradeRules.Cost(tree, ion, 1)[iron]);
        Assert.Equal((int)Math.Round(l1 * 1.5, MidpointRounding.AwayFromZero), UpgradeRules.Cost(tree, ion, 2)[iron]);
        Assert.Equal((int)Math.Round(l1 * 2.25, MidpointRounding.AwayFromZero), UpgradeRules.Cost(tree, ion, 3)[iron]);

        Give(game, "iron", 1000);
        Give(game, "copper", 7);
        var before = (int[])game.Bank.Amounts.Clone();
        Assert.Equal(PurchaseStatus.Ok, game.Buy(ion));
        Assert.Equal(1, game.Upgrades["ionThrusters"]);
        Assert.Equal(before[iron] - l1, game.Bank.Amounts[iron]);
        Assert.Equal(before[Res(game.Config, "copper")], game.Bank.Amounts[Res(game.Config, "copper")]); // only what it costs
        game.Buy(ion);
        Assert.Equal(before[iron] - l1 - UpgradeRules.Cost(tree, ion, 2)[iron], game.Bank.Amounts[iron]);
    }

    [Fact]
    public void PurchaseEnforcesPrerequisitesMaxLevelAndFunds()
    {
        var game = NewGame(withSave: false);
        var tree = game.Config.Upgrades;
        foreach (var r in game.Config.Resources.Resources)
            Give(game, r.Id, 100000);

        // Launch Shield needs Bulkheads 1, Warp Relay needs Bulkheads 2
        var respawn = tree.Find("respawnShielding")!;
        var beacon = tree.Find("emergencyBeacon")!;
        var spare = tree.Find("spareParts")!;
        var bank = (int[])game.Bank.Amounts.Clone();
        Assert.Equal(PurchaseStatus.Locked, game.Buy(respawn));
        Assert.Equal(bank, game.Bank.Amounts); // nothing deducted
        Assert.Equal(0, game.Upgrades["respawnShielding"]);
        game.Buy(spare);
        Assert.Equal(PurchaseStatus.Ok, game.Buy(respawn));
        Assert.Equal(PurchaseStatus.Locked, game.Buy(beacon));
        game.Buy(spare);
        Assert.Equal(PurchaseStatus.Ok, game.Buy(beacon));

        // Max level
        Assert.Equal(PurchaseStatus.Ok, game.Buy(spare));
        Assert.Equal(spare.MaxLevel, game.Upgrades["spareParts"]);
        bank = (int[])game.Bank.Amounts.Clone();
        Assert.Equal(PurchaseStatus.Maxed, game.Buy(spare));
        Assert.Equal(bank, game.Bank.Amounts);
        Assert.Equal(spare.MaxLevel, game.Upgrades["spareParts"]);

        // Not enough ore: refused, nothing changes
        var poor = NewGame(withSave: false);
        var ion = tree.Find("ionThrusters")!;
        Give(poor, "iron", ion.Cost["iron"] - 1);
        Assert.Equal(PurchaseStatus.TooExpensive, poor.Buy(ion));
        Assert.Equal(ion.Cost["iron"] - 1, poor.Bank.Amounts[Res(poor.Config, "iron")]);
        Assert.Equal(0, poor.Upgrades["ionThrusters"]);
    }

    // ---------------------------------------------------------------- effects next round

    private static PocketSpaceGame Bought(params string[] ids)
    {
        var game = new PocketSpaceGame(Config(), 9);
        foreach (var r in game.Config.Resources.Resources)
            game.Bank.Amounts[Res(game.Config, r.Id)] = 100000;
        foreach (var id in ids)
            Assert.Equal(PurchaseStatus.Ok, game.Buy(game.Config.Upgrades.Find(id)!));
        return game;
    }

    [Fact]
    public void UpgradeEffectsApplyFromTheNextRound()
    {
        var plain = new PocketSpaceGame(Config(), 9);
        plain.StartRound(seed: 1);
        var ship = plain.Config.Ship;

        var game = Bought("spareParts", "ionThrusters", "gyroStabilisers", "calibratedOptics", "fastLoader", "magnetCoil",
            "prospectorLens", "magnetCoil", "oreRefinery", "respawnShielding", "phaseShieldCore", "ionThrusters",
            "inertialDampers");
        game.StartRound(seed: 1);
        Assert.Equal(ship.HullHp + 20, game.HullHp);
        Assert.Equal(ship.ThrustAccel * 1.10f, game.Stats.Thrust, 3);
        Assert.Equal(ship.MaxSpeed * 1.10f, game.Stats.MaxSpeed, 3);
        Assert.Equal(ship.TurnSpeed * 1.05f, game.Stats.TurnSpeed, 3);
        Assert.Equal(1.05f, game.Stats.Damage, 3);
        Assert.Equal(1f / 1.05f, game.Stats.Cooldown, 3);
        Assert.Equal(1.20f, game.Stats.Magnet, 3);
        Assert.Equal(1.05f, game.Stats.XpGain, 3);
        Assert.Equal(0.05f, game.Stats.OreYield, 3);
        Assert.Equal(1.15f, game.Stats.BrakeDrag, 3);
        Assert.Equal(ship.Invulnerability + 0.5f, game.Stats.Invulnerability, 3);
        Assert.Equal(0, game.ShieldCharges);
        Assert.Equal(0, game.ShieldHp);
        Assert.Equal(1, game.Stats.Shield);
        Assert.Equal(ship.ShieldRecharge * 0.85f, game.Stats.ShieldRecharge, 3);
        Assert.Equal(plain.HullHp + 20, game.HullHp);
        Assert.Equal(0, plain.ShieldCharges);

        // Launch invulnerability is the upgraded value when the round goes live
        var countdown = Bought("spareParts", "respawnShielding", "respawnShielding");
        countdown.StartRound(seed: 1, countdown: true);
        for (var i = 0; i < 60 * 4 && countdown.Phase == GamePhase.Countdown; i++)
            countdown.Step(default, Dt);
        Assert.Equal(GamePhase.Playing, countdown.Phase);
        Assert.Equal(ship.Invulnerability + 1f, countdown.Ship.Invulnerable, 1);
    }

    [Fact]
    public void WarpRelayMakesEscapeFaster()
    {
        var game = Bought("spareParts", "spareParts", "emergencyBeacon");
        Assert.Equal(game.Config.Difficulty.FleeHoldSeconds - 0.5f, game.WarpSeconds, 3);
    }

    [Fact]
    public void RerollsDealANewHandAndRunOut()
    {
        var game = Bought("prospectorLens", "prospectorLens", "levelUpReroll");
        game.StartRound(seed: 2, countdown: false);
        Assert.Equal(1, game.RerollsLeft);
        game.AddXp(game.XpToNext);
        Assert.True(game.LevelUpOpen);
        Assert.True(game.CanReroll);
        // Interact while the cards are still coming in is ignored
        game.Step(new InputState { Interact = true }, Dt);
        Assert.Equal(1, game.RerollsLeft);
        // Interact on the cards rerolls (once), once they're in
        for (var i = 0; i < 60 && !game.CardsReady; i++)
            game.Step(default, Dt);
        Assert.True(game.CardsReady);
        game.Step(new InputState { Interact = true }, Dt);
        Assert.Equal(0, game.RerollsLeft);
        Assert.True(game.LevelUpOpen);
        Assert.False(game.CanReroll);
        Assert.False(game.Reroll());
        game.ChooseCard(0);
        Assert.False(game.LevelUpOpen);
        // Holding Interact after the reroll doesn't charge the warp home until it's released
        game.Step(new InputState { Interact = true }, Dt);
        Assert.False(game.FleeCharging);

        var none = new PocketSpaceGame(Config(), 9);
        none.StartRound(seed: 2, countdown: false);
        none.AddXp(none.XpToNext);
        Assert.False(none.CanReroll);
    }

    [Fact]
    public void StartingCacheGrantsAWeaponThenAChoiceOfTwo()
    {
        var l1 = Bought("fastLoader", "fastLoader", "startingCache");
        l1.StartRound(seed: 3, countdown: false);
        Assert.Equal(2, l1.Loadout.Weapons.Count);
        Assert.Equal(1, l1.Loadout.Weapons[1].Level);

        var l2 = Bought("fastLoader", "fastLoader", "startingCache", "startingCache");
        l2.StartRound(seed: 3, countdown: false);
        Assert.Equal(2, l2.Loadout.Weapons.Count);
        Assert.Equal(2, l2.Loadout.Weapons[1].Level);

        var l3 = Bought("fastLoader", "fastLoader", "startingCache", "startingCache", "startingCache");
        l3.StartRound(seed: 3, countdown: false);
        Assert.True(l3.CacheHand);
        Assert.Equal(2, l3.Cards!.Count);
        // Exempt from the level-up owned-upgrade rule: two new level-2 weapons, never an upgrade
        Assert.All(l3.Cards, c => Assert.True(c.Kind == CardKind.NewWeapon && c.Level == 2));
        Assert.DoesNotContain(l3.Cards, CardRoller.IsOwnedUpgrade);
        Assert.Equal(2, l3.Cards.Select(c => c.Id).Distinct().Count());
        Assert.False(l3.CanReroll);
        var pick = l3.Cards[1];
        l3.ChooseCard(1);
        Assert.False(l3.CacheHand);
        Assert.Equal(pick.Id, l3.Loadout.Weapons[1].Def.Id);
        Assert.Equal(2, l3.Loadout.Weapons[1].Level);
    }

    [Fact]
    public void ArmourySlotAndCargoScannerChangeRoundRules()
    {
        var game = Bought("calibratedOptics", "calibratedOptics", "calibratedOptics", "armourySlot", "magnetCoil",
            "oreRefinery", "oreRefinery", "cargoScanner");
        game.StartRound(seed: 4, countdown: false);
        Assert.Equal(1, game.Stats.WeaponSlots);
        foreach (var w in game.Config.Weapons.Weapons.Where(w => !w.EvolutionOnly && w.Id != "blaster").Take(4))
            game.Loadout.Weapons.Add(new WeaponInstance(w));
        Assert.Equal(5, game.Loadout.Weapons.Count);
        Assert.DoesNotContain(CardRoller.Pool(game.Loadout, game.Config), p => p.Card.Kind == CardKind.NewWeapon);

        var plain = new PocketSpaceGame(Config(), 9);
        plain.StartRound(seed: 4, countdown: false);
        var copper = game.Config.Asteroids.Types.First(t => t.Resource == "copper");
        var iron = game.Config.Asteroids.Types.First(t => t.Resource == "iron");
        Assert.Equal(plain.TypeWeight(copper) * 1.08f, game.TypeWeight(copper), 3);
        Assert.Equal(plain.TypeWeight(iron), game.TypeWeight(iron), 3);
    }

    // ---------------------------------------------------------------- save.json

    [Fact]
    public void SaveRoundTripsBankUpgradesStatsAndSettings()
    {
        var game = NewGame();
        Give(game, "iron", 500);
        Give(game, "gold", 40);
        game.Buy(game.Config.Upgrades.Find("spareParts")!);
        game.Buy(game.Config.Upgrades.Find("magnetCoil")!);
        game.Bank.Add(new RoundResult { Outcome = RoundOutcome.Survived, Seconds = 300, Level = 13, Collected = new int[6], Banked = [10, 5, 0, 0, 2, 0] });
        game.Settings.Music = 0.3f;
        game.Settings.Crt = false;
        Assert.True(game.Save());

        var loaded = NewGame();
        Assert.Equal(game.Bank.Amounts, loaded.Bank.Amounts);
        Assert.Equal(game.Bank.LifetimeOre, loaded.Bank.LifetimeOre);
        Assert.Equal(1, loaded.Bank.RoundsPlayed);
        Assert.Equal(1, loaded.Bank.RoundsSurvived);
        Assert.Equal(13, loaded.Bank.BestLevel);
        Assert.Equal(300f, loaded.Bank.BestSeconds);
        Assert.Equal(1, loaded.Upgrades["spareParts"]);
        Assert.Equal(1, loaded.Upgrades["magnetCoil"]);
        Assert.Equal(0.3f, loaded.Settings.Music);
        Assert.False(loaded.Settings.Crt);
        Assert.Null(loaded.Settings.Master); // never changed: still follows audio.json
        Assert.Equal(SaveSystem.CurrentVersion, loaded.Saves!.LoadedVersion);
        Assert.False(loaded.Saves.RecoveredFromBackup);
    }

    [Fact]
    public void UnknownKeysAndUpgradesSurviveASave()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(
            Path.Combine(_dir, SaveSystem.FileName),
            """
            {
              "version": 1, "resources": { "iron": 7, "unobtainium": 3 },
              "banks": { "hauler": { "copper": 22, "futureOre": 4 } },
              "upgrades": { "spareParts": 1, "futureNode": 2 }, "achievements": [1, 2]
            }
            """
        );
        var game = NewGame();
        Assert.Equal(7, game.Bank.Amounts[0]);
        Assert.Equal(2, game.Upgrades["futureNode"]);
        Give(game, "iron", 1);
        game.Save();
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(_dir, SaveSystem.FileName)))!;
        Assert.Equal(8, (int)json["resources"]!["iron"]!);
        Assert.Equal(3, (int)json["resources"]!["unobtainium"]!);
        Assert.Equal(22, (int)json["resources"]!["copper"]!);
        Assert.Equal(4, (int)json["banks"]!["hauler"]!["futureOre"]!);
        Assert.Equal(22, NewGame().Bank.Amounts[1]);
        Assert.Equal(2, (int)json["upgrades"]!["futureNode"]!);
        Assert.Equal(2, json["achievements"]!.AsArray().Count);
    }

    [Fact]
    public void SaveIsWrittenAtomicallyWithABackup()
    {
        var game = NewGame();
        Give(game, "iron", 10);
        game.Save();
        Assert.False(File.Exists(Path.Combine(_dir, SaveSystem.BackupName))); // nothing to back up yet
        Give(game, "iron", 5);
        game.Save();
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        var backup = JsonNode.Parse(File.ReadAllText(Path.Combine(_dir, SaveSystem.BackupName)))!;
        var main = JsonNode.Parse(File.ReadAllText(Path.Combine(_dir, SaveSystem.FileName)))!;
        Assert.Equal(10, (int)backup["resources"]!["iron"]!);
        Assert.Equal(15, (int)main["resources"]!["iron"]!);
    }

    [Fact]
    public void CorruptSaveRecoversFromTheBackup()
    {
        var game = NewGame();
        Give(game, "iron", 42);
        game.Buy(game.Config.Upgrades.Find("magnetCoil")!);
        game.Save();
        Give(game, "iron", 100);
        game.Save(); // .bak now holds the first state
        var main = Path.Combine(_dir, SaveSystem.FileName);
        File.WriteAllText(main, File.ReadAllText(main)[..40]); // truncated mid-write by a crash, say

        var loaded = NewGame();
        Assert.True(loaded.Saves!.RecoveredFromBackup);
        Assert.Equal(42 - game.Config.Upgrades.Find("magnetCoil")!.Cost["iron"], loaded.Bank.Amounts[0]);
        Assert.Equal(1, loaded.Upgrades["magnetCoil"]);
        Assert.True(File.Exists(Path.Combine(_dir, SaveSystem.CorruptName)));
        Assert.NotEmpty(loaded.Saves.Warnings);

        // The next save replaces the corrupt file and leaves the good backup alone
        var backupText = File.ReadAllText(Path.Combine(_dir, SaveSystem.BackupName));
        loaded.Save();
        Assert.Equal(backupText, File.ReadAllText(Path.Combine(_dir, SaveSystem.BackupName)));
        Assert.True(SaveSystem.TryParse(File.ReadAllText(main), out _, out _, out _));

        // Both broken: a new game with a warning, no crash
        File.WriteAllText(main, "{{{ not json");
        File.WriteAllText(Path.Combine(_dir, SaveSystem.BackupName), "");
        var fresh = NewGame();
        Assert.Equal(-1, fresh.Saves!.LoadedVersion);
        Assert.All(fresh.Bank.Amounts, a => Assert.Equal(0, a));
        Assert.Contains(fresh.Saves.Warnings, w => w.Contains("new game"));
    }

    [Fact]
    public void V0SaveMigratesToV1()
    {
        Directory.CreateDirectory(_dir);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "save_v0.json"), Path.Combine(_dir, SaveSystem.FileName));
        var game = NewGame();
        Assert.Equal(0, game.Saves!.LoadedVersion);
        Assert.Equal([120, 14, 6, 3, 1, 0], game.Bank.Amounts);
        Assert.Equal(4, game.Bank.RoundsPlayed);
        Assert.Equal(1, game.Bank.RoundsSurvived);
        Assert.Equal(300f, game.Bank.BestSeconds);
        Assert.Equal(412, game.Bank.TotalOre);
        Assert.True(game.Settings.MusicMuted);
        Assert.Empty(game.Upgrades.All);

        game.Save();
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(_dir, SaveSystem.FileName)))!.AsObject();
        Assert.Equal(1, (int)json["version"]!);
        Assert.False(json.ContainsKey("inventory"));
        Assert.Equal(120, (int)json["resources"]!["iron"]!);
        Assert.Equal("unknown keys must survive the migration", (string)json["futureFeature"]!["note"]!);
        var reloaded = NewGame();
        Assert.Equal(1, reloaded.Saves!.LoadedVersion);
        Assert.Equal(game.Bank.Amounts, reloaded.Bank.Amounts);
    }

    [Fact]
    public void QuittingMidRoundBanksNothing()
    {
        var game = NewGame();
        game.ControlsHintEnabled = false;
        ToHub(game);
        Give(game, "iron", 30);
        HubTests.LaunchFromWormhole(game); // autosaves the hub Iron on launch
        var bankBefore = (int[])game.Bank.Amounts.Clone();
        for (var i = 0; i < 60 * 5; i++)
        {
            game.Ship.Invulnerable = 1f;
            game.Step(new InputState { Fire = true }, Dt);
            if (game.LevelUpOpen)
                game.ChooseCard(0);
        }
        Assert.Equal(GamePhase.Playing, game.Phase);
        game.Cargo[0] += 80; // plenty in the hold
        game.SaveOnExit(); // the app closes mid-round
        game.Save(); // even an explicit save can't contain the hold

        var relaunched = NewGame();
        Assert.Equal(bankBefore, relaunched.Bank.Amounts);
        Assert.Equal(0, relaunched.Bank.RoundsPlayed);
        Assert.Equal(GamePhase.Title, relaunched.Phase);
    }

    [Fact]
    public void RoundEndAndHubIronAutosave()
    {
        var game = NewGame();
        ToHub(game);
        // Hub Iron goes straight to the bank and is saved when pausing (Android backgrounding) or launching
        game.Bank.Deposit(0, 3);
        game.Pause();
        Assert.Equal(3, NewGame().Bank.Amounts[0]);
        game.Resume();
        HubTests.LaunchFromWormhole(game);
        for (var i = 0; i < 60 * 4 && game.Phase == GamePhase.Countdown; i++)
            game.Step(default, Dt);
        game.Cargo[0] = 20;
        game.ReturnEarly(); // the banked cargo is saved at the round end, before the warp-out finishes
        var relaunched = NewGame();
        Assert.Equal(23, relaunched.Bank.Amounts[0]);
        Assert.Equal(1, relaunched.Bank.RoundsPlayed);
        Assert.Equal(1, relaunched.Bank.RoundsReturned);
    }

    [Fact]
    public void SettingsStartFromTheDataDefaultsAndPersistWithoutTouchingThem()
    {
        var audioJson = Path.Combine(AppContext.BaseDirectory, "data", "audio.json");
        var original = File.ReadAllText(audioJson);
        var game = NewGame();
        Assert.Equal(game.Config.Audio.Music, game.EffectiveAudio.Music); // 0.49 in the shipped data
        Assert.Equal(game.Config.Audio.MusicMuted, game.EffectiveAudio.MusicMuted);

        var changed = 0;
        game.SettingsChanged += () => changed++;
        game.ToggleMusicMute();
        game.ToggleCrt();
        Assert.Equal(2, changed);

        var relaunched = NewGame();
        Assert.Equal(!game.Config.Audio.MusicMuted, relaunched.EffectiveAudio.MusicMuted);
        Assert.False(relaunched.Settings.Crt);
        Assert.Equal(relaunched.Config.Audio.Music, relaunched.EffectiveAudio.Music); // untouched volume follows the data
        Assert.Equal(original, File.ReadAllText(audioJson));
        Assert.False(JsonNode.Parse(File.ReadAllText(Path.Combine(_dir, SaveSystem.FileName)))!["settings"]!.AsObject().ContainsKey("music"));
    }

    [Fact]
    public void SettingsPanelChangesVolumesFromTheHubPauseMenu()
    {
        var game = NewGame();
        ToHub(game);
        game.Pause();
        game.Step(default, Dt);
        game.Step(new InputState { Vertical = 1f }, Dt);
        game.Step(default, Dt);
        game.Step(new InputState { Vertical = 1f }, Dt); // SETTINGS
        for (var i = 0; i < 20; i++)
            game.Step(default, Dt);
        game.Step(new InputState { Fire = true }, Dt);
        Assert.Equal(HubPanel.Settings, game.Panel);
        game.Step(default, Dt);
        game.Step(new InputState { Vertical = 1f }, Dt); // MUSIC VOLUME
        game.Step(default, Dt);
        game.Step(new InputState { Turn = 1f }, Dt);
        Assert.Equal(MathF.Round((game.Config.Audio.Music + 0.05f) * 100f) / 100f, game.Settings.Music);
        game.Step(default, Dt);
        game.Step(new InputState { Pause = true }, Dt); // back to the pause menu, saved
        Assert.Equal(HubPanel.None, game.Panel);
        Assert.True(game.Paused);
        Assert.Equal(game.Settings.Music, NewGame().Settings.Music);
    }

    [Fact]
    public void StatsPanelOpensFromTheHubPauseMenu()
    {
        var game = NewGame();
        ToHub(game);
        game.Pause();
        game.Step(default, Dt);
        game.Step(new InputState { Vertical = 1f }, Dt);
        for (var i = 0; i < 20; i++)
            game.Step(default, Dt);
        game.Step(new InputState { Fire = true }, Dt);
        Assert.Equal(HubPanel.Stats, game.Panel);
        var canvas = new Canvas(360, 360);
        game.SetPlayfieldSize(360, 360);
        GameRenderer.Draw(game, canvas);
        game.Step(default, Dt);
        game.Step(new InputState { Fire = true }, Dt);
        Assert.Equal(HubPanel.None, game.Panel);
        Assert.True(game.Paused);
    }

    // ---------------------------------------------------------------- Workshop UI

    private static PocketSpaceGame AtWorkshop(int width = 480, int height = 270)
    {
        var game = new PocketSpaceGame(Config(), 6);
        game.SetPlayfieldSize(width, height);
        ToHub(game);
        game.Ship.Position = game.BasePosition + new Vector2(0, 30);
        Assert.Equal(HubTarget.Base, game.NearbyTarget);
        HubTests.Interact(game);
        Assert.True(game.WorkshopOpen);
        return game;
    }

    [Fact]
    public void FirstWorkshopTouchHitsTheDisplayedTileAndPurchaseTimeDoesNotTransfer()
    {
        var game = AtWorkshop();
        Give(game, "iron", 1000);
        var node = game.Config.Upgrades.Find("ionThrusters")!;
        var tile = game.WorkshopLayout.Node(node.BranchIndex, node.Row);
        var finger = new InputState { Pointer = true, PointerPosition = new(tile.X + 2, tile.Y + 1) };
        game.ActiveDevice = InputDevice.Touch;
        Assert.Equal(tile, game.WorkshopLayout.Node(node.BranchIndex, node.Row));
        Assert.False(game.ShowWorkshopButton);
        for (var i = 0; i < 20; i++)
            game.Step(finger, Dt);
        Assert.Equal(node, game.WorkshopSelected);
        Assert.True(game.BuyProgress > 0.4f);
        game.ActiveDevice = InputDevice.Gamepad;
        Assert.True(game.ShowWorkshopButton);
        Assert.Equal(0, game.BuyProgress);
        for (var i = 0; i < 20; i++)
            game.Step(new InputState { Confirm = true }, Dt);
        Assert.Equal(0, game.Upgrades[node.Id]);
        Assert.True(game.BuyProgress > 0.4f);
    }

    [Fact]
    public void WorkshopNavigatesAndBuysWithHoldToBuy()
    {
        var game = AtWorkshop();
        var audio = new RecordingAudio();
        game.Audio = audio;
        Give(game, "iron", 1000);
        Assert.Equal("spareParts", game.WorkshopSelected!.Id);
        game.Step(new InputState { Turn = 1f }, Dt); // -> engines
        game.Step(default, Dt);
        Assert.Equal("ionThrusters", game.WorkshopSelected!.Id);
        Assert.Contains(Sfx.MenuMove, audio.Played);

        // Holding fire for less than holdSeconds buys nothing; releasing resets the charge
        var hold = game.Config.Upgrades.HoldSeconds;
        for (var t = 0f; t < hold * 0.5f; t += Dt)
            game.Step(new InputState { Fire = true }, Dt);
        Assert.True(game.BuyProgress > 0.3f);
        game.Step(default, Dt);
        Assert.Equal(0f, game.BuyProgress);
        Assert.Equal(0, game.Upgrades["ionThrusters"]);
        for (var t = 0f; t < hold + 0.1f; t += Dt)
            game.Step(new InputState { Fire = true }, Dt);
        Assert.Equal(1, game.Upgrades["ionThrusters"]);
        Assert.Contains(Sfx.Purchase, audio.Played);
        // Still holding: no second purchase until fire is released
        for (var t = 0f; t < hold * 2f; t += Dt)
            game.Step(new InputState { Fire = true }, Dt);
        Assert.Equal(1, game.Upgrades["ionThrusters"]);

        // Locked node: the denied sound, nothing bought
        game.Step(default, Dt);
        game.Step(new InputState { Vertical = 1f }, Dt);
        game.Step(default, Dt);
        game.Step(new InputState { Vertical = 1f }, Dt);
        game.Step(default, Dt);
        Assert.Equal("inertialDampers", game.WorkshopSelected!.Id);
        audio.Played.Clear();
        game.Step(new InputState { Fire = true }, Dt);
        Assert.Contains(Sfx.Denied, audio.Played);
        Assert.Equal(0, game.Upgrades["inertialDampers"]);

        // Back (gamepad B) closes it
        game.Step(default, Dt);
        game.Step(new InputState { Back = true }, Dt);
        Assert.False(game.WorkshopOpen);
    }

    [Fact]
    public void LostHullRequiresAnExplicitAffordableReplacementAfterReload()
    {
        var g = NewGame();
        g.Bank.ShipsUnlocked = 2;
        Assert.True(g.SelectShip("hauler"));
        g.Upgrades["flSalvage"] = 3;
        g.Upgrades["hlPlates"] = 1;
        g.Upgrades["hlmHull"] = 1;
        Give(g, "iron", 40);
        g.StartRound(9, false, "calm");
        g.Ship.Invulnerable = 0;
        g.Asteroids.Clear();
        g.Asteroids.Add(new Asteroid { Type = g.Config.Asteroids.Types[0], Size = AsteroidSize.Large,
            Position = g.Ship.Position, Radius = 20, Hp = 100 });
        g.Step(default, Dt);
        Assert.Equal(RoundOutcome.Died, g.LastResult!.Outcome);

        g = NewGame();
        Assert.Equal("pocket", g.CurrentShip.Id);
        Assert.False(g.SelectShip("hauler"));
        ToHub(g);
        g.Ship.Position = g.BasePosition + new Vector2(0, 30);
        HubTests.Interact(g);
        g.SelectWorkshopShipRow();
        Assert.True(g.CycleShip(1));
        var hauler = g.PickerShip;
        Assert.Equal("hauler", hauler.Id);
        Assert.Equal("pocket", g.CurrentShip.Id);
        Assert.Equal(56, g.HullPrice(hauler));
        Assert.False(g.ReplaceHull(hauler));
        Assert.Equal(40, g.ReplacementFunds);
        Give(g, "iron", 20);
        g.Step(default, Dt);
        var buy = g.WorkshopLayout.Buy;
        for (var i = 0; i < 90; i++)
            g.Step(new InputState { Pointer = true, PointerPosition = new(buy.X + 5, buy.Y + 5) }, Dt);
        Assert.Equal("hauler", g.CurrentShip.Id);
        Assert.False(g.ReplaceHull(hauler));
        var loaded = NewGame();
        Assert.Equal("hauler", loaded.CurrentShip.Id);
        Assert.Empty(loaded.Bank.LostHulls);
        Assert.Equal(4, loaded.Bank.Amounts[0]);
        Assert.True(loaded.SelectShip("pocket"));
        Assert.Equal(4, loaded.Bank.Amounts[0]);
        Assert.Equal(1, loaded.Upgrades["hlmHull"]);
        Assert.Equal(0, loaded.Upgrades["hlPlates"]);
    }

    [Fact]
    public void DuoTouchHoldsBuyOneFleetRankPerPress()
    {
        var g = AtWorkshop(286, 407);
        g.Upgrades["holdHangar"] = 1;
        Array.Fill(g.Bank.Amounts, 999);
        g.ShowWorkshopPage(WorkshopPage.Fleet);
        var node = g.Config.Fleet.Find("flSalvage")!;
        var cell = g.WorkshopLayout.Node(node.BranchIndex, node.Row);
        var touch = new TouchInput { SplitUi = true };
        for (var rank = 1; rank <= 3; rank++)
        {
            touch.UiFingerDown(1, new Vector2(cell.X + 4, cell.Y + 4));
            for (var i = 0; i < 110; i++)
                g.Step(touch.Read(), Dt);
            touch.UiFingerUp(1);
            g.Step(touch.Read(), Dt);
            touch.ConsumeTap();
            Assert.Equal(rank, g.Upgrades[node.Id]);
            Assert.Equal(80 - 8 * rank, g.HullPrice(g.Ships[1]));
        }
    }

    [Fact]
    public void HoldingANodeDirectlyBuysOnceAndSlidingOffCancels()
    {
        var game = AtWorkshop(286, 407);
        game.TouchUi = true;
        game.ActiveDevice = InputDevice.Touch;
        Give(game, "iron", 900);
        var layout = game.WorkshopLayout;
        var magnet = game.Config.Upgrades.Find("magnetCoil")!;
        var cell = layout.Node(magnet.BranchIndex, magnet.Row);
        Assert.False(game.ShowWorkshopButton);
        var oldButton = new InputState { Pointer = true, PointerPosition = new(layout.Buy.X + 4, layout.Buy.Y + 4) };
        for (var i = 0; i < 90; i++)
            game.Step(oldButton, Dt);
        Assert.Equal(900, game.Bank.Amounts[0]);
        game.Step(default, Dt);
        var touch = new InputState { Pointer = true, PointerPosition = new(cell.X + 4, cell.Y + 4) };
        for (var i = 0; i < 12; i++)
            game.Step(touch, Dt);
        Assert.Equal(magnet, game.WorkshopSelected);
        Assert.InRange(game.BuyProgress, 0.01f, 0.99f);
        var other = layout.Node(0, 0);
        game.Step(new InputState { Pointer = true, PointerPosition = new(other.X + 4, other.Y + 4) }, Dt);
        for (var i = 0; i < 90; i++)
            game.Step(touch, Dt);
        Assert.Equal(0, game.BuyProgress);
        Assert.Equal(0, game.Upgrades[magnet.Id]);
        game.Step(default, Dt);
        for (var i = 0; i < 180; i++)
            game.Step(touch, Dt);
        Assert.Equal(1, game.Upgrades[magnet.Id]);
        game.Step(new InputState { Tap = true, TapPosition = touch.PointerPosition }, Dt);
        Assert.Equal(1, game.Upgrades[magnet.Id]);
    }

    [Fact]
    public void WorkshopDesktopPointerCanStillHoldBuyButton()
    {
        var game = AtWorkshop();
        Give(game, "iron", 1000);
        var layout = game.WorkshopLayout;
        var magnet = game.Config.Upgrades.Find("magnetCoil")!;
        var cell = layout.Node(magnet.BranchIndex, magnet.Row);
        var tap = new Vector2(cell.X + cell.W / 2f, cell.Y + cell.H / 2f);
        // A short press selects without buying.
        for (var i = 0; i < 8; i++)
            game.Step(new InputState { Tap = i == 0, TapPosition = tap, Pointer = true, PointerPosition = tap, Fire = true }, Dt);
        Assert.Equal(magnet, game.WorkshopSelected);
        Assert.Equal(0, game.Upgrades["magnetCoil"]);
        game.Step(default, Dt);
        var buy = new Vector2(layout.Buy.X + 4, layout.Buy.Y + 4);
        for (var t = 0f; t < game.Config.Upgrades.HoldSeconds + 0.1f; t += Dt)
            game.Step(new InputState { Pointer = true, PointerPosition = buy, Fire = true }, Dt);
        Assert.Equal(1, game.Upgrades["magnetCoil"]);
        // The close button
        game.Step(default, Dt);
        var close = new Vector2(layout.Close.X + 5, layout.Close.Y + 5);
        game.Step(new InputState { Tap = true, TapPosition = close }, Dt);
        Assert.False(game.WorkshopOpen);
    }

    [Theory]
    [InlineData(480, 270)]
    [InlineData(360, 360)]
    [InlineData(600, 270)]
    [InlineData(270, 480)]
    public void WorkshopLayoutFitsTheCanvas(int width, int height)
    {
        var game = AtWorkshop(width, height);
        var layout = game.WorkshopLayout;
        var tree = game.Config.Upgrades;
        var cells = new List<UiRect>();
        for (var b = 0; b < tree.Branches.Count; b++)
            for (var r = 0; r < tree.Branches[b].Nodes.Count; r++)
                cells.Add(layout.Node(b, r));
        foreach (var c in cells.Append(layout.Buy).Append(layout.Close))
        {
            Assert.True(c.X >= 0 && c.Y >= 16 - 16 && c.X + c.W <= width && c.Y + c.H <= height, $"{c} outside {width}x{height}");
        }
        foreach (var c in cells)
        {
            Assert.True(c.Y >= 16 && c.Y + c.H < layout.DetailY, $"{c} overlaps the header or details");
            Assert.True(c.W >= 50, $"cells too narrow at {width}x{height}");
        }
        for (var i = 0; i < cells.Count; i++)
            for (var j = i + 1; j < cells.Count; j++)
                Assert.False(Overlap(cells[i], cells[j]));
        Assert.True(layout.Buy.Y >= layout.DetailY + 76, "the details need room above the Buy button");
        Assert.True(layout.Buy.Y + layout.Buy.H <= layout.DetailBottom);
        Assert.True(layout.HintY + 5 <= height);
        // Every node name (or its short form) fits its cell
        foreach (var u in tree.Upgrades)
            Assert.True(
                PixelFont.Measure(u.Name) <= layout.ColumnWidth - 13 || PixelFont.Measure(u.Short) <= layout.ColumnWidth - 13,
                $"{u.Id} doesn't fit at {width}x{height}"
            );
        // Settings rows fit too (the list scrolls when they don't all fit: on 270-high canvases the last rows)
        var settingsRows = game.SettingsRows.ToList();
        Assert.True(game.SettingsLayout.Visible >= Math.Min(settingsRows.Count, 11));
        foreach (var row in settingsRows)
        {
            var r = game.SettingsRowRect(row);
            if (r.W == 0)
                continue; // scrolled out of view
            Assert.True(r.X >= 0 && r.Y >= 30 && r.X + r.W <= width && r.Y + r.H <= height - 12);
        }
        GameRenderer.Draw(game, new Canvas(width, height)); // draws without throwing
    }

    private static bool Overlap(UiRect a, UiRect b) => a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H;
}
