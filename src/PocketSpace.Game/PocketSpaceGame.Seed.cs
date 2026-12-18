using System.Globalization;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

// One round at a time. The editor lives in the playtest hub, out of the saved settings and normal builds.
public sealed partial class PocketSpaceGame
{
    public const float SeedHoldSeconds = 0.5f;
    private int _heldWormhole = -1;
    private InputDevice _holdDevice;
    private float _launchHold;
    public float SeedHoldProgress => _launchHold / SeedHoldSeconds;
    internal int? SeedWormhole { get; private set; }

    private void CancelLaunchHold()
    {
        _heldWormhole = -1;
        _launchHold = 0f;
    }

    private bool StepLaunchButton(in InputState input, bool pressed, float dt)
    {
        if (pressed)
        {
            _heldWormhole = NearbyWormhole;
            _holdDevice = ActiveDevice;
        }
        if (_heldWormhole < 0)
            return false;

        var wormhole = _heldWormhole;
        if (input.InteractCanceled || input.Back || ActiveDevice != _holdDevice)
            CancelLaunchHold();
        else if (!input.Interact)
        {
            CancelLaunchHold();
            Interact(HubTarget.Wormhole, wormhole);
        }
        else
        {
            _launchHold += dt;
            if (_launchHold >= SeedHoldSeconds - 1e-6f)
            {
                Pause();
                SeedWormhole = wormhole;
                OpenPanel(HubPanel.RoundSeed);
            }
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

    internal string SeedDigits { get; private set; } = "";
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
        "SET" => SeedWormhole.HasValue || SeedDigits.Length > 0,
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

    private void ActivateSeedKey()
    {
        if (!SeedKeyEnabled(SeedKey))
            return;
        var key = SeedKeys[SeedKey];
        switch (key)
        {
            case "BACK":
                ClosePanel();
                return;
            case "RANDOM" when SeedWormhole.HasValue:
                SeedDigits = "";
                break;
            case "RANDOM":
            case "SET":
                NextRoundSeed = key == "SET" && SeedDigits.Length > 0 ? int.Parse(SeedDigits, CultureInfo.InvariantCulture) : null;
                var launch = SeedWormhole;
                ClosePanel();
                if (launch is { } wormhole)
                    Interact(HubTarget.Wormhole, wormhole);
                else
                    PauseMenu.Open();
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
