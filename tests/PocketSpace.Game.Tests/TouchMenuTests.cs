using System.Numerics;

namespace PocketSpace.Game.Tests;

/// <summary>
/// Touch-only play: the stick and fire exist only while the ship is flying; menus, panels and the level-up cards are
/// tapped (on release) and dragged, never steered.
/// </summary>
[Collection(nameof(TextSizeCollection))]
public class TouchMenuTests
{
    private const float Dt = 1 / 60f;
    private const int Width = 480;
    private static readonly Vector2 Left = new(60, 200);
    private static readonly Vector2 Right = new(400, 150);

    private static GameConfig Config() => GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));

    // ---------------------------------------------------------------- TouchInput

    [Fact]
    public void OutsideFlightAFingerNeitherSteersNorFires()
    {
        var touch = new TouchInput { Flight = false };
        touch.FingerDown(1, Left, Width, null);
        touch.FingerMove(1, Left + new Vector2(28, 0));
        touch.FingerDown(2, Right, Width, null);
        var s = touch.Read();
        Assert.False(touch.StickActive);
        Assert.Equal(0f, s.Turn);
        Assert.Equal(Vector2.Zero, s.Move);
        Assert.False(s.Fire);
        Assert.False(s.FieldTap);
        Assert.True(s.Pointer);
    }

    [Fact]
    public void AMenuTapLandsOnReleaseAndADragTapsNothing()
    {
        var touch = new TouchInput { Flight = false };
        touch.FingerDown(1, Right, Width, null);
        Assert.False(touch.Read().Tap); // not on touch-down
        touch.FingerMove(1, Right + new Vector2(2, 3)); // within the slop: still a tap
        touch.FingerUp(1);
        var s = touch.Read();
        Assert.True(s.Tap);
        Assert.Equal(Right, s.TapPosition); // where it went down
        touch.ConsumeTap();

        // A drag scrolls and taps nothing
        touch.FingerDown(2, Right, Width, null);
        touch.FingerMove(2, Right + new Vector2(0, -20));
        Assert.Equal(-20f, touch.Read().DragY);
        touch.ConsumeTap();
        touch.FingerMove(2, Right + new Vector2(0, -30));
        Assert.Equal(-10f, touch.Read().DragY);
        touch.FingerUp(2);
        Assert.False(touch.Read().Tap);
    }

    [Fact]
    public void FingersDownWhenFlightChangesAreIgnoredUntilLifted()
    {
        var touch = new TouchInput();
        touch.FingerDown(1, Left, Width, null); // the stick
        touch.FingerDown(2, Right, Width, null); // fire
        Assert.True(touch.Read().Fire);
        touch.ConsumeTap();

        // The level-up cards open: the held stick and fire let go, and lifting them later taps no card
        touch.Flight = false;
        Assert.False(touch.StickActive);
        Assert.False(touch.Read().Fire);
        touch.FingerUp(1);
        touch.FingerUp(2);
        Assert.False(touch.Read().Tap);

        // A finger on a menu when flight resumes neither fires nor taps
        touch.FingerDown(3, Right, Width, null);
        touch.Flight = true;
        touch.FingerUp(3);
        var s = touch.Read();
        Assert.False(s.Tap || s.Fire);
    }

    [Fact]
    public void StickSizeSetsHowFarTheFingerMovesForFullDeflection()
    {
        Assert.Equal(22f, TouchInput.RadiusFor(StickSize.Small));
        Assert.Equal(28f, TouchInput.RadiusFor(StickSize.Normal));
        Assert.Equal(36f, TouchInput.RadiusFor(StickSize.Large));
        Assert.True(TouchInput.RadiusFor(StickSize.Large) * 2 < 270 / 2); // fits a 270 px short side with room to spare

        var touch = new TouchInput { StickRadius = TouchInput.RadiusFor(StickSize.Large) };
        touch.FingerDown(1, Left, Width, null);
        touch.FingerMove(1, Left + new Vector2(18f, 0f)); // half of Large
        Assert.Equal(0.5f, touch.Read().Turn, 3);

        touch.StickRadius = TouchInput.RadiusFor(StickSize.Small);
        touch.FingerMove(1, Left + new Vector2(22f, 0f)); // all of Small
        Assert.Equal(1f, touch.Read().Turn, 3);
    }

    // ---------------------------------------------------------------- the game

    private static PocketSpaceGame ToHub()
    {
        var game = new PocketSpaceGame(Config(), 3) { Saves = new SaveSystem(new MemorySaveStorage()) };
        game.LoadSave();
        game.SetPlayfieldSize(Width, 270);
        game.TouchUi = true;
        game.ActiveDevice = InputDevice.Touch;
        for (var i = 0; i < 30 && game.Phase == GamePhase.Title; i++)
        {
            game.Step(default, Dt);
            game.Step(new InputState { Tap = true }, Dt);
        }
        Assert.Equal(GamePhase.Home, game.Phase);
        return game;
    }

    private static void Run(PocketSpaceGame game, int steps)
    {
        for (var i = 0; i < steps; i++)
            game.Step(default, Dt);
    }

    private static void Tap(PocketSpaceGame game, UiRect r) =>
        game.Step(new InputState { Tap = true, TapPosition = new Vector2(r.X + r.W / 2f, r.Y + r.H / 2f) }, Dt);

    [Fact]
    public void FlightControlsOnlyWhileTheShipIsFlying()
    {
        var game = ToHub();
        Run(game, 10);
        Assert.True(game.FlightControls);
        game.Pause();
        Assert.False(game.FlightControls);
        game.Resume();
        Assert.True(game.FlightControls);

        game.StartRound(seed: 1, countdown: true);
        Assert.True(game.FlightControls); // the countdown: the ship can turn
        game.StartRound(seed: 1, countdown: false);
        Assert.True(game.FlightControls);
        game.AddXp(game.XpToNext);
        Assert.True(game.LevelUpOpen);
        Assert.False(game.FlightControls);
    }

    [Fact]
    public void SettingsScrollsByDragAndBackIsReachableByTouch()
    {
        var game = ToHub();
        Run(game, 30);
        game.Pause();
        Run(game, 60);
        Tap(game, game.PauseMenu.ItemRect(2));
        Run(game, 30);
        Assert.Equal(HubPanel.Settings, game.Panel);
        var layout = game.SettingsLayout;
        Assert.True(layout.MoreBelow); // 270 high: the list doesn't fit
        Assert.Equal(0, game.SettingsRowRect(SettingsRow.Back).W);

        // Drag up a long way: the last rows scroll into view, the selection doesn't matter
        for (var i = 0; i < 10; i++)
            game.Step(new InputState { DragY = -20f }, Dt);
        var back = game.SettingsRowRect(SettingsRow.Back);
        Assert.True(back.W > 0);
        Assert.Equal(SettingsRow.Master, game.SettingsSelection);
        Tap(game, back);
        Assert.Equal(HubPanel.None, game.Panel);
    }

    [Fact]
    public void LevelUpCardsAreTappedAndRerolledByTouch()
    {
        var game = ToHub();
        game.Upgrades["levelUpReroll"] = 1;
        game.StartRound(seed: 1, countdown: false);
        game.AddXp(game.XpToNext);
        for (var i = 0; i < 300 && !game.CardsReady; i++)
            game.Step(default, Dt);
        Assert.True(game.CardsReady);
        Run(game, 60); // past the input guard
        var canvas = new Canvas(Width, 270);
        GameRenderer.Draw(game, canvas); // lays out the cards and the REROLL button as drawn
        Assert.Equal(game.Cards!.Count, game.CardRects.Count);
        Assert.False(game.InteractButtonVisible); // the cards have their own buttons

        // The pause button still works over the cards
        Tap(game, game.PauseButton);
        Assert.True(game.Paused);
        game.Resume();
        Run(game, 60);

        // REROLL is a button on the card screen
        Assert.True(game.RerollButton.W > 0);
        var hand = game.Cards!.ToList();
        Tap(game, game.RerollButton);
        Assert.Equal(0, game.RerollsLeft);
        Assert.NotSame(hand, game.Cards);
        for (var i = 0; i < 300 && !game.CardsReady; i++)
            game.Step(default, Dt);
        Run(game, 60); // the new hand's input guard
        GameRenderer.Draw(game, canvas);
        Assert.Equal(0, game.RerollButton.W); // none left: no button

        // Tap a card (even the one highlighted when the hand opened): it's selected, not taken; tap it again: taken
        Assert.Equal(1, game.CardSelection);
        Tap(game, game.CardRects[1]);
        Assert.Equal(1, game.CardSelection);
        Assert.True(game.LevelUpOpen);
        Run(game, 2);
        Tap(game, game.CardRects[1]);
        Assert.False(game.LevelUpOpen);
        Assert.NotNull(game.LastPicked);
    }
}
