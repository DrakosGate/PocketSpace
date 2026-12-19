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

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    public void BrakeAllowsAimingAndFiringWithNormalCoasting(float speed)
    {
        var game = new PocketSpaceGame(Config(), 42) { TouchUi = true };
        game.Settings.Controls = ControlScheme.Directional;
        game.StartRound(42, false, "calm");
        var coasting = new PocketSpaceGame(Config(), 42);
        coasting.StartRound(42, false, "calm");
        game.Ship.Velocity = coasting.Ship.Velocity = new(speed, 0);
        var angle = game.Ship.Angle;
        var touch = new TouchInput();
        var button = game.BrakeButton;
        touch.FingerDown(1, new(button.X + 5, button.Y + 5), Width, null, brakeButton: button);
        Assert.False(touch.Read().Fire || touch.Read().FieldTap);
        touch.FingerDown(2, Left, Width, null);
        touch.FingerMove(2, Left + new Vector2(28, 28));
        touch.FingerDown(3, Right, Width, null);
        Assert.True(touch.Read().Fire && touch.Read().Brake);
        for (int i = 0; i < 20; i++)
        {
            coasting.Step(default, Dt);
            game.Step(touch.Read(), Dt);
            Assert.False(game.Ship.Thrusting);
            Assert.Equal(coasting.Ship.Velocity, game.Ship.Velocity);
            Assert.Equal(coasting.Ship.Position, game.Ship.Position);
        }
        Assert.NotEqual(angle, game.Ship.Angle);
        if (speed > 0)
            Assert.True(game.Ship.Velocity.X > 0);
        touch.FingerCancel(1);
        game.Step(touch.Read(), Dt);
        Assert.True(game.Ship.Thrusting);
    }

    [Theory]
    [InlineData(286, 407)]
    [InlineData(480, 270)]
    public void BrakeIsLargestWithSpaceBetweenAllThreeFlightButtons(int width, int height)
    {
        var g = new PocketSpaceGame(Config(), 42) { TouchUi = true, Safe = new(6, 12, 6, 12) };
        g.SetPlayfieldSize(width, height);
        g.StartRound(42, false, "calm");
        var brake = g.BrakeButton;
        var auto = g.AutoFireButton;
        var escape = g.InteractButton;
        Assert.True(brake.W > auto.W && auto.W > escape.W);
        Assert.True(auto.X + auto.W < brake.X);
        Assert.True(escape.Y + escape.H < brake.Y);
        Assert.True(brake.X + brake.W <= width - g.Safe.Right);
        Assert.True(brake.Y + brake.H <= height - g.Safe.Bottom);
        var touch = new TouchInput();
        touch.FingerDown(1, new(brake.X + brake.W / 2, brake.Y + brake.H / 2), width, escape, autoFireButton: auto, brakeButton: brake);
        var state = touch.Read();
        Assert.True(state.Brake);
        Assert.False(state.AutoFireToggle || state.Interact || state.Fire);
    }

    [Fact]
    public void TheAutoFireButtonTogglesOncePerPressAndNeverFires()
    {
        var touch = new TouchInput();
        var button = new UiRect(420, 230, 22, 22);
        touch.FingerDown(1, new Vector2(430, 240), Width, null, autoFireButton: button);
        var s = touch.Read();
        Assert.True(s.AutoFireToggle);
        Assert.False(s.Fire);
        Assert.False(s.FieldTap);
        touch.ConsumeTap();
        Assert.False(touch.Read().AutoFireToggle); // held: one switch per press
        touch.FingerDown(2, Right, Width, null, autoFireButton: button);
        Assert.True(touch.Read().Fire); // anywhere else on the right still fires
    }

    [Fact]
    public void WithAutoFireTheStickStartsAnywhereButTheButtons()
    {
        var interact = new UiRect(450, 230, 26, 26);
        var autoFire = new UiRect(424, 234, 22, 22);
        var touch = new TouchInput { AutoFire = true };
        touch.FingerDown(1, new Vector2(430, 240), Width, interact, autoFireButton: autoFire);
        Assert.False(touch.StickActive); // the AUTO FIRE button still switches
        Assert.True(touch.Read().AutoFireToggle);
        touch.FingerDown(2, new Vector2(460, 240), Width, interact, autoFireButton: autoFire);
        Assert.False(touch.StickActive); // and Interact still presses
        Assert.True(touch.Read().Interact);

        touch.FingerDown(3, Right, Width, interact, autoFireButton: autoFire);
        Assert.True(touch.StickActive); // the right half starts the stick
        touch.FingerMove(3, Right + new Vector2(28, 0));
        Assert.Equal(1f, touch.Read().Turn, 3);

        // Without auto fire the right half fires and the stick stays on the left
        var manual = new TouchInput();
        manual.FingerDown(1, Right, Width, interact, autoFireButton: autoFire);
        Assert.False(manual.StickActive);
        Assert.True(manual.Read().Fire);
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

    [Fact]
    public void ACancelledFingerLetsGoWithoutTapping()
    {
        var touch = new TouchInput { Flight = false };
        touch.FingerDown(1, Right, Width, null);
        touch.FingerCancel(1); // e.g. the app went to the background with the finger on a menu item
        var s = touch.Read();
        Assert.False(s.Tap);
        Assert.False(s.Pointer);

        touch.Flight = true;
        touch.FingerDown(2, Left, Width, null);
        Assert.True(touch.StickActive);
        touch.FingerCancel(2);
        Assert.False(touch.StickActive);
    }

    [Fact]
    public void FingersHeldAcrossTheBackgroundNeitherFireNorTap()
    {
        var touch = new TouchInput();
        touch.FingerDown(1, Left, Width, null); // the stick
        touch.FingerDown(2, Right, Width, null); // fire
        touch.ReleaseAll(); // backgrounded; SDL may never send these fingers' lifts
        var s = touch.Read();
        Assert.False(touch.StickActive);
        Assert.False(s.Fire || s.FieldTap);

        // A finger on a menu, released after coming back, taps nothing
        touch.Flight = false;
        touch.FingerDown(3, Right, Width, null);
        touch.ReleaseAll();
        touch.FingerUp(3);
        touch.FingerMove(1, Left + new Vector2(28, 0));
        s = touch.Read();
        Assert.False(s.Tap || s.Pointer || s.Fire);
        Assert.Equal(0f, s.Turn);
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

    // What the host does on WillEnterBackground (GameHost's Lifecycle), then one frame after coming back
    private static void Background(PocketSpaceGame game, TouchInput touch)
    {
        game.Pause();
        touch.ReleaseAll();
    }

    private static void Frame(PocketSpaceGame game, TouchInput touch)
    {
        touch.Flight = game.FlightControls;
        game.Step(touch.Read(), Dt);
        touch.ConsumeTap();
    }

    private static Vector2 Centre(UiRect r) => new(r.X + r.W / 2f, r.Y + r.H / 2f);

    [Fact]
    public void ComingBackFromTheBackgroundShowsThePauseMenuAndOnlyRESUMEResumes()
    {
        // Flying in a round, stick and fire held as the app goes to the background
        var game = ToHub();
        game.StartRound(seed: 1, countdown: false);
        var touch = new TouchInput();
        Run(game, 30);
        touch.FingerDown(1, Left, Width, null);
        touch.FingerDown(2, Right, Width, null);
        Frame(game, touch);
        Background(game, touch);
        Assert.True(game.Paused);
        touch.FingerUp(1); // the lifts arrive late, or never
        touch.FingerUp(2);
        for (var i = 0; i < 60; i++)
            Frame(game, touch);
        Assert.True(game.Paused);
        Assert.False(touch.StickActive);

        // A tap anywhere but RESUME doesn't resume; RESUME does
        touch.FingerDown(3, new Vector2(4, 4), Width, null);
        touch.FingerUp(3);
        Frame(game, touch);
        Assert.True(game.Paused);
        touch.FingerDown(4, Centre(game.PauseMenu.ItemRect(0)), Width, null);
        touch.FingerUp(4);
        Frame(game, touch);
        Assert.False(game.Paused);
    }

    [Fact]
    public void AFingerOnACardWhenBackgroundedPicksNothing()
    {
        var game = ToHub();
        game.StartRound(seed: 1, countdown: false);
        game.AddXp(game.XpToNext);
        for (var i = 0; i < 300 && !game.CardsReady; i++)
            game.Step(default, Dt);
        Run(game, 60); // past the input guard
        GameRenderer.Draw(game, new Canvas(Width, 270)); // lays out the cards
        var touch = new TouchInput { Flight = false };
        touch.FingerDown(1, Centre(game.CardRects[game.CardSelection]), Width, null);
        Background(game, touch);
        touch.FingerUp(1);
        Frame(game, touch);
        Assert.True(game.Paused);
        Assert.True(game.LevelUpOpen);

        // RESUME goes back to the same hand, still unpicked
        Run(game, 30);
        touch.FingerDown(2, Centre(game.PauseMenu.ItemRect(0)), Width, null);
        touch.FingerUp(2);
        Frame(game, touch);
        Assert.False(game.Paused);
        Assert.True(game.LevelUpOpen);
        Assert.Null(game.LastPicked);
    }

    [Fact]
    public void BackgroundingTheWorkshopComesBackToTheHubPauseMenu()
    {
        var game = ToHub();
        Run(game, 10);
        game.Ship.Position = game.BasePosition + new Vector2(0, 30);
        HubTests.Interact(game);
        Assert.True(game.WorkshopOpen);
        var touch = new TouchInput { Flight = false };
        touch.FingerDown(1, Right, Width, null); // e.g. holding BUY
        Background(game, touch);
        Assert.True(game.Paused);
        Assert.False(game.WorkshopOpen);
        touch.FingerUp(1);
        for (var i = 0; i < 30; i++)
            Frame(game, touch);
        Assert.True(game.Paused);
        Assert.Equal(HubPanel.None, game.Panel);
    }

    [Fact]
    public void BackgroundingTheTitleLeavesItAsItWas()
    {
        // No pause menu on the title (nothing is running), and the held finger's late lift doesn't tap past it
        var game = new PocketSpaceGame(Config(), 3) { Saves = new SaveSystem(new MemorySaveStorage()) };
        game.LoadSave();
        game.SetPlayfieldSize(Width, 270);
        game.TouchUi = true;
        Run(game, 60);
        var touch = new TouchInput { Flight = false };
        touch.FingerDown(1, Right, Width, null);
        Background(game, touch);
        Assert.False(game.Paused);
        touch.FingerUp(1);
        Frame(game, touch);
        Assert.Equal(GamePhase.Title, game.Phase);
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
    public void SwitchingAfterScrollingKeepsTheVisibleSettingsAndAcceptsTheFirstDirection()
    {
        var game = ToHub();
        game.Pause();
        Run(game, 30);
        Tap(game, game.PauseMenu.ItemRect(2));
        game.Step(new InputState { DragY = -120 }, Dt);
        var first = game.SettingsLayout.First;
        Assert.True(first > 0);
        game.ActiveDevice = InputDevice.Gamepad;
        game.Step(new InputState { Vertical = 1 }, Dt);
        Assert.Equal(first, game.SettingsLayout.First);
        Assert.Equal(game.SettingsRows[first + 1], game.SettingsSelection);
        game.ActiveDevice = InputDevice.Touch;
        Tap(game, game.SettingsLayout.Close);
        Assert.Equal(HubPanel.None, game.Panel);
        Assert.True(game.Paused);
        Assert.Equal(2, game.PauseMenu.Selection);
    }

    [Fact]
    public void AControllerMoveBreaksTheTwoTapCardGesture()
    {
        var game = ToHub();
        game.StartRound(seed: 1, countdown: false);
        game.AddXp(game.XpToNext);
        Run(game, 180);
        var canvas = new Canvas(Width, 270);
        GameRenderer.Draw(game, canvas);
        Tap(game, game.CardRects[0]);
        Assert.True(game.CardHighlighted(0));
        game.ActiveDevice = InputDevice.Gamepad;
        game.Step(new InputState { Turn = 1 }, Dt);
        Assert.True(game.CardHighlighted(1));
        game.ActiveDevice = InputDevice.Touch;
        Tap(game, game.CardRects[1]);
        Assert.True(game.LevelUpOpen);
        Assert.True(game.CardHighlighted(1));
        game.ActiveDevice = InputDevice.Gamepad;
        game.Step(new InputState { Confirm = true }, Dt);
        Assert.False(game.LevelUpOpen);
    }

    [Fact]
    public void ChangingDevicesRestartsManualWarpFromZeroWithoutANeutralTick()
    {
        var game = ToHub();
        game.StartRound(seed: 1, countdown: false);
        game.Step(default, Dt);
        var held = new InputState { Interact = true };
        for (int i = 0; i < 20; i++)
            game.Step(held, Dt);
        Assert.True(game.FleeCharging);
        game.ActiveDevice = InputDevice.Gamepad;
        Assert.False(game.FleeCharging);
        game.Step(held, Dt);
        Assert.Equal(Dt / game.WarpSeconds, game.FleeProgress, 5);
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
