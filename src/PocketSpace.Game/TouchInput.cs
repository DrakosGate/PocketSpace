using System.Numerics;

namespace PocketSpace.Game;

/// <summary>
/// Touch controls (Android and desktop touch screens). A finger that lands on
/// the left half becomes a floating virtual stick: x = turn, up = thrust. Any finger on the right
/// half fires while held, except the Interact button (bottom-right), which holds Interact and is never a
/// fire press or a menu tap. Positions are kept in canvas pixels so the overlay can be drawn there.
/// In split mode (<see cref="SplitUi"/>) the menus are on the second screen: main-screen fingers only steer, fire and
/// tap the pause button, and second-screen fingers (<see cref="UiFingerDown"/>) only tap and point at the UI.
/// </summary>
public sealed class TouchInput
{
    private const float StickRadius = 28f; // canvas pixels

    private readonly Dictionary<ulong, Vector2> _fireFingers = new();
    private readonly HashSet<ulong> _interactFingers = new();
    private readonly List<(ulong Finger, Vector2 Position)> _held = new(); // every finger off the Interact button, oldest first
    private ulong? _stickFinger;
    private Vector2 _stickOrigin;
    private Vector2 _stickPosition;
    private Vector2? _pendingTap;
    private Vector2? _pendingFieldTap;
    private readonly List<(ulong Finger, Vector2 Position)> _uiHeld = new(); // second-screen fingers, oldest first
    private bool _pendingFire; // a press that lifts within the frame still counts once (no lost inputs)
    private bool _pendingInteract;

    /// <summary>A finger has touched the screen at least once (show touch UI such as the pause button).</summary>
    public bool Used { get; private set; }

    /// <summary>The UI is on the second screen: main-screen touches no longer tap or point at it.</summary>
    public bool SplitUi { get; set; }

    /// <summary>Drops the pending tap once a simulation step has seen it (taps are one-shot).</summary>
    public void ConsumeTap()
    {
        _pendingTap = null;
        _pendingFieldTap = null;
        _pendingFire = _pendingInteract = false;
    }

    /// <summary>A finger on the second screen (split mode), in its canvas pixels: a UI tap and pointer, never fire or the stick.</summary>
    public void UiFingerDown(ulong finger, Vector2 uiPos, bool modeSwitch = false)
    {
        Used = true;
        if (modeSwitch)
            return; // like the main screen: the touch that switches to touch mode never taps
        _pendingTap = uiPos;
        _uiHeld.Add((finger, uiPos));
    }

    public void UiFingerMove(ulong finger, Vector2 uiPos)
    {
        var index = _uiHeld.FindIndex(h => h.Finger == finger);
        if (index >= 0)
            _uiHeld[index] = (finger, uiPos);
    }

    public void UiFingerUp(ulong finger) => _uiHeld.RemoveAll(h => h.Finger == finger);

    /// <param name="canvasPos">The finger in canvas pixels.</param>
    /// <param name="interactButton">The on-screen Interact button while it is shown, else null.</param>
    /// <param name="modeSwitch">
    /// This touch switched from controller mode to touch mode: it may grab the stick, but never fires, taps or
    /// presses Interact (the buttons weren't on screen yet), so a switch can't shoot or pick a card by accident.
    /// </param>
    public void FingerDown(ulong finger, Vector2 canvasPos, int canvasWidth, UiRect? interactButton, bool modeSwitch = false)
    {
        Used = true;
        if (modeSwitch)
        {
            if (_stickFinger == null && canvasPos.X < canvasWidth / 2f)
            {
                _stickFinger = finger;
                _stickOrigin = _stickPosition = canvasPos;
            }
            return; // otherwise inert until lifted
        }
        if (interactButton is { } button && button.Contains(canvasPos))
        {
            _interactFingers.Add(finger); // not a fire press, not a tap
            _pendingInteract = true;
            return;
        }
        _pendingFieldTap = canvasPos; // the pause button hit-tests this
        if (!SplitUi)
        {
            _pendingTap = canvasPos; // menus hit-test this
            _held.Add((finger, canvasPos));
        }
        if (_stickFinger == null && canvasPos.X < canvasWidth / 2f)
        {
            _stickFinger = finger;
            _stickOrigin = _stickPosition = canvasPos;
        }
        else
        {
            _fireFingers[finger] = canvasPos;
            _pendingFire = true;
        }
    }

    public void FingerMove(ulong finger, Vector2 canvasPos)
    {
        if (_stickFinger == finger)
            _stickPosition = canvasPos;
        var index = _held.FindIndex(h => h.Finger == finger);
        if (index >= 0)
            _held[index] = (finger, canvasPos);
    }

    public void FingerUp(ulong finger)
    {
        if (_stickFinger == finger)
            _stickFinger = null;
        _fireFingers.Remove(finger);
        _interactFingers.Remove(finger);
        _held.RemoveAll(h => h.Finger == finger);
    }

    /// <summary>
    /// Controller input took over: drops every finger (no stuck stick, fire or Interact from a finger left on the
    /// glass) and any unconsumed tap. Fingers still down stay ignored until lifted, since their moves and lifts
    /// no longer match anything.
    /// </summary>
    public void ReleaseAll()
    {
        _stickFinger = null;
        _fireFingers.Clear();
        _interactFingers.Clear();
        _held.Clear();
        _uiHeld.Clear();
        _pendingTap = null;
        _pendingFieldTap = null;
        _pendingFire = _pendingInteract = false;
    }

    /// <summary>A finger is driving the virtual stick (the overlay circle is drawn).</summary>
    public bool StickActive => _stickFinger != null;

    public InputState Read()
    {
        var state = new InputState
        {
            Fire = _fireFingers.Count > 0 || _pendingFire,
            Interact = _interactFingers.Count > 0 || _pendingInteract,
            Tap = _pendingTap.HasValue,
            TapPosition = _pendingTap ?? default,
            FieldTap = _pendingFieldTap.HasValue,
            FieldTapPosition = _pendingFieldTap ?? default,
        };
        // The newest finger on the UI's screen (e.g. on the Buy button)
        var pointers = SplitUi ? _uiHeld : _held;
        state.Pointer = pointers.Count > 0;
        state.PointerPosition = pointers.Count > 0 ? pointers[^1].Position : default;
        if (_stickFinger != null)
        {
            var offset = (_stickPosition - _stickOrigin) / StickRadius;
            if (offset.Length() > 1f)
                offset = Vector2.Normalize(offset);
            state.Move = offset; // Directional steering applies its own dead zone
            if (offset.Length() > 0.2f)
            {
                state.Turn = offset.X;
                state.Thrust = MathF.Max(0f, -offset.Y);
            }
        }
        return state;
    }

    public void DrawOverlay(Canvas canvas)
    {
        if (_stickFinger == null)
            return;
        var color = Canvas.Rgb(90, 90, 110);
        canvas.Circle((int)_stickOrigin.X, (int)_stickOrigin.Y, (int)StickRadius, color);
        var knob = _stickPosition - _stickOrigin;
        if (knob.Length() > StickRadius)
            knob = Vector2.Normalize(knob) * StickRadius;
        canvas.Circle((int)(_stickOrigin.X + knob.X), (int)(_stickOrigin.Y + knob.Y), 6, color);
    }
}
