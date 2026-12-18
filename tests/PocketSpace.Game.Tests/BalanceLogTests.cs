using System.Numerics;
using System.Text.Json;

namespace PocketSpace.Game.Tests;

public class BalanceLogTests
{
    private static PocketSpaceGame NewGame() =>
        new(GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data")), 17);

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
    public void RestoredFragmentsAreExcludedFromWholeRoundResults()
    {
        var game = NewGame();
        var logs = new List<BalanceLog>();
        game.RecordBalance = logs.Add;
        game.StartRound(19, false);
        Assert.True(game.RestoreRun(game.CaptureRun()));
        game.ReturnEarly();
        Assert.Empty(logs);
    }
}
