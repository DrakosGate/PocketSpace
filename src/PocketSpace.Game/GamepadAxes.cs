using System.Numerics;

namespace PocketSpace.Game;

/// <summary>
/// A stick or trigger takes control on the same edge that first affects play. After a handoff, small
/// changes to a held axis (including its return to rest) mustn't take control back. Each axis rearms
/// independently, with a little hysteresis at the edge of the dead zone.
/// </summary>
public sealed class GamepadAxes
{
    private const float StickDeadZone = 0.25f;
    private const float TriggerThreshold = 0.35f;
    private const float Hysteresis = 0.05f;

    private bool _ignoreStick;
    private Vector2 _stick, _pendingStick, _heldDirection;
    private uint _triggersDown, _ignoreTriggers, _pressed;

    public Vector2 Stick => _stick == Vector2.Zero ? _pendingStick : _stick;
    public uint Triggers => (_triggersDown & ~_ignoreTriggers) | _pressed;

    /// <returns>True on a fresh tilt of the left stick.</returns>
    public bool MoveStick(Vector2 raw)
    {
        var length = raw.Length();
        // A fast reversal can skip the neutral sample entirely. Moving back along the same
        // direction toward rest is still the old gesture.
        if (length <= StickDeadZone - Hysteresis ||
            (_ignoreStick && length > StickDeadZone && Vector2.Dot(raw, _heldDirection) <= 0))
        {
            _heldDirection = Vector2.Zero;
            _ignoreStick = false;
        }
        if (_ignoreStick || length <= StickDeadZone)
        {
            _stick = Vector2.Zero;
            return false;
        }
        var pressed = _heldDirection == Vector2.Zero;
        _heldDirection = raw;
        _stick = raw * (MathF.Min((length - StickDeadZone) / (1f - StickDeadZone), 1f) / length);
        // Keep a flick that starts and finishes between ticks. Never delay a release already seen by play.
        if (pressed || (_pendingStick != Vector2.Zero && _stick.LengthSquared() > _pendingStick.LengthSquared()))
            _pendingStick = _stick;
        return pressed;
    }

    /// <returns>True on a fresh pull. A short pull survives until a simulation step sees it.</returns>
    public bool MoveTrigger(PadButton trigger, float value)
    {
        uint bit = PadBindings.Bit(trigger);
        if (value <= TriggerThreshold - Hysteresis)
        {
            _triggersDown &= ~bit;
            _ignoreTriggers &= ~bit;
        }
        if (value <= TriggerThreshold || (_triggersDown & bit) != 0)
            return false;
        _triggersDown |= bit;
        _pressed |= bit;
        return true;
    }

    public void Consume()
    {
        _pressed = 0;
        _pendingStick = Vector2.Zero;
    }

    public void ReleaseAll()
    {
        _ignoreStick = _heldDirection != Vector2.Zero;
        _stick = Vector2.Zero;
        _ignoreTriggers = _triggersDown;
        Consume();
    }
}
