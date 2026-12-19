using System.Numerics;
using PocketSpace.Game;

namespace PocketSpace.Platform;

/// <summary>
/// Drains SDL events into keyboard, gamepad and touch sources and merges them into one
/// <see cref="InputState"/>. The last input type used picks controller or touch mode (<see cref="InputModeSwitch"/>).
/// </summary>
public sealed unsafe class SdlInput : IDisposable
{
    private readonly byte* _keys;
    private readonly int _keyCount;
    private readonly ButtonLatch<SdlScancode> _keyboard = new();
    private readonly PressLatch _system = new();
    private readonly bool _mobile;

    public SdlInput(InputDevice initial, bool mobile = false)
    {
        _mobile = mobile;
        var count = 0;
        _keys = Sdl.PInvoke.GetKeyboardState(&count);
        _keyCount = count;
        Modes = new InputModeSwitch(initial);
        Modes.DeviceChanged += device =>
        {
            if (device == InputDevice.Touch)
                ReleaseControllers();
            _mouseTap = _mouseHeld = null;
        };
    }

    public GamepadInput Gamepad { get; } = new();
    public InputModeSwitch Modes { get; }
    public TouchInput Touch => Modes.Touch;
    public bool QuitRequested { get; private set; }

    /// <summary>Logs each gamepad button press (checking built-in controls on a device).</summary>
    public bool LogButtons { get; init; }

    /// <summary>F5 was pressed: reload data/*.json (desktop tuning hot-reload).</summary>
    public bool ReloadRequested { get; set; }

    /// <summary>F2 was pressed: toggle CRT post-process vs plain nearest-neighbour output.</summary>
    public bool ToggleCrtRequested { get; set; }

    /// <summary>M was pressed: mute / unmute the music.</summary>
    public bool ToggleMusicRequested { get; set; }

    /// <summary>F3 was pressed: toggle the debug overlay.</summary>
    public bool ToggleDebugRequested { get; set; }

    /// <summary>Esc or Android Back was pressed (not a repeat). The loop quits if the game is on the title.</summary>
    public bool EscapePressed { get; set; }

    /// <summary>The gamepad being played with was disconnected (dropout, flat battery): the loop pauses the game.</summary>
    public bool PadLost { get; set; }

    /// <summary>The device used most recently (prompt glyphs).</summary>
    public InputDevice ActiveDevice => Modes.Device;

    /// <summary>Touch mode: show the touch overlay and touch prompts.</summary>
    public bool TouchMode => Modes.TouchMode;

    /// <param name="toCanvas">Maps a normalised (0..1) window position to canvas pixels.</param>
    /// <param name="interactButton">The Interact target when available in flight, even before touch takes over.</param>
    /// <param name="autoFireButton">The AUTO FIRE target when available in flight, even before touch takes over.</param>
    public void ProcessEvent(in SdlEvent ev, Func<Vector2, Vector2> toCanvas, UiRect? interactButton, int canvasWidth, UiRect? autoFireButton = null, UiRect? brakeButton = null)
    {
        switch (ev.type)
        {
            case SdlEventType.Quit:
            case SdlEventType.WindowCloseRequested:
            case SdlEventType.Terminating:
                QuitRequested = true;
                break;
            // Android Back (system key or gesture): opens / closes the pause menu, quits from the title. Not a
            // controller input, since the back gesture is made on the touch screen.
            case SdlEventType.KeyDown when ev.key.scancode == SdlScancode.AcBack:
                if (ev.key.repeat == 0)
                {
                    if (LogButtons)
                        HostLog.Write("[Key] Back");
                    EscapePressed = true;
                    _system.Press(new InputState { Pause = true });
                }
                break;
            case SdlEventType.KeyDown when ev.key.repeat == 0:
                Modes.ControllerInput(InputDevice.Keyboard);
                if (LogButtons)
                    HostLog.Write($"[Key] {ev.key.scancode}");
                KeyPressed(ev.key.scancode);
                break;
            case SdlEventType.GamepadButtonDown when Gamepad.IsDriving(ev.gbutton.which):
                Modes.ControllerInput(InputDevice.Gamepad);
                Gamepad.Press((SdlGamepadButton)ev.gbutton.button);
                if (LogButtons)
                    HostLog.Write($"[Gamepad] {(SdlGamepadButton)ev.gbutton.button}");
                if ((SdlGamepadButton)ev.gbutton.button == SdlGamepadButton.Back)
                    EscapePressed = true; // the built-in controls' Back key: quits from the title like Android Back
                break;
            case SdlEventType.GamepadAxisMotion when Gamepad.IsDriving(ev.gaxis.which)
                && Gamepad.AxisMotion((SdlGamepadAxis)ev.gaxis.axis, ev.gaxis.value):
                if (LogButtons && ActiveDevice != InputDevice.Gamepad)
                    HostLog.Write($"[Gamepad] axis {(SdlGamepadAxis)ev.gaxis.axis} {ev.gaxis.value}");
                Modes.ControllerInput(InputDevice.Gamepad);
                break;
            case SdlEventType.GamepadAdded:
                Gamepad.Open(ev.gdevice.which);
                break;
            case SdlEventType.GamepadRemoved:
                var driving = Gamepad.Close(ev.gdevice.which);
                if (Modes.PadRemoved(driving, Gamepad.Connected, _mobile))
                    PadLost = true;
                break;
            case SdlEventType.FingerDown when IsTouchScreen(ev.tfinger.touchID):
                Modes.FingerDown(ev.tfinger.fingerID, toCanvas(new Vector2(ev.tfinger.x, ev.tfinger.y)), canvasWidth, interactButton, autoFireButton, brakeButton);
                break;
            case SdlEventType.FingerMotion when IsTouchScreen(ev.tfinger.touchID):
                Modes.FingerMove(ev.tfinger.fingerID, toCanvas(new Vector2(ev.tfinger.x, ev.tfinger.y)));
                break;
            case SdlEventType.FingerUp when IsTouchScreen(ev.tfinger.touchID):
                Modes.FingerUp(ev.tfinger.fingerID);
                break;
            case SdlEventType.FingerCanceled when IsTouchScreen(ev.tfinger.touchID):
                Modes.FingerCancel(ev.tfinger.fingerID); // lets go without tapping
                break;
        }
    }

