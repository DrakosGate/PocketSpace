using System.Numerics;

namespace PocketSpace.Game.Tests;

/// <summary>Phase 6a: last-input-wins switching between controller and touch mode, latched presses, the FPS counter.</summary>
public class InputModeTests : IDisposable
{
    private const int Width = 360;
    private static readonly Vector2 Left = new(60, 200);
    private static readonly Vector2 Right = new(300, 150);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pocketspace-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void ControllerModeIgnoresNothingAndShowsNoTouchInput()
    {
        var modes = new InputModeSwitch(InputDevice.Keyboard);
        Assert.False(modes.TouchMode);
        modes.ControllerInput(InputDevice.Gamepad);
        Assert.Equal(InputDevice.Gamepad, modes.Device);
        Assert.False(modes.TouchMode);
        Assert.Equal(0, modes.Switches);
        Assert.False(modes.ReadTouch().Fire);
    }

    [Fact]
    public void LosingThePadInUsePausesButAnIdlePadDroppingDoesNot()
    {
        var modes = new InputModeSwitch(InputDevice.Gamepad);
        Assert.True(modes.PadRemoved(drivingPad: true)); // Bluetooth dropout or flat battery mid-play
        Assert.False(modes.PadRemoved(drivingPad: false)); // a second pad that wasn't driving the ship

        // Playing on touch or keyboard: a connected but idle pad dropping changes nothing
        modes.FingerDown(1, Right, Width, interactButton: null);
        Assert.False(modes.PadRemoved(drivingPad: true));
        modes.ControllerInput(InputDevice.Keyboard);
        Assert.False(modes.PadRemoved(drivingPad: true));
    }

    [Fact]
    public void PausingOnALostPadOnlyPausesARoundOrTheHub()
    {
        var game = new PocketSpaceGame(GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data")), 1);
        game.Pause(); // on the title
        Assert.False(game.Paused);
        game.StartRound(countdown: false);
        game.Pause();
        Assert.True(game.Paused);
    }

    [Fact]
    public void ATouchSwitchesToTouchModeWithoutFiringOrTapping()
    {
        var modes = new InputModeSwitch(InputDevice.Gamepad);
        modes.FingerDown(1, Right, Width, interactButton: null);
        Assert.True(modes.TouchMode);
        Assert.Equal(1, modes.Switches);
        var state = modes.ReadTouch();
        Assert.False(state.Fire); // no fire-on-switch
        Assert.False(state.Tap); // nor a tap that could pick a card or a menu item
        Assert.False(state.Pointer);

        // The next touch is a normal one: fires immediately (in flight it's a fire press, never a UI tap)
        modes.FingerDown(2, Right + new Vector2(10, 0), Width, interactButton: null);
        state = modes.ReadTouch();
        Assert.True(state.Fire);
        Assert.False(state.Tap);
        modes.FingerUp(2);
        modes.Touch.ConsumeTap(); // a step saw the press
        Assert.False(modes.ReadTouch().Fire);
    }

    [Fact]
    public void TheSwitchingTouchStillDrivesTheStick()
    {
        var modes = new InputModeSwitch(InputDevice.Keyboard);
        modes.FingerDown(1, Left, Width, interactButton: null);
        Assert.True(modes.Touch.StickActive);
        modes.FingerMove(1, Left + new Vector2(28, 0)); // full right
        var state = modes.ReadTouch();
        Assert.Equal(1f, state.Turn, 3);
        Assert.False(state.Fire);
    }

    [Fact]
    public void TheSwitchingTouchDoesNotPressAHiddenInteractButton()
    {
        var modes = new InputModeSwitch(InputDevice.Gamepad);
        var button = new UiRect(330, 240, 26, 26);
        modes.FingerDown(1, new Vector2(340, 250), Width, button);
        Assert.False(modes.ReadTouch().Interact);
        modes.FingerDown(2, new Vector2(342, 252), Width, button);
        Assert.True(modes.ReadTouch().Interact);
    }

    [Fact]
    public void ControllerInputReleasesEveryFingerAndHidesTouch()
    {
        var modes = new InputModeSwitch(InputDevice.Touch);
        modes.FingerDown(1, Left, Width, interactButton: null);
        modes.FingerMove(1, Left + new Vector2(0, -28));
        modes.FingerDown(2, Right, Width, interactButton: null);
        var state = modes.ReadTouch();
        Assert.True(state.Fire);
        Assert.True(state.Thrust > 0.9f);

        modes.ControllerInput(InputDevice.Gamepad);
        Assert.False(modes.TouchMode);
        Assert.False(modes.Touch.StickActive);
        Assert.Equal(default, modes.ReadTouch());
        Assert.Equal(default, modes.Touch.Read()); // dropped, not just hidden: no stuck fire when touch comes back

        // The old fingers moving or lifting afterwards changes nothing
        modes.FingerMove(1, Left);
        modes.FingerUp(2);
        Assert.Equal(default, modes.Touch.Read());
        Assert.False(modes.TouchMode);
    }

    [Fact]
    public void SwitchingBackAndForthCountsEachChange()
    {
        var modes = new InputModeSwitch(InputDevice.Keyboard);
        modes.FingerDown(1, Right, Width, null);
        modes.FingerUp(1);
        modes.ControllerInput(InputDevice.Keyboard);
        modes.ControllerInput(InputDevice.Gamepad); // controller to controller: still controller mode
        modes.FingerDown(2, Right, Width, null);
        Assert.Equal(3, modes.Switches);
        Assert.True(modes.TouchMode);
    }

    [Fact]
    public void AQuickTouchStillPressesOnce()
    {
        var modes = new InputModeSwitch(InputDevice.Touch);
        var button = new UiRect(330, 240, 26, 26);
        modes.FingerDown(1, new Vector2(340, 250), Width, button);
        modes.FingerUp(1); // lifted before the frame was read
        modes.FingerDown(2, Right, Width, button);
        modes.FingerUp(2);
        var state = modes.ReadTouch();
        Assert.True(state.Interact);
        Assert.True(state.Fire);
        modes.Touch.ConsumeTap();
        state = modes.ReadTouch();
        Assert.False(state.Interact);
        Assert.False(state.Fire);
    }

    [Fact]
    public void LatchedPressesSurviveARelease()
    {
        var latch = new PressLatch();
        latch.Press(new InputState { Pause = true });
        latch.Press(new InputState { Fire = true });
        var state = latch.Apply(default); // released before the frame was polled
        Assert.True(state.Pause);
        Assert.True(state.Fire);
        latch.Consume();
        Assert.Equal(default, latch.Apply(default));
    }

    [Fact]
    public void ALatchedBackPressOpensAndClosesThePauseMenu()
    {
        var game = new PocketSpaceGame(GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data")), 3);
        for (var i = 0; i < 30 && game.Phase == GamePhase.Title; i++)
        {
            game.Step(default, 1 / 60f);
            game.Step(new InputState { Fire = true }, 1 / 60f);
        }
        Assert.Equal(GamePhase.Home, game.Phase);
        var latch = new PressLatch();
        void Back()
        {
            latch.Press(new InputState { Pause = true });
            game.Step(latch.Apply(default), 1 / 60f);
            latch.Consume();
            game.Step(latch.Apply(default), 1 / 60f);
        }
        for (var i = 0; i < 30; i++)
            game.Step(default, 1 / 60f);
        Back();
        Assert.True(game.Paused);
        Back();
        Assert.False(game.Paused);
    }

    [Fact]
    public void FpsCounterAveragesOverHalfASecond()
    {
        var fps = new FpsCounter();
        for (var i = 0; i < 29; i++)
            fps.Tick(1 / 60.0, 2.0);
        Assert.Equal(0f, fps.Fps); // the first window isn't over yet
        fps.Tick(1 / 60.0, 3.5);
        Assert.Equal(60f, fps.Fps, 1);
        Assert.Equal(2.05f, fps.WorkMs, 2); // work time, not 1000 / fps
        Assert.Equal("60 (2ms)", fps.Text);
        for (var i = 0; i < 15; i++)
            fps.Tick(1 / 30.0, 12.0);
        Assert.Equal(30f, fps.Fps, 1);
        Assert.Equal("30 (12ms)", fps.Text);
    }

    [Fact]
    public void ShowFpsDefaultsOffAndPersists()
    {
        var config = GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));
        var game = new PocketSpaceGame(config, 1) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        game.LoadSave();
        Assert.False(game.ShowFps);
        game.Settings.ShowFps = true;
        Assert.True(game.Save());

        var relaunched = new PocketSpaceGame(config, 1) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        relaunched.LoadSave();
        Assert.True(relaunched.ShowFps);
        Assert.True(relaunched.Settings.ShowFps);
    }

