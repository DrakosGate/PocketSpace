using System.Numerics;

namespace PocketSpace.Game.Tests;

/// <summary>Second-screen (split) mode: the setting, UI layout on the second canvas, its HUD layout and touch routing.</summary>
[Collection(nameof(TextSizeCollection))]
public class SecondScreenTests : IDisposable
{
    private const float Dt = 1 / 60f;
    private const int UiW = 310, UiH = 270; // the AYN Thor's 1240x1080 lower screen at x4

    public void Dispose() => PixelFont.Size = TextSize.Normal;

    private static GameConfig Config() => GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));

    private static PocketSpaceGame NewGame(MemorySaveStorage? storage = null)
    {
        var game = new PocketSpaceGame(Config(), 3) { Saves = new SaveSystem(storage ?? new MemorySaveStorage()) };
        game.LoadSave();
        game.SetPlayfieldSize(480, 270);
        game.ControlsHintEnabled = false;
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

    private static void Run(PocketSpaceGame game, int steps, InputState input = default)
    {
        for (var i = 0; i < steps; i++)
        {
            game.Ship.Invulnerable = 1f;
            game.Step(input, Dt);
        }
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

    [Fact]
    public void SettingIsOffByDefaultAndSurvivesASaveRoundTrip()
    {
        var storage = new MemorySaveStorage();
        var game = NewGame(storage);
        Assert.False(game.SecondScreenEnabled);
        Assert.False(game.WantsSecondScreen);
        game.SecondScreenAvailable = true;
        Assert.False(game.WantsSecondScreen); // available but off

        game.Settings.SecondScreen = true;
        Assert.True(game.Save());
        Assert.Contains("\"secondScreen\": true", storage.Read(SaveSystem.FileName));
        var again = NewGame(storage);
        Assert.True(again.SecondScreenEnabled);
        Assert.False(again.WantsSecondScreen); // no display reported yet
        again.SecondScreenAvailable = true;
        Assert.True(again.WantsSecondScreen);

        // Closing the desktop window turns it off (saved)
        again.DisableSecondScreen();
        Assert.False(NewGame(storage).SecondScreenEnabled);
    }

    [Fact]
    public void SettingsRowShowsOnlyWithASecondDisplayAndToggles()
    {
        var game = NewGame();
        ToHub(game);
        Assert.DoesNotContain(SettingsRow.SecondScreen, game.SettingsRows);
        game.SecondScreenAvailable = true;
        Assert.Contains(SettingsRow.SecondScreen, game.SettingsRows);
        Assert.Equal(Enum.GetValues<SettingsRow>().Length - 1, game.SettingsRows.Count); // all but HAPTICS (no haptics here)

        OpenSettings(game);
        for (var i = 0; i < 20 && game.SettingsSelection != SettingsRow.SecondScreen; i++)
        {
            game.Step(new InputState { Vertical = 1f }, Dt);
            game.Step(default, Dt);
        }
        Assert.Equal(SettingsRow.SecondScreen, game.SettingsSelection);
        game.Step(new InputState { Confirm = true }, Dt);
        Assert.True(game.SecondScreenEnabled);
        Assert.True(game.WantsSecondScreen);

        // The display goes away while the row is selected: it disappears and the selection moves to a visible row
        game.SecondScreenAvailable = false;
        game.Step(default, Dt);
        Assert.DoesNotContain(SettingsRow.SecondScreen, game.SettingsRows);
        Assert.Contains(game.SettingsSelection, game.SettingsRows);
        Assert.False(game.WantsSecondScreen);
        Assert.True(game.SecondScreenEnabled); // the setting stays for when it comes back
        Assert.NotEqual(default, game.SettingsRowRect(game.SettingsSelection));
    }

    [Theory]
    [InlineData(TextSize.Small)]
    [InlineData(TextSize.Normal)]
    [InlineData(TextSize.Large)]
    [InlineData(TextSize.ExtraLarge)]
    public void SplitModeLaysTheUiOutOnTheSecondCanvas(TextSize size)
    {
        var game = NewGame();
        game.Settings.TextSize = size;
        game.ApplyTextSize();
        game.SecondScreenAvailable = true;
        ToHub(game);
        Assert.True(game.SetSplitScreen((UiW, UiH)));
        Assert.False(game.SetSplitScreen((UiW, UiH))); // no change
        Assert.True(game.SplitScreen);
        Assert.Equal((480, 270), (game.Width, game.Height)); // the playfield keeps the main canvas
        Assert.Equal((UiW, UiH), (game.UiWidth, game.UiHeight));
        Assert.Equal(SafeInsets.None, game.UiSafe);

        // Menus, panels and the hint fit the second canvas
        game.Safe = new SafeInsets(10, 10, 10, 10); // the main screen's insets don't apply to it
        game.Pause();
        for (var i = 0; i < game.PauseMenu.Items.Length; i++)
            AssertInside(game.PauseMenu.ItemRect(i), UiW, UiH);
        OpenSettings(game);
        foreach (var row in game.SettingsRows.ToList())
        {
            game.Step(new InputState { Vertical = 1f }, Dt);
            game.Step(default, Dt);
            AssertInside(game.SettingsRowRect(game.SettingsSelection), UiW, UiH);
        }
        var l = game.WorkshopLayout;
        Assert.Equal((UiW, UiH), (l.CanvasWidth, l.CanvasHeight));
        Assert.True(l.Left >= 0 && l.Left + l.Width <= UiW);
        AssertInside(l.Buy, UiW, UiH);
        AssertInside(game.ControlsHintBox, UiW, UiH);

        // Both screens draw in every phase without throwing
        var main = new Canvas(480, 270);
        var ui = new Canvas(UiW, UiH);
        GameRenderer.Draw(game, main);
        SecondScreenRenderer.Draw(game, ui);

        // Back to single-screen: the UI follows the playfield again
        Assert.True(game.SetSplitScreen(null));
        Assert.Equal((480, 270), (game.UiWidth, game.UiHeight));
        Assert.Equal(480, game.PauseMenu.ScreenWidth);
        PixelFont.Size = TextSize.Normal;
    }

    [Theory]
    [InlineData(TextSize.Small)]
    [InlineData(TextSize.Normal)]
    [InlineData(TextSize.Large)]
    [InlineData(TextSize.ExtraLarge)]
    public void RoundHudLayoutFitsTheSecondCanvas(TextSize size)
    {
        PixelFont.Size = size;
        foreach (var (w, h) in new[] { (UiW, UiH), (270, 310), (480, 270) })
        foreach (var boss in new[] { false, true })
        {
            var l = SecondScreenLayout.For(w, h, resources: 6, weapons: 6, passives: 6, hasMods: true, boss);
            Assert.True(l.XpBarY > l.HeaderY && l.StatusY > l.XpBarY && l.CargoTitleY > l.StatusY);
            for (var i = 0; i < 6; i++)
                AssertInside(l.Cargo(i), w, l.LoadoutTitleY);
            for (var i = 0; i < 6; i++)
                AssertInside(l.Item(0, i), w / 2 + 3, l.ModsY);
            for (var i = 0; i < 6; i++)
            {
                var r = l.Item(1, i);
                Assert.True(r.X >= w / 2 - 3 && r.X + r.W <= w && r.Y + r.H <= l.ModsY, $"passive {i} at {size} {w}x{h}");
            }
            for (var i = 0; i < 5; i++)
                AssertInside(l.Mod(i, 5), w, h);
            if (size <= TextSize.Normal)
            {
                Assert.True(l.ItemNames, $"names fit at {size} {w}x{h}");
                Assert.True(l.ModsY + l.ItemH <= l.BossY, $"mods clear the boss bar at {size} {w}x{h}");
            }
        }
    }

    [Fact]
    public void SplitTouchRoutesMainScreenToTheFieldAndSecondScreenToTheUi()
    {
        var modes = new InputModeSwitch(InputDevice.Touch);
        modes.Touch.SplitUi = true;
        // Main screen right side: fires and can hit the pause button, but never taps or points at the UI
        modes.FingerDown(1, new Vector2(400, 100), 480, null);
        var s = modes.ReadTouch();
        Assert.True(s.Fire && s.FieldTap && !s.Tap && !s.Pointer);
        Assert.Equal(new Vector2(400, 100), s.FieldTapPosition);
        modes.Touch.ConsumeTap();
        modes.FingerUp(1);
        // Second screen: a UI pointer, and a tap when it lifts; no fire or stick
        modes.UiFingerDown(2, new Vector2(50, 60));
        s = modes.ReadTouch();
        Assert.True(s.Pointer && !s.Tap && !s.Fire && !s.FieldTap && s.Move == Vector2.Zero);
        modes.UiFingerUp(2);
        s = modes.ReadTouch();
        Assert.True(s.Tap && !s.Pointer);
        Assert.Equal(new Vector2(50, 60), s.TapPosition);

        // Single-screen menus (not flying): a main-screen touch is a UI pointer that taps on release, never fire
        modes.Touch.SplitUi = false;
        modes.Touch.Flight = false;
        modes.Touch.ConsumeTap();
        modes.FingerDown(3, new Vector2(400, 100), 480, null);
        s = modes.ReadTouch();
        Assert.True(s.Pointer && !s.Tap && !s.Fire && !s.FieldTap);
        modes.FingerUp(3);
        Assert.True(modes.ReadTouch().Tap);
    }

    [Fact]
    public void FirstSecondScreenTouchPointsAndTapsOnRelease()
    {
        var modes = new InputModeSwitch(InputDevice.Gamepad);
        modes.Touch.SplitUi = true;
        modes.UiFingerDown(1, new Vector2(10, 10));
        Assert.True(modes.TouchMode);
        Assert.True(modes.ReadTouch().Pointer);
        Assert.False(modes.ReadTouch().Tap);
        modes.UiFingerUp(1);
        Assert.True(modes.ReadTouch().Tap);
        Assert.Equal(new Vector2(10, 10), modes.ReadTouch().TapPosition);
        modes.Touch.ConsumeTap();
        Assert.False(modes.ReadTouch().Tap);
    }

    [Fact]
    public void CancelledSecondScreenTapAndInterruptedDragNeverSelect()
    {
        var modes = new InputModeSwitch(InputDevice.Gamepad);
        modes.Touch.SplitUi = true;
        modes.UiFingerDown(1, new(10, 10));
        modes.Touch.UiFingerCancel(1);
        Assert.Equal(default, modes.ReadTouch());
        modes.UiFingerDown(2, new(20, 20));
        modes.UiFingerMove(2, new(20, 60));
        modes.ControllerInput(InputDevice.Gamepad);
        modes.UiFingerUp(2);
        Assert.Equal(default, modes.Touch.Read());
    }

    [Fact]
    public void InSplitModeACardTapSelectsThenPicks()
    {
        var game = NewGame();
        game.StartRound(countdown: false);
        game.Step(default, Dt);
        game.SetSplitScreen((UiW, UiH));
        game.AddXp(game.XpToNext);
        Assert.True(game.LevelUpOpen);
        var ui = new Canvas(UiW, UiH);
        for (var i = 0; i < 240 && !game.CardsReady; i++)
            game.Step(default, Dt);
        Assert.True(game.CardsReady);
        Run(game, 30); // past the input guard
        SecondScreenRenderer.Draw(game, ui);
        var cards = game.Cards!.Count;
        Assert.Equal(cards, game.CardRects.Count);
        foreach (var r in game.CardRects)
            AssertInside(r, UiW, UiH);

        // A main-screen tap (field) doesn't pick; a tap on another card selects it, a second tap picks it
        game.Step(new InputState { FieldTap = true, FieldTapPosition = new Vector2(240, 135) }, Dt);
        Assert.True(game.LevelUpOpen);
        var target = game.CardSelection == 0 ? cards - 1 : 0;
        var rect = game.CardRects[target];
        var tap = new Vector2(rect.X + rect.W / 2, rect.Y + rect.H / 2);
        game.Step(new InputState { Tap = true, TapPosition = tap }, Dt);
        Assert.True(game.LevelUpOpen);
        Assert.Equal(target, game.CardSelection);
        var picked = game.Cards![target];
        game.Step(new InputState { Tap = true, TapPosition = tap }, Dt);
        Assert.Same(picked, game.LastPicked);
    }

    [Fact]
    public void WithTouchNoCardIsHighlightedUntilOneIsTapped()
    {
        var game = NewGame();
        game.StartRound(countdown: false);
        game.Step(default, Dt);
        game.AddXp(game.XpToNext);
        for (var i = 0; i < 240 && !game.CardsReady; i++)
            game.Step(default, Dt);
        Run(game, 30); // past the input guard
        var cards = game.Cards!.Count;
        Assert.True(game.CardHighlighted(game.CardSelection)); // a controller has a highlight to move

        game.TouchUi = true;
        GameRenderer.Draw(game, new Canvas(480, 270));
        for (var i = 0; i < cards; i++)
            Assert.False(game.CardHighlighted(i)); // nothing looks picked yet

        // The middle card (where a controller's highlight starts) takes a tap to select and one to pick, like the rest
        var middle = game.CardSelection;
        var rect = game.CardRects[middle];
        var tap = new Vector2(rect.X + rect.W / 2, rect.Y + rect.H / 2);
        game.Step(new InputState { Tap = true, TapPosition = tap }, Dt);
        Assert.True(game.LevelUpOpen);
        Assert.True(game.CardHighlighted(middle));
        var picked = game.Cards![middle];
        game.Step(new InputState { Tap = true, TapPosition = tap }, Dt);
        Assert.Same(picked, game.LastPicked);
    }

    [Fact]
    public void SplitMainScreenDrawsNoHudAndTheSecondScreenDoes()
    {
        var game = NewGame();
        game.StartRound(countdown: false);
        Run(game, 240); // past the arrival flash and GO!
        game.Asteroids.Clear();
        game.Pickups.Clear();
        game.Particles.Clear();
        var single = new Canvas(480, 270);
        GameRenderer.Draw(game, single);
        game.SetSplitScreen((UiW, UiH));
        var main = new Canvas(480, 270);
        GameRenderer.Draw(game, main);
        var ui = new Canvas(UiW, UiH);
        SecondScreenRenderer.Draw(game, ui);

        // The single-screen HUD's XP bar (a 90 px panel-coloured strip, top-left); split mode leaves it to the second screen
        var barY = 6 + PixelFont.Height() + 2; // GameRenderer.XpBarY
        Assert.True(Lit(single, 6, barY, 90, 3) > 200, $"{game.LevelUpOpen} {Lit(single, 6, barY, 90, 3)}");
        Assert.True(Lit(main, 6, barY, 90, 3) < 20, $"main {Lit(main, 6, barY, 90, 3)} single {Lit(single, 6, barY, 90, 3)} {game.Phase}");
        Assert.True(Lit(ui, 0, 0, UiW, 60) > 50);
        // OLED: the second screen's background is true black
        Assert.Equal(0u, ui.Pixels[(UiH - 2) * UiW + UiW / 2] & 0x00FFFFFFu);
    }

    private static int Count(Canvas c, int x0, int y0, int w, int h, uint color)
    {
        var n = 0;
        for (var y = y0; y < y0 + h; y++)
        for (var x = x0; x < x0 + w; x++)
            if (c.Pixels[y * c.Width + x] == color)
                n++;
        return n;
    }

    private static int Lit(Canvas c, int x0, int y0, int w, int h)
    {
        var n = 0;
        for (var y = y0; y < y0 + h; y++)
        for (var x = x0; x < x0 + w; x++)
            if ((c.Pixels[y * c.Width + x] & 0x00FFFFFFu) != 0)
                n++;
        return n;
    }

    private static void AssertInside(UiRect r, int w, int h) =>
        Assert.True(r.W > 0 && r.H > 0 && r.X >= 0 && r.Y >= 0 && r.X + r.W <= w && r.Y + r.H <= h, $"{r} outside {w}x{h}");
}
