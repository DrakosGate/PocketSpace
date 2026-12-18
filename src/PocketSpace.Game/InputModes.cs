using System.Numerics;

namespace PocketSpace.Game;

/// <summary>
/// Last input wins: any key or gamepad input puts the game in controller mode (touch overlay hidden, controller
/// prompts), any touch puts it in touch mode (stick circle, pause and Interact buttons, touch prompts). The input
/// that switches still counts, except that a switching touch can't fire, tap or press Interact (see
/// <see cref="TouchInput.FingerDown"/>), and switching to controller mode lets go of every finger.
/// </summary>
public sealed class InputModeSwitch(InputDevice initial)
{
    public TouchInput Touch { get; } = new();

    /// <summary>The device used most recently (prompt glyphs).</summary>
    public InputDevice Device { get; private set; } = initial;

    /// <summary>Touch mode: draw the touch overlay and use touch prompts.</summary>
    public bool TouchMode => Device == InputDevice.Touch;

    /// <summary>Mode changes so far (logging).</summary>
    public int Switches { get; private set; }

    /// <summary>A key or gamepad button / stick was used.</summary>
    public void ControllerInput(InputDevice device)
    {
        if (device == InputDevice.Touch)
            throw new ArgumentException("Touch input goes through FingerDown.", nameof(device));
        if (TouchMode)
        {
            Touch.ReleaseAll();
            Switches++;
        }
        Device = device;
    }

    /// <summary>
    /// A gamepad was disconnected. True if it was the one being played with (the pad driving the ship, in controller
    /// mode with the gamepad last used), so the game should pause; an idle pad dropping while on touch or keyboard
    /// changes nothing.
    /// </summary>
    public bool PadRemoved(bool drivingPad) => drivingPad && Device == InputDevice.Gamepad;

    public void FingerDown(ulong finger, Vector2 canvasPos, int canvasWidth, UiRect? interactButton, UiRect? autoFireButton = null, UiRect? brakeButton = null)
    {
        var switching = !TouchMode;
        if (switching)
            Switches++;
        Device = InputDevice.Touch;
        Touch.FingerDown(finger, canvasPos, canvasWidth, interactButton, modeSwitch: switching, autoFireButton: autoFireButton, brakeButton: brakeButton);
    }

    /// <summary>A finger on the second screen (split mode), in its canvas pixels.</summary>
    public void UiFingerDown(ulong finger, Vector2 uiPos)
    {
        var switching = !TouchMode;
        if (switching)
            Switches++;
        Device = InputDevice.Touch;
        Touch.UiFingerDown(finger, uiPos, modeSwitch: switching);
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
/// Remembers button presses that arrive as events, so a press and release inside one frame (a quick tap of a
/// button, or adb's instant key events) is still seen by one simulation step. Polled state covers held buttons.
/// </summary>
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
