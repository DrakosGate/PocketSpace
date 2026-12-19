using System.Text.Json.Nodes;

namespace PocketSpace.Game.Tests;

/// <summary>
/// The text size changes <see cref="PixelFont.Size"/>, which every layout reads, so these tests run on their own
/// (not alongside the other classes).
/// </summary>
[CollectionDefinition(nameof(TextSizeCollection), DisableParallelization = true)]
public sealed class TextSizeCollection;

/// <summary>First-zone controls hint, text size setting and controller rebinding.</summary>
[Collection(nameof(TextSizeCollection))]
public class ControlsSettingsTests : IDisposable
{
    private const float Dt = 1 / 60f;

    public void Dispose() => PixelFont.Size = TextSize.Normal;

    private static GameConfig Config() => GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));

    private static PocketSpaceGame NewGame(MemorySaveStorage storage, int width = 480, int height = 270)
    {
        var game = new PocketSpaceGame(Config(), 3) { Saves = new SaveSystem(storage) };
        game.LoadSave();
        game.SetPlayfieldSize(width, height);
        return game;
    }

    private static void Run(PocketSpaceGame game, int steps, InputState input = default)
    {
        for (var i = 0; i < steps; i++)
        {
            game.Ship.Invulnerable = 1f;
            game.Step(input, Dt);
        }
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

    private static void OpenSettings(PocketSpaceGame game)
    {
        game.Pause();
        Run(game, 30);
        game.Step(new InputState { Vertical = 1f }, Dt);
        game.Step(default, Dt);
        game.Step(new InputState { Vertical = 1f }, Dt); // SETTINGS
        Run(game, 20);
        game.Step(new InputState { Confirm = true }, Dt);
        Assert.Equal(HubPanel.Settings, game.Panel);
        game.Step(default, Dt);
    }

    private static void SelectSettingsRow(PocketSpaceGame game, SettingsRow row)
    {
        for (var i = 0; i < 20 && game.SettingsSelection != row; i++)
        {
            game.Step(new InputState { Vertical = 1f }, Dt);
            game.Step(default, Dt);
        }
        Assert.Equal(row, game.SettingsSelection);
    }

    private static InputState Tap(UiRect r) => new() { Tap = true, TapPosition = new(r.X + r.W / 2f, r.Y + r.H / 2f) };

    [Fact]
    public void ResetDefaultsToCancelAndIgnoresHeldConfirm()
    {
        var storage = new MemorySaveStorage();
        var g = NewGame(storage);
        ToHub(g);
        g.Bank.Deposit(0, 31);
        g.Upgrades["spareParts"] = 2;
        g.Save();
        OpenSettings(g);
        SelectSettingsRow(g, SettingsRow.ResetProgress);
        Run(g, 45, new InputState { Confirm = true });
        Assert.Equal(HubPanel.ResetProgress, g.Panel);
        Assert.Equal(0, g.ResetMenu.Selection);
        Run(g, 2);
        g.Step(new InputState { Confirm = true }, Dt);
        Assert.Equal(HubPanel.Settings, g.Panel);
        Assert.Equal(SettingsRow.ResetProgress, g.SettingsSelection);
        Run(g, 3);
        g.Step(new InputState { Confirm = true }, Dt);
        Run(g, 20);
        g.Step(new InputState { Back = true }, Dt);
        Assert.Equal(HubPanel.Settings, g.Panel);
        Assert.Equal(31, g.Bank.Amounts[0]);
        Assert.Equal(2, NewGame(storage).Upgrades["spareParts"]);
    }

    [Theory]
    [InlineData(286, 407, TextSize.Normal)]
    [InlineData(270, 270, TextSize.ExtraLarge)]
    [InlineData(480, 270, TextSize.Large)]
    public void TouchResetNeedsSeparateConfirmationAndStartsAFreshPocket(int width, int height, TextSize size)
    {
        var storage = new MemorySaveStorage();
        var g = NewGame(storage, width, height);
        g.Settings.TextSize = size;
        g.ApplyTextSize();
        ToHub(g);
        g.Settings.AutoFire = true;
        g.Settings.MusicMuted = true;
        g.Bank.ShipsUnlocked = 3;
        g.Bank.Deposit(0, 41);
        Assert.True(g.SelectShip("hauler"));
        g.Bank.Deposit(1, 18);
        g.Bank.Deposit(3, 45);
        g.Bank.Wearing["hauler"] = new() { ["hull"] = "paint" };
        g.Bank.WinsByShip["pocket"] = 2;
        g.Bank.RoundsPlayed = 5;
        g.Upgrades["spareParts"] = 3;
        g.Upgrades["startingCache"] = 3;
        g.NextRoundSeed = 1234;
        g.Save();
        storage.WriteAtomic(RunSnapshot.FileName, "old run");
        storage.WriteAtomic("Playtests/test.jsonl", "round");
        OpenSettings(g);
        g.TouchUi = true;
        g.Step(new InputState { DragY = -1000 }, Dt);
        var row = g.SettingsRowRect(SettingsRow.ResetProgress);
        Assert.True(row.W > 0);
        g.Step(Tap(row), Dt);
        Assert.Equal(HubPanel.ResetProgress, g.Panel);
        var reset = g.ResetMenu.ItemRect(1);
        var cancel = g.ResetMenu.ItemRect(0);
        Assert.True(cancel.Y >= 0 && reset.Y + reset.H <= height);
        Assert.True(reset.X >= 0 && reset.X + reset.W <= width);
        GameRenderer.Draw(g, new Canvas(width, height));
        g.Step(Tap(reset), Dt); // guard against an accidental double tap
        Assert.Equal(3, g.ShipsUnlocked);
        Run(g, 20);
        g.Step(Tap(cancel), Dt);
        Assert.Equal(HubPanel.Settings, g.Panel);
        Assert.Equal(row, g.SettingsRowRect(SettingsRow.ResetProgress));
        Assert.Equal(18, g.Bank.Amounts[1]);
        g.Step(Tap(row), Dt);
        Run(g, 20);
        g.Step(Tap(reset), Dt);
        Assert.Equal(GamePhase.Home, g.Phase);
        Assert.False(g.Paused);
        Assert.Null(g.NextRoundSeed);
        Assert.Equal("blaster", Assert.Single(g.Loadout.Weapons).Def.Id);
        Assert.False(storage.Exists(RunSnapshot.FileName));
        Assert.Equal("round", storage.Read("Playtests/test.jsonl"));
        void Fresh(PocketSpaceGame game)
        {
            Assert.Equal("pocket", game.CurrentShip.Id);
            Assert.Equal(1, game.ShipsUnlocked);
            Assert.Empty(game.Upgrades.All);
            Assert.Empty(game.Bank.Wearing);
            Assert.Empty(game.Bank.WinsByShip);
            Assert.Equal(0, game.Bank.RoundsPlayed);
            Assert.Equal(0, game.Bank.TotalOre);
            Assert.All(game.Bank.Amounts, n => Assert.Equal(0, n));
            Assert.True(game.Settings.AutoFire);
            Assert.True(game.Settings.MusicMuted);
            Assert.Equal(size, game.Settings.TextSize);
        }
        Fresh(g);
        Fresh(NewGame(storage));
        storage.WriteAtomic(SaveSystem.FileName, "broken");
        var backup = NewGame(storage);
        Assert.True(backup.Saves!.RecoveredFromBackup);
        Fresh(backup);
    }

    private sealed class UnwritableStorage : ISaveStorage
    {
        public string Location => "test";
        public string? Read(string name) => null;
        public bool Exists(string name) => false;
        public void WriteAtomic(string name, string text) => throw new IOException("no space");
        public void Copy(string from, string to) => throw new InvalidOperationException();
        public void Delete(string name) => throw new InvalidOperationException();
    }

    [Fact]
    public void IfTheNewSaveCannotBeWrittenTheOldProgressStaysActive()
    {
        var g = NewGame(new MemorySaveStorage());
        ToHub(g);
        g.Bank.Deposit(0, 52);
        g.Upgrades["spareParts"] = 1;
        g.Saves = new SaveSystem(new UnwritableStorage());
        OpenSettings(g);
        SelectSettingsRow(g, SettingsRow.ResetProgress);
        g.Step(new InputState { Confirm = true }, Dt);
        Run(g, 30);
        g.Step(new InputState { Vertical = 1 }, Dt);
        g.Step(default, Dt);
        g.Step(new InputState { Confirm = true }, Dt);
        Assert.Equal(HubPanel.ResetProgress, g.Panel);
        Assert.True(g.ResetFailed);
        Assert.Equal(0, g.ResetMenu.Selection);
        Assert.Equal(52, g.Bank.Amounts[0]);
        Assert.Equal(1, g.Upgrades["spareParts"]);
    }

    // ---------------------------------------------------------------- controls hint

    [Fact]
    public void HintHoldsTheCountdownAndTheHeldLaunchPressDoesNotHideIt()
    {
        var game = NewGame(new MemorySaveStorage());
        ToHub(game);
        game.Ship.Position = game.WormholePositions[0];
        // Hold Interact from the launch press through the warp: the hint opens and stays (not hidden for good)
        for (var i = 0; i < 60 * 5 && game.Phase == GamePhase.Home; i++)
            game.Step(new InputState { Interact = true }, Dt);
        Assert.Equal(GamePhase.Countdown, game.Phase);
        Assert.True(game.ControlsHintOpen);
        Run(game, 120, new InputState { Interact = true });
        Assert.True(game.ControlsHintOpen);
        Assert.Equal(game.Config.Difficulty.CountdownSeconds, game.CountdownRemaining, 3);
        Assert.NotEqual(true, game.Settings.HideControlsHint);
        Assert.False(game.FleeCharging);
    }

    [Fact]
    public void ConfirmDismissesOnceWithoutFiringAndItShowsAgainNextZone()
    {
        var game = NewGame(new MemorySaveStorage());
        ToHub(game);
        HubTests.LaunchFromWormhole(game, 0);
        Assert.True(game.ControlsHintOpen);
        Run(game, 30);
        // Dismiss with the shoot button (gamepad A is both Confirm and Shoot by default) and keep holding it
        var held = new InputState { Fire = true, Confirm = true };
        game.Step(held, Dt);
        Assert.False(game.ControlsHintOpen);
        Run(game, (int)(game.Config.Difficulty.CountdownSeconds * 60f) + 30, held);
        Assert.Equal(GamePhase.Playing, game.Phase);
        Assert.Empty(game.Bullets); // the dismissing press never fired
        Assert.NotEqual(true, game.Settings.HideControlsHint);

        // Home and out again: shown again
        game.ReturnEarly();
        for (var i = 0; i < 60 * 10 && game.Phase != GamePhase.Summary; i++)
            game.Step(default, Dt);
        for (var i = 0; i < 60 && game.Phase == GamePhase.Summary; i++)
        {
            game.Step(default, Dt);
            game.Step(new InputState { Fire = true }, Dt);
        }
        Assert.Equal(GamePhase.Home, game.Phase);
        HubTests.LaunchFromWormhole(game, 0);
        Assert.True(game.ControlsHintOpen);
    }

    [Fact]
    public void InteractHidesTheHintForGoodWithoutStartingAFleeCharge()
    {
        var storage = new MemorySaveStorage();
        var game = NewGame(storage);
        ToHub(game);
        HubTests.LaunchFromWormhole(game, 0);
        Run(game, 30);
        game.Step(new InputState { Interact = true }, Dt);
        Assert.False(game.ControlsHintOpen);
        Assert.True(game.Settings.HideControlsHint);
        Run(game, (int)(game.Config.Difficulty.CountdownSeconds * 60f) + 60, new InputState { Interact = true });
        Assert.Equal(GamePhase.Playing, game.Phase);
        Assert.False(game.FleeCharging); // held since the dismissing press: latched

        var reloaded = NewGame(storage);
        Assert.True(reloaded.Settings.HideControlsHint);
        Assert.False(reloaded.ControlsHintWanted);
    }

    [Fact]
    public void HintListsTheCurrentGamepadBindings()
    {
        var game = NewGame(new MemorySaveStorage());
        game.Settings.ControllerType = ControllerType.Xbox;
        game.ActiveDevice = InputDevice.Gamepad;
        game.Settings.Pad.Assign(PadAction.Shoot, PadButton.RT);
        game.Settings.Pad.Assign(PadAction.Leave, PadButton.LB);
        game.Settings.Pad.Assign(PadAction.Thrust, PadButton.RB);
        var lines = game.ControlsHintLines();
        Assert.Contains(("RT", "SHOOT"), lines);
        Assert.Contains(("HOLD LB", "Return to The Hold"), lines);
        Assert.Contains(("STICK UP OR RB", "THRUST"), lines);
        Assert.Contains("LB", game.ControlsHintFooter);
        game.ActiveDevice = InputDevice.Touch;
        Assert.Contains(("HOLD RIGHT SIDE", "SHOOT"), game.ControlsHintLines());
        game.ActiveDevice = InputDevice.Gamepad;
        Assert.Equal(lines, game.ControlsHintLines());
        game.ActiveDevice = InputDevice.Keyboard;
        Assert.Contains(("SPACE", "SHOOT"), game.ControlsHintLines());
    }

    [Theory]
    [InlineData(ControllerType.Nintendo, "B A Y X L R ZL ZR", "+", "-")]
    [InlineData(ControllerType.Psx, "× ○ □ △ L1 R1 L2 R2", "START", "SELECT")]
    [InlineData(ControllerType.Xbox, "A B X Y LB RB LT RT", "MENU", "VIEW")]
    public void ControllerLabelsFollowButtonPositions(ControllerType type, string buttons, string start, string select)
    {
        var game = NewGame(new MemorySaveStorage());
        game.ActiveDevice = InputDevice.Gamepad;
        game.Settings.ControllerType = type;
        var labels = game.PadLabels;
        Assert.Equal(buttons, string.Join(" ", PadBindings.Assignable.Select(b => labels[b])));
        Assert.Equal(start, labels.Start);
        Assert.Equal(select, labels.Select);
        Assert.Equal(labels[PadButton.A], labels.Confirm);
        Assert.Equal(labels[PadButton.B], labels.Back);
        Assert.Contains((labels.Confirm, "SHOOT"), game.ControlsHintLines());
        Assert.Contains(($"HOLD {labels[PadButton.LT]}", "TURN WITHOUT THRUST"), game.ControlsHintLines());
        Assert.Equal($"{labels.Confirm}  OK      {labels[PadButton.Y]}  NEVER SHOW AGAIN", game.ControlsHintFooter);
        Assert.Equal($"{labels.Confirm}/{labels[PadButton.RT]}", labels.Fire(game.PadBindings));

        game.PadBindings.Assign(PadAction.Leave, PadButton.RT);
        Assert.Equal(labels.Confirm, labels.Fire(game.PadBindings));
        game.PadBindings.Assign(PadAction.Leave, PadButton.A);
        Assert.Equal($"{labels.Confirm}  OK", game.ControlsHintFooter);
    }

    [Fact]
    public void ControllerTypeChangesPromptsAndPersistsWithoutRemapping()
    {
        var storage = new MemorySaveStorage();
        storage.WriteAtomic(SaveSystem.FileName, """{ "version": 1, "settings": { "padBindings": { "shoot": "x" } } }""");
        var game = NewGame(storage);
        game.ActiveDevice = InputDevice.Gamepad;
        ToHub(game);
        OpenSettings(game);
        SelectSettingsRow(game, SettingsRow.ControllerType);
        Assert.Equal(ControllerType.Nintendo, game.ControllerType);
        Assert.Contains(("Y", "SHOOT"), game.ControlsHintLines());

        game.Step(new InputState { Turn = -1f }, Dt);
        Assert.Equal(ControllerType.Xbox, game.ControllerType);
        Assert.Contains(("X", "SHOOT"), game.ControlsHintLines());
        game.Step(default, Dt);
        game.Step(new InputState { Turn = 1f }, Dt);
        Assert.Equal(ControllerType.Nintendo, game.ControllerType);
        game.Step(default, Dt);
        game.Step(new InputState { Confirm = true }, Dt);
        Assert.Equal(ControllerType.Psx, game.ControllerType);
        Assert.Contains(("□", "SHOOT"), game.ControlsHintLines());
        game.Step(new InputState { Back = true }, Dt);

        var reloaded = NewGame(storage);
        Assert.Equal(ControllerType.Psx, reloaded.ControllerType);
        Assert.Equal(PadButton.X, reloaded.PadBindings.Shoot);
        Assert.Equal(PadButton.Y, reloaded.PadBindings.Leave);
    }

    [Fact]
    public void PsxSymbolsRenderAtTheirMeasuredWidth()
    {
        var shapes = new HashSet<string>();
        foreach (var symbol in new[] { "×", "○", "□", "△" })
        {
            var canvas = new Canvas(5, 5);
            canvas.TextFixed(symbol, 0, 0, GameRenderer.TextColor);
            Assert.Contains(GameRenderer.TextColor, canvas.Pixels);
            Assert.True(shapes.Add(string.Join(",", canvas.Pixels)));
            Assert.Equal(5, PixelFont.MeasurePixels(symbol, 1));
        }
        Assert.Equal(30, PixelFont.MeasurePixels("×/○", 2)); // 5 + 3 + 5 columns and two gaps, doubled
    }

    // ---------------------------------------------------------------- bindings

    [Fact]
    public void AssigningAButtonInUseSwapsAndNeverLeavesShootOrLeaveUnbound()
    {
        var pad = new PadBindings();
        Assert.True(pad.Assign(PadAction.Shoot, PadButton.Y)); // Leave had Y: swap
        Assert.Equal(PadButton.Y, pad.Shoot);
        Assert.Equal(PadButton.A, pad.Leave);
        Assert.False(pad.Assign(PadAction.Thrust, PadButton.Y)); // Shoot would be left with Thrust's "none"
        Assert.Equal(PadButton.None, pad.Thrust);
        Assert.False(pad.Assign(PadAction.Leave, PadButton.None));
        Assert.True(pad.Assign(PadAction.Thrust, PadButton.LT));
        Assert.True(pad.Assign(PadAction.Shoot, PadButton.LT)); // swap: Thrust takes Y
        Assert.Equal(PadButton.Y, pad.Thrust);
        pad.Reset();
        Assert.True(pad.IsDefault);
    }

    [Fact]
    public void CyclingSkipsButtonsOtherActionsUse()
    {
        var pad = new PadBindings();
        var seen = new HashSet<PadButton>();
        for (var i = 0; i < 20; i++)
            seen.Add(pad.Cycle(PadAction.Thrust, 1));
        Assert.DoesNotContain(PadButton.A, seen);
        Assert.DoesNotContain(PadButton.Y, seen);
        Assert.Contains(PadButton.None, seen);
        Assert.Contains(PadButton.RT, seen);
        for (var i = 0; i < 20; i++)
            Assert.NotEqual(PadButton.None, pad.Cycle(PadAction.Shoot, -1));
    }

    [Fact]
    public void SettingsRoundTripThroughTheSave()
    {
        var storage = new MemorySaveStorage();
        var game = NewGame(storage);
        game.Settings.TextSize = TextSize.ExtraLarge;
        game.Settings.StickSize = StickSize.Large;
        game.Settings.PlayArea = PlayArea.Medium;
        game.Settings.HideControlsHint = true;
        game.Settings.Pad.Assign(PadAction.Shoot, PadButton.RB);
        game.Settings.Pad.Assign(PadAction.Thrust, PadButton.LT);
        Assert.True(game.Save());
        var settings = JsonNode.Parse(storage.Read(SaveSystem.FileName)!)!["settings"]!;
        Assert.Equal("extralarge", (string?)settings["textSize"]);
        Assert.Equal("large", (string?)settings["stickSize"]);
        Assert.Equal("medium", (string?)settings["playArea"]);
        Assert.Equal("rb", (string?)settings["padBindings"]!["shoot"]);

        var reloaded = NewGame(storage);
        Assert.Equal(TextSize.ExtraLarge, reloaded.TextSize);
        Assert.Equal(StickSize.Large, reloaded.StickSize);
        Assert.Equal(PlayArea.Medium, reloaded.PlayArea);
        Assert.True(reloaded.Settings.HideControlsHint);
        Assert.Equal(PadButton.RB, reloaded.PadBindings.Shoot);
        Assert.Equal(PadButton.LT, reloaded.PadBindings.Thrust);
        Assert.Equal(PadButton.Y, reloaded.PadBindings.Leave);

        // Back to the defaults: nothing written
        reloaded.Settings.Pad.Reset();
        reloaded.Save();
        Assert.Null(JsonNode.Parse(storage.Read(SaveSystem.FileName)!)!["settings"]!["padBindings"]);
    }

    [Fact]
    public void ConflictingSavedBindingsAreIgnored()
    {
        var storage = new MemorySaveStorage();
        storage.WriteAtomic(SaveSystem.FileName,
            """{ "version": 1, "settings": { "padBindings": { "shoot": "y", "leave": "y" }, "textSize": "huge", "stickSize": "huge", "playArea": "tiny", "controllerType": "99" } }""");
        var game = NewGame(storage);
        Assert.True(game.PadBindings.IsDefault);
        Assert.Equal(ControllerType.Nintendo, game.ControllerType);
        Assert.Equal(TextSize.Normal, game.TextSize);
        Assert.Equal(StickSize.Normal, game.StickSize);
        Assert.Equal(PlayArea.Full, game.PlayArea);
    }

    [Fact]
    public void PlayAreaKeepsTheThumbsRoomAlongTheLongSideAtTheSamePixelSize()
    {
        Assert.Equal(PlayMargins.None, PlayMargins.For(PlayArea.Full, 2002, 2849));

        // Portrait (an iPhone Duo, x7): the room goes under the game; the width and the pixel scale stay
        var portrait = PlayMargins.For(PlayArea.Medium, 2002, 2849);
        Assert.Equal((0f, 0f, 0f), (portrait.Left, portrait.Top, portrait.Right));
        Assert.Equal(0.2f, portrait.Bottom, 3);
        var full = Resolution.Choose(2002, 2849);
        var smaller = Resolution.Choose(2002, 2849, portrait);
        Assert.Equal(full.Scale, smaller.Scale);
        Assert.Equal(full.Width, smaller.Width);
        Assert.Equal(portrait.Region(2002, 2849).Height / full.Scale, smaller.Height);
        var box = Letterbox.Fit(2002, 2849, smaller.Width, smaller.Height, portrait);
        Assert.InRange(box.Y, 0, full.Scale); // at the top (less than a pixel of remainder), the room below it
        Assert.True(box.Y + box.Height <= 2849 * 0.8f + 1);

        // Landscape: split left and right, centred
        var landscape = PlayMargins.For(PlayArea.Small, 2849, 2002);
        Assert.Equal(0.15f, landscape.Left, 3);
        Assert.Equal(0.15f, landscape.Right, 3);
        var wide = Resolution.Choose(2849, 2002, landscape);
        Assert.Equal(Resolution.Choose(2849, 2002).Height, wide.Height); // the short side keeps its 270+ px
        var lbox = Letterbox.Fit(2849, 2002, wide.Width, wide.Height, landscape);
        Assert.InRange(lbox.X, (int)(2849 * 0.15f), (int)(2849 * 0.15f) + wide.Scale);
        Assert.InRange(2849 - (lbox.X + lbox.Width) - lbox.X, -wide.Scale, wide.Scale);
    }

    [Theory]
    [InlineData(480, 270)]
    [InlineData(286, 407)]
    public void FullCargoAndNextUnlockLeaveRoomForContinue(int width, int height)
    {
        var g = new PocketSpaceGame(Config(), 4);
        g.Settings.TextSize = TextSize.ExtraLarge;
        g.SetPlayfieldSize(width, height);
        g.StartRound(42, false, "calm");
        Array.Fill(g.Cargo, 99);
        typeof(PocketSpaceGame).GetMethod("EndRound", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(g, [RoundOutcome.Survived]);
        for (var i = 0; i < 240; i++)
            g.Step(default, Dt);
        Assert.Equal(GamePhase.Summary, g.Phase);
        var canvas = new Canvas(width, height);
        GameRenderer.Draw(g, canvas);
        Assert.Equal(TextSize.ExtraLarge, PixelFont.Size);
        var lastOre = g.Config.Resources.Resources[^1].ColorValue;
        var lastRow = Array.LastIndexOf(canvas.Pixels, lastOre);
        Assert.True(lastRow >= 0);
        // Below the final Ore and chest there must be space for both the Total and the prompt.
        Assert.True(lastRow / width + 2 * PixelFont.GlyphHeight * 2 + 8 < height);
        Assert.Contains(GameRenderer.TextColor, canvas.Pixels[(lastRow + 1)..]);
    }

    [Fact]
    public void AutoFireStopsAtTheHoldAndReturnsInTheBelt()
    {
        var game = NewGame(new MemorySaveStorage());
        game.Settings.AutoFire = true;
        game.StartRound(42, false, "calm");
        Assert.True(game.AutoFire);
        game.ReturnEarly();
        for (var i = 0; i < 300 && game.Phase == GamePhase.RoundEnd; i++)
            game.Step(default, Dt);
        for (var i = 0; i < 60 && game.Phase == GamePhase.Summary; i++)
        {
            game.Step(default, Dt);
            game.Step(new InputState { Fire = true }, Dt);
        }
        Assert.Equal(GamePhase.Home, game.Phase);
        Run(game, 120);
        Assert.False(game.AutoFire);
        Assert.Empty(game.Bullets);
        Run(game, 12, new InputState { Fire = true });
        Assert.NotEmpty(game.Bullets);
        game.StartRound(43, false, "calm");
        Assert.True(game.AutoFire);
    }

    [Fact]
    public void EveryLowercaseLetterHasItsOwnGlyphWithTheSameAdvance()
    {
        var upper = new Canvas(PixelFont.Advance, PixelFont.GlyphHeight);
        var lower = new Canvas(PixelFont.Advance, PixelFont.GlyphHeight);
        for (char c = 'a'; c <= 'z'; c++)
        {
            upper.Clear(0);
            lower.Clear(0);
            upper.TextFixed(c.ToString().ToUpperInvariant(), 0, 0, GameRenderer.TextColor);
            lower.TextFixed(c.ToString(), 0, 0, GameRenderer.TextColor);
            Assert.Contains(GameRenderer.TextColor, lower.Pixels);
            Assert.False(upper.Pixels.SequenceEqual(lower.Pixels), c.ToString());
        }
    }

    [Fact]
    public void AutoFireShootsWithoutHoldingFire()
    {
        var game = NewGame(new MemorySaveStorage());
        ToHub(game);
        Run(game, 240); // past the coast out of the hangar
        game.Bullets.Clear();
        Run(game, 60);
        Assert.Empty(game.Bullets); // off by default: nothing fires without Fire

        game.Settings.AutoFire = true;
        Run(game, 60);
        Assert.NotEmpty(game.Bullets);
    }

    [Fact]
    public void AutoFireSettingTogglesAndPersists()
    {
        var storage = new MemorySaveStorage();
        var game = NewGame(storage);
        ToHub(game);
        OpenSettings(game);
        SelectSettingsRow(game, SettingsRow.AutoFire);
        Assert.False(game.AutoFire);
        game.Step(new InputState { Confirm = true }, Dt);
        Assert.True(game.AutoFire);
        game.Save();
        Assert.Equal(true, (bool?)JsonNode.Parse(storage.Read(SaveSystem.FileName)!)!["settings"]!["autoFire"]);
        Assert.True(NewGame(storage).AutoFire);
    }

    [Fact]
    public void TheTouchAutoFireButtonSwitchesTheSettingAndSavesIt()
    {
        var storage = new MemorySaveStorage();
        var game = NewGame(storage);
        game.TouchUi = true;
        ToHub(game);
        Run(game, 10);
        Assert.True(game.InteractButtonVisible);
        game.Step(new InputState { AutoFireToggle = true }, Dt);
        Assert.True(game.AutoFire);
        Assert.True(NewGame(storage).AutoFire); // saved at once
        game.Step(new InputState { AutoFireToggle = true }, Dt);
        Assert.False(game.AutoFire);

        game.Pause(); // the button is hidden: a stray toggle does nothing
        game.Step(new InputState { AutoFireToggle = true }, Dt);
        Assert.False(game.AutoFire);
    }

    [Fact]
    public void PlayAreaSettingStepsDownToSeventyPercent()
    {
        var game = NewGame(new MemorySaveStorage());
        ToHub(game);
        OpenSettings(game);
        SelectSettingsRow(game, SettingsRow.PlayArea);
        Assert.Equal(PlayArea.Full, game.PlayArea);
        game.Step(new InputState { Turn = -1f }, Dt);
        Assert.Equal(PlayArea.Full, game.PlayArea); // stops at Full
        for (var i = 0; i < 5; i++)
        {
            game.Step(default, Dt);
            game.Step(new InputState { Turn = 1f }, Dt);
        }
        Assert.Equal(PlayArea.Small, game.PlayArea);
        Assert.Equal(0.7f, PlayMargins.Kept(game.PlayArea));
    }

    [Fact]
    public void GamepadRebindPanelListensForTheNextButton()
    {
        var game = NewGame(new MemorySaveStorage());
        game.ActiveDevice = InputDevice.Gamepad;
        ToHub(game);
        OpenSettings(game);
        SelectSettingsRow(game, SettingsRow.Buttons);
        game.Step(new InputState { Confirm = true }, Dt);
        Assert.Equal(HubPanel.Buttons, game.Panel);
        game.Step(default, Dt);

        // Thrust: A starts listening; the A press itself must be released first
        var a = new InputState { Confirm = true, PadButtons = PadBindings.Bit(PadButton.A) };
        game.Step(a, Dt);
        Assert.Equal(PadAction.Thrust, game.ListeningFor);
        game.Step(a, Dt);
        Assert.Equal(PadAction.Thrust, game.ListeningFor);
        game.Step(default, Dt);
        game.Step(new InputState { PadButtons = PadBindings.Bit(PadButton.RB) }, Dt);
        Assert.Null(game.ListeningFor);
        Assert.Equal(PadButton.RB, game.PadBindings.Thrust);

        // Shoot onto B (the menus' back button): binds, and doesn't close the panel
        game.Step(default, Dt);
        game.Step(new InputState { Vertical = 1f }, Dt);
        game.Step(default, Dt);
        Assert.Equal(ButtonsRow.Shoot, game.ButtonsSelection);
        game.Step(a, Dt);
        game.Step(default, Dt);
        game.Step(new InputState { Back = true, PadButtons = PadBindings.Bit(PadButton.B) }, Dt);
        Assert.Equal(PadButton.B, game.PadBindings.Shoot);
        Assert.Equal(HubPanel.Buttons, game.Panel);
        game.Step(default, Dt);

        // Leave onto RB swaps with Thrust
        game.Step(new InputState { Vertical = 1f }, Dt);
        game.Step(default, Dt);
        game.Step(a, Dt);
        game.Step(default, Dt);
        game.Step(new InputState { PadButtons = PadBindings.Bit(PadButton.RB) }, Dt);
        Assert.Equal(PadButton.RB, game.PadBindings.Leave);
        Assert.Equal(PadButton.Y, game.PadBindings.Thrust);

        // Reset to defaults, then B goes back to Settings (B is Shoot no more after the reset)
        game.Step(default, Dt);
        game.Step(new InputState { Vertical = 1f }, Dt);
        game.Step(default, Dt);
        Assert.Equal(ButtonsRow.Reset, game.ButtonsSelection);
        game.Step(a, Dt);
        Assert.True(game.PadBindings.IsDefault);
        game.Step(default, Dt);
        game.Step(new InputState { Back = true }, Dt);
        Assert.Equal(HubPanel.Settings, game.Panel);
        Assert.Equal(SettingsRow.Buttons, game.SettingsSelection);
    }

    [Fact]
    public void KeyboardCyclesBindingsWithLeftRight()
    {
        var game = NewGame(new MemorySaveStorage());
        game.ActiveDevice = InputDevice.Keyboard;
        ToHub(game);
        OpenSettings(game);
        SelectSettingsRow(game, SettingsRow.Buttons);
        game.Step(new InputState { Confirm = true }, Dt);
        game.Step(default, Dt);
        game.Step(new InputState { Turn = 1f }, Dt);
        Assert.NotEqual(PadButton.None, game.PadBindings.Thrust);
        Assert.Null(game.ListeningFor);
    }

    // ---------------------------------------------------------------- text size

    [Fact]
    public void TextSizeSettingStepsThroughThePresets()
    {
        var game = NewGame(new MemorySaveStorage());
        ToHub(game);
        OpenSettings(game);
        SelectSettingsRow(game, SettingsRow.TextSize);
        game.Step(new InputState { Turn = 1f }, Dt);
        Assert.Equal(TextSize.Large, game.TextSize);
        Assert.Equal(TextSize.Large, PixelFont.Size);
        game.Step(default, Dt);
        game.Step(new InputState { Turn = 1f }, Dt);
        game.Step(default, Dt);
        game.Step(new InputState { Turn = 1f }, Dt); // stops at the end
        Assert.Equal(TextSize.ExtraLarge, game.TextSize);
        Assert.Equal(2, PixelFont.Scaled(1, TextSize.Large));
        Assert.Equal(3, PixelFont.Scaled(1, TextSize.ExtraLarge));
        Assert.Equal(1, PixelFont.Scaled(1, TextSize.Small));
        Assert.Equal(2, PixelFont.Scaled(3, TextSize.Small));
    }

    [Fact]
    public void StickSizeSettingStepsThroughThePresets()
    {
        var game = NewGame(new MemorySaveStorage());
        ToHub(game);
        OpenSettings(game);
        SelectSettingsRow(game, SettingsRow.StickSize);
        Assert.Equal(StickSize.Normal, game.StickSize);
        game.Step(new InputState { Turn = 1f }, Dt);
        Assert.Equal(StickSize.Large, game.StickSize);
        game.Step(default, Dt);
        game.Step(new InputState { Turn = 1f }, Dt); // stops at the end
        Assert.Equal(StickSize.Large, game.StickSize);
        game.Step(default, Dt);
        game.Step(new InputState { Turn = -1f }, Dt);
        game.Step(default, Dt);
        game.Step(new InputState { Turn = -1f }, Dt);
        Assert.Equal(StickSize.Small, game.StickSize);
    }

    // ---------------------------------------------------------------- frame rate

    [Fact]
    public void DuoTouchStepsThroughAndSavesIPhoneRefreshRates()
    {
        var storage = new MemorySaveStorage();
        var g = NewGame(storage, 286, 407);
        g.DefaultFrameRate = 60;
        g.UseIPhoneFrameRates = true;
        ToHub(g);
        OpenSettings(g);
        g.ActiveDevice = InputDevice.Touch;
        var row = g.SettingsRowRect(SettingsRow.FrameRate);
        Assert.True(row.W > 0);
        void Tap(bool right, int expected)
        {
            g.Step(new() { Tap = true, TapPosition = new(row.X + (right ? row.W - 10 : 10), row.Y + row.H / 2) }, Dt);
            Assert.Equal(expected, g.FrameRate);
            g.Step(default, Dt);
            g.Save();
            var reloaded = NewGame(storage);
            reloaded.UseIPhoneFrameRates = true;
            Assert.Equal(expected, reloaded.FrameRate);
        }
        Tap(true, 80);
        Tap(true, 120);
        Tap(true, FrameRates.Max);
        foreach (var rate in new[] { 120, 80, 60, 48, 40, 30, 24, 20, 16, 15, 12, 10, 10 })
            Tap(false, rate);
    }

    [Fact]
    public void FrameRateSettingStepsFromThePlatformDefaultAndIsSaved()
    {
        var storage = new MemorySaveStorage();
        var game = NewGame(storage);
        game.DefaultFrameRate = 60;
        Assert.Equal(60, game.FrameRate);
        ToHub(game);
        OpenSettings(game);
        SelectSettingsRow(game, SettingsRow.FrameRate);
        game.Step(new InputState { Turn = 1f }, Dt);
        Assert.Equal(FrameRates.Max, game.FrameRate);
        game.Step(default, Dt);
        game.Step(new InputState { Turn = 1f }, Dt); // stops at MAX
        Assert.Equal(FrameRates.Max, game.FrameRate);
        game.Step(default, Dt);
        game.Step(new InputState { Turn = -1f }, Dt);
        game.Step(default, Dt);
        game.Step(new InputState { Turn = -1f }, Dt);
        Assert.Equal(30, game.FrameRate);
        game.Step(default, Dt);
        game.Step(new InputState { Confirm = true }, Dt); // fire steps up and wraps round
        Assert.Equal(60, game.FrameRate);

        game.Save();
        Assert.Equal(60, (int?)JsonNode.Parse(storage.Read(SaveSystem.FileName)!)!["settings"]!["frameRate"]);
        var reloaded = NewGame(storage);
        reloaded.DefaultFrameRate = FrameRates.Max;
        Assert.Equal(60, reloaded.FrameRate);
    }

    [Theory]
    [InlineData(FrameRates.Max, false, FrameRates.Max)]
    [InlineData(120, false, 120)]
    [InlineData(80, false, 80)]
    [InlineData(80, true, FrameRates.PowerSaving)]
    [InlineData(120, true, FrameRates.PowerSaving)]
    [InlineData(60, false, 60)]
    [InlineData(30, false, 30)]
    [InlineData(FrameRates.Max, true, FrameRates.PowerSaving)]
    [InlineData(60, true, FrameRates.PowerSaving)]
    [InlineData(30, true, 30)]
    [InlineData(20, true, 20)] // never raised above the player's choice
    public void PowerSavingHoldsTheFrameRateTo30(int setting, bool powerSaving, int expected) =>
        Assert.Equal(expected, FrameRates.Effective(setting, powerSaving));

    [Fact]
    public void UnknownSavedFrameRatesFallBackToTheDefault()
    {
        var storage = new MemorySaveStorage();
        storage.WriteAtomic(SaveSystem.FileName, """{ "version": 1, "settings": { "frameRate": 45 } }""");
        var game = NewGame(storage);
        Assert.Null(game.Settings.FrameRate);
    }

    public static IEnumerable<object[]> SizesAndCanvases() =>
        from size in Enum.GetValues<TextSize>()
        from canvas in new[] { (360, 360), (480, 270) }
        select new object[] { size, canvas.Item1, canvas.Item2 };

    [Theory]
    [MemberData(nameof(SizesAndCanvases))]
    public void ScreensLayOutAtEveryTextSize(TextSize size, int width, int height)
    {
        var game = NewGame(new MemorySaveStorage(), width, height);
        game.Settings.TextSize = size;
        game.ApplyTextSize();
        var canvas = new Canvas(width, height);
        void Draw() => GameRenderer.Draw(game, canvas);
        Draw(); // title
        ToHub(game);
        Draw();

        // Settings: every row reachable (scrolls into view), inside the canvas
        OpenSettings(game);
        var rows = game.SettingsRows.Count;
        for (var i = 0; i < rows; i++)
        {
            var layout = game.SettingsLayout;
            var r = game.SettingsRowRect(game.SettingsSelection);
            Assert.True(layout.IsVisible(game.SettingsRows.ToList().IndexOf(game.SettingsSelection)));
            Assert.True(r.X >= 0 && r.Y >= 0 && r.X + r.W <= width && r.Y + r.H <= height, $"{game.SettingsSelection} at {size}");
            Assert.True(layout.Top - layout.HeaderH >= 0 && layout.Bottom + layout.FooterH <= height);
            Assert.True(r.H >= PixelFont.Height() + 4, "row text fits the row");
            Draw();
            game.Step(new InputState { Vertical = 1f }, Dt);
            game.Step(default, Dt);
        }
        SelectSettingsRow(game, SettingsRow.Buttons);
        game.Step(new InputState { Confirm = true }, Dt);
        Assert.Equal(HubPanel.Buttons, game.Panel);
        Draw();

        // Menus: items inside the screen
        var menu = game.PauseMenu;
        for (var i = 0; i < menu.Items.Length; i++)
        {
            var r = menu.ItemRect(i);
            Assert.True(r.X >= 0 && r.Y >= 0 && r.X + r.W <= width && r.Y + r.H <= height);
            Assert.True(PixelFont.Measure(menu.Items[i], 2) <= r.W || PixelFont.MeasurePixels(menu.Items[i], 1) <= r.W);
        }

        // A round: the hint, the HUD, level-up cards, the pause screen and the summary
        game = NewGame(new MemorySaveStorage(), width, height);
        game.Settings.TextSize = size;
        ToHub(game);
        HubTests.LaunchFromWormhole(game, 0);
        Assert.True(game.ControlsHintOpen);
        var box = game.ControlsHintBox;
        Assert.True(box.X >= 0 && box.Y >= 0 && box.X + box.W <= width && box.Y + box.H <= height);
        Draw();
        Run(game, 30);
        game.Step(new InputState { Confirm = true }, Dt);
        Run(game, (int)(game.Config.Difficulty.CountdownSeconds * 60f) + 10);
        Draw();
        game.AddXp(game.XpToNext);
        Run(game, 90);
        Assert.True(game.LevelUpOpen);
        Draw();
        game.ChooseCard(0);
        Run(game, 30);
        game.Pause();
        Draw();
        game.Resume();
        game.ReturnEarly();
        for (var i = 0; i < 60 * 10 && game.Phase != GamePhase.Summary; i++)
            game.Step(default, Dt);
        Run(game, 120);
        Draw();
    }
}
