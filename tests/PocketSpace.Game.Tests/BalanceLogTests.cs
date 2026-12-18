using System.Numerics;
using System.Text.Json;

namespace PocketSpace.Game.Tests;

public class BalanceLogTests
{
    private static PocketSpaceGame NewGame() =>
        new(GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data")), 17);

    private static PocketSpaceGame RecordingGame(ISaveStorage storage)
    {
        var writer = new PlaytestWriter(storage, "player", "123", "iOS 0.71 (123)", _ => { });
        var game = NewGame();
        game.RecordBalance = game.RecordCheckpoint = writer.Record;
        return game;
    }

    [Fact]
    public void AbruptStopLeavesChoicesAndProgressWithoutCountingAResult()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var game = RecordingGame(new FileSaveStorage(folder.FullName));
            game.Upgrades["levelUpReroll"] = 1;
            game.StartRound(42, false);
            var file = Assert.Single(folder.GetFiles("partial-123-*.json"));
            JsonElement Read() => JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(file.FullName));
            Assert.Equal("partial", Read().GetProperty("Source").GetString());
            Assert.Equal(0, Read().GetProperty("Round").GetProperty("Seconds").GetSingle());
            game.Ship.Invulnerable = 20;
            for (int i = 0; i < 330; i++)
                game.Step(default, 1 / 60f);
            Assert.InRange(Read().GetProperty("Round").GetProperty("Seconds").GetSingle(), 5f, 5.1f);
            game.Cargo[0] = 12;
            game.AddXp(game.XpToNext);
            Assert.True(game.Reroll());
            Assert.Single(Read().GetProperty("Round").GetProperty("Decisions").EnumerateArray());
            game.ChooseCard(0);
            var round = Read().GetProperty("Round");
            Assert.Equal("Partial", round.GetProperty("Outcome").GetString());
            Assert.Equal(game.RoundTime, round.GetProperty("Seconds").GetSingle());
            Assert.Equal(12, round.GetProperty("Collected")[0].GetInt32());
            Assert.Empty(round.GetProperty("Banked").EnumerateArray());
            Assert.Equal(2, round.GetProperty("Decisions").GetArrayLength());
            Assert.Equal(0, round.GetProperty("Decisions")[1].GetProperty("Pick").GetInt32());
            Assert.Equal($"partial-123-{round.GetProperty("RunId").GetString()}.json", file.Name);
            // Simulate a fresh process with no background/exit callback, replaying the same seed.
            var restarted = RecordingGame(new FileSaveStorage(folder.FullName));
            restarted.StartRound(42, false);
            Assert.Equal(2, folder.GetFiles("partial-*.json").Length);
            Assert.Empty(folder.GetFiles("*.jsonl"));
            restarted.ReturnEarly();
            Assert.Equal(file.Name, Assert.Single(folder.GetFiles("partial-*.json")).Name);
            Assert.Single(File.ReadLines(Path.Combine(folder.FullName, "player-123.jsonl")));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void BackgroundFlushesAndFinishReplacesOnlyItsOwnCheckpoint()
    {
        var storage = new MemorySaveStorage();
        var game = RecordingGame(storage);
        string? path = null;
        game.RecordCheckpoint += record => path = $"partial-123-{record.RunId}.json";
        game.StartRound(42, false);
        game.Step(default, 1 / 60f);
        game.Pause();
        game.SaveOnExit();
        var checkpoint = JsonSerializer.Deserialize<JsonElement>(storage.Read(path!)!).GetProperty("Round");
        Assert.True(game.RoundTime > 0);
        Assert.Equal(game.RoundTime, checkpoint.GetProperty("Seconds").GetSingle());
        Assert.False(storage.Exists("player-123.jsonl"));
        game.Resume();
        game.ReturnEarly();
        var result = JsonSerializer.Deserialize<JsonElement>(storage.Read("player-123.jsonl")!);
        var round = result.GetProperty("Round");
        Assert.Equal("ReturnedEarly", round.GetProperty("Outcome").GetString());
        Assert.Equal(checkpoint.GetProperty("RunId").GetString(), round.GetProperty("RunId").GetString());
        Assert.False(storage.Exists(path!));
        game.StartRound(42, false);
        game.ReturnEarly();
        Assert.Equal(2, storage.Read("player-123.jsonl")!.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void DeviceRecordIncludesBuildAndNestedFieldsWithoutReflection()
    {
        var game = NewGame();
        var lines = new List<string>();
        game.RecordBalance = log => lines.Add(new BalanceRecord("player", log, "iOS 0.71 (123)").ToJson());
        game.Upgrades["levelUpReroll"] = 1;
        game.StartRound(17, false, "standard");
        game.Settings.AutoFire = true;
        game.Step(default, 1 / 60f);
        game.AddXp(game.XpToNext);
        var rerolled = game.Cards!.Select(c => c.Id).ToArray();
        Assert.True(game.Reroll());
        var kept = game.Cards!.Select(c => c.Id).ToArray();
        game.ChooseCard(0);
        game.ReturnEarly();
        var line = Assert.Single(lines);
        Assert.DoesNotContain('\n', line);
        using var doc = JsonDocument.Parse(line);
        var record = doc.RootElement;
        Assert.Equal("player", record.GetProperty("Source").GetString());
        Assert.Equal("iOS 0.71 (123)", record.GetProperty("AppBuild").GetString());
        var round = record.GetProperty("Round");
        Assert.Equal(1, round.GetProperty("Schema").GetInt32());
        Assert.Equal(1, round.GetProperty("Sources").GetProperty("blaster//1").GetProperty("Projectiles").GetInt32());
        Assert.Equal(JsonValueKind.Null, round.GetProperty("BossCrackedAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, round.GetProperty("Decisions")[0].GetProperty("Pick").ValueKind);
        Assert.Equal(0, round.GetProperty("Decisions")[1].GetProperty("Pick").GetInt32());
        var decisions = round.GetProperty("Decisions");
        string[] Offers(int i) => decisions[i].GetProperty("Offered").EnumerateArray()
            .Select(e => e.GetString()!.Split('/')[1]).ToArray();
        Assert.Equal(rerolled, Offers(0));
        Assert.Equal(kept, Offers(1));
        Assert.Equal("blaster//1", Assert.Single(decisions[1].GetProperty("Before").EnumerateArray()).GetString());
        Assert.NotEmpty(round.GetProperty("Build").EnumerateArray());
    }

    [Fact]
    public void RecordingDoesNotChangeTheSimulationOrSavedRun()
    {
        var observed = NewGame();
        var control = NewGame();
        var logs = new List<BalanceLog>();
        observed.RecordBalance = logs.Add;
        observed.RecordCheckpoint = log => Assert.Equal("Partial", log.Outcome);
        foreach (var game in new[] { observed, control })
        {
            game.StartRound(17, false, "hard");
            var pilot = new DemoPilot { Dodge = true };
            for (var tick = 0; tick < 3600; tick++)
            {
                game.Ship.Invulnerable = 1;
                game.Step(pilot.Read(game), 1 / 60f);
            }
        }
        Assert.Equal(control.CaptureRun(), observed.CaptureRun());
        observed.ReturnEarly();
        var round = Assert.Single(logs);
        Assert.NotEmpty(round.Sources);
        Assert.Equal(round.Sources.Values.Sum(s => s.Damage), round.Minutes.Values.Sum(m => m.Damage), 4);
        foreach (var output in round.Sources.Values)
            Assert.InRange(output.Connected + output.ExpiredUnhit, 0, output.Projectiles);
    }

    [Fact]
    public void HandsRecordOfferedAlternativesAndRerollsAndResetOnNextRound()
    {
        var game = NewGame();
        var logs = new List<BalanceLog>();
        game.RecordBalance = logs.Add;
        game.Upgrades["levelUpReroll"] = 1;
        game.StartRound(22, false, "standard");
        game.AddXp(game.XpToNext);
        var ids = game.Cards!.Select(c => c.Id).ToArray();
        Assert.True(game.Reroll());
        game.ChooseCard(1);
        game.ReturnEarly();
        game.StartRound(23, true, "calm");
        game.ReturnEarly();
        Assert.Equal(2, logs.Count);
        Assert.Equal(1, logs[0].Permanent["levelUpReroll"]);
        Assert.Equal(2, logs[0].Decisions.Count);
        var hand = logs[0].Decisions[0];
        Assert.Null(hand.Pick);
        Assert.Equal(ids, hand.Offered.Select(c => c.Split('/')[1]));
        Assert.Equal(1, logs[0].Decisions[1].Pick);
        Assert.Equal("calm", logs[1].Sector);
        Assert.Empty(logs[1].Decisions);
    }

    [Fact]
    public void AProjectileKeepsItsLaunchLevelAndCreditsOnlyHpRemovedAfterArmour()
    {
        var game = NewGame();
        BalanceLog? log = null;
        game.RecordBalance = round => log = round;
        game.StartRound(17, false);
        game.Asteroids.Clear();
        game.Settings.AutoFire = true;
        game.Step(default, 1 / 60f);
        var bullet = Assert.Single(game.Bullets);
        game.Loadout.Weapons[0] = new WeaponInstance(game.Config.FindWeapon("blaster")!, 5, 1);
        game.Asteroids.Clear();
        game.Asteroids.Add(new Asteroid
        {
            Type = game.Config.Asteroids.Types.Single(t => t.Id == "dense"),
            Hp = 0.25f, Size = AsteroidSize.Small, Radius = 6,
            Position = bullet.Position + bullet.Velocity / 60, Velocity = Vector2.Zero,
        });
        game.Settings.AutoFire = false;
        game.Step(default, 1 / 60f);
        game.ReturnEarly();
        var source = log!.Sources["blaster//1"];
        Assert.Equal(1, source.Connected);
        Assert.Equal(0.25, source.Damage, 4);
        Assert.Equal(0.15, source.Overkill, 4);
        Assert.Equal(1, log.Kills["dense"]);
    }

    [Fact]
    public void OldSnapshotsKeepLaterChoicesWithoutCountingAWholeRound()
    {
        var game = NewGame();
        var logs = new List<BalanceLog>();
        game.RecordBalance = logs.Add;
        BalanceLog? partial = null;
        game.RecordCheckpoint = r => partial = r;
        game.StartRound(19, false);
        Assert.True(game.RestoreRun(game.CaptureRun()));
        game.Resume();
        game.AddXp(game.XpToNext);
        game.ChooseCard(1);
        game.SaveOnExit();
        game.ReturnEarly();
        Assert.True(partial!.MissingOpening);
        Assert.Equal(1, Assert.Single(partial.Decisions).Pick);
        Assert.Equal("Partial", partial.Outcome);
        Assert.Equal("ReturnedEarly", partial.EndOutcome);
        Assert.Empty(logs);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(120)]
    public void SavedRunContinuesTheSameAttemptWithEveryOfferAndReroll(int ticks)
    {
        var disk = new MemorySaveStorage();
        var game = RecordingGame(disk);
        game.Saves = new SaveSystem(disk);
        game.Upgrades["levelUpReroll"] = 1;
        game.StartRound(19, false, "calm");
        game.Settings.AutoFire = true;
        for (var i = 0; i < ticks; i++)
            game.Step(default, 1 / 60f);
        game.AddXp(game.XpToNext);
        var offers = game.Cards!.Select(c => c.Id).ToArray();
        Assert.True(game.Reroll());
        game.ChooseCard(0);
        game.AddXp(game.XpToNext);
        var pending = game.Cards!.Select(c => c.Id).ToArray();
        string? id = null;
        game.RecordCheckpoint += log => id = log.RunId;
        game.SaveOnExit();
        Assert.True(game.SaveRun());

        var next = RecordingGame(disk);
        next.Saves = new SaveSystem(disk);
        next.OfferSavedRun();
        Assert.True(next.RunOffered);
        Assert.Contains($"0:{(int)game.RoundTime:00}", next.ResumeMenu.Items[0]);
        next.ResumeRun();
        Assert.Equal(game.RoundTime, next.RoundTime);
        next.Resume();
        next.ChooseCard(1);
        next.ReturnEarly();
        var record = JsonSerializer.Deserialize<JsonElement>(disk.Read("player-123.jsonl")!).GetProperty("Round");
        Assert.Equal(id, record.GetProperty("RunId").GetString());
        Assert.False(disk.Exists($"partial-123-{id}.json"));
        Assert.False(disk.Exists("run.playtest"));
        if (ticks > 0)
            Assert.True(record.GetProperty("Sources").GetProperty("blaster//1").GetProperty("Projectiles").GetInt32() > 0);
        var hands = record.GetProperty("Decisions");
        Assert.Equal(3, hands.GetArrayLength());
        Assert.Equal(JsonValueKind.Null, hands[0].GetProperty("Pick").ValueKind);
        Assert.Equal(0, hands[1].GetProperty("Pick").GetInt32());
        Assert.Equal(1, hands[2].GetProperty("Pick").GetInt32());
        string[] Options(int index) => hands[index].GetProperty("Offered").EnumerateArray()
            .Select(x => x.GetString()!.Split('/')[1]).ToArray();
        Assert.Equal(offers, Options(0));
        Assert.Equal(pending, Options(2));
    }
}
