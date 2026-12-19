using System.Text.Json;

namespace PocketSpace.Game.Tests;

public class RoundSeedTests
{
    private const float Dt = 1 / 60f;

    private static PocketSpaceGame Game(int seed = 23)
    {
        var game = new PocketSpaceGame(GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data")), seed)
        {
            ControlsHintEnabled = false,
            TouchUi = true,
        };
        game.SetPlayfieldSize(286, 407);
        game.Upgrades["startingCache"] = 3;
        game.Upgrades["levelUpReroll"] = 2;
        return game;
    }

    private static void Tap(PocketSpaceGame game, UiRect r) =>
        game.Step(new InputState { Tap = true, TapPosition = new(r.X + r.W / 2, r.Y + r.H / 2) }, Dt);

    private static void OpenSeed(PocketSpaceGame game)
    {
        game.Ship.Position = game.WormholePositions[0];
        game.Ship.Velocity = default;
        game.Step(default, Dt);
        Tap(game, game.SeedButton(0));
        Assert.Equal(HubPanel.RoundSeed, game.Panel);
        GameRenderer.Draw(game, new Canvas(game.Width, game.Height));
    }

    private static void Hub(PocketSpaceGame game)
    {
        for (int i = 0; i < 20; i++)
            game.Step(default, Dt);
        game.Step(new InputState { Confirm = true }, Dt);
        for (int i = 0; i < 90; i++)
            game.Step(default, Dt);
        Assert.Equal(GamePhase.Home, game.Phase);
    }

    private static void Type(PocketSpaceGame game, string digits)
    {
        foreach (var digit in digits)
            Tap(game, game.SeedKeyRect(digit == '0' ? 10 : digit - '1'));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(42)]
    [InlineData(int.MaxValue)]
    public void SeedEnteredInHubMatchesRunnerIncludingCacheDrawsAndRerolls(int seed)
    {
        var game = Game();
        string? line = null;
        game.RecordBalance = r => line = new BalanceRecord("player", r).ToJson();
        Hub(game);
        OpenSeed(game);
        Type(game, seed.ToString());
        Tap(game, game.SeedKeyRect(11)); // SET
        Assert.Equal(seed, game.NextRoundSeed);
        game.Resume();
        HubTests.LaunchFromWormhole(game, 2);
        Assert.Null(game.NextRoundSeed);
        Assert.Equal(seed, game.RoundSeed);
        var runner = Game(44);
        runner.StartRound(seed, false, "hard");
        Assert.Equal(runner.Sector.Id, game.Sector.Id);
        Assert.Equal(runner.Asteroids.Select(a => (a.Type.Id, a.Position, a.Velocity, a.Hp)),
            game.Asteroids.Select(a => (a.Type.Id, a.Position, a.Velocity, a.Hp)));
        while (game.Phase == GamePhase.Countdown)
            game.Step(default, Dt);
        static string[] Hand(PocketSpaceGame g) => g.Cards!.Select(c => $"{c.Id}/{c.Level}/{c.Branch}").ToArray();
        Assert.Equal(Hand(runner), Hand(game));
        foreach (var g in new[] { game, runner })
        {
            g.ChooseCard(0);
            g.AddXp(g.XpToNext);
        }
        Assert.Equal(Hand(runner), Hand(game));
        Assert.True(game.Reroll());
        Assert.True(runner.Reroll());
        Assert.Equal(Hand(runner), Hand(game));
        game.ReturnEarly();
        using var doc = JsonDocument.Parse(line!);
        var r = doc.RootElement.GetProperty("Round");
        Assert.Equal(seed, r.GetProperty("Seed").GetInt32());
        Assert.True(r.GetProperty("SeedSelected").GetBoolean());
        game.StartRound();
        Assert.False(game.SeedSelected);
        Assert.NotNull(game.RoundSeed);
    }

    [Fact]
    public void KeypadCanCancelClearRepeatAndRejectOverflow()
    {
        var game = Game();
        Hub(game);
        game.Pause();
        Assert.DoesNotContain("ROUND SEED", game.PauseMenu.Items);
        game.Resume();
        game.RecordBalance = _ => { };
        OpenSeed(game);
        Type(game, "21474836479");
        Tap(game, game.SeedKeyRect(9)); // DEL
        Tap(game, game.SeedKeyRect(11));
        Assert.Equal(214748364, game.NextRoundSeed);
        OpenSeed(game);
        Tap(game, game.SeedKeyRect(14));
        Type(game, "4");
        Tap(game, game.SeedKeyRect(12)); // BACK
        Assert.Equal("", game.SeedDigits);
        Assert.Equal(HubPanel.RoundSeed, game.Panel);
        Tap(game, game.SeedKeyRect(12));
        Assert.True(game.FlightControls);
        Assert.Equal(214748364, game.NextRoundSeed);
        OpenSeed(game);
        Tap(game, game.SeedKeyRect(14)); // RANDOM
        Tap(game, game.SeedKeyRect(11));
        Assert.Null(game.NextRoundSeed);
        game.StartRound(123);
        game.ReturnEarly();
        for (int i = 0; i < 180; i++)
            game.Step(default, Dt);
        Hub(game);
        OpenSeed(game);
        Tap(game, game.SeedKeyRect(13)); // LAST
        Tap(game, game.SeedKeyRect(11));
        Assert.Equal(123, game.NextRoundSeed);
    }

    private static PocketSpaceGame AtWormhole()
    {
        var game = Game();
        game.ActiveDevice = InputDevice.Touch;
        game.RecordBalance = _ => { };
        Hub(game);
        game.Bank.ClearedRisk["pocket"] = 2;
        game.Ship.Position = game.WormholePositions[2];
        game.Ship.Velocity = new(180, 0);
        return game;
    }

    private static TouchInput PressLaunch(PocketSpaceGame game)
    {
        var touch = new TouchInput();
        var button = game.InteractButton;
        touch.FingerDown(1, new(button.X + 13, button.Y + 13), game.Width, button);
        return touch;
    }

    [Fact]
    public void HalfSecondHoldLaunchesTheSelectedSeedOnce()
    {
        var game = AtWormhole();
        Tap(game, game.SeedButton(2));
        Assert.Equal(HubPanel.RoundSeed, game.Panel);
        Type(game, "3557");
        Tap(game, game.SeedKeyRect(11));
        Assert.False(game.Paused || game.Departing);
        var touch = PressLaunch(game);
        var position = game.Ship.Position;
        for (int i = 0; i < 29; i++)
        {
            game.Step(touch.Read(), Dt);
            touch.ConsumeTap();
        }
        Assert.InRange(game.LaunchHoldProgress, 0.95f, 0.99f);
        Assert.False(game.Departing || game.Paused);
        Assert.Equal(position, game.Ship.Position);
        GameRenderer.Draw(game, new Canvas(game.Width, game.Height));
        game.Step(touch.Read(), Dt);
        Assert.Equal(2, game.DepartingWormhole);
        for (int i = 0; i < 300 && game.Phase == GamePhase.Home; i++)
            game.Step(default, Dt);
        Assert.Equal(GamePhase.Countdown, game.Phase);
        Assert.Equal("hard", game.Sector.Id);
        Assert.Equal(3557, game.RoundSeed);
        Assert.Null(game.NextRoundSeed);
    }

    [Fact]
    public void QuickTapCancelAndPauseDoNotLaunch()
    {
        var game = AtWormhole();
        game.NextRoundSeed = 27;
        var touch = PressLaunch(game);
        game.Step(touch.Read(), Dt);
        touch.ConsumeTap();
        touch.FingerCancel(1);
        game.Step(InputState.Combine(default, touch.Read()), Dt);
        Assert.False(game.Departing);
        Assert.Equal(0, game.LaunchHoldProgress);
        game.Step(new InputState { Interact = true }, Dt);
        game.Pause();
        game.Resume();
        game.Step(default, Dt);
        Assert.False(game.Departing);
        touch = PressLaunch(game);
        touch.FingerUp(1); // a complete tap between frames
        game.Step(touch.Read(), Dt);
        touch.ConsumeTap();
        game.Step(touch.Read(), Dt);
        Assert.False(game.Departing || game.Paused);
        Assert.Equal(27, game.NextRoundSeed);
    }

    [Fact]
    public void HardwareBackPopsOneDigitPerPressThenCloses()
    {
        var game = AtWormhole();
        game.NextRoundSeed = 42;
        Tap(game, game.SeedButton(2));
        for (var i = 0; i < 4; i++)
            game.Step(new InputState { Back = true }, Dt);
        Assert.Equal("4", game.SeedDigits);
        game.Step(default, Dt);
        game.Step(new InputState { Back = true }, Dt);
        Assert.Equal("", game.SeedDigits);
        Assert.True(game.Paused);
        game.Step(default, Dt);
        game.Step(new InputState { Back = true }, Dt);
        Assert.True(game.FlightControls);
        Assert.False(game.Departing);
        Assert.Equal(42, game.NextRoundSeed);
    }

    [Fact]
    public void DockingAndRegularFlightsRequireAHoldAndFlightsNeedClearance()
    {
        var game = AtWormhole();
        game.Ship.Position = game.BasePosition;
        game.Step(new InputState { Interact = true }, Dt);
        Assert.True(game.Docking);
        Assert.False(game.WorkshopOpen);
        for (int i = 0; i < 35; i++)
            game.Step(new InputState { Interact = true }, Dt);
        Assert.True(game.WorkshopOpen);
        var regular = AtWormhole();
        regular.RecordBalance = null;
        regular.Bank.ClearedRisk.Clear();
        regular.Ship.Velocity = default;
        for (int i = 0; i < 45; i++)
            regular.Step(new InputState { Interact = true }, Dt);
        Assert.False(regular.Departing);
        Assert.False(regular.CanLaunch(1));
        Assert.False(regular.CanLaunch(2));
        regular.Ship.Position = regular.WormholePositions[0];
        regular.Step(default, Dt);
        regular.Step(new InputState { Interact = true }, Dt);
        Assert.False(regular.Departing);
        for (int i = 1; i < 30; i++)
            regular.Step(new InputState { Interact = true }, Dt);
        Assert.True(regular.Departing);
    }

    [Fact]
    public void PreparedPocketOpeningOffersBothLevelTwoWeapons()
    {
        var game = Game();
        game.StartRound(3557, false, "hard");
        Assert.True(game.CacheHand);
        Assert.Equal(new[] { ("seeker", 2), ("beam", 2) }, game.Cards!.Select(c => (c.Id, c.Level)));
    }

    [Fact]
    public void PreparedSiegeOpeningNoLongerEvolvesAtRankOne()
    {
        var g = Game();
        BalanceLog? log = null;
        g.RecordBalance = record => log = record;
        g.StartRound(3593, false, "hard");
        foreach (var pick in new[] { "seeker", "seeker", "TORPEDO", "heavy", "seeker", "magnet" })
        {
            for (int i = 0; i < 120 && !g.CardsReady; i++)
                g.Step(default, Dt);
            var index = g.Cards!.ToList().FindIndex(c => c.Id == pick || c.Name == pick);
            Assert.True(index >= 0, $"Missing {pick}");
            g.ChooseCard(index);
            for (int i = 0; i < 120 && g.LevelUpOpen; i++)
                g.Step(default, Dt);
            g.AddXp(g.XpToNext);
        }
        Assert.True(g.CoilActive);
        Assert.Null(g.Loadout.Weapon("siege"));
        Assert.DoesNotContain(g.Cards!, c => c.Kind == CardKind.Evolution);
        g.ReturnEarly();
        Assert.Equal(6, log!.Decisions.Count);
        var last = log.Decisions[^1];
        Assert.Equal("NewPassive/magnet//1", last.Offered[last.Pick!.Value]);
    }

    [Fact]
    public void AGeneratedSeedReproducesTheFieldAndTheNextRandomRoundStaysIndependent()
    {
        var a = Game();
        var b = Game();
        a.StartRound(countdown: false);
        b.StartRound(countdown: false);
        Assert.False(a.SeedSelected);
        var first = a.RoundSeed;
        Assert.NotNull(first);
        var opening = a.Asteroids.Select(r => (r.Position, r.Velocity)).ToArray();
        a.StartRound(first, false);
        Assert.Equal(opening, a.Asteroids.Select(r => (r.Position, r.Velocity)));
        a.StartRound();
        b.StartRound();
        Assert.Equal(b.RoundSeed, a.RoundSeed);
        Assert.NotEqual(first, a.RoundSeed);
    }

    [Fact]
    public void BackgroundSnapshotsDontChangeTheNextHandOrField()
    {
        var a = Game();
        var b = Game();
        foreach (var g in new[] { a, b })
        {
            g.StartRound(81, false, "hard");
            g.ChooseCard(0);
        }
        for (int i = 0; i < 1200; i++)
        {
            if (i % 100 == 0)
                a.CaptureRun();
            foreach (var g in new[] { a, b })
            {
                g.Ship.Invulnerable = 1;
                if (g.CardsReady)
                    g.ChooseCard(0);
                g.Step(new InputState { Fire = i > 0, Turn = 0.4f }, Dt);
            }
        }
        Assert.Equal(b.CaptureRun(), a.CaptureRun());
        Assert.True(b.RestoreRun(a.CaptureRun()));
        Assert.Equal(81, b.RoundSeed);
        Assert.True(b.SeedSelected);
    }
}
