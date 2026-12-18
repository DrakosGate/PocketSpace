using PocketSpace.Game;

namespace PocketSpace.Platform;

/// <summary>
/// SDL gamepads with hotplug: the first connected pad drives the ship. Polled once a frame after
/// the event queue is drained. Thrust, Shoot and Leave (Interact) follow <see cref="Bindings"/>; menus always use the
/// stick / D-pad, A (confirm), B (back) and Start (pause).
/// </summary>
public sealed unsafe class GamepadInput : IDisposable
{
    private const float StickDeadZone = 0.25f;

    /// <summary>A trigger counts as pressed past this (0..1).</summary>
    public const float TriggerThreshold = 0.35f;

    private readonly List<(uint Id, SdlGamepad Pad, bool BuiltIn, bool Rumbles)> _open = new();

    /// <summary>The player's controller bindings (hub Settings).</summary>
    public PadBindings Bindings { get; set; } = new();

    /// <summary>Whether a gamepad (by SDL name) is the device's own controls (the platform decides; null = none are).</summary>
    public Func<string, bool>? IsBuiltIn { get; set; }

    public bool Connected => _open.Count > 0;

    /// <summary>The pad driving the ship is the device's built-in controls.</summary>
    public bool ActiveBuiltIn => _open.Count > 0 && _open[0].BuiltIn;

    /// <summary>SDL reports rumble for the pad driving the ship.</summary>
    public bool ActiveRumbles => _open.Count > 0 && _open[0].Rumbles;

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
            _open.Add((id, pad, builtIn, rumbles));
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

    public PocketSpace.Game.InputState Read()
    {
        if (_open.Count == 0)
            return default;
        var pad = _open[0].Pad;
        float Axis(SdlGamepadAxis a) => Math.Max(Sdl.Gamepad.GetGamepadAxis(pad, a) / 32767f, -1f);
        bool Button(SdlGamepadButton b) => Sdl.Gamepad.GetGamepadButton(pad, b);

        var x = Axis(SdlGamepadAxis.Leftx);
        var y = Axis(SdlGamepadAxis.Lefty);
        var length = MathF.Sqrt(x * x + y * y);
        if (length <= StickDeadZone)
            x = y = 0f;
        else
        {
            var scaled = MathF.Min((length - StickDeadZone) / (1f - StickDeadZone), 1f) / length;
            x *= scaled;
            y *= scaled;
        }

        uint held = 0;
        foreach (var b in PadBindings.Assignable)
            if (b is PadButton.LT or PadButton.RT
                    ? Axis(b == PadButton.LT ? SdlGamepadAxis.LeftTrigger : SdlGamepadAxis.RightTrigger) > TriggerThreshold
                    : Button(ToSdl(b)))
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
            // The Shoot binding fires (A by default); the right trigger is an alternate fire while nothing else uses it
            Fire = Held(Bindings.Shoot) || (Held(PadButton.RT) && Bindings.ActionOn(PadButton.RT) == null),
            Confirm = Button(SdlGamepadButton.South), // menus: A always confirms, whatever Shoot is on
            Vertical = Math.Clamp(vertical, -1f, 1f),
            // Directional steering: the stick (already dead-zoned) plus the D-pad's 8 directions
            Move = PocketSpace.Game.InputState.ClampLength(new System.Numerics.Vector2(Math.Clamp(turn, -1f, 1f), Math.Clamp(vertical, -1f, 1f))),
            Interact = Held(Bindings.Leave), // Y by default
            // Start, or Back / Select (Android's Back key on built-in controls arrives as this button)
            Pause = Button(SdlGamepadButton.Start) || Button(SdlGamepadButton.Back),
            Back = Button(SdlGamepadButton.East), // B
            PadButtons = held,
        };
    }

    /// <summary>What a button press means, for presses shorter than a frame (see <see cref="PocketSpace.Game.PressLatch"/>).</summary>
    public PocketSpace.Game.InputState Pressed(SdlGamepadButton button)
    {
        var state = button switch
        {
            SdlGamepadButton.South => new PocketSpace.Game.InputState { Confirm = true },
            SdlGamepadButton.Start or SdlGamepadButton.Back => new() { Pause = true },
            SdlGamepadButton.East => new() { Back = true },
            _ => default,
        };
        return Bound(state, FromSdl(button));
    }

    /// <summary>A trigger pulled past the threshold, as a press (see <see cref="Pressed(SdlGamepadButton)"/>).</summary>
    public PocketSpace.Game.InputState TriggerPressed(bool left) =>
        Bound(left ? default : new PocketSpace.Game.InputState { Fire = Bindings.ActionOn(PadButton.RT) == null }, left ? PadButton.LT : PadButton.RT);

    // Adds the bound action (and the raw button bit) of a press
    private PocketSpace.Game.InputState Bound(PocketSpace.Game.InputState state, PadButton button)
    {
        if (button == PadButton.None)
            return state;
        state.PadButtons |= PadBindings.Bit(button);
        switch (Bindings.ActionOn(button))
        {
            case PadAction.Shoot:
                state.Fire = true;
                break;
            case PadAction.Leave:
                state.Interact = true;
                break;
            // Thrust is held, not pressed: the poll sees it
        }
        return state;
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

    private static PadButton FromSdl(SdlGamepadButton button) =>
        button switch
        {
            SdlGamepadButton.South => PadButton.A,
            SdlGamepadButton.East => PadButton.B,
            SdlGamepadButton.West => PadButton.X,
            SdlGamepadButton.North => PadButton.Y,
            SdlGamepadButton.LeftShoulder => PadButton.LB,
            SdlGamepadButton.RightShoulder => PadButton.RB,
            _ => PadButton.None,
        };

    public void Dispose()
    {
        foreach (var open in _open)
            open.Pad.Dispose();
        _open.Clear();
    }
}