    [Fact]
    public void SettingsPanelTogglesShowFps()
    {
        var config = GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));
        var game = new PocketSpaceGame(config, 1) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        game.LoadSave();
        game.SetPlayfieldSize(360, 270);
        for (var i = 0; i < 30 && game.Phase == GamePhase.Title; i++)
        {
            game.Step(default, 1 / 60f);
            game.Step(new InputState { Fire = true }, 1 / 60f);
        }
        for (var i = 0; i < 30; i++)
            game.Step(default, 1 / 60f);
        game.Pause();
        for (var i = 0; i < 60; i++)
            game.Step(default, 1 / 60f); // past the menu's input guard
        // Settings is the third pause item; open it, then tap the right half of the SHOW FPS row
        var settingsItem = game.PauseMenu.ItemRect(2);
        game.Step(new InputState { Tap = true, TapPosition = new Vector2(settingsItem.X + 2, settingsItem.Y + 2) }, 1 / 60f);
        for (var i = 0; i < 60; i++)
            game.Step(default, 1 / 60f);
        Assert.Equal(HubPanel.Settings, game.Panel);
        for (var i = 0; i < 20 && game.SettingsSelection != SettingsRow.ShowFps; i++)
        {
            game.Step(new InputState { Vertical = 1f }, 1 / 60f); // scroll the row into view
            game.Step(default, 1 / 60f);
        }
        var row = game.SettingsRowRect(SettingsRow.ShowFps);
        game.Step(new InputState { Tap = true, TapPosition = new Vector2(row.X + row.W - 4, row.Y + 4) }, 1 / 60f);
        Assert.True(game.ShowFps);
    }

    [Fact]
    public void RoundedCornersGrowTheInsetsUntilACornerBoxClearsTheCurve()
    {
        Assert.Equal(SafeInsets.None, SafeInsets.None.ClearCorners(0f));

        // r = 24 canvas px: a box at (d, d) clears the curve when d >= 24 (1 - 1/sqrt 2) = 7.03
        var cleared = new SafeInsets(0, 0, 0, 15).ClearCorners(24f);
        Assert.Equal(new SafeInsets(8, 8, 8, 15), cleared); // the home-indicator inset is already wider
        var d = cleared.Left;
        var centre = new Vector2(24f, 24f);
        Assert.True(Vector2.Distance(new Vector2(d, d), centre) <= 24f);
        Assert.True(Vector2.Distance(new Vector2(d - 1, d - 1), centre) > 24f); // and no wider than it needs to be
    }
}
