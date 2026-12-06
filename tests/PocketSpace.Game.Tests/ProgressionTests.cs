using PocketSpace.Game;

namespace PocketSpace.Game.Tests;

public class ProgressionTests
{
    private static string DataDir => Path.Combine(AppContext.BaseDirectory, "data");

    private static string ReadData(string name) => File.ReadAllText(Path.Combine(DataDir, name));

    [Theory]
    [InlineData(1, 10)] // round(5 + 4 + 0.6) = round(9.6)
    [InlineData(2, 15)] // round(15.4)
    [InlineData(3, 22)] // round(22.4)
    [InlineData(5, 40)]
    [InlineData(10, 105)]
    [InlineData(15, 200)]
    public void XpCurveMatchesFormula(int level, int expected) =>
        Assert.Equal(expected, GameConfig.LoadDirectory(DataDir).Xp.ToNext(level));

    [Fact]
    public void LevelIncrementsExactlyAtCurveThresholds()
    {
        var game = new PocketSpaceGame(GameConfig.LoadDirectory(DataDir), seed: 1);
        game.AddXp(9);
        Assert.Equal(1, game.Level);
        game.AddXp(1); // 10 total -> level 2
        Assert.Equal(2, game.Level);
        Assert.Equal(0, game.Xp);
        game.AddXp(15 + 22); // exactly levels 2->3 and 3->4 in one go
        Assert.Equal(4, game.Level);
        Assert.Equal(0, game.Xp);
        Assert.Equal(game.Config.Xp.ToNext(4), game.XpToNext);
    }

    [Fact]
    public void XpCoefficientsComeFromJson()
    {
        var config = GameConfig.Load(name => name == "xp.json" ? """{ "base": 0, "linear": 10, "quadratic": 0 }""" : null);
        Assert.Equal(30, config.Xp.ToNext(3));
    }

    [Fact]
    public void ShippedDataHasAllTypesWithGddHpAndGates()
    {
        var types = GameConfig.LoadDirectory(DataDir).Asteroids.Types;
        Assert.Equal(new[] { "iron", "copper", "gold", "silver", "crystal", "volatile", "dense", "comet" }, types.Select(t => t.Id));
        Assert.Equal(new[] { 6, 4, 2 }, types[3].Hp);
        Assert.Equal(new[] { 10, 6, 3 }, types[4].Hp);
        Assert.Equal(new[] { 5, 3, 1 }, types[5].Hp);
        Assert.Equal(new[] { 20, 12, 6 }, types[6].Hp);
        // GDD 7.3 time gates: Dense 1:00, Crystal 2:00, Volatile 3:00
        Assert.Equal(new[] { 0f, 0f, 0f, 0f, 120f, 180f, 60f, 40f }, types.Select(t => t.MinTimeSec));
        Assert.Equal(new[] { 3, 2, 1 }, types[0].Hp);
        Assert.Equal(new[] { 4, 3, 2 }, types[1].Hp);
        Assert.Equal(new[] { 8, 5, 3 }, types[2].Hp);
        // All types move in straight lines so their paths are predictable
        Assert.All(types, t => Assert.Equal(BehaviourKind.Straight, t.Behaviour.ParsedKind));
        Assert.Equal(types.Count, types.Select(t => t.ColorValue).Distinct().Count());
    }

    [Fact]
    public void ChangingJsonWeightChangesSpawns()
    {
        // Same data, but copper/gold weights zeroed: only iron may spawn
        var asteroidsJson = ReadData("asteroids.json");
        foreach (var w in new[] { 28, 7, 14, 3, 4 })
            asteroidsJson = asteroidsJson.Replace($"\"weight\": {w},", "\"weight\": 0,");
        var config = GameConfig.Load(name =>
            name == "asteroids.json" ? asteroidsJson : File.Exists(Path.Combine(DataDir, name)) ? ReadData(name) : null);
        var game = new PocketSpaceGame(config, seed: 7);
        for (var i = 0; i < 60 * 30; i++)
            game.Step(default, 1 / 60f);
        Assert.NotEmpty(game.Asteroids);
        Assert.All(game.Asteroids, a => Assert.Equal("iron", a.Type.Id));
    }

    [Fact]
    public void DeathKeepsHalfOfEachOreRoundedDown()
    {
        var game = new PocketSpaceGame(GameConfig.LoadDirectory(DataDir), seed: 3);
        game.StartRound(countdown: false);
        game.Cargo[0] = 7;
        game.Cargo[1] = 4;
        game.Cargo[3] = 1;
        // Sit still until all lives are lost
        for (var i = 0; i < 60 * 600 && game.Phase == GamePhase.Playing; i++)
        {
            game.Step(default, 1 / 60f);
            if (game.LevelUpOpen)
                game.ChooseCard(0);
        }
        Assert.Equal(GamePhase.RoundEnd, game.Phase);
        var result = game.LastResult!;
        Assert.Equal(RoundOutcome.Died, result.Outcome);
        Assert.True(result.Banked[0] >= 3); // at least floor(7 * 0.5); pickups collected may add more
        Assert.Equal(result.Collected.Select(c => c / 2), result.Banked);
        Assert.Equal(result.Banked, game.Bank.Amounts);
    }
}
