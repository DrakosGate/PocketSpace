using System.Numerics;
using PocketSpace.Game;

namespace PocketSpace.Game.Tests;

/// <summary>The hub's three wormholes: difficulty profiles, the seeded random layout and the sector stats.</summary>
public class WormholeTests : IDisposable
{
    private const float Dt = 1 / 60f;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pocketspace-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static GameConfig Config() => GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));

    public static readonly (int W, int H)[] Canvases = [(480, 270), (360, 360), (600, 270), (270, 480), (512, 288)];

    [Fact]
    public void DataDefinesCalmStandardAndHard()
    {
        var w = Config().Difficulty.Wormholes;
        Assert.Equal(new[] { "calm", "standard", "hard" }, w.Select(x => x.Id));
        Assert.True(w[0].Size < w[1].Size && w[1].Size < w[2].Size);
        Assert.True(w[1].IsNeutral);
        Assert.Equal(0.8f, w[0].SpeedMul);
        Assert.Equal(1.333f, w[2].SpeedMul);
        Assert.True(w[0].BudgetMul < 1f && w[0].RareWeightMul < 1f && w[0].SwarmMul < 1f);
        Assert.True(w[2].BudgetMul > 1f && w[2].RareWeightMul > 1f && w[2].SwarmMul > 1f);
    }

    [Theory]
    [InlineData("calm")]
    [InlineData("standard")]
    [InlineData("hard")]
    public void ProfileMultipliersScaleTheRound(string id)
    {
        var config = Config();
        var profile = config.Difficulty.FindWormhole(id);
        var d = config.Difficulty;
        var game = new PocketSpaceGame(config, 4);
        game.StartRound(seed: 9, countdown: false, sector: id);
        Assert.Same(profile, game.Sector);
        Assert.Equal(d.SpeedStartMul * profile.SpeedMul, game.SpeedMultiplier, 4);
        Assert.Equal(d.BudgetBase * game.AreaScale * profile.BudgetMul, game.ThreatTarget, 3);

        var standard = new PocketSpaceGame(Config(), 4);
        standard.StartRound(seed: 9, countdown: false, sector: "standard");
        foreach (var type in config.Asteroids.Types)
        {
            var other = standard.Config.Asteroids.Types.Single(t => t.Id == type.Id);
            var expected = standard.TypeWeight(other) * (type.ResourceIndex > 0 ? profile.RareWeightMul : 1f);
            Assert.Equal(expected, game.TypeWeight(type), 3);
        }

        // The within-round ramp still runs on top: speed at 5:00 is speedEndMul * profile
        var end = (float)(d.SpeedEndMul * profile.SpeedMul);
        for (var i = 0; i < 60 * 20; i++)
        {
            game.Ship.Invulnerable = 1e6f;
            game.Step(default, Dt * 15f);
            if (game.LevelUpOpen)
                game.ChooseCard(0);
            if (game.Phase != GamePhase.Playing)
                break;
            Assert.InRange(game.SpeedMultiplier, d.SpeedStartMul * profile.SpeedMul - 1e-4f, end + 1e-4f);
        }
    }

    [Theory]
    [InlineData("calm", 6)]
    [InlineData("standard", 10)]
    [InlineData("hard", 13)]
    public void SwarmSizeFollowsTheProfile(string id, int expected)
    {
        var config = Config();
        config.Difficulty.Swarms = [new SwarmDef { Time = 2f, CountMin = 10, CountMax = 10 }];
        var game = new PocketSpaceGame(config, 5);
        game.StartRound(countdown: false, sector: id);
        for (var i = 0; i < 60 * 3; i++)
        {
            game.Ship.Invulnerable = 1e6f;
            game.Step(default, Dt);
            if (game.LevelUpOpen)
                game.ChooseCard(0);
        }
        Assert.Equal(1, game.SwarmsSpawned);
        Assert.Equal(expected, game.LastSwarmTypes.Count);
    }

    [Fact]
    public void HubAndTitleAreUnscaled()
    {
        var game = new PocketSpaceGame(Config(), 3);
        game.StartRound(seed: 1, countdown: false, sector: "hard");
        game.ReturnEarly();
        Assert.Same(WormholeDef.Neutral, PassToHub(game).ActiveProfile);
        Assert.Equal("hard", game.Sector.Id); // remembered for the summary / stats
    }

    // ---------------------------------------------------------------- layout

    [Fact]
    public void LayoutHoldsItsConstraintsForManySeedsOnEveryCanvas()
    {
        var config = Config();
        var sizes = config.Difficulty.Wormholes.Select(w => w.Size).ToArray();
        var range = config.Difficulty.Hub.InteractRange;
        foreach (var (w, h) in Canvases)
            for (var seed = 0; seed < 1500; seed++)
            {
                var layout = HubLayout.Generate(seed, w, h, SafeInsets.None, sizes, range);
                AssertLayout(layout, w, h, sizes, range, $"seed {seed} {w}x{h}");
                Assert.Equal(layout, HubLayout.Generate(seed, w, h, SafeInsets.None, sizes, range)); // deterministic
            }
    }

    internal static void AssertLayout(HubLayout.Result layout, int w, int h, float[] sizes, float range, string where)
    {
        var spawn = new Vector2(w / 2f, h / 2f);
        var b = layout.Base;
        // The mothership (hull, engines, bridge, hangar lip, bob) is fully on screen, below the inventory bar and above
        // the stats line, sized from the canvas
        Assert.Equal(HubLayout.HullHalf(w, h), layout.Hull);
        var ext = HubLayout.HullExtent(layout.Hull);
        Assert.True(b.X - ext.X >= 0 && b.X + ext.X <= w, $"mothership x {where}");
        Assert.True(b.Y - ext.Y >= 16 && b.Y + ext.Y <= h - 10, $"mothership y {where}");
        Assert.True(layout.Hull.X * 2f >= w * 0.3f || layout.Hull.X * 2f >= HubLayout.HullMaxLength, $"mothership is large {where}");
        // Its hangar faces the middle, is out of Interact range of the spawn, and the spawn isn't over the hull
        Assert.Equal(b.Y < spawn.Y ? 1 : -1, layout.BayDir);
        Assert.True(Vector2.Distance(layout.Hangar, spawn) > PocketSpaceGame.BaseRadius + range, $"hangar vs spawn {where}");
        Assert.True(layout.HullDistance(spawn) > 10f, $"spawn over the hull {where}");
        var all = new List<(Vector2 P, float R)>();
        for (var i = 0; i < sizes.Length; i++)
        {
            var p = layout.Wormholes[i];
            var extent = HubLayout.WormholeExtent(sizes[i]);
            Assert.True(p.X - extent >= 0 && p.X + extent <= w && p.X - 16 >= 0 && p.X + 16 <= w, $"wormhole {i} x {where}");
            Assert.True(p.Y - extent >= 16 && p.Y + HubLayout.WormholeLabelBottom(sizes[i]) <= h - 10, $"wormhole {i} y {where}");
            Assert.True(Vector2.Distance(p, spawn) > sizes[i] + range, $"wormhole {i} vs spawn {where}");
            // Wormholes (and their labels) keep the gap to the larger hull
            Assert.True(layout.HullDistance(p) >= HubLayout.WormholeLabelBottom(sizes[i]) + HubLayout.Gap, $"wormhole {i} vs hull {where}");
            all.Add((p, extent));
        }
        for (var i = 0; i < all.Count; i++)
            for (var j = i + 1; j < all.Count; j++)
                Assert.True(
                    Vector2.Distance(all[i].P, all[j].P) >= all[i].R + all[j].R + HubLayout.Gap,
                    $"structures {i} and {j} overlap {where}");
    }

    [Theory]
    [InlineData(480, 270)]
    [InlineData(360, 360)]
    [InlineData(600, 270)]
    [InlineData(270, 480)]
    public void PositionsAreStableInTheHubAndReRollAfterEachRound(int w, int h)
    {
        var game = new PocketSpaceGame(Config(), 21);
        foreach (var facility in game.Config.Hold.Upgrades)
            game.Upgrades[facility.Id] = 1;
        game.SetPlayfieldSize(w, h);
        ToHub(game);
        var seeds = new HashSet<int>();
        for (var round = 0; round < 6; round++)
        {
            var layout = game.Layout;
            AssertLayout(layout, w, h, game.Wormholes.Select(x => x.Size).ToArray(), game.Config.Difficulty.Hub.InteractRange, $"round {round}");
            seeds.Add(game.HubSeed);
            // Fly about, open the Workshop, pause: nothing moves
            for (var i = 0; i < 120; i++)
                game.Step(new InputState { Thrust = 1f, Turn = 0.3f, Fire = i % 20 < 10 }, Dt);
            game.Pause();
            game.Resume();
            Assert.Equal(layout, game.Layout);
            game.SetPlayfieldSize(w, h);
            Assert.Equal(layout, game.Layout);

            HubTests.LaunchFromWormhole(game, round % 3);
            Assert.Equal(game.Wormholes[round % 3].Id, game.Sector.Id);
            game.ReturnEarly();
            PassToHub(game);
            Assert.Equal(game.Wormholes[round % 3].Label, game.LastResult!.SectorLabel);
            Assert.NotEqual(layout, game.Layout);
        }
        Assert.Equal(6, seeds.Count);
    }

    [Fact]
    public void NearestWormholeWinsAndLaunchesItsProfile()
    {
        var game = new PocketSpaceGame(Config(), 2);
        game.SetPlayfieldSize(480, 270);
        ToHub(game);
        for (var i = 0; i < game.Wormholes.Count; i++)
        {
            var p = game.WormholePositions[i];
            game.Ship.Position = p + new Vector2(game.Wormholes[i].Size + 5f, 0);
            Assert.Equal(HubTarget.Wormhole, game.NearbyTarget);
            Assert.Equal(i, game.NearbyWormhole);
        }
        game.Ship.Position = new Vector2(240, 135);
        Assert.Equal(HubTarget.None, game.NearbyTarget);
        Assert.Equal(-1, game.NearbyWormhole);

        HubTests.LaunchFromWormhole(game, 2);
        Assert.Equal("hard", game.Sector.Id);
        Assert.Equal(game.Config.Difficulty.SpeedStartMul * 1.333f, game.SpeedMultiplier, 4);
    }

    [Fact]
    public void RoundsPerSectorAreCountedAndSaved()
    {
        var game = new PocketSpaceGame(Config(), 5) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        game.LoadSave();
        foreach (var id in new[] { "hard", "calm", "hard" })
        {
            game.StartRound(countdown: false, sector: id);
            game.ReturnEarly();
            PassToHub(game);
        }
        Assert.Equal(2, game.Bank.RoundsBySector["hard"]);
        Assert.Equal(1, game.Bank.RoundsBySector["calm"]);

        var relaunched = new PocketSpaceGame(Config(), 6) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        relaunched.LoadSave();
        Assert.Equal(2, relaunched.Bank.RoundsBySector["hard"]);
        Assert.Equal(1, relaunched.Bank.RoundsBySector["calm"]);
        Assert.False(relaunched.Bank.RoundsBySector.ContainsKey("standard"));
    }

    [Theory]
    [InlineData(480, 270)]
    [InlineData(360, 360)]
    [InlineData(600, 270)]
    [InlineData(270, 480)]
    public void SummaryAndStatsShowTheSector(int w, int h)
    {
        var game = new PocketSpaceGame(Config(), 7);
        game.SetPlayfieldSize(w, h);
        game.StartRound(countdown: false, sector: "hard");
        game.ReturnEarly();
        for (var i = 0; i < 60 * 10 && game.Phase == GamePhase.RoundEnd; i++)
            game.Step(default, Dt);
        Assert.Equal(GamePhase.Summary, game.Phase);
        Assert.Equal("HIGH RISK", game.LastResult!.SectorLabel);
        for (var i = 0; i < 60; i++)
            game.Step(default, Dt); // let the warp's white-out clear
        var canvas = new Canvas(w, h);
        GameRenderer.Draw(game, canvas);
        // "THE BELT   HIGH RISK" is drawn in the Hard wormhole's colour
        var red = game.Config.Difficulty.FindWormhole("hard").ColorValue;
        Assert.Contains(red, canvas.Pixels);
        MetaRenderer.DrawStats(game, canvas);
    }

    private static void ToHub(PocketSpaceGame game)
    {
        for (var i = 0; i < 60 && game.Phase == GamePhase.Title; i++)
        {
            game.Step(default, Dt);
            game.Step(new InputState { Fire = true }, Dt);
        }
        Assert.Equal(GamePhase.Home, game.Phase);
    }

    private static PocketSpaceGame PassToHub(PocketSpaceGame game)
    {
        for (var i = 0; i < 60 * 10 && game.Phase == GamePhase.RoundEnd; i++)
            game.Step(default, Dt);
        Assert.Equal(GamePhase.Summary, game.Phase);
        for (var i = 0; i < 120 && game.Phase == GamePhase.Summary; i++)
            game.Step(new InputState { Fire = i % 2 == 1 }, Dt);
        Assert.Equal(GamePhase.Home, game.Phase);
        return game;
    }
}
