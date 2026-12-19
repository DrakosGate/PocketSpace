using System.Globalization;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

// Seeds belong to a single departure. Editing the seed never commits a launch.
public sealed partial class PocketSpaceGame
{
    public const float LaunchHoldSeconds = 0.5f;
    private int _heldWormhole = -1;
    private InputDevice _holdDevice;
    private float _launchHold;
    public float LaunchHoldProgress => _launchHold / LaunchHoldSeconds;
    internal int? SeedWormhole { get; private set; }

    private void CancelLaunchHold()
    {
        _heldWormhole = -1;
        _launchHold = 0f;
    }

    public int ClearedRisk => Bank.WinsByShip.GetValueOrDefault(CurrentShip.Id) > 0
        ? 3 : Bank.ClearedRisk.GetValueOrDefault(CurrentShip.Id);

    public bool CanLaunch(int index) => (uint)index < (uint)Wormholes.Count && Wormholes[index].Stages <= ClearedRisk + 1;
    internal static string DisplayName(string label) =>
        CultureInfo.InvariantCulture.TextInfo.ToTitleCase(label.ToLowerInvariant());

    public string RiskRequirement(int index)
    {
        if ((uint)index >= (uint)Wormholes.Count || CanLaunch(index))
            return "";
        var prerequisite = Wormholes[index].Stages - 1;
        foreach (var sector in Wormholes)
            if (sector.Stages == prerequisite)
                return $"Locked: Beat {DisplayName(sector.Label)} with {DisplayName(CurrentShip.Name)}";
        return "LOCKED";
    }

    // Use the same main-screen coordinates for the visible flight prompt and touch hit test.
    public UiRect LaunchBox(int index)
    {
        var p = WormholePositions[index];
        var w = Math.Min(Width - Safe.Left - Safe.Right - 6, Math.Max(154, PixelFont.Measure("HOLD TO LAUNCH HIGH RISK  15:00  +50%") + 24));
        var h = PixelFont.Height() + 33;
        var x = (int)Math.Clamp(p.X - w / 2, Safe.Left + 3, Width - Safe.Right - w - 3);
        var top = Safe.Top + (SplitScreen ? 4 : ScreenRenderer.HubStripHeight(this) + 4);
        var gap = (int)HubLayout.WormholeExtent(Wormholes[index].Size) + 5;
        var y = (int)p.Y - gap - h;
        if (y < top)
            y = (int)p.Y + gap;
        return new UiRect(x, Math.Clamp(y, top, Math.Max(top, InteractButton.Y - h - 4)), w, h);
    }

    public UiRect SeedButton(int index)
    {
        var box = LaunchBox(index);
        return new UiRect(box.X + 2, box.Y + box.H - 25, box.W - 4, 21);
    }

    private bool StepLaunchButton(in InputState input, bool pressed, float dt)
    {
        var nearby = NearbyWormhole;
        var back = input.Back && !_previousBack;
        _previousBack = input.Back;
        if (CanLaunch(nearby) && (back || (input.FieldTap && SeedButton(nearby).Contains(input.FieldTapPosition))
            || (input.Tap && SeedButton(nearby).Contains(input.TapPosition))))
        {
            Pause();
            SeedWormhole = nearby;
            OpenPanel(HubPanel.RoundSeed);
            _previousBack = input.Back;
            return true;
        }
        if (pressed && nearby >= 0)
        {
            if (!CanLaunch(nearby))
            {
                Audio.Play(Sfx.Denied);
                return true;
            }
            _heldWormhole = nearby;
            _holdDevice = ActiveDevice;
        }
        if (_heldWormhole < 0)
            return false;
        if (input.InteractCanceled || input.Back || !input.Interact || ActiveDevice != _holdDevice || nearby != _heldWormhole)
            CancelLaunchHold();
        else if ((_launchHold += dt) >= LaunchHoldSeconds - 1e-6f)
        {
            CancelLaunchHold();
            Interact(HubTarget.Wormhole, nearby);
        }
        return true;
    }

    internal static readonly string[] SeedKeys = [
        "1", "2", "3",
        "4", "5", "6",
        "7", "8", "9",
        "DEL", "0", "SET",
        "BACK", "LAST", "RANDOM"
    ];

    public string SeedDigits { get; private set; } = "";
    internal int SeedKey { get; private set; }

    public UiRect SeedKeyRect(int index)
    {
        var safe = UiSafe;
        var w = UiWidth - safe.Left - safe.Right;
        var h = UiHeight - safe.Top - safe.Bottom;
        var dx = Math.Min(82, (w - 8) / 3);
        var dy = Math.Min(48, (h - 14 - PixelFont.Height(2) * 2) / 5);
        var top = safe.Top + (h - dy * 5) / 2 + PixelFont.Height(2) + 4;
        return new UiRect(safe.Left + (w - dx * 3) / 2 + index % 3 * dx + 2, top + index / 3 * dy, dx - 4, dy - 4);
    }

    internal bool SeedKeyEnabled(int index) => SeedKeys[index] switch
    {
        "DEL" => SeedDigits.Length > 0,
        "SET" => true,
        "LAST" => RoundSeed >= 0,
        "RANDOM" or "BACK" => true,
        _ => SeedDigits.Length < 9 || (SeedDigits.Length == 9 &&
            int.Parse(SeedDigits, CultureInfo.InvariantCulture) * 10L + (SeedKeys[index][0] - '0') <= int.MaxValue)
    };

    private void StepSeedPanel(in InputState input, float dt, bool confirm)
    {
        var dx = _navX.Step(input.Turn, dt);
        var dy = _navY.Step(input.Vertical, dt);
        SeedKey = (SeedKey / 3 + dy + 5) % 5 * 3 + (SeedKey % 3 + dx + 3) % 3;
        if (input.Tap)
        {
            for (int i = 0; i < SeedKeys.Length; i++)
                if (SeedKeyRect(i).Contains(input.TapPosition))
                {
                    SeedKey = i;
                    ActivateSeedKey();
                    return;
                }
        }
        else if (confirm)
            ActivateSeedKey();
    }

    private void SeedBack()
    {
        if (SeedDigits.Length == 0)
        {
            ClosePanel();
            return;
        }
        SeedDigits = SeedDigits[..^1];
        Audio.Play(Sfx.MenuMove);
    }

    private void ActivateSeedKey()
    {
        if (!SeedKeyEnabled(SeedKey))
            return;
        var key = SeedKeys[SeedKey];
        switch (key)
        {
            case "BACK":
                SeedBack();
                return;
            case "RANDOM":
                SeedDigits = "";
                break;
            case "SET":
                NextRoundSeed = SeedDigits.Length > 0 ? int.Parse(SeedDigits, CultureInfo.InvariantCulture) : null;
                ClosePanel();
                return;
            case "LAST":
                SeedDigits = RoundSeed!.Value.ToString(CultureInfo.InvariantCulture);
                break;
            case "DEL":
                SeedDigits = SeedDigits[..^1];
                break;
            default:
                SeedDigits = SeedDigits == "0" ? key : SeedDigits + key;
                break;
        }
        Audio.Play(Sfx.MenuMove);
    }
}
