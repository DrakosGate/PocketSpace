using System.Numerics;
using PocketSpace.Game;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game.Tests;

/// <summary>Resolution policy, the hold-Interact flee warp and the in-world home base hub.</summary>
public class HubTests
{
    private const float Dt = 1 / 60f;
    private static GameConfig Config() => GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));

    private static void Run(PocketSpaceGame game, int steps, InputState input = default, bool god = true)
    {
        for (var i = 0; i < steps; i++)
        {
            if (god)
                game.Ship.Invulnerable = 1e6f;
            game.Step(input, Dt);
            if (game.LevelUpOpen)
                game.ChooseCard(0);
        }
    }

    /// <summary>Holds for a docking or undocking sequence. Other interactions only need a press.</summary>
    internal static void Interact(PocketSpaceGame game)
    {
        game.Step(default, Dt);
        int frames = game.HoldMapOpen || game.NearbyTarget == HubTarget.Base ? 36 : 1;
        Run(game, frames, new InputState { Interact = true });
        game.Step(default, Dt);
    }

    /// <summary>Parks the ship at a wormhole (default Standard), presses Interact and waits out the warp transition.</summary>
    internal static void LaunchFromWormhole(PocketSpaceGame game, int wormhole = 1)
    {
        game.Ship.Position = game.WormholePositions[wormhole];
        game.Ship.Velocity = Vector2.Zero;
        Assert.Equal(HubTarget.Wormhole, game.NearbyTarget);
        Assert.Equal(wormhole, game.NearbyWormhole);
        game.Bank.ClearedRisk[game.CurrentShip.Id] = Math.Max(game.ClearedRisk, game.Wormholes[wormhole].Stages - 1);
        game.Step(default, Dt);
        Run(game, 30, new InputState { Interact = true });
        Assert.True(game.Departing || game.Phase == GamePhase.Countdown);
        for (var i = 0; i < 60 * 5 && game.Phase == GamePhase.Home; i++)
            game.Step(default, Dt);
    }

    private static PocketSpaceGame InHub(int seed = 3, int width = 480, int height = 270)
    {
        var game = new PocketSpaceGame(Config(), seed);
        game.SetPlayfieldSize(width, height);
        game.Step(default, Dt);
        game.Step(new InputState { Fire = true }, Dt); // title is a press-fire prompt
        for (var i = 0; i < 30 && game.Phase == GamePhase.Title; i++)
        {
            game.Step(default, Dt);
            game.Step(new InputState { Fire = true }, Dt);
        }
        Assert.Equal(GamePhase.Home, game.Phase);
        return game;
    }

    [Fact]
    public void WorkshopRumbleCanStillBeStoppedAfterTheRequestedTapEnds()
    {
        var game = InHub();
        game.ActiveDevice = InputDevice.Gamepad;
        game.Ship.Position = game.BasePosition + new Vector2(0, 30);
        // Model a controller that keeps running until it gets a zero, regardless of the requested duration.
        var commands = new List<(ushort Low, ushort High, uint Ms)>();
        var pad = new GamepadRumble((low, high, ms) => commands.Add((low, high, ms)), () => game.Time);
        var feedback = new HapticFeedback(pad, () => game.Haptics && !game.Paused, () => game.Time);
        game.Audio = new HapticGameAudio(game.Audio, feedback);
        game.Event += (e, _) => feedback.Event(e);

        Interact(game);
        Assert.True(game.WorkshopOpen);
        Assert.InRange(Assert.Single(commands).Ms, 1u, 20u);
        pad.Stop(); // the first frame after opening is already past the 12 ms tap
        Run(game, 65);
        pad.Stop();
        Assert.Equal(2, commands.Count);
        Assert.Equal(((ushort)0, (ushort)0, 0u), commands[^1]);
    }

    [Fact]
    public void SwitchProStaysQuietOpeningAndNavigatingTheWorkshop()
    {
        var game = InHub();
        game.ActiveDevice = InputDevice.Gamepad;
        game.Ship.Position = game.BasePosition + new Vector2(0, 30);
        var commands = new List<(ushort Low, ushort High, uint Ms)>();
        var pad = new GamepadRumble((low, high, ms) => commands.Add((low, high, ms)), () => game.Time);
        var feedback = new HapticFeedback(pad, () => game.Haptics && !game.Paused, () => game.Time) { UiEnabled = false };
        game.Audio = new HapticGameAudio(game.Audio, feedback);
        game.Event += (e, _) => feedback.Event(e);

        Interact(game);
        Assert.True(game.WorkshopOpen);
        Run(game, 75, new InputState { Turn = 1 });
        Interact(game);
        Assert.False(game.WorkshopOpen);
        Assert.Empty(commands);

        game.Audio.Play(Sfx.Mine); // even a gameplay tick immediately after closing still plays
        Assert.Equal(GamepadRumble.Pulse(HapticStrength.Tick), Assert.Single(commands));
    }

    // ---------------------------------------------------------------- resolution policy (GDD 14.4)

    [Theory]
    [InlineData(720, 720, 2, 360, 360)]
    [InlineData(1920, 1080, 4, 480, 270)]
    [InlineData(2400, 1080, 4, 600, 270)]
    [InlineData(2560, 1440, 5, 512, 288)]
    [InlineData(3200, 2400, 8, 400, 300)] // iPad landscape with More Space
    [InlineData(2400, 3200, 8, 300, 400)] // same display in portrait
    [InlineData(1440, 810, 3, 480, 270)]
    [InlineData(2880, 1620, 6, 480, 270)]
    [InlineData(1080, 1920, 4, 270, 480)] // portrait
    [InlineData(1280, 720, 2, 640, 360)]
    [InlineData(3840, 2160, 8, 480, 270)]
    [InlineData(1921, 1081, 4, 480, 270)] // odd: floor, the 1 px remainder is letterboxed
    [InlineData(1000, 500, 2, 500, 250)] // between ranges: 250 is closer to 270..360 than 500
    public void CanvasSizeIsTheLargestScaleWithTheShortSideIn270To360(int w, int h, int scale, int cw, int ch)
    {
        var r = Resolution.Choose(w, h);
        Assert.Equal((scale, cw, ch), (r.Scale, r.Width, r.Height));
        var box = Letterbox.Fit(w, h, r.Width, r.Height);
        Assert.Equal(r.Width * scale, box.Width); // integer scaled
        Assert.True(w - box.Width < scale && h - box.Height < scale); // only the sub-scale remainder is letterboxed
    }

    [Theory]
    [InlineData(2752, 2064)] // iPad Pro 13" (x7)
    [InlineData(3200, 2400)]
    [InlineData(2400, 3200)]
    [InlineData(2064, 2752)] // portrait
    [InlineData(3840, 2160)] // x8
    [InlineData(2560, 1440)] // x5
    [InlineData(2622, 1206)] // iPhone (x4: already the CRT's density)
    [InlineData(1920, 1080)]
    public void CrtSurfaceIsFourPixelsPerCanvasPixel(int w, int h)
    {
        var r = Resolution.Choose(w, h);
        var f = r.SurfaceFraction(crt: true, w, h);
        var (sw, sh) = ((int)(w * f), (int)(h * f)); // the drawable size, truncated as MoltenVK does
        var box = Letterbox.Fit(sw, sh, r.Width, r.Height);
        Assert.Equal(r.Width * Math.Min(r.Scale, Resolution.CrtPixelsPerCanvasPixel), box.Width);
        Assert.True(sw <= w && sh <= h);
        Assert.True(sw - box.Width <= Resolution.CrtPixelsPerCanvasPixel && sh - box.Height <= Resolution.CrtPixelsPerCanvasPixel);
        Assert.Equal(1f, r.SurfaceFraction(crt: false, w, h)); // plain output keeps every screen pixel
    }

    [Fact]
    public void TinyWindowsKeepAUsableCanvas()
    {
        var r = Resolution.Choose(400, 200);
        Assert.Equal(270, r.Height);
        Assert.Equal(540, r.Width);
    }

    [Fact]
    public void PlayfieldMatchesTheCanvasAndBudgetsScaleWithArea()
    {
        var game = new PocketSpaceGame(Config(), 1);
        game.StartRound(seed: 1, countdown: false);
        var baseTarget = game.ThreatTarget;
        var baseCap = game.MaxAsteroids;
        game.SetPlayfieldSize(600, 270);
        Assert.Equal((600, 270), (game.Width, game.Height));
        Assert.Equal(baseTarget * 1.25f, game.ThreatTarget, 3);
        Assert.Equal((int)MathF.Round(baseCap * 1.25f), game.MaxAsteroids);
        Assert.Equal(new Vector2(10, 260), game.Wrap(new Vector2(610, -10)));
        game.SetPlayfieldSize(360, 360); // same area as 480x270
        Assert.Equal(baseTarget, game.ThreatTarget, 3);
        Run(game, 120);
        Assert.All(game.Asteroids, a => Assert.True(a.Position.X < 360 && a.Position.Y < 360));
    }

    [Theory]
    [InlineData(360, 360)]
    [InlineData(600, 270)]
    [InlineData(270, 480)]
    public void ScreensLayOutInsideOddCanvases(int w, int h)
    {
        var game = InHub(5, w, h);
        var canvas = new Canvas(w, h);
        GameRenderer.Draw(game, canvas);
        Assert.InRange(game.BasePosition.X, 40, w - 40);
        Assert.All(game.WormholePositions, p => Assert.InRange(p.X, 20, w - 20));
        game.Pause();
        GameRenderer.Draw(game, canvas);
        for (var i = 0; i < game.PauseMenu.Items.Length; i++)
        {
            var r = game.PauseMenu.ItemRect(i);
            Assert.True(r.X >= 0 && r.Y >= 0 && r.X + r.W <= w && r.Y + r.H <= h);
        }
        game.Resume();
        LaunchFromWormhole(game);
        Run(game, 60 * 4);
        game.AddXp(1000); // opens the level-up cards
        GameRenderer.Draw(game, canvas);
        Assert.True(game.InteractButton.X + game.InteractButton.W <= w && game.InteractButton.Y + game.InteractButton.H <= h);
    }

    // ---------------------------------------------------------------- hold Interact to flee

    [Fact]
    public void HoldingInteractForFiveSecondsWarpsHomeBankingAllCargo()
    {
        var game = new PocketSpaceGame(Config(), 9);
        game.Config.Juice.HitStop.Max = 0; // measure five seconds of flight without random impact freezes
        game.StartRound(countdown: false);
        Run(game, 30);
        game.Cargo[1] += 9;
        game.Cargo[3] += 2;
        var hold = new InputState { Interact = true, Fire = true, Thrust = 1f, Turn = 0.3f }; // flying and shooting
        var steps = (int)MathF.Ceiling(game.Config.Difficulty.FleeHoldSeconds * 60);
        Run(game, steps - 2, hold);
        Assert.Equal(GamePhase.Playing, game.Phase);
        Assert.True(game.FleeCharging);
        Assert.InRange(game.FleeRemaining, 0.01f, 0.1f);
        Assert.True(game.Bullets.Count > 0 || game.Ship.Velocity.Length() > 0f); // moves and shoots while charging
        Run(game, 3, hold);

        Assert.Equal(GamePhase.RoundEnd, game.Phase);
        var r = game.LastResult!;
        Assert.Equal(RoundOutcome.ReturnedEarly, r.Outcome);
        Assert.Equal(r.Collected, r.Banked);
        Assert.True(r.Banked[1] >= 9 && r.Banked[3] >= 2);
        Assert.Equal(-1, r.ChestResource);
        Assert.Equal(r.Banked, game.Bank.Amounts);
        Run(game, (int)(game.Config.Difficulty.WarpOutSeconds * 60) + 2);
        Assert.Equal(GamePhase.Summary, game.Phase);
    }

    [Fact]
    public void ReleasingInteractCancelsTheFlee()
    {
        var game = new PocketSpaceGame(Config(), 9);
        game.StartRound(countdown: false);
        Run(game, 1); // the launch press must be released first
        Run(game, 4 * 60, new InputState { Interact = true });
        Assert.True(game.FleeProgress > 0.7f);
        Run(game, 1);
        Assert.False(game.FleeCharging);
        Run(game, 4 * 60, new InputState { Interact = true });
        Assert.Equal(GamePhase.Playing, game.Phase); // starts again from zero
    }

    [Fact]
    public void DestructionDuringWarpEndsTheRound()
    {
        var game = new PocketSpaceGame(Config(), 9);
        game.StartRound(countdown: false);
        var hold = new InputState { Interact = true };
        Run(game, 1);
        Run(game, 3 * 60, hold);
        Assert.True(game.FleeCharging);
        // Park a rock on the ship
        game.Ship.Invulnerable = 0f;
        var rock = game.Asteroids[0];
        rock.Position = game.Ship.Position;
        rock.BaseVelocity = rock.Velocity = Vector2.Zero;
        game.Step(hold, Dt);
        Assert.False(game.Ship.Alive);
        Assert.False(game.FleeCharging);
        Assert.Equal(GamePhase.RoundEnd, game.Phase);
        Assert.Equal(RoundOutcome.Died, game.LastResult!.Outcome);
    }

    [Fact]
    public void TheLaunchPressDoesNotStartAFleeCharge()
    {
        var game = InHub();
        game.ControlsHintEnabled = false; // (ControlsHintTests cover the held launch press against the hint)
        game.Ship.Position = game.WormholePositions[0];
        Run(game, 30, new InputState { Interact = true });
        Assert.True(game.Departing);
        Run(game, 60 * 7, new InputState { Interact = true }); // keep holding through warp + countdown + 2 s
        Assert.Equal(GamePhase.Playing, game.Phase);
        Assert.False(game.FleeCharging);
    }

    // ---------------------------------------------------------------- hub

    [Fact]
    public void HubRocksAreHarmlessAndBankIronDirectly()
    {
        var game = InHub();
        var hub = game.Config.Difficulty.Hub;
        Assert.InRange(game.Asteroids.Count, hub.RocksMin, hub.RocksMax);
        Assert.All(game.Asteroids, a => Assert.Equal(hub.RockType, a.Type.Id));
        var iron = game.Config.Resources.Resources.FindIndex(r => r.Id == "iron");
        var before = game.Bank.Amounts[iron];
        var hull = game.HullHp;

        // A rock sitting on the ship does nothing
        var rock = game.Asteroids[0];
        rock.Position = game.Ship.Position;
        rock.BaseVelocity = rock.Velocity = Vector2.Zero;
        Run(game, 60, god: false);
        Assert.True(game.Ship.Alive);
        Assert.Equal(GamePhase.Home, game.Phase);
        Assert.Equal(hull, game.HullHp);
        Assert.Contains(rock, game.Asteroids);

        // Shoot it to pieces (fire held, ship pointing at it), then sweep up the ore
        rock.Position = game.Ship.Position + game.Ship.Forward * 40f;
        var count = game.Asteroids.Count;
        for (var i = 0; i < 60 * 3 && game.Asteroids.Contains(rock); i++)
        {
            rock.Position = game.Ship.Position + game.Ship.Forward * 40f;
            game.Step(new InputState { Fire = true }, Dt);
        }
        Assert.DoesNotContain(rock, game.Asteroids);
        Assert.True(game.Asteroids.Count >= count); // split
        Assert.DoesNotContain(game.Pickups, p => p.Kind == PickupKind.Xp); // no XP in the hub
        foreach (var p in game.Pickups.ToList())
            game.Ship.Position = p.Position;
        for (var i = 0; i < 120 && game.Pickups.Count > 0; i++)
        {
            game.Ship.Position = game.Pickups[0].Position;
            game.Step(default, Dt);
        }
        Assert.True(game.Bank.Amounts[iron] > before); // banked straight into the inventory
        Assert.All(game.Cargo, c => Assert.Equal(0, c));
        Assert.Equal(1, game.Level);
        Assert.Equal(0, game.Xp);
        Assert.False(game.LevelUpOpen);
    }

    [Fact]
    public void HubRespawnsRocksSlowly()
    {
        var game = InHub();
        game.Asteroids.Clear();
        Run(game, 60 * 2);
        Assert.True(game.Asteroids.Count <= 1);
        Run(game, 60 * 60);
        Assert.InRange(game.Asteroids.Count, game.Config.Difficulty.Hub.RocksMin, game.Config.Difficulty.Hub.RocksMax);
    }

    [Fact]
    public void InteractNearTheWormholeStartsAFreshRound()
    {
        var game = InHub();
        // Mess up some state in the hub
        Run(game, 30, new InputState { Fire = true, Thrust = 1f });
        game.Ship.Position = new Vector2(240, 135); // the spawn point is clear of every Interact range
        game.Ship.Velocity = Vector2.Zero;
        Interact(game); // far from anything: nothing happens
        Assert.False(game.Departing);
        Assert.False(game.WorkshopOpen);

        LaunchFromWormhole(game);
        Assert.Equal(GamePhase.Countdown, game.Phase);
        Assert.Equal(game.Stats.Hull, game.HullHp);
        Assert.Equal(1, game.Level);
        Assert.Equal(0, game.Xp);
        Assert.All(game.Cargo, c => Assert.Equal(0, c));
        Assert.Equal(0f, game.RoundTime);
        Assert.Empty(game.Bullets);
        Assert.Empty(game.Pickups);
        Assert.True(game.Ship.Alive);
        Assert.Equal(new Vector2(game.Width / 2f, game.Height / 2f), game.Ship.Position);
        Assert.Single(game.Loadout.Weapons);
        Assert.True(game.Asteroids.Count > 0);
    }

    [Fact]
    public void HubPauseQuitsToTitle()
    {
        var game = InHub();
        game.Step(new InputState { Pause = true }, Dt);
        Assert.True(game.Paused);
        Assert.Equal(["RESUME", "STATS", "SETTINGS", "QUIT TO TITLE"], game.PauseMenu.Items);
        game.Step(new InputState { Vertical = -1f }, Dt); // wraps to the last item
        Run(game, 20);
        game.Step(new InputState { Fire = true }, Dt);
        Assert.Equal(GamePhase.Title, game.Phase);
    }
}
