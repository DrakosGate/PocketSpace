namespace PocketSpace.Platform;

/// <summary>
/// SDL gamepads with hotplug: the first connected pad drives the ship. Polled once a frame after
/// the event queue is drained.
/// </summary>
public sealed unsafe class GamepadInput : IDisposable
{
    private const float StickDeadZone = 0.25f;
    private const float TriggerThreshold = 0.35f;

    private readonly List<(uint Id, SdlGamepad Pad)> _open = new();

    public bool Connected => _open.Count > 0;

    public void Open(uint id)
    {
        if (_open.Exists(e => e.Id == id))
            return;
        try
        {
            var pad = Sdl.Gamepad.OpenGamepad(id);
            _open.Add((id, pad));
            HostLog.Write($"[Gamepad] Connected: {Sdl.Gamepad.GetGamepadName(pad)}");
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

    public void Close(uint id)
    {
        var index = _open.FindIndex(e => e.Id == id);
        if (index < 0)
            return;
        _open[index].Pad.Dispose();
        _open.RemoveAt(index);
        HostLog.Write("[Gamepad] Disconnected");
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

        var turn = x;
        if (Button(SdlGamepadButton.DpadLeft))
            turn -= 1f;
        if (Button(SdlGamepadButton.DpadRight))
            turn += 1f;
        // Stick up is negative Y
        var thrust = MathF.Max(0f, -y);
        if (Button(SdlGamepadButton.DpadUp))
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
            // A (South) fires; the right trigger is an alternate fire
            Fire =
                Button(SdlGamepadButton.South)
                || Axis(SdlGamepadAxis.RightTrigger) > TriggerThreshold,
            Vertical = Math.Clamp(vertical, -1f, 1f),
            // Directional steering: the stick (already dead-zoned) plus the D-pad's 8 directions
            Move = PocketSpace.Game.InputState.ClampLength(new System.Numerics.Vector2(Math.Clamp(turn, -1f, 1f), Math.Clamp(vertical, -1f, 1f))),
            Interact = Button(SdlGamepadButton.North), // Y
            // Start, or Back / Select (Android's Back key on built-in controls arrives as this button)
            Pause = Button(SdlGamepadButton.Start) || Button(SdlGamepadButton.Back),
            Back = Button(SdlGamepadButton.East), // B
        };
    }

    /// <summary>What a button press means, for presses shorter than a frame (see <see cref="PocketSpace.Game.PressLatch"/>).</summary>
    public static PocketSpace.Game.InputState Pressed(SdlGamepadButton button) =>
        button switch
        {
            SdlGamepadButton.South => new() { Fire = true },
            SdlGamepadButton.North => new() { Interact = true },
            SdlGamepadButton.Start or SdlGamepadButton.Back => new() { Pause = true },
            SdlGamepadButton.East => new() { Back = true },
            _ => default,
        };

    public void Dispose()
    {
        foreach (var (_, pad) in _open)
            pad.Dispose();
        _open.Clear();
    }
}
