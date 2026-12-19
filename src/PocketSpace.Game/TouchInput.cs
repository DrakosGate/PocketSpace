using System.Numerics;

namespace PocketSpace.Game;

/// <summary>Size of the virtual stick (hub Settings "STICK SIZE", saved).</summary>
public enum StickSize
{
    Small,
    Normal,
    Large,
}

/// <summary>
/// Touch controls (iOS, Android and desktop touch screens). While the ship is flying (<see cref="Flight"/>) a finger
/// that lands on the left half becomes a floating virtual stick (x = turn, up = thrust) and any finger on the right
/// half fires while held, except on the Interact, Brake and Auto Fire buttons in the bottom right.
/// Brake lets the ship turn while coasting. With <see cref="AutoFire"/> on, nothing needs holding to fire, so
/// a finger landing anywhere but those buttons can start the stick. Otherwise (menus, panels,
/// level-up cards) a finger is only a pointer: it taps what it lifts off without moving far (<see cref="TapSlop"/>)
/// and drags to scroll, and never steers or fires. Positions are kept in canvas pixels so the overlay can be drawn
/// there. In split mode (<see cref="SplitUi"/>) the menus are on the second screen: main-screen fingers only steer,
/// fire and tap the pause button, and second-screen fingers (<see cref="UiFingerDown"/>) only tap, point and drag.
/// </summary>
public sealed class TouchInput
{
    /// <summary>The virtual stick's radius in canvas pixels: full deflection this far from where the finger landed.</summary>
    public float StickRadius { get; set; } = RadiusFor(StickSize.Normal);

    /// <summary>The stick radius (canvas pixels) for a STICK SIZE; Large still fits a 270 px short side.</summary>
    public static float RadiusFor(StickSize size) =>
        size switch
        {
            StickSize.Small => 22f,
            StickSize.Large => 36f,
            _ => 28f,
        };

    /// <summary>
    /// AUTO FIRE is on (set by the host each frame): the weapons fire on their own, so the stick can start anywhere on
    /// the screen, not only on the left half; fingers on the Interact and AUTO FIRE buttons still press them.
    /// </summary>
    public bool AutoFire { get; set; }

    /// <summary>The main-screen pause target, including over cards in split mode. Empty when unavailable.</summary>
    public UiRect PauseButton { get; set; }
    public UiRect WarpPrompt { get; set; }
    public UiRect SecondWarpPrompt { get; set; }

    /// <summary>A UI finger that moves further than this (canvas pixels) is a drag, and lifting it taps nothing.</summary>
    public const float TapSlop = 6f;

    private enum Role
    {
        Stick,
        Fire,
        Interact,
        Brake,

        /// <summary>On the AUTO FIRE button: switched it when it landed; never fires or taps.</summary>
        Toggle,

        /// <summary>A pointer on the UI (taps on release, drags).</summary>
        Ui,

        /// <summary>Ignored until lifted: the controls it belonged to went away.</summary>
        Inert,
    }

    private sealed class Finger(Role role, Vector2 down, bool secondScreen)
    {
        public Role Role = role;
        public readonly Vector2 Down = down;
        public Vector2 Position = down;
        public bool Moved; // past the tap slop: a drag
        public readonly bool SecondScreen = secondScreen;
    }

    private readonly Dictionary<ulong, Finger> _fingers = new(); // main-screen fingers
    private readonly Dictionary<ulong, Finger> _uiFingers = new(); // second-screen fingers (split mode)
    private readonly List<Finger> _pointers = new(); // UI fingers down, oldest first
    private ulong? _stickFinger;
    private Vector2 _stickOrigin;
    private Vector2 _stickPosition;
    private Vector2? _pendingTap;
    private Vector2? _pendingFieldTap;
    private float _dragY;
    private bool _pendingFire; // a press that lifts within the frame still counts once (no lost inputs)
    private bool _pendingBrake;
    private bool _pendingInteract;
    private bool _interactCanceled, _pointerCanceled;
    private bool _pendingToggle;
    private bool _flight = true;

    /// <summary>A finger has touched the screen at least once (show touch UI such as the pause button).</summary>
    public bool Used { get; private set; }

    /// <summary>The UI is on the second screen: main-screen touches no longer tap or point at it.</summary>
    public bool SplitUi { get; set; }

