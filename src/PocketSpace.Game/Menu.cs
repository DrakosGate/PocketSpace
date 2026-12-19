using System.Numerics;

namespace PocketSpace.Game;

/// <summary>A screen-space rectangle in canvas pixels.</summary>
public readonly record struct UiRect(int X, int Y, int W, int H)
{
    public bool Contains(Vector2 p) => p.X >= X && p.X < X + W && p.Y >= Y && p.Y < Y + H;
}

/// <summary>
/// A vertical list of buttons driven by the one-stick + fire input (GDD 11): up/down (or left/right)
/// moves the highlight with hold-to-repeat, fire/Enter activates, a tap activates the tapped item.
/// Fire must be released after the menu opens, so a held button never activates by accident.
/// A menu with no items is a "press fire / tap to continue" prompt.
/// </summary>
public sealed class Menu
{
    private const float OpenGuard = 0.25f;
    private float _guard;
    private bool _armed;
    private bool _previousPress;
    private int _navDirection;
    private float _navRepeat;

    public Menu(int centreY, int itemWidth, params string[] items)
    {
        Items = items;
        Enabled = items.Select(_ => true).ToArray();
        CentreY = centreY;
        _itemWidth = itemWidth;
    }

    private readonly int _itemWidth;

    public string[] Items { get; }
    public bool[] Enabled { get; }
    public int Selection { get; set; }
    public int CentreY { get; set; }
    /// <summary>Item width: the given width, widened for big text (the labels are drawn at size 2), within the screen.</summary>
    public int ItemWidth =>
        Math.Min(
            ScreenWidth - 16,
            Math.Max(_itemWidth, Items.Length == 0 ? 0 : Items.Max(i => PixelFont.Measure(i, 2)) + 2 * PixelFont.Measure(">", 2) + 20)
        );

    /// <summary>Canvas width the items are centred in (set by the game when the canvas resizes).</summary>
    public int ScreenWidth { get; set; } = PocketSpaceGame.BaseWidth;
    /// <summary>Item height: 18 at normal text size (labels are drawn at size 2).</summary>
    public static int ItemHeight => PixelFont.Height(2) + 8;
    public const int ItemGap = 6;

    /// <summary>True once fire has been released after opening (the prompt is live).</summary>
    public bool Armed => _armed;

    public UiRect ItemRect(int index)
    {
        var total = Items.Length * ItemHeight + (Items.Length - 1) * ItemGap;
        var top = CentreY - total / 2;
        return new UiRect((ScreenWidth - ItemWidth) / 2, top + index * (ItemHeight + ItemGap), ItemWidth, ItemHeight);
    }

    public void Open(int selection = 0)
    {
        Selection = Math.Clamp(selection, 0, Math.Max(0, Items.Length - 1));
        _guard = OpenGuard;
        _armed = false;
        _previousPress = true;
        _navDirection = 0;
    }

    // A new device starts from neutral. Preserve the selection and the time guard on a newly opened menu.
    internal void ReleaseInput()
    {
        _previousPress = false;
        _armed = _guard <= 0f;
        _navDirection = 0;
    }

    /// <summary>Returns the activated item index (0 for a prompt), or -1.</summary>
    public int Update(in InputState input, float dt)
    {
        _guard -= dt;
        var press = input.Fire || input.Confirm;
        var pressed = press && !_previousPress;
        _previousPress = press;
        if (!press && _guard <= 0f)
            _armed = true;

        if (input.Tap)
        {
            // Touch: tap an item (or anywhere, for a prompt). The tap's own fire press is ignored.
            if (_guard > 0f)
                return -1;
            if (Items.Length == 0)
                return 0;
            for (var i = 0; i < Items.Length; i++)
                if (Enabled[i] && ItemRect(i).Contains(input.TapPosition))
                {
                    Selection = i;
                    return i;
                }
            return -1;
        }

        if (Items.Length > 0)
        {
            var axis = MathF.Abs(input.Vertical) >= MathF.Abs(input.Turn) ? input.Vertical : input.Turn;
            var direction = axis > 0.5f ? 1 : axis < -0.5f ? -1 : 0;
            if (direction != 0)
            {
                _navRepeat -= dt;
                if (direction != _navDirection || _navRepeat <= 0f)
                {
                    Selection = (Selection + direction + Items.Length) % Items.Length;
                    _navRepeat = direction != _navDirection ? 0.4f : 0.18f;
                }
            }
            _navDirection = direction;
        }

        if (pressed && _armed && (Items.Length == 0 || Enabled[Selection]))
            return Items.Length == 0 ? 0 : Selection;
        return -1;
    }
}
