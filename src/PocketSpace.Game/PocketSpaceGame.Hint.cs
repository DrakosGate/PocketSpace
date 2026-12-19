using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

// First-zone controls hint: entering a zone from the hub shows the controls (with the current bindings) over the
// frozen countdown until it's dismissed. Confirm (gamepad south, Enter, Space, a tap) dismisses it for this zone;
// Interact (the Leave button, R, the touch action button) hides it for good (saved).
public sealed partial class PocketSpaceGame
{
    private const float HintGuard = 0.3f;

    private bool _hintArmed;
    private float _hintGuard;

    /// <summary>The controls hint is on screen; the round (countdown included) waits for it.</summary>
    public bool ControlsHintOpen { get; private set; }

    /// <summary>Offer the hint when entering a zone from the hub (headless tests and bots switch it off).</summary>
    public bool ControlsHintEnabled { get; set; } = true;

    /// <summary>The hint will show on the next zone entry (not hidden for good).</summary>
    public bool ControlsHintWanted => ControlsHintEnabled && Settings.HideControlsHint != true;

    private void OfferControlsHint()
    {
        if (!ControlsHintWanted || Phase is not (GamePhase.Countdown or GamePhase.Playing))
            return;
        ControlsHintOpen = true;
        _hintArmed = false;
        _hintGuard = HintGuard;
    }

    /// <summary>The touch buttons under the hint: OK (dismiss this time) and NEVER SHOW AGAIN.</summary>
    public (UiRect Ok, UiRect Hide) ControlsHintButtons
    {
        get
        {
            var box = ControlsHintBox;
            var h = PixelFont.Height() + 10;
            var y = box.Y + box.H - h - 8;
            var okW = PixelFont.Measure("OK") + 24;
            var hideW = PixelFont.Measure("NEVER SHOW AGAIN") + 16;
            var gap = 8;
            if (okW + gap + hideW > box.W - 12)
                hideW = box.W - 12 - gap - okW;
            var x = box.X + (box.W - okW - gap - hideW) / 2;
            return (new UiRect(x, y, okW, h), new UiRect(x + okW + gap, y, hideW, h));
        }
    }

    /// <summary>The hint panel's rectangle.</summary>
    public UiRect ControlsHintBox
    {
        get
        {
            var lines = ControlsHintLines();
            var line = PixelFont.LineHeight() + 3;
            var h = PixelFont.Height(2) + 16 + lines.Count * line + 10 + PixelFont.Height() + 22;
            var widest = Math.Max(lines.Max(l => PixelFont.Measure(l.Keys) + PixelFont.Measure(l.Action)) + 40,
                PixelFont.Measure(TouchUi ? "OK NEVER SHOW AGAIN" : ControlsHintFooter) + 40);
            var w = Math.Min(UiWidth - 12, Math.Max(240, widest));
            h = Math.Min(h, UiHeight - 8);
            return new UiRect((UiWidth - w) / 2, Math.Max(4, (UiHeight - h) / 2), w, h);
        }
    }

    /// <summary>The control list for the device in use, with the player's bindings: (keys, what they do).</summary>
    public List<(string Keys, string Action)> ControlsHintLines()
    {
        var pad = Settings.Pad;
        var directional = Controls == ControlScheme.Directional;
        var lines = new List<(string, string)>();
        switch (ActiveDevice)
        {
            case InputDevice.Gamepad:
                if (directional)
                    lines.Add(("STICK", "STEER AND THRUST"));
                else
                {
                    lines.Add(("STICK LEFT-RIGHT", "STEER"));
                    lines.Add((pad.Thrust == PadButton.None ? "STICK UP" : $"STICK UP OR {PadLabels[pad.Thrust]}", "THRUST"));
                }
                if (pad.ActionOn(PadButton.LT) == null && !Config.Ship.Anchored)
                    lines.Add(($"HOLD {PadLabels[PadButton.LT]}", "TURN WITHOUT THRUST"));
                lines.Add((PadLabels[pad.Shoot], "SHOOT"));
                lines.Add(($"HOLD {PadLabels[pad.Leave]}", "Return to The Hold"));
                break;
            case InputDevice.Touch:
                lines.Add(directional ? ("LEFT STICK", "STEER AND THRUST") : ("STICK LEFT-RIGHT", "STEER"));
                if (!directional)
                    lines.Add(("STICK UP", "THRUST"));
                if (!Config.Ship.Anchored)
                    lines.Add(("HOLD SQUARE", "TURN WITHOUT THRUST"));
                lines.Add(("HOLD RIGHT SIDE", "SHOOT"));
                lines.Add(("HOLD DIAMOND", "Return to The Hold"));
                break;
            default:
                if (directional)
                    lines.Add(("ARROWS OR WASD", "STEER AND THRUST"));
                else
                {
                    lines.Add(("LEFT-RIGHT OR A-D", "STEER"));
                    lines.Add(("UP OR W", "THRUST"));
                }
                if (!Config.Ship.Anchored)
                    lines.Add(("HOLD B", "TURN WITHOUT THRUST"));
                lines.Add(("SPACE", "SHOOT"));
                lines.Add(("HOLD R", "Return to The Hold"));
                break;
        }
        return lines;
    }

    /// <summary>The dismiss line under the list (controller / keyboard; touch shows buttons instead).</summary>
    public string ControlsHintFooter => ActiveDevice switch
    {
        // Confirm takes priority when Leave is bound to the same button.
        InputDevice.Gamepad when PadBindings.Leave == PadButton.A => $"{PadLabels.Confirm}  OK",
        InputDevice.Gamepad => $"{PadLabels.Confirm}  OK      {PadLabels[PadBindings.Leave]}  NEVER SHOW AGAIN",
        _ => "ENTER  OK      R  NEVER SHOW AGAIN",
    };

    private void StepControlsHint(in InputState input, float dt)
    {
        _hintGuard -= dt;
        var ok = input.Confirm || input.Fire;
        if (input.Tap)
        {
            if (_hintGuard > 0f)
                return;
            CloseControlsHint(forever: ControlsHintButtons.Hide.Contains(input.TapPosition));
            return;
        }
        if (!_hintArmed)
        {
            // The press that launched (Interact near the wormhole) or anything held must be let go first
            _hintArmed = _hintGuard <= 0f && !ok && !input.Interact;
            return;
        }
        // Leave on the same button as confirm: that press only dismisses
        if (input.Interact && !input.Confirm)
            CloseControlsHint(forever: true);
        else if (ok)
            CloseControlsHint(forever: false);
    }

    private void CloseControlsHint(bool forever)
    {
        ControlsHintOpen = false;
        // The dismissing press must not also shoot or start the leave-early charge
        _fireLatched = true;
        _fleeLatched = true;
        Audio.Play(Sfx.MenuConfirm);
        if (forever)
        {
            Settings.HideControlsHint = true;
            Save();
        }
    }
}
