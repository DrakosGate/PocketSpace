using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

// Second-screen mode (dual-screen handhelds such as the AYN Thor, or a second window on desktop): the main screen
// shows only the playfield, the second one the HUD, cards, menus, panels and the controls hint (SecondScreenRenderer).
// The platform reports whether a second display exists (SecondScreenAvailable), reads WantsSecondScreen to open or
// close it, and calls SetSplitScreen once it is presenting (and again with null when it goes away).
public sealed partial class PocketSpaceGame
{
    /// <summary>A second display exists (set by the platform); the Settings panel lists SECOND SCREEN only then.</summary>
    public bool SecondScreenAvailable { get; set; }

    /// <summary>The SECOND SCREEN setting (saved; off by default).</summary>
    public bool SecondScreenEnabled => Settings.SecondScreen ?? false;

    /// <summary>The platform should show the second screen: the setting is on and a display is there for it.</summary>
    public bool WantsSecondScreen => SecondScreenAvailable && SecondScreenEnabled;

    /// <summary>The UI is on the second screen (its canvas is <see cref="UiWidth"/> x <see cref="UiHeight"/>).</summary>
    public bool SplitScreen { get; private set; }

    private int _uiWidth;
    private int _uiHeight;

    /// <summary>Width of the canvas the UI (menus, panels, cards, hint) is laid out on: the second screen's in split mode, else the playfield's.</summary>
    public int UiWidth => SplitScreen ? _uiWidth : Width;

    public int UiHeight => SplitScreen ? _uiHeight : Height;

    /// <summary>Safe-area insets of the UI canvas (the second screen has none).</summary>
    public SafeInsets UiSafe => SplitScreen ? SafeInsets.None : Safe;

    /// <summary>
    /// Split mode on with the second screen's canvas size, or off (null): menus and panels are re-laid out for the
    /// canvas they now appear on. Returns true if anything changed.
    /// </summary>
    public bool SetSplitScreen((int Width, int Height)? uiCanvas)
    {
        var split = uiCanvas != null;
        var (w, h) = uiCanvas is { } size ? (Math.Max(64, size.Width), Math.Max(64, size.Height)) : (0, 0);
        if (split == SplitScreen && w == _uiWidth && h == _uiHeight)
            return false;
        SplitScreen = split;
        _uiWidth = w;
        _uiHeight = h;
        LayoutMenus();
        return true;
    }

    /// <summary>The level-up cards as last drawn (UI canvas pixels); touch taps pick from these.</summary>
    public List<UiRect> CardRects { get; } = new();

    /// <summary>The touch REROLL button on the level-up cards as last drawn (UI canvas pixels); empty when not shown.</summary>
    public UiRect RerollButton { get; set; }

    private object? _tappedHand; // the hand whose CardSelection a tap chose (the highlight a hand opens with doesn't count)

    /// <summary>
    /// The card drawn highlighted. With the touch UI no card is highlighted until one is tapped (a highlight the hand
    /// opens with would look picked, yet still need two taps); a controller always has one to move.
    /// </summary>
    public bool CardHighlighted(int index) => index == CardSelection && (!TouchUi || _tappedHand == _cards);

    // Touch: a tap on a card selects it, a second tap on it picks it. Returns true if the tap was used.
    private bool TapCard(in InputState input)
    {
        if (!input.Tap)
            return false;
        for (var i = 0; i < CardRects.Count && _cards != null && i < _cards.Count; i++)
        {
            if (!CardRects[i].Contains(input.TapPosition))
                continue;
            if (i == CardSelection && _tappedHand == _cards)
                ChooseCard(i);
            else
            {
                CardSelection = i;
                _tappedHand = _cards;
                Audio.Play(Sfx.CardMove, 0f, 0.03f);
            }
            return true;
        }
        return false;
    }

    /// <summary>Turns the SECOND SCREEN setting off (e.g. its desktop window was closed) and saves.</summary>
    public void DisableSecondScreen()
    {
        if (!SecondScreenEnabled)
            return;
        Settings.SecondScreen = false;
        SettingsChanged?.Invoke();
        Save();
    }
}