    /// <summary>
    /// The ship is flying (<see cref="PocketSpaceGame.FlightControls"/>): fingers steer, fire and press Interact.
    /// Off, they only tap, point and drag. Fingers down when this changes are ignored until lifted, so a finger on
    /// the stick can't pick a level-up card and a finger on a menu can't fire.
    /// </summary>
    public bool Flight
    {
        get => _flight;
        set
        {
            if (_flight == value)
                return;
            _flight = value;
            foreach (var finger in _fingers.Values.Concat(_uiFingers.Values))
                if (!value || finger.Role != Role.Interact) // keep a hold that resumed flight from Pause
                    finger.Role = Role.Inert;
            _pointers.Clear();
            _stickFinger = null;
            ConsumeTap();
        }
    }

    /// <summary>Drops the pending tap, drag and quick presses once a simulation step has seen them (one-shot).</summary>
    public void ConsumeTap()
    {
        _pendingTap = null;
        _pendingFieldTap = null;
        _dragY = 0f;
        _pendingFire = _pendingBrake = _pendingInteract = _pendingToggle = _interactCanceled = _pointerCanceled = false;
    }

    /// <summary>A finger on the second screen (split mode), in its canvas pixels: a UI pointer, never fire or the stick.</summary>
    public void UiFingerDown(ulong finger, Vector2 uiPos)
    {
        Used = true;
        if (SecondWarpPrompt.Contains(uiPos))
        {
            _uiFingers[finger] = new Finger(Role.Interact, uiPos, secondScreen: true);
            _pendingInteract = true;
            return;
        }
        var f = new Finger(Role.Ui, uiPos, secondScreen: true);
        _uiFingers[finger] = f;
        _pointers.Add(f);
    }

    public void UiFingerMove(ulong finger, Vector2 uiPos)
    {
        if (_uiFingers.TryGetValue(finger, out var f))
            MovePointer(f, uiPos);
    }

    public void UiFingerUp(ulong finger)
    {
        if (_uiFingers.Remove(finger, out var f))
            LiftPointer(f);
    }

    public void UiFingerCancel(ulong finger)
    {
        if (!_uiFingers.Remove(finger, out var f))
            return;
        if (f.Role == Role.Interact)
        {
            _pendingInteract = false;
            _interactCanceled = true;
        }
        _pointerCanceled |= _pointers.Remove(f) && !_flight;
    }

    /// <param name="canvasPos">The finger in canvas pixels.</param>
    /// <param name="interactButton">The Interact target when available in flight, else null.</param>
    /// <param name="autoFireButton">The AUTO FIRE target when available in flight, else null.</param>
    /// <param name="modeSwitch">
    /// The first finger can steer, fire or use visible UI. Don't activate a flight button that was hidden
    /// when it landed, or turn a touch in that button's footprint into a shot.
    /// </param>
    public void FingerDown(ulong finger, Vector2 canvasPos, int canvasWidth, UiRect? interactButton, bool modeSwitch = false, UiRect? autoFireButton = null, UiRect? brakeButton = null)
    {
        Used = true;
        if (PauseButton.Contains(canvasPos))
        {
            if (!modeSwitch)
                _pendingFieldTap = canvasPos;
            return;
        }
        var role = Role.Inert;
        if (_flight)
        {
            if (brakeButton is { } stop && stop.Contains(canvasPos))
                role = Role.Brake;
            else if (WarpPrompt.Contains(canvasPos) || (interactButton is { } button && button.Contains(canvasPos)))
                role = Role.Interact;
            else if (autoFireButton is { } toggle && toggle.Contains(canvasPos))
                role = Role.Toggle;
            else if (_stickFinger == null && (AutoFire || canvasPos.X < canvasWidth / 2f))
            {
                role = Role.Stick;
                _stickFinger = finger;
                _stickOrigin = _stickPosition = canvasPos;
            }
            else
                role = Role.Fire;

            if (modeSwitch && role is Role.Interact or Role.Toggle or Role.Brake)
                return;
            _pendingBrake |= role == Role.Brake;
            _pendingInteract |= role == Role.Interact;
            _pendingToggle |= role == Role.Toggle;
            _pendingFire |= role == Role.Fire;
            if (role is Role.Stick or Role.Fire)
                _pendingFieldTap = canvasPos; // the visible wormhole seed prompt also accepts the first touch
        }
        else if (!SplitUi && WarpPrompt.Contains(canvasPos))
        {
            role = Role.Interact;
            _pendingInteract = true;
        }
        else if (!SplitUi)
            role = Role.Ui; // menus are on this screen
        var f = new Finger(role, canvasPos, secondScreen: false);
        _fingers[finger] = f;
        if (role == Role.Ui)
            _pointers.Add(f);
    }

