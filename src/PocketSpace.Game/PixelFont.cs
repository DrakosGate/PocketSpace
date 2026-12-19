namespace PocketSpace.Game;

/// <summary>UI text size (hub Settings "TEXT SIZE", saved). The pixel font only scales in whole steps.</summary>
public enum TextSize
{
    /// <summary>Headings one step smaller; body text unchanged (it's already the smallest the font goes).</summary>
    Small,
    Normal,

    /// <summary>Every size one step bigger (body text 2x).</summary>
    Large,

    /// <summary>Every size two steps bigger (body text 3x).</summary>
    ExtraLarge,
}

/// <summary>
/// Tiny built-in 3x5 pixel font: digits, A-Z, a-z and punctuation. A "scale" passed to <see cref="Measure"/>
/// and <see cref="Draw"/> is a logical size that <see cref="Size"/> turns into the pixel scale actually drawn
/// (<see cref="Scaled(int)"/>), so every UI string follows the player's text-size setting.
/// </summary>
public static class PixelFont
{
    public const int GlyphWidth = 3;
    public const int GlyphHeight = 5;
    public const int Advance = GlyphWidth + 1;

    // Each glyph is 5 rows of 3 bits, top row first. PSX symbols use 5 columns to keep the shapes distinct.
    private const string WideGlyphs = "×○□△";
    private static readonly Dictionary<char, string> Glyphs = new()
    {
        ['×'] = "10001" + "01010" + "00100" + "01010" + "10001",
        ['○'] = "01110" + "10001" + "10001" + "10001" + "01110",
        ['□'] = "11111" + "10001" + "10001" + "10001" + "11111",
        ['△'] = "00100" + "01010" + "01010" + "10001" + "11111",
        ['0'] = "111101101101111",
        ['1'] = "010110010010111",
        ['2'] = "111001111100111",
        ['3'] = "111001111001111",
        ['4'] = "101101111001001",
        ['5'] = "111100111001111",
        ['6'] = "111100111101111",
        ['7'] = "111001001010010",
        ['8'] = "111101111101111",
        ['9'] = "111101111001111",
        ['A'] = "010101111101101",
        ['B'] = "110101110101110",
        ['C'] = "011100100100011",
        ['D'] = "110101101101110",
        ['E'] = "111100110100111",
        ['F'] = "111100110100100",
        ['G'] = "011100101101011",
        ['H'] = "101101111101101",
        ['I'] = "111010010010111",
        ['J'] = "001001001101010",
        ['K'] = "101101110101101",
        ['L'] = "100100100100111",
        ['M'] = "101111111101101",
        ['N'] = "110101101101101",
        ['O'] = "010101101101010",
        ['P'] = "110101110100100",
        ['Q'] = "010101101110011",
        ['R'] = "110101110101101",
        ['S'] = "011100010001110",
        ['T'] = "111010010010010",
        ['U'] = "101101101101111",
        ['V'] = "101101101101010",
        ['W'] = "101101111111101",
        ['X'] = "101101010101101",
        ['Y'] = "101101010010010",
        ['Z'] = "111001010100111",
        ['a'] = "000110011101111",
        ['b'] = "100100110101110",
        ['c'] = "000011100100011",
        ['d'] = "001001011101011",
        ['e'] = "000010101110011",
        ['f'] = "001010111010010",
        ['g'] = "000011101011110",
        ['h'] = "100100110101101",
        ['i'] = "010000010010010",
        ['j'] = "001000001001110",
        ['k'] = "100101110101101",
        ['l'] = "110010010010011",
        ['m'] = "000000111111101",
        ['n'] = "000000110101101",
        ['o'] = "000010101101010",
        ['p'] = "000110101110100",
        ['q'] = "000011101011001",
        ['r'] = "000000101110100",
        ['s'] = "000011110001110",
        ['t'] = "010111010010011",
        ['u'] = "000000101101011",
        ['v'] = "000000101101010",
        ['w'] = "000000101111111",
        ['x'] = "000000101010101",
        ['y'] = "000101101011110",
        ['z'] = "000111001010111",
        ['-'] = "000000111000000",
        [':'] = "000010000010000",
        ['.'] = "000000000000010",
        ['!'] = "010010010000010",
        [' '] = "000000000000000",
        ['>'] = "100010001010100",
        ['<'] = "001010100010001",
        ['+'] = "000010111010000",
        ['%'] = "101001010100101",
        ['/'] = "001001010100100",
        [','] = "000000000010100",
        ['('] = "010100100100010",
        [')'] = "010001001001010",
        ['['] = "011010010010011",
        [']'] = "110010010010110",
    };

