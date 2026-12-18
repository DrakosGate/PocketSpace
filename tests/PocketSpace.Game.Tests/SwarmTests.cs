using PocketSpace.Game;

namespace PocketSpace.Game.Tests;

public class SwarmTests
{
    private static string DataDir => Path.Combine(AppContext.BaseDirectory, "data");

    [Fact]
    public void SwarmsWarnThenSpawnAtConfiguredTimes()
    {
        var config = GameConfig.LoadDirectory(DataDir);
        var diff = config.Difficulty;
        Assert.Equal(new[] { 90f, 180f, 270f }, diff.Swarms.Select(s => s.Time));

        var game = new PocketSpaceGame(config, 21);
        var warnings = new List<float>();
        var spawns = new List<(float Time, int Count, List<string> Types)>();
        game.Event += (e, _) =>
        {
            if (e == GameEvent.SwarmWarning)
                warnings.Add(game.RoundTime);
            else if (e == GameEvent.SwarmSpawned)
                spawns.Add((game.RoundTime, game.LastSwarmTypes.Count, game.LastSwarmTypes.Select(t => t.Id).ToList()));
        };
        game.StartRound(countdown: false);
        var markersSeen = 0;
        for (var i = 0; i < 60 * 285; i++)
        {
            game.Ship.Invulnerable = 1e6f;
            game.Step(default, 1 / 60f);
            if (game.LevelUpOpen)
                game.ChooseCard(0);
            markersSeen = Math.Max(markersSeen, game.SwarmMarkers.Count);
        }

        Assert.Equal(3, game.SwarmsSpawned);
        Assert.Equal(3, warnings.Count);
        for (var i = 0; i < 3; i++)
        {
            Assert.InRange(warnings[i], diff.Swarms[i].Time - diff.SwarmWarning, diff.Swarms[i].Time - diff.SwarmWarning + 0.05f);
            Assert.InRange(spawns[i].Time, diff.Swarms[i].Time, diff.Swarms[i].Time + 0.05f);
            Assert.InRange(spawns[i].Count, 8, 12);
        }
        Assert.InRange(markersSeen, 8, 12);
        Assert.Contains("crystal", spawns[2].Types); // the first listed rare type that exists
        Assert.Empty(game.SwarmMarkers);
    }

    [Fact]
    public void SwarmRocksFollowTheSpeedRampAndSmallMediumSizes()
    {
        var config = GameConfig.LoadDirectory(DataDir);
        config.Difficulty.Swarms = [new SwarmDef { Time = 2f, CountMin = 10, CountMax = 10 }];
        var game = new PocketSpaceGame(config, 5);
        game.StartRound(countdown: false);
        var before = new HashSet<Asteroid>();
        for (var i = 0; i < 60 * 3; i++)
        {
            if (game.RoundTime < 1.99f)
                before = game.Asteroids.ToHashSet();
            game.Ship.Invulnerable = 1e6f;
            game.Step(default, 1 / 60f);
            if (game.LevelUpOpen)
                game.ChooseCard(0);
        }
        Assert.Equal(1, game.SwarmsSpawned);
        var swarm = game.Asteroids.Where(a => !before.Contains(a) && a.Size != AsteroidSize.Large).ToList();
        Assert.True(swarm.Count >= 10);
        var ramp = game.Config.Difficulty.SpeedStartMul + (game.Config.Difficulty.SpeedEndMul - game.Config.Difficulty.SpeedStartMul) * 2f / game.RoundDuration;
        foreach (var a in swarm.Take(10))
        {
            var max = config.Asteroids.Sizes.Get(a.Size).SpeedMax * a.Type.SpeedMul * ramp;
            Assert.True(a.BaseVelocity.Length() <= max + 0.5f);
        }
    }
}
