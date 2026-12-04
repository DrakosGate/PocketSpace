using System.Numerics;
using PocketSpace.Game;

namespace PocketSpace.Desktop.Platform;

/// <summary>
/// Drains SDL events into keyboard, gamepad and touch sources and merges them into one
/// <see cref="InputState"/>.
/// </summary>
public sealed unsafe class SdlInput : IDisposable
{
    private readonly byte* _keys;
    private readonly int _keyCount;

    public SdlInput()
    {
        var count = 0;
        _keys = Sdl.PInvoke.GetKeyboardState(&count);
        _keyCount = count;
    }

    public GamepadInput Gamepad { get; } = new();
    public TouchInput Touch { get; } = new();
    public bool QuitRequested { get; private set; }

    /// <summary>F5 was pressed: reload data/*.json (desktop tuning hot-reload).</summary>
    public bool ReloadRequested { get; set; }

    /// <summary>F2 was pressed: toggle CRT post-process vs plain nearest-neighbour output.</summary>
    public bool ToggleCrtRequested { get; set; }

    /// <summary>M was pressed: mute / unmute the music.</summary>
    public bool ToggleMusicRequested { get; set; }

    /// <summary>F3 was pressed: toggle the debug overlay.</summary>
    public bool ToggleDebugRequested { get; set; }

    /// <summary>Esc was pressed (a key-down, not a repeat). The loop quits if the game is on the title.</summary>
    public bool EscapePressed { get; set; }

    /// <summary>The device used most recently (prompt glyphs).</summary>
    public InputDevice ActiveDevice { get; private set; }

    /// <param name="toCanvas">Maps a normalised (0..1) window position to canvas pixels.</param>
    /// <param name="interactButton">The touch Interact button while it is on screen, else null.</param>
    public void ProcessEvent(in SdlEvent ev, Func<Vector2, Vector2> toCanvas, UiRect? interactButton, int canvasWidth)
    {
        switch (ev.type)
        {
            case SdlEventType.KeyDown:
                ActiveDevice = InputDevice.Keyboard;
                break;
            case SdlEventType.GamepadButtonDown:
                ActiveDevice = InputDevice.Gamepad;
                break;
            case SdlEventType.GamepadAxisMotion when Math.Abs((int)ev.gaxis.value) > 16000:
                ActiveDevice = InputDevice.Gamepad;
                break;
            case SdlEventType.FingerDown:
                ActiveDevice = InputDevice.Touch;
                break;
        }
        switch (ev.type)
        {
            case SdlEventType.Quit:
            case SdlEventType.WindowCloseRequested:
            case SdlEventType.Terminating:
                QuitRequested = true;
                break;
            case SdlEventType.KeyDown when ev.key.scancode == SdlScancode.Escape && ev.key.repeat == 0:
                EscapePressed = true;
                break;
            case SdlEventType.KeyDown when ev.key.scancode == SdlScancode.F3 && ev.key.repeat == 0:
                ToggleDebugRequested = true;
                break;
            case SdlEventType.KeyDown when ev.key.scancode == SdlScancode.F5 && ev.key.repeat == 0:
                ReloadRequested = true;
                break;
            case SdlEventType.KeyDown when ev.key.scancode == SdlScancode.F2 && ev.key.repeat == 0:
                ToggleCrtRequested = true;
                break;
            case SdlEventType.KeyDown when ev.key.scancode == SdlScancode.M && ev.key.repeat == 0:
                ToggleMusicRequested = true;
                break;
            case SdlEventType.GamepadAdded:
                Gamepad.Open(ev.gdevice.which);
                break;
            case SdlEventType.GamepadRemoved:
                Gamepad.Close(ev.gdevice.which);
                break;
            case SdlEventType.FingerDown:
                Touch.FingerDown(
                    (ulong)ev.tfinger.fingerID,
                    toCanvas(new Vector2(ev.tfinger.x, ev.tfinger.y)),
                    canvasWidth,
                    interactButton
                );
                break;
            case SdlEventType.FingerMotion:
                Touch.FingerMove(
                    (ulong)ev.tfinger.fingerID,
                    toCanvas(new Vector2(ev.tfinger.x, ev.tfinger.y))
                );
                break;
            case SdlEventType.FingerUp:
            case SdlEventType.FingerCanceled:
                Touch.FingerUp((ulong)ev.tfinger.fingerID);
                break;
        }
    }

    public InputState Read()
    {
        var keyboard = new InputState
        {
            Turn =
                (Down(SdlScancode.Right) || Down(SdlScancode.D) ? 1f : 0f)
                - (Down(SdlScancode.Left) || Down(SdlScancode.A) ? 1f : 0f),
            Thrust = Down(SdlScancode.Up) || Down(SdlScancode.W) ? 1f : 0f,
            Fire = Down(SdlScancode.Space),
            Vertical =
                (Down(SdlScancode.Down) || Down(SdlScancode.S) ? 1f : 0f)
                - (Down(SdlScancode.Up) || Down(SdlScancode.W) ? 1f : 0f),
            Confirm = Down(SdlScancode.Return) || Down(SdlScancode.KpEnter),
            Interact = Down(SdlScancode.R),
            Pause = Down(SdlScancode.Escape) || Down(SdlScancode.P),
            Back = Down(SdlScancode.Backspace),
        };
        return InputState.Combine(
            InputState.Combine(keyboard, Gamepad.Read()),
            Touch.Read()
        );
    }

    private bool Down(SdlScancode key) => (int)key < _keyCount && _keys[(int)key] != 0;

    public void Dispose() => Gamepad.Dispose();
}