    /// <summary>The current UI text size (set from the game's settings before layout and drawing).</summary>
    public static TextSize Size { get; set; } = TextSize.Normal;

    /// <summary>The pixel scale a logical size draws at under <paramref name="size"/>.</summary>
    public static int Scaled(int scale, TextSize size) =>
        Math.Max(1, size switch
        {
            TextSize.Small => scale - 1,
            TextSize.Large => scale + 1,
            TextSize.ExtraLarge => scale + 2,
            _ => scale,
        });

    /// <summary>The pixel scale a logical size draws at under the current <see cref="Size"/>.</summary>
    public static int Scaled(int scale) => Scaled(scale, Size);

    /// <summary>Width of <paramref name="text"/> at logical size <paramref name="scale"/>.</summary>
    public static int Measure(string text, int scale = 1) => MeasurePixels(text, Scaled(scale));

    /// <summary>Width at an exact pixel scale (no text-size setting).</summary>
    public static int MeasurePixels(string text, int pixelScale) =>
        text.Length == 0 ? 0 : (text.Length * Advance + 2 * text.AsSpan().CountAny(WideGlyphs) - 1) * pixelScale;

    /// <summary>Glyph height at logical size <paramref name="scale"/>.</summary>
    public static int Height(int scale = 1) => GlyphHeight * Scaled(scale);

    /// <summary>Distance between stacked lines at logical size <paramref name="scale"/> (8 for normal body text).</summary>
    public static int LineHeight(int scale = 1)
    {
        var s = Scaled(scale);
        return GlyphHeight * s + 2 + s;
    }

    /// <summary>How many characters fit in <paramref name="width"/> pixels at logical size <paramref name="scale"/>.</summary>
    public static int CharsFitting(int width, int scale = 1) => Math.Max(1, (width + 1) / (Advance * Scaled(scale)));

    /// <summary>The largest pixel scale (from the logical size's down to 1) at which the text fits in <paramref name="width"/>.</summary>
    public static int FitPixels(string text, int scale, int width)
    {
        var px = Scaled(scale);
        while (px > 1 && MeasurePixels(text, px) > width)
            px--;
        return px;
    }

    /// <summary>Draws at logical size <paramref name="scale"/>, shrinking (never below 1x) so the text stays on the canvas.</summary>
    public static void Draw(Canvas canvas, string text, int x, int y, uint color, int scale = 1) =>
        DrawPixels(canvas, text, x, y, color, FitPixels(text, scale, canvas.Width - Math.Max(0, x)));

    /// <summary>
    /// Runs <paramref name="draw"/> at the current text size, or the largest size down to Normal at which
    /// <paramref name="fits"/> holds (fixed-size panels that can't grow with big text), then restores the size.
    /// </summary>
    public static void WithSizeFitting(Func<bool> fits, Action draw)
    {
        var saved = Size;
        try
        {
            while (Size > TextSize.Normal && !fits())
                Size--;
            draw();
        }
        finally
        {
            Size = saved;
        }
    }

    /// <summary>Draws at an exact pixel scale (button glyphs inside icons, which must not grow).</summary>
    public static void DrawPixels(Canvas canvas, string text, int x, int y, uint color, int scale)
    {
        foreach (var raw in text)
        {
            var width = GlyphWidth;
            if (Glyphs.TryGetValue(raw, out var bits))
            {
                width = bits.Length / GlyphHeight;
                for (var row = 0; row < GlyphHeight; row++)
                for (var col = 0; col < width; col++)
                    if (bits[row * width + col] == '1')
                        canvas.FillRect(x + col * scale, y + row * scale, scale, scale, color);
            }
            x += (width + 1) * scale;
        }
    }
}
