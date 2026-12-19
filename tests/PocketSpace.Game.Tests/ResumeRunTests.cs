using System.Text;

namespace PocketSpace.Game.Tests;

/// <summary>run.snapshot: a round saved on backgrounding, offered once at the next launch (RESUME RUN / ABANDON RUN).</summary>
public sealed class ResumeRunTests : IDisposable
{
    private const float Dt = 1 / 60f;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pocketspace-resume-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    private static GameConfig Config() => GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));

    private string RunFile => Path.Combine(_dir, RunSnapshot.FileName);

    private PocketSpaceGame WithStorage(int seed = 1)
    {
        var game = new PocketSpaceGame(Config(), seed) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        game.LoadSave();
        return game;
    }

    /// <summary>Flies a round with the demo pilot (picking level-up cards), the ship kept invulnerable so it lasts.</summary>
    private static void Fly(PocketSpaceGame game, DemoPilot pilot, int steps)
    {
        for (var i = 0; i < steps && game.Phase == GamePhase.Playing; i++)
        {
            game.Ship.Invulnerable = 1e6f;
            game.Step(pilot.Read(game), Dt);
        }
    }

    /// <summary>A HIGH RISK round a while in: level-ups picked, a swarm or two, the Motherlode in the field.</summary>
    private static PocketSpaceGame BusyRound(int seed)
    {
        var game = new PocketSpaceGame(Config(), seed);
        var boss = game.Config.Boss;
        game.RoundStartTime = boss.SpawnTime - boss.WarningSeconds - 2f;
        game.StartRound(countdown: false, sector: "hard");
        game.AddXp(400); // a few level-ups queued, so the loadout grows while flying
        Fly(game, new DemoPilot(), 60 * 20);
        Assert.Equal(GamePhase.Playing, game.Phase);
        Assert.NotNull(game.Boss);
        return game;
    }

    /// <summary>The snapshot of both games after flying them on with identical input: equal text means equal state.</summary>
    private static void AssertContinueIdentically(PocketSpaceGame live, PocketSpaceGame restored, int steps)
    {
        live.Resume();
        restored.Resume();
        var before = live.RoundTime;
        var a = new DemoPilot();
        var b = new DemoPilot();
        for (var i = 0; i < steps && live.Phase == GamePhase.Playing; i++)
        {
            live.Ship.Invulnerable = restored.Ship.Invulnerable = 1e6f;
            live.Step(a.Read(live), Dt);
            restored.Step(b.Read(restored), Dt);
            Assert.Equal(live.Asteroids.Count, restored.Asteroids.Count);
        }
        Assert.Equal(GamePhase.Playing, live.Phase);
        Assert.Equal(live.Phase, restored.Phase);
        Assert.True(live.RoundTime > before + 1f, $"the round ran on ({before} -> {live.RoundTime})");
        live.Pause();
        restored.Pause();
        Assert.Equal(live.CaptureRun(), restored.CaptureRun());
    }

    // ---------------------------------------------------------------- round trip

    [Fact]
    public void ARestoredRoundMatchesAndContinuesIdentically()
    {
        var live = BusyRound(seed: 5);
        live.Pause(); // what backgrounding does first
        var text = live.CaptureRun();

        var restored = new PocketSpaceGame(Config(), 77); // another seed: everything has to come from the snapshot
        Assert.True(restored.RestoreRun(text));
        Assert.Equal(GamePhase.Playing, restored.Phase);
        Assert.True(restored.Paused, "resumes into the pause menu");
        Assert.Equal(live.RoundTime, restored.RoundTime);
        Assert.Equal(live.Sector.Id, restored.Sector.Id);
        Assert.Equal(live.Level, restored.Level);
        Assert.Equal(live.Xp, restored.Xp);
        Assert.Equal(live.HullHp, restored.HullHp);
        Assert.Equal(live.Cargo, restored.Cargo);
        Assert.Equal(live.PendingLevelUps, restored.PendingLevelUps);
        Assert.Equal(live.Loadout.Weapons.Select(w => (w.Def.Id, w.Level, w.Branch)), restored.Loadout.Weapons.Select(w => (w.Def.Id, w.Level, w.Branch)));
        Assert.Equal(live.Loadout.Passives.Select(p => (p.Def.Id, p.Level)), restored.Loadout.Passives.Select(p => (p.Def.Id, p.Level)));
        Assert.Equal(live.Asteroids.Select(a => (a.Type.Id, a.Size, a.Position, a.Hp)), restored.Asteroids.Select(a => (a.Type.Id, a.Size, a.Position, a.Hp)));
        Assert.Equal(live.Pickups.Count, restored.Pickups.Count);
        Assert.Equal(live.Bullets.Count, restored.Bullets.Count);
        Assert.Equal(live.SwarmsSpawned, restored.SwarmsSpawned);
        // The boss's parts are the restored field's own rocks
        var boss = restored.Boss!;
        Assert.Contains(boss.Core, restored.Asteroids);
        Assert.All(boss.Segments, s => Assert.Contains(s, restored.Asteroids));
        Assert.Equal(live.Boss!.SegmentsDestroyed, boss.SegmentsDestroyed);
        Assert.Equal(live.Stats.Damage, restored.Stats.Damage);

        AssertContinueIdentically(live, restored, 60 * 15);
    }

    // Real payloads from the two v7 writers and the later flight builds. Each fired one volley
    // from a fresh Pocket. The Flak and v9 saves also exercise the old shared effect ordinal.
    [Theory]
    [InlineData("v7-flak", "flakcannon", 4, 12, EffectKind.Airburst)]
    [InlineData("v7-flight", "spread", 3, 0, null)]
    [InlineData("v8", "spread", 3, 0, null)]
    [InlineData("v9", "spread", 3, 0, EffectKind.Shatter)]
    public void EarlierBuildsResumeAndResaveShots(string build, string weapon, int shots, int shards, EffectKind? effect)
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", $"run-{build}.snapshot"));
        var game = new PocketSpaceGame(Config());
        Assert.True(game.RestoreRun(text));
        void Check()
        {
            Assert.Equal(weapon, Assert.Single(game.Loadout.Weapons).Def.Id);
            Assert.Equal(shots, game.Bullets.Count);
            Assert.All(game.Bullets, b => Assert.Equal(shards, b.Shards));
            if (effect.HasValue)
                Assert.Contains(game.Effects, e => e.Kind == effect.Value);
            if (build != "v9")
                Assert.Equal(2, game.Loadout.ModLevel("coreDrill"));
        }
        Check();
        var updated = game.CaptureRun();
        game = new PocketSpaceGame(Config());
        Assert.True(game.RestoreRun(updated));
        Check();
    }

    [Fact]
    public void FlakShellsInFlightSurviveTheSnapshotAndStillBurst()
    {
        var live = new PocketSpaceGame(Config(), 5);
        live.StartRound(countdown: false);
        live.Step(default, Dt); // release the start latch
        live.Asteroids.Clear();
        live.Ship.Invulnerable = 1e6f;
        live.Loadout.Weapons.Clear();
        live.Loadout.Weapons.Add(new WeaponInstance(live.Config.FindWeapon("flakcannon")!, 1));
        live.Step(new InputState { Fire = true }, Dt);
        live.Step(default, Dt);
        Assert.Equal(4, live.Bullets.Count(b => b.Shards == 12));
        live.Pause();

        var restored = new PocketSpaceGame(Config(), 77);
        Assert.True(restored.RestoreRun(live.CaptureRun()));
        Assert.Equal(
            live.Bullets.Select(b => (b.Kind, b.Shards, b.ShardDamage, b.ShardReach, b.BurstColor)),
            restored.Bullets.Select(b => (b.Kind, b.Shards, b.ShardDamage, b.ShardReach, b.BurstColor)));
        live.Resume();
        restored.Resume();
        var shrapnel = 0;
        for (var i = 0; i < 60; i++)
        {
            live.Ship.Invulnerable = restored.Ship.Invulnerable = 1e6f;
            live.Step(default, Dt);
            restored.Step(default, Dt);
            shrapnel = Math.Max(shrapnel, restored.Bullets.Count(b => b.Kind == ProjectileKind.Shrapnel));
        }
        Assert.Equal(48, shrapnel); // all four restored shells burst into 12 shards
        live.Pause();
        restored.Pause();
        Assert.Equal(live.CaptureRun(), restored.CaptureRun());
    }

    [Fact]
    public void ARoundSnapshottedMidLevelUpKeepsTheHandAndItsTransition()
    {
        var live = new PocketSpaceGame(Config(), 11);
        live.StartRound(countdown: false, sector: "standard");
        Fly(live, new DemoPilot(), 60 * 5);
        live.AddXp(live.XpToNext * 3); // more than one level: a queue behind the hand
        for (var i = 0; i < 5; i++)
            live.Step(default, Dt); // into the ease-down
        Assert.True(live.LevelUpOpen);
        live.Pause();

        var restored = new PocketSpaceGame(Config(), 2);
        Assert.True(restored.RestoreRun(live.CaptureRun()));
        Assert.Equal(live.Cards!.Select(c => (c.Kind, c.Id, c.Level, c.Branch, c.Name)), restored.Cards!.Select(c => (c.Kind, c.Id, c.Level, c.Branch, c.Name)));
        Assert.Equal(live.LevelUpStage, restored.LevelUpStage);
        Assert.Equal(live.SimTimeScale, restored.SimTimeScale);
        Assert.Equal(live.PendingLevelUps, restored.PendingLevelUps);

        AssertContinueIdentically(live, restored, 60 * 10);
    }

    [Fact]
    public void ACountdownSnapshotResumesTheCountdown()
    {
        var live = new PocketSpaceGame(Config(), 4);
        live.StartRound(sector: "calm");
        live.Step(default, Dt);
        live.Pause();
        var restored = new PocketSpaceGame(Config(), 4);
        Assert.True(restored.RestoreRun(live.CaptureRun()));
        Assert.Equal(GamePhase.Countdown, restored.Phase);
        Assert.Equal(live.CountdownRemaining, restored.CountdownRemaining);
        restored.Resume();
        for (var i = 0; i < 60 * 4; i++)
            restored.Step(default, Dt);
        Assert.Equal(GamePhase.Playing, restored.Phase);
    }

    // ---------------------------------------------------------------- the file: written on background, used once

    [Fact]
    public void BackgroundingMidRoundWritesTheSnapshotAndTheNextLaunchResumesItOnce()
    {
        var game = WithStorage();
        game.StartRound(countdown: false, sector: "standard");
        Fly(game, new DemoPilot(), 60 * 8);
        game.Cargo[0] += 7;
        game.Pause();
        Assert.True(game.SaveRun());
        Assert.True(File.Exists(RunFile));
        Assert.False(File.Exists(Path.Combine(_dir, SaveSystem.FileName)), "save.json isn't touched mid-round");

        // The OS closes the app; the next launch offers the run on the title
        var relaunched = WithStorage(seed: 9);
        relaunched.OfferSavedRun();
        Assert.True(relaunched.RunOffered);
        Assert.Equal(GamePhase.Title, relaunched.Phase);

        // RESUME RUN is the first item: release, then press fire
        for (var i = 0; i < 30; i++)
            relaunched.Step(default, Dt);
        relaunched.Step(new InputState { Fire = true }, Dt);
        Assert.Equal(GamePhase.Playing, relaunched.Phase);
        Assert.True(relaunched.Paused);
        Assert.Equal(game.Cargo, relaunched.Cargo);
        Assert.Equal(game.RoundTime, relaunched.RoundTime);
        Assert.False(relaunched.RunOffered);
        Assert.False(File.Exists(RunFile), "used once: deleted on resuming");

        // A third launch has nothing to offer
        var again = WithStorage();
        again.OfferSavedRun();
        Assert.False(again.RunOffered);
    }

    [Fact]
    public void AbandoningBanksNothingAndDeletesTheSnapshot()
    {
        var game = WithStorage();
        game.Bank.Amounts[0] = 12;
        Assert.True(game.Save());
        var played = game.Bank.RoundsPlayed;
        game.StartRound(countdown: false, sector: "standard");
        game.Cargo[0] = 50;
        game.Pause();
        Assert.True(game.SaveRun());

        var relaunched = WithStorage();
        relaunched.OfferSavedRun();
        Assert.True(relaunched.RunOffered);
        // Down to ABANDON RUN, release, fire
        for (var i = 0; i < 30; i++)
            relaunched.Step(default, Dt);
        relaunched.Step(new InputState { Vertical = 1f }, Dt);
        for (var i = 0; i < 5; i++)
            relaunched.Step(default, Dt);
        relaunched.Step(new InputState { Fire = true }, Dt);
        Assert.False(relaunched.RunOffered);
        Assert.Equal(GamePhase.Title, relaunched.Phase);
        Assert.False(File.Exists(RunFile));
        Assert.Equal(12, relaunched.Bank.Amounts[0]);
        Assert.Equal(played, relaunched.Bank.RoundsPlayed);

        // The title works as usual afterwards
        for (var i = 0; i < 30; i++)
            relaunched.Step(default, Dt);
        relaunched.Step(new InputState { Fire = true }, Dt);
        Assert.Equal(GamePhase.Home, relaunched.Phase);
        Assert.Equal(12, relaunched.Bank.Amounts[0]);
    }

    [Fact]
    public void ReturningToTheForegroundOrEndingTheRoundDeletesTheSnapshot()
    {
        var game = WithStorage();
        game.StartRound(countdown: false, sector: "calm");
        game.Pause();
        Assert.True(game.SaveRun());
        game.DiscardRun(); // foreground: play carries on
        Assert.False(File.Exists(RunFile));

        Assert.True(game.SaveRun());
        game.Resume();
        game.ReturnEarly();
        Assert.False(File.Exists(RunFile), "no snapshot outlives its round");
    }

    [Fact]
    public void NothingIsWrittenOutsideARound()
    {
        var game = WithStorage();
        Assert.False(game.SaveRun()); // title
        game.StartRound(countdown: false, sector: "calm");
        game.ReturnEarly();
        Assert.Equal(GamePhase.RoundEnd, game.Phase); // banked already
        Assert.False(game.SaveRun());
        Assert.False(File.Exists(RunFile));
        Assert.Throws<InvalidOperationException>(() => game.CaptureRun());
    }

    // ---------------------------------------------------------------- bad snapshots are ignored safely

    private string ValidSnapshot()
    {
        var game = new PocketSpaceGame(Config(), 3);
        game.StartRound(countdown: false, sector: "standard");
        Fly(game, new DemoPilot(), 60 * 3);
        game.Pause();
        return game.CaptureRun();
    }

    public static TheoryData<string> Damage =>
    [
        "garbage",
        "",
        "{ \"version\": 1 }",
        "truncated",
        "flipped",
        "version",
        "unknown weapon",
    ];

    [Theory]
    [MemberData(nameof(Damage))]
    public void ADamagedOrMismatchedSnapshotIsIgnoredAndDeleted(string damage)
    {
        var good = ValidSnapshot();
        var lines = good.Split('\n');
        var text = damage switch
        {
            "truncated" => good[..(good.Length / 2)],
            // One payload character changed: the checksum catches it
            "flipped" => lines[0] + "\n" + (lines[1][10] == 'A' ? lines[1][..10] + "B" + lines[1][11..] : lines[1][..10] + "A" + lines[1][11..]) + "\n",
            "version" => good.Replace($"POCKETSPACE-RUN {RunSnapshot.Version} ", $"POCKETSPACE-RUN {RunSnapshot.Version + 1} "),
            // Intact, but naming a weapon this build doesn't have
            "unknown weapon" => RunSnapshot.Encode(ReplaceBytes(RunSnapshot.Decode(good, out _)!, Config().LevelUp.StartingWeapon)),
            _ => damage,
        };
        Directory.CreateDirectory(_dir);
        File.WriteAllText(RunFile, text);

        var game = WithStorage();
        game.OfferSavedRun();
        Assert.False(game.RunOffered);
        Assert.False(File.Exists(RunFile));
        Assert.Contains(game.Saves!.Warnings, w => w.Contains(RunSnapshot.FileName));

        // Restoring it directly is refused and leaves the game as it was
        Assert.False(game.RestoreRun(text));
        Assert.Equal(GamePhase.Title, game.Phase);
        Assert.False(game.Paused);
    }

    /// <summary>The payload with every occurrence of the id's bytes replaced by the same number of 'x's.</summary>
    private static byte[] ReplaceBytes(byte[] payload, string id)
    {
        var needle = Encoding.UTF8.GetBytes(id);
        var result = (byte[])payload.Clone();
        var found = 0;
        for (var i = 0; i + needle.Length <= result.Length; i++)
            if (result.AsSpan(i, needle.Length).SequenceEqual(needle))
            {
                result.AsSpan(i, needle.Length).Fill((byte)'x');
                found++;
            }
        Assert.True(found > 0);
        return result;
    }
}
