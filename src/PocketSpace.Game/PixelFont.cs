namespace PocketSpace.Game;

/// <summary>Tiny built-in 3x5 pixel font: digits, A-Z and a little punctuation.</summary>
public static class PixelFont
{
    public const int GlyphWidth = 3;
    public const int GlyphHeight = 5;
    public const int Advance = GlyphWidth + 1;

    // Each glyph is 5 rows of 3 bits, top row first
    private static readonly Dictionary<char, string> Glyphs = new()
    {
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
    };

    public static int Measure(string text, int scale = 1) =>
        text.Length == 0 ? 0 : (text.Length * Advance - 1) * scale;

    public static void Draw(Canvas canvas, string text, int x, int y, uint color, int scale = 1)
    {
        foreach (var raw in text)
        {
            if (Glyphs.TryGetValue(char.ToUpperInvariant(raw), out var bits))
                for (var row = 0; row < GlyphHeight; row++)
                for (var col = 0; col < GlyphWidth; col++)
                    if (bits[row * GlyphWidth + col] == '1')
                        canvas.FillRect(x + col * scale, y + row * scale, scale, scale, color);
            x += Advance * scale;
        }
    }
}
