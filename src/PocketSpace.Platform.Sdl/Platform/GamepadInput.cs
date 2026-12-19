using System.Numerics;
using PocketSpace.Game;

namespace PocketSpace.Platform;

/// <summary>
/// SDL gamepads with hotplug: the first connected pad drives the ship. Polled once a frame after
/// the event queue is drained. Thrust, Shoot and Leave (Interact) follow <see cref="Bindings"/>; menus always use the
/// stick / D-pad, south (confirm), east (back) and Start (pause).
/// </summary>
public sealed unsafe class GamepadInput : IDisposable
{
    private readonly ButtonLatch<SdlGamepadButton> _buttons = new();
    private GamepadAxes _axes = new();
    private Vector2 _rawStick;

    private readonly List<(uint Id, SdlGamepad Pad, bool BuiltIn, bool Rumbles, bool SwitchPro)> _open = new();

    /// <summary>The player's controller bindings (hub Settings).</summary>
    public PadBindings Bindings { get; set; } = new();

    /// <summary>Whether a gamepad (by SDL name) is the device's own controls (the platform decides; null = none are).</summary>
    public Func<string, bool>? IsBuiltIn { get; set; }

    public bool Connected => _open.Count > 0;

    public bool IsDriving(uint id) => Connected && _open[0].Id == id;

    /// <summary>The pad driving the ship is the device's built-in controls.</summary>
    public bool ActiveBuiltIn => _open.Count > 0 && _open[0].BuiltIn;

    /// <summary>SDL reports rumble for the pad driving the ship.</summary>
    public bool ActiveRumbles => _open.Count > 0 && _open[0].Rumbles;

    /// <summary>Switch Pro controllers can turn even a 12 ms UI tick into a long buzz.</summary>
    public bool ActiveSwitchPro => Connected && _open[0].SwitchPro;

    public void Open(uint id)
    {
        if (_open.Exists(e => e.Id == id))
            return;
        try
        {
            var pad = Sdl.Gamepad.OpenGamepad(id);
            var name = Sdl.Gamepad.GetGamepadName(pad) ?? "";
            var builtIn = IsBuiltIn?.Invoke(name) == true;
            var rumbles = Sdl.PInvoke.GetBooleanProperty(Sdl.Gamepad.GetGamepadProperties(pad), Sdl.Constants.PropJoystickCapRumbleBoolean, 0) != 0;
            var switchPro = Sdl.Gamepad.GetRealGamepadType(pad) == SdlGamepadType.NintendoSwitchPro
                || Sdl.Gamepad.GetGamepadType(pad) == SdlGamepadType.NintendoSwitchPro
                || name.Contains("Switch Pro", StringComparison.OrdinalIgnoreCase);
            _open.Add((id, pad, builtIn, rumbles, switchPro));
            HostLog.Write($"[Gamepad] Connected: {name}{(builtIn ? " (built-in)" : "")}{(rumbles ? ", rumble" : ", no rumble")}");
            var mapping = Sdl.PInvoke.GetGamepadMapping(pad);
            if (mapping != null)
            {
                HostLog.Write($"[Gamepad] mapping: {System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)mapping)}");
                Sdl.PInvoke.Free(mapping);
            }
        }
        catch (SdlException e)
        {
            HostLog.Write($"[Gamepad] Couldn't open {id}: {e.Message}");
        }
    }

    /// <returns>True if it was the pad driving the ship (the first connected).</returns>
    public bool Close(uint id)
    {
        var index = _open.FindIndex(e => e.Id == id);
        if (index < 0)
            return false;
        _open[index].Pad.Dispose();
        _open.RemoveAt(index);
        HostLog.Write("[Gamepad] Disconnected");
        if (index == 0)
        {
            _buttons.ReleaseAll();
            _axes = new();
            _rawStick = default;
        }
        return index == 0;
    }

    /// <summary>
    /// Rumbles the pad that drives the ship: low and high motor (0..0xFFFF) for a time (ms); 0, 0, 0 stops it. Pads
    /// without rumble ignore it.
    /// </summary>
    public void Rumble(ushort low, ushort high, uint ms)
    {
        if (_open.Count == 0)
            return;
        try
        {
            Sdl.Gamepad.RumbleGamepad(_open[0].Pad, low, high, ms);
        }
        catch (SdlException)
        {
            // No rumble motors
        }
    }

