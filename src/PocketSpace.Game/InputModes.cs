using System.Numerics;

namespace PocketSpace.Game;

/// <summary>
/// The last deliberate input owns the controls and prompts. The event that changes mode still counts.
/// </summary>
public sealed class InputModeSwitch(InputDevice initial)
{
    public TouchInput Touch { get; } = new();

    /// <summary>The device used most recently (prompt glyphs).</summary>
    public InputDevice Device { get; private set; } = initial;

    /// <summary>Raised before the next event, even when two devices are used in the same frame.</summary>
    public event Action<InputDevice>? DeviceChanged;

    /// <summary>Touch mode: draw the touch overlay and use touch prompts.</summary>
    public bool TouchMode => Device == InputDevice.Touch;

    /// <summary>Mode changes so far (logging).</summary>
    public int Switches { get; private set; }

    /// <summary>A key or gamepad button / stick was used.</summary>
    public void ControllerInput(InputDevice device)
    {
        if (device == InputDevice.Touch)
            throw new ArgumentException("Touch input goes through FingerDown.", nameof(device));
        SetDevice(device);
    }

    /// <summary>
    /// A gamepad was disconnected. True if it was the one being played with (the pad driving the ship, in controller
    /// mode with the gamepad last used), so the game should pause; an idle pad dropping while on touch or keyboard
    /// changes nothing.
    /// </summary>
    public bool PadRemoved(bool drivingPad, bool anotherPad = false, bool mobile = false)
    {
        if (!drivingPad || Device != InputDevice.Gamepad)
            return false;
        if (!anotherPad)
            SetDevice(mobile ? InputDevice.Touch : InputDevice.Keyboard);
        return true;
    }

    private void SetDevice(InputDevice device)
    {
        if (device == Device)
            return;
        if (TouchMode)
            Touch.ReleaseAll();
        if (TouchMode != (device == InputDevice.Touch))
            Switches++;
        Device = device;
        DeviceChanged?.Invoke(device);
    }

    public void FingerDown(ulong finger, Vector2 canvasPos, int canvasWidth, UiRect? interactButton, UiRect? autoFireButton = null, UiRect? brakeButton = null)
    {
        var switching = !TouchMode;
        SetDevice(InputDevice.Touch);
        Touch.FingerDown(finger, canvasPos, canvasWidth, interactButton, modeSwitch: switching, autoFireButton: autoFireButton, brakeButton: brakeButton);
    }

    /// <summary>A finger on the second screen (split mode), in its canvas pixels.</summary>
    public void UiFingerDown(ulong finger, Vector2 uiPos)
    {
        SetDevice(InputDevice.Touch);
        Touch.UiFingerDown(finger, uiPos);
    }

    public void UiFingerMove(ulong finger, Vector2 uiPos) => Touch.UiFingerMove(finger, uiPos);

    public void UiFingerUp(ulong finger) => Touch.UiFingerUp(finger);

    public void FingerMove(ulong finger, Vector2 canvasPos) => Touch.FingerMove(finger, canvasPos);

    public void FingerUp(ulong finger) => Touch.FingerUp(finger);

    public void FingerCancel(ulong finger) => Touch.FingerCancel(finger);

    /// <summary>The touch controls' input (nothing in controller mode).</summary>
    public InputState ReadTouch() => TouchMode ? Touch.Read() : default;
}

/// <summary>
/// Latch physical buttons before mapping them to actions. A quick press lasts one step, a held press
/// lasts until release, and a button held across a handoff needs a fresh down event. Polling and the
/// press event count only once, including for directional input.
/// </summary>
public sealed class ButtonLatch<T> where T : struct, Enum
{
    private readonly HashSet<T> _pressed = new();
    private readonly HashSet<T> _enabled = new();

    public void Press(T button)
    {
        _enabled.Add(button);
        _pressed.Add(button);
    }

    public bool Down(T button, bool held) => _pressed.Contains(button) || (held && _enabled.Contains(button));
    public void Consume() => _pressed.Clear();

    public void ReleaseAll()
    {
        _enabled.Clear();
        Consume();
    }
}

/// <summary>Remembers one-shot actions that arrive as events, such as Android's system Back gesture.</summary>
public sealed class PressLatch
{
    private InputState _pressed;

    public void Press(in InputState pressed) => _pressed = InputState.Combine(_pressed, pressed);

    /// <summary>The polled state with any latched presses added.</summary>
    public InputState Apply(in InputState polled) => InputState.Combine(polled, _pressed);

    /// <summary>A simulation step has seen the presses.</summary>
    public void Consume() => _pressed = default;
}

/// <summary>
/// The FPS counter's numbers, averaged over windows of <see cref="Window"/> seconds so the readout doesn't flicker:
/// frames per second and the frame's work time (whichever of CPU work or GPU time bounds it, without vsync waits).
/// </summary>
public sealed class FpsCounter
{
    public const float Window = 0.5f;

    private double _elapsed;
    private double _work;
    private int _frames;

    /// <summary>Frames per second over the last window (0 until the first window ends).</summary>
    public float Fps { get; private set; }

    /// <summary>Average work per frame (ms) over the last window: max(CPU work, GPU time), vsync waits excluded.</summary>
    public float WorkMs { get; private set; }

    /// <summary>One frame took <paramref name="seconds"/> of wall time, of which <paramref name="workMs"/> was work.</summary>
    public void Tick(double seconds, double workMs)
    {
        if (seconds <= 0)
            return;
        _elapsed += seconds;
        _work += workMs;
        _frames++;
        if (_elapsed < Window - 1e-6)
            return;
        Fps = (float)(_frames / _elapsed);
        WorkMs = (float)(_work / _frames);
        _elapsed = _work = 0;
        _frames = 0;
    }

    /// <summary>The readout, e.g. "60 (2ms)".</summary>
    public string Text => $"{Fps:0} ({WorkMs:0}ms)";
}

/// <summary>Safe-area insets in canvas pixels (display cutouts, rounded corners): HUD and touch buttons stay inside.</summary>
public readonly record struct SafeInsets(int Left, int Top, int Right, int Bottom)
{
    public static SafeInsets None => default;

    /// <summary>
    /// Grows every inset so that a box whose corner sits on the insets clears screen corners rounded at
    /// <paramref name="radius"/> canvas px: the box corner (d, d) is inside the curve when d >= r (1 - 1/sqrt 2).
    /// An edge's inset counts for both corners it touches, so a corner already cleared by its cutout stays as it is.
    /// </summary>
    public SafeInsets ClearCorners(float radius)
    {
        if (radius <= 0f)
            return this;
        var d = (int)MathF.Ceiling(radius * (1f - 1f / MathF.Sqrt(2f)));
        return new SafeInsets(Math.Max(Left, d), Math.Max(Top, d), Math.Max(Right, d), Math.Max(Bottom, d));
    }
}