    private System.Numerics.Vector2? _mouseTap;
    private System.Numerics.Vector2? _mouseHeld;

    /// <summary>
    /// A touch (or, with <paramref name="mouse"/>, a desktop click) on the second screen, in its canvas pixels. Touches
    /// switch to touch mode like the main screen; clicks tap the UI without changing modes.
    /// </summary>
    public void SecondScreenTouch(SecondScreenTouchKind kind, ulong finger, Vector2 uiPos, bool mouse)
    {
        if (mouse)
        {
            switch (kind)
            {
                case SecondScreenTouchKind.Down:
                    _mouseTap = uiPos;
                    _mouseHeld = uiPos;
                    break;
                case SecondScreenTouchKind.Move when _mouseHeld != null:
                    _mouseHeld = uiPos;
                    break;
                case SecondScreenTouchKind.Up:
                    _mouseHeld = null;
                    break;
            }
            return;
        }
        switch (kind)
        {
            case SecondScreenTouchKind.Down:
                Modes.UiFingerDown(finger, uiPos);
                break;
            case SecondScreenTouchKind.Move:
                Modes.UiFingerMove(finger, uiPos);
                break;
            case SecondScreenTouchKind.Cancel:
                Touch.UiFingerCancel(finger);
                break;
            case SecondScreenTouchKind.Up:
                Modes.UiFingerUp(finger);
                break;
        }
    }

    // Only a touch screen counts as touch: a mouse, pen or macOS trackpad (indirect) never switches to touch mode
    private static bool IsTouchScreen(ulong touchId) =>
        touchId != Sdl.Constants.MouseTouchId
        && touchId != Sdl.Constants.PenTouchId
        && Sdl.PInvoke.GetTouchDeviceType(touchId) == SdlTouchDeviceType.Direct;

    private void KeyPressed(SdlScancode key)
    {
        switch (key)
        {
            case SdlScancode.Escape:
                EscapePressed = true;
                break;
            case SdlScancode.F3:
                ToggleDebugRequested = true;
                break;
            case SdlScancode.F5:
                ReloadRequested = true;
                break;
            case SdlScancode.F2:
                ToggleCrtRequested = true;
                break;
            case SdlScancode.M:
                ToggleMusicRequested = true;
                break;
        }
        _keyboard.Press(key);
    }

    private InputState ReadKeyboard()
    {
        var keyboard = new InputState
        {
            Turn =
                (Down(SdlScancode.Right) || Down(SdlScancode.D) ? 1f : 0f)
                - (Down(SdlScancode.Left) || Down(SdlScancode.A) ? 1f : 0f),
            Thrust = Down(SdlScancode.Up) || Down(SdlScancode.W) ? 1f : 0f,
            Fire = Down(SdlScancode.Space),
            Brake = Down(SdlScancode.B),
            Vertical =
                (Down(SdlScancode.Down) || Down(SdlScancode.S) ? 1f : 0f)
                - (Down(SdlScancode.Up) || Down(SdlScancode.W) ? 1f : 0f),
            Confirm = Down(SdlScancode.Return) || Down(SdlScancode.KpEnter),
            Interact = Down(SdlScancode.R),
            Pause = Down(SdlScancode.Escape) || Down(SdlScancode.P),
            Back = Down(SdlScancode.Backspace),
        };
        keyboard.Move = InputState.ClampLength(new System.Numerics.Vector2(keyboard.Turn, keyboard.Vertical)); // 8 directions
        return keyboard;
    }

    public InputState Read()
    {
        var polled = TouchMode ? Modes.ReadTouch() : InputState.Combine(ReadKeyboard(), Gamepad.Read());
        if (_mouseTap != null || _mouseHeld != null)
            polled = InputState.Combine(polled, new InputState
            {
                Tap = _mouseTap.HasValue,
                TapPosition = _mouseTap ?? default,
                Pointer = _mouseHeld.HasValue,
                PointerPosition = _mouseHeld ?? default,
            });
        return _system.Apply(polled);
    }

    /// <summary>A simulation step has seen this frame's one-shot input (taps and latched presses).</summary>
    public void ConsumeOneShots()
    {
        Touch.ConsumeTap();
        _mouseTap = null;
        _keyboard.Consume();
        Gamepad.ConsumeOneShots();
        _system.Consume();
    }

    /// <summary>
    /// The app went to the background or came back: forget every finger (SDL may never send the lift of one held
    /// across the gap), and any tap or latched press not yet seen, so nothing from before fires, steers or taps.
    /// </summary>
    public void ReleaseAll()
    {
        Touch.ReleaseAll();
        _mouseTap = null;
        _mouseHeld = null;
        _system.Consume();
        ReleaseControllers();
    }

    private void ReleaseControllers()
    {
        _keyboard.ReleaseAll();
        Gamepad.ReleaseAll();
    }

    private bool Down(SdlScancode key) => _keyboard.Down(key, (int)key < _keyCount && _keys[(int)key] != 0);

    public void Dispose() => Gamepad.Dispose();
}