    public void Press(SdlGamepadButton button) => _buttons.Press(button);

    /// <summary>Only the left stick and triggers are bound. Ignore unrelated axis motion.</summary>
    public bool AxisMotion(SdlGamepadAxis axis, short value)
    {
        var v = Math.Max(value / 32767f, -1f);
        switch (axis)
        {
            case SdlGamepadAxis.Leftx:
                _rawStick.X = v;
                return _axes.MoveStick(_rawStick);
            case SdlGamepadAxis.Lefty:
                _rawStick.Y = v;
                return _axes.MoveStick(_rawStick);
            case SdlGamepadAxis.LeftTrigger:
                return _axes.MoveTrigger(PadButton.LT, v);
            case SdlGamepadAxis.RightTrigger:
                return _axes.MoveTrigger(PadButton.RT, v);
            default:
                return false;
        }
    }

    public void ConsumeOneShots()
    {
        _buttons.Consume();
        _axes.Consume();
    }

    public void ReleaseAll()
    {
        _buttons.ReleaseAll();
        _axes.ReleaseAll();
    }

    public PocketSpace.Game.InputState Read()
    {
        if (_open.Count == 0)
            return default;
        var pad = _open[0].Pad;
        bool Button(SdlGamepadButton b) => _buttons.Down(b, Sdl.Gamepad.GetGamepadButton(pad, b));

        var x = _axes.Stick.X;
        var y = _axes.Stick.Y;
        uint held = _axes.Triggers;
        foreach (var b in PadBindings.Assignable)
            if (b is not (PadButton.LT or PadButton.RT) && Button(ToSdl(b)))
                held |= PadBindings.Bit(b);
        bool Held(PadButton b) => (held & PadBindings.Bit(b)) != 0;

        var turn = x;
        if (Button(SdlGamepadButton.DpadLeft))
            turn -= 1f;
        if (Button(SdlGamepadButton.DpadRight))
            turn += 1f;
        // Stick up is negative Y
        var thrust = MathF.Max(0f, -y);
        if (Button(SdlGamepadButton.DpadUp) || Held(Bindings.Thrust))
            thrust = 1f;
        // Menus: stick Y (down positive) and the D-pad
        var vertical = y;
        if (Button(SdlGamepadButton.DpadUp))
            vertical -= 1f;
        if (Button(SdlGamepadButton.DpadDown))
            vertical += 1f;

        return new PocketSpace.Game.InputState
        {
            Turn = Math.Clamp(turn, -1f, 1f),
            Thrust = thrust,
            Brake = Held(PadButton.LT) && Bindings.ActionOn(PadButton.LT) == null,
            // The right trigger is an alternate fire while nothing else uses it
            Fire = Held(Bindings.Shoot) || (Held(PadButton.RT) && Bindings.ActionOn(PadButton.RT) == null),
            Confirm = Button(SdlGamepadButton.South), // menus always confirm with south, whatever Shoot is on
            Vertical = Math.Clamp(vertical, -1f, 1f),
            // Directional steering: the stick (already dead-zoned) plus the D-pad's 8 directions
            Move = PocketSpace.Game.InputState.ClampLength(new System.Numerics.Vector2(Math.Clamp(turn, -1f, 1f), Math.Clamp(vertical, -1f, 1f))),
            Interact = Held(Bindings.Leave),
            // Start, or Back / Select (Android's Back key on built-in controls arrives as this button)
            Pause = Button(SdlGamepadButton.Start) || Button(SdlGamepadButton.Back),
            Back = Button(SdlGamepadButton.East),
            PadButtons = held,
        };
    }

    private static SdlGamepadButton ToSdl(PadButton button) =>
        button switch
        {
            PadButton.A => SdlGamepadButton.South,
            PadButton.B => SdlGamepadButton.East,
            PadButton.X => SdlGamepadButton.West,
            PadButton.Y => SdlGamepadButton.North,
            PadButton.LB => SdlGamepadButton.LeftShoulder,
            _ => SdlGamepadButton.RightShoulder,
        };

    public void Dispose()
    {
        foreach (var open in _open)
            open.Pad.Dispose();
        _open.Clear();
    }
}
