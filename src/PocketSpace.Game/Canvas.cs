namespace PocketSpace.Game;

/// <summary>
/// A CPU pixel buffer in R8G8B8A8 order (little-endian uint = 0xAABBGGRR), uploaded to the GPU
/// once per frame. All drawing is plain pixel plotting.
/// </summary>
public sealed class Canvas(int width, int height)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public uint[] Pixels { get; } = new uint[width * height];

    public static uint Rgb(byte r, byte g, byte b) =>
        0xFF000000u | ((uint)b << 16) | ((uint)g << 8) | r;

    /// <summary>Parses "#rrggbb".</summary>
    public static uint ParseHex(string hex)
    {
        var h = hex.TrimStart('#');
        if (h.Length != 6)
            throw new FormatException($"Colour '{hex}' must be #rrggbb.");
        var v = Convert.ToUInt32(h, 16);
        return Rgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    public void Clear(uint color) => Array.Fill(Pixels, color);

    /// <summary>Blends the whole buffer toward <paramref name="color"/> by <paramref name="amount"/> (0..1; warp white-outs).</summary>
    public void FadeTo(uint color, float amount)
    {
        var a = (uint)(Math.Clamp(amount, 0f, 1f) * 256f);
        if (a == 0)
            return;
        uint cr = color & 0xFF,
            cg = (color >> 8) & 0xFF,
            cb = (color >> 16) & 0xFF;
        var keep = 256 - a;
        var pixels = Pixels;
        for (var i = 0; i < pixels.Length; i++)
        {
            var p = pixels[i];
            var r = ((p & 0xFF) * keep + cr * a) >> 8;
            var g = (((p >> 8) & 0xFF) * keep + cg * a) >> 8;
            var b = (((p >> 16) & 0xFF) * keep + cb * a) >> 8;
            pixels[i] = 0xFF000000u | (b << 16) | (g << 8) | r;
        }
    }

    /// <summary>Darkens the whole buffer (overlay backdrop); factor is 0..256 (256 = unchanged).</summary>
    public void Dim(uint factor)
    {
        var pixels = Pixels;
        for (var i = 0; i < pixels.Length; i++)
        {
            var p = pixels[i];
            var r = (p & 0xFF) * factor >> 8;
            var g = ((p >> 8) & 0xFF) * factor >> 8;
            var b = ((p >> 16) & 0xFF) * factor >> 8;
            pixels[i] = 0xFF000000u | (b << 16) | (g << 8) | r;
        }
    }

    /// <summary>1-pixel rectangle outline.</summary>
    public void Rect(int x, int y, int w, int h, uint color)
    {
        FillRect(x, y, w, 1, color);
        FillRect(x, y + h - 1, w, 1, color);
        FillRect(x, y, 1, h, color);
        FillRect(x + w - 1, y, 1, h, color);
    }

    public void Plot(int x, int y, uint color)
    {
        if ((uint)x < (uint)Width && (uint)y < (uint)Height)
            Pixels[y * Width + x] = color;
    }

    /// <summary>Plots with toroidal wrap, so shapes crossing an edge appear on the other side.</summary>
    public void PlotWrapped(int x, int y, uint color)
    {
        x %= Width;
        if (x < 0)
            x += Width;
        y %= Height;
        if (y < 0)
            y += Height;
        Pixels[y * Width + x] = color;
    }

    public void Line(float x0, float y0, float x1, float y1, uint color, bool wrap = false)
    {
        // Bresenham on rounded endpoints
        int ax = (int)MathF.Round(x0),
            ay = (int)MathF.Round(y0),
            bx = (int)MathF.Round(x1),
            by = (int)MathF.Round(y1);
        int dx = Math.Abs(bx - ax),
            sx = ax < bx ? 1 : -1;
        int dy = -Math.Abs(by - ay),
            sy = ay < by ? 1 : -1;
        var err = dx + dy;
        while (true)
        {
            if (wrap)
                PlotWrapped(ax, ay, color);
            else
                Plot(ax, ay, color);
            if (ax == bx && ay == by)
                break;
            var e2 = 2 * err;
            if (e2 >= dy)
            {
                err += dy;
                ax += sx;
            }
            if (e2 <= dx)
            {
                err += dx;
                ay += sy;
            }
        }
    }

    /// <summary>Midpoint circle outline.</summary>
    public void Circle(int cx, int cy, int radius, uint color)
    {
        int x = radius,
            y = 0,
            err = 1 - radius;
        while (x >= y)
        {
            Plot(cx + x, cy + y, color);
            Plot(cx + y, cy + x, color);
            Plot(cx - y, cy + x, color);
            Plot(cx - x, cy + y, color);
            Plot(cx - x, cy - y, color);
            Plot(cx - y, cy - x, color);
            Plot(cx + y, cy - x, color);
            Plot(cx + x, cy - y, color);
            y++;
            if (err < 0)
                err += 2 * y + 1;
            else
            {
                x--;
                err += 2 * (y - x) + 1;
            }
        }
    }

    public void FillRect(int x, int y, int w, int h, uint color)
    {
        for (var j = y; j < y + h; j++)
        for (var i = x; i < x + w; i++)
            Plot(i, j, color);
    }

    public void Text(string text, int x, int y, uint color, int scale = 1) =>
        PixelFont.Draw(this, text, x, y, color, scale);

    /// <summary>Centred on the canvas; shrinks (never below 1x) to keep a 2-pixel margin each side.</summary>
    public void TextCentered(string text, int y, uint color, int scale = 1) => TextIn(text, 0, Width, y, color, scale, 2);

    /// <summary>Centred in [x, x + width); shrinks (never below 1x) to fit inside, less <paramref name="margin"/> each side.</summary>
    public void TextIn(string text, int x, int width, int y, uint color, int scale = 1, int margin = 0)
    {
        var px = PixelFont.FitPixels(text, scale, width - 2 * margin);
        PixelFont.DrawPixels(this, text, x + (width - PixelFont.MeasurePixels(text, px)) / 2, y, color, px);
    }

    /// <summary>Text at an exact pixel scale, ignoring the text-size setting (glyphs inside button icons).</summary>
    public void TextFixed(string text, int x, int y, uint color, int pixelScale = 1) =>
        PixelFont.DrawPixels(this, text, x, y, color, pixelScale);
}