    public void FingerMove(ulong finger, Vector2 canvasPos)
    {
        if (!_fingers.TryGetValue(finger, out var f))
            return;
        if (f.Role == Role.Stick)
            _stickPosition = canvasPos;
        else if (f.Role == Role.Ui)
            MovePointer(f, canvasPos);
        f.Position = canvasPos;
    }

    public void FingerUp(ulong finger)
    {
        if (!_fingers.Remove(finger, out var f))
            return;
        if (_stickFinger == finger)
            _stickFinger = null;
        if (f.Role == Role.Ui)
            LiftPointer(f);
    }

    /// <summary>
    /// The system took the finger away (SDL FingerCanceled: a system gesture, or the app going to the background):
    /// it lets go like a lift, but never taps what was under it.
    /// </summary>
    public void FingerCancel(ulong finger)
    {
        if (!_fingers.Remove(finger, out var f))
            return;
        if (f.Role == Role.Interact)
        {
            _pendingInteract = false;
            _interactCanceled = true;
        }
        if (f.Role == Role.Brake)
            _pendingBrake = false;
        if (_stickFinger == finger)
            _stickFinger = null;
        _pointerCanceled |= _pointers.Remove(f) && !_flight;
    }

    private void MovePointer(Finger f, Vector2 position)
    {
        if (f.Role != Role.Ui)
            return;
        // The newest finger drags (two fingers down don't scroll twice as fast)
        if (_pointers.Count > 0 && _pointers[^1] == f)
            _dragY += position.Y - f.Position.Y;
        f.Position = position;
        if (Vector2.Distance(position, f.Down) > TapSlop)
            f.Moved = true;
    }

    private void LiftPointer(Finger f)
    {
        _pointers.Remove(f);
        if (f.Role == Role.Ui && !f.Moved)
            _pendingTap = f.Down; // a tap lands where the finger went down (what was under it then)
    }

    /// <summary>
    /// Controller input took over, or the app went to the background or came back: drops every finger (no stuck stick, fire or Interact from a finger left on the
    /// glass) and any unconsumed tap. Fingers still down stay ignored until lifted, since their moves and lifts
    /// no longer match anything (and a finger held across the background may never get its lift).
    /// </summary>
    public void ReleaseAll()
    {
        _fingers.Clear();
        _uiFingers.Clear();
        ConsumeTap();
        _pointerCanceled = !_flight && _pointers.Count > 0;
        _pointers.Clear();
        _stickFinger = null;
    }

    /// <summary>A finger is driving the virtual stick (the overlay circle is drawn).</summary>
    public bool StickActive => _stickFinger != null;

    public InputState Read()
    {
        var firing = false;
        var interacting = false;
        var braking = false;
        foreach (var f in _fingers.Values)
        {
            firing |= f.Role == Role.Fire;
            braking |= f.Role == Role.Brake;
            interacting |= f.Role == Role.Interact;
        }
        foreach (var f in _uiFingers.Values)
            interacting |= f.Role == Role.Interact;
        var state = new InputState
        {
            Brake = braking || _pendingBrake,
            Fire = firing || _pendingFire,
            Interact = interacting || _pendingInteract,
            InteractCanceled = _interactCanceled,
            PointerCanceled = _pointerCanceled,
            Tap = _pendingTap.HasValue,
            TapPosition = _pendingTap ?? default,
            FieldTap = _pendingFieldTap.HasValue,
            FieldTapPosition = _pendingFieldTap ?? default,
            AutoFireToggle = _pendingToggle,
            DragY = _dragY,
        };
        // The newest finger on the UI (e.g. holding the Buy button)
        state.Pointer = _pointers.Count > 0;
        state.PointerPosition = _pointers.Count > 0 ? _pointers[^1].Position : default;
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
