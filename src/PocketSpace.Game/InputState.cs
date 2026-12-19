using System.Numerics;

namespace PocketSpace.Game;

/// <summary>
/// Platform-neutral player intent for one simulation tick. Keyboard, gamepad and touch sources
/// each produce one of these and they are merged with <see cref="Combine"/>.
/// </summary>
public struct InputState
{
    /// <summary>-1 = rotate counter-clockwise (left), +1 = clockwise (right).</summary>
    public float Turn;

    /// <summary>0..1 forward thrust.</summary>
    public float Thrust;

    /// <summary>
    /// Raw movement direction for the Directional control scheme (x right, y down; length 0..1): the stick, the
    /// D-pad, WASD / arrows (8 directions) or the touch stick. Classic steering uses Turn / Thrust instead.
    /// </summary>
    public Vector2 Move;

    /// <summary>Hold to cut thrust while coasting, steering and firing.</summary>
    public bool Brake;
    public bool Fire;

    /// <summary>Menu navigation: -1 = up, +1 = down (arrows/WS, stick Y, D-pad).</summary>
    public float Vertical;

    /// <summary>Menu confirm besides fire (Enter).</summary>
    public bool Confirm;

    /// <summary>
    /// Held Interact button (keyboard R, gamepad Leave binding, touch interact button). Hub: press near the base or wormhole.
    /// Round: hold for fleeHoldSeconds to warp home.
    /// </summary>
    public bool Interact;

    /// <summary>The OS cancelled the Interact touch. A pending launch must not treat this as a tap.</summary>
    public bool InteractCanceled;

    /// <summary>Held pause button (Esc/P, gamepad Start); the game reacts to the press edge.</summary>
    public bool Pause;

    /// <summary>Held back / cancel button (gamepad east, Backspace): closes the Workshop and hub panels.</summary>
    public bool Back;

    /// <summary>
    /// A touch tap on the UI landed this tick at <see cref="TapPosition"/> (UI canvas pixels: the second screen's in
    /// split mode, else the main canvas). Menus, panels and cards hit-test this. One-shot.
    /// </summary>
    public bool Tap;
    public Vector2 TapPosition;

    /// <summary>A touch tap on the main screen at <see cref="FieldTapPosition"/> (main canvas pixels; the touch pause button). One-shot.</summary>
    public bool FieldTap;
    public Vector2 FieldTapPosition;

    /// <summary>The touch AUTO FIRE button was pressed this tick (switches the setting). One-shot.</summary>
    public bool AutoFireToggle;

    /// <summary>
    /// Touch drag on the UI this tick: how far (UI canvas pixels, + = down) the pointer finger moved, for scrolling
    /// lists. One-shot.
    /// </summary>
    public float DragY;

    /// <summary>A finger is held on the UI (outside flight) at <see cref="PointerPosition"/> (canvas pixels).</summary>
    public bool Pointer;
    public Vector2 PointerPosition;
    public bool PointerCanceled;

    /// <summary>
    /// Gamepad buttons held (or pressed since the last step), one bit per <see cref="PadButton"/>
    /// (<see cref="PadBindings.Bit"/>). Only the controller rebinding screen reads these.
    /// </summary>
    public uint PadButtons;

    /// <summary>Limits a direction to length 1 (a diagonal of two digital inputs, or two sources at once).</summary>
    public static Vector2 ClampLength(Vector2 v)
    {
        var length = v.Length();
        return length > 1f ? v / length : v;
    }

    public static InputState Combine(InputState a, InputState b) =>
        new()
        {
            Turn = Math.Clamp(a.Turn + b.Turn, -1f, 1f),
            Thrust = Math.Max(a.Thrust, b.Thrust),
            Move = ClampLength(a.Move + b.Move),
            Brake = a.Brake || b.Brake,
            Fire = a.Fire || b.Fire,
            Vertical = Math.Clamp(a.Vertical + b.Vertical, -1f, 1f),
            Confirm = a.Confirm || b.Confirm,
            Interact = a.Interact || b.Interact,
            InteractCanceled = a.InteractCanceled || b.InteractCanceled,
            Pause = a.Pause || b.Pause,
            Back = a.Back || b.Back,
            Tap = a.Tap || b.Tap,
            TapPosition = a.Tap ? a.TapPosition : b.TapPosition,
            FieldTap = a.FieldTap || b.FieldTap,
            FieldTapPosition = a.FieldTap ? a.FieldTapPosition : b.FieldTapPosition,
            AutoFireToggle = a.AutoFireToggle || b.AutoFireToggle,
            Pointer = a.Pointer || b.Pointer,
            PointerCanceled = a.PointerCanceled || b.PointerCanceled,
            PointerPosition = a.Pointer ? a.PointerPosition : b.PointerPosition,
            DragY = a.DragY + b.DragY,
            PadButtons = a.PadButtons | b.PadButtons,
        };
}

/// <summary>The input device used most recently; picks the button glyphs in prompts.</summary>
public enum InputDevice
{
    Keyboard,
    Gamepad,
    Touch,
}
