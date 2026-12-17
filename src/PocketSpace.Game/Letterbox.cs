using System.Numerics;

namespace PocketSpace.Game;

/// <summary>
/// Where the low-res canvas lands inside the output surface: the largest integer scale that fits,
/// centred, falling back to a fractional fit only when the surface is smaller than the canvas.
/// </summary>
public readonly record struct Letterbox(int X, int Y, int Width, int Height)
{
    /// <summary>
    /// Fits the canvas inside the output less <paramref name="margins"/> (PLAY AREA: room kept clear for the
    /// player's thumbs), centred in what's left.
    /// </summary>
    public static Letterbox Fit(int outWidth, int outHeight, int canvasWidth, int canvasHeight, PlayMargins margins)
    {
        if (margins == PlayMargins.None)
            return Fit(outWidth, outHeight, canvasWidth, canvasHeight);
        var (x, y, w, h) = margins.Region(outWidth, outHeight);
        var box = Fit(w, h, canvasWidth, canvasHeight);
        return box with { X = box.X + x, Y = box.Y + y };
    }

    public static Letterbox Fit(int outWidth, int outHeight, int canvasWidth, int canvasHeight)
    {
        int width,
            height;
        var scale = Math.Min(outWidth / canvasWidth, outHeight / canvasHeight);
        if (scale >= 1)
        {
            width = canvasWidth * scale;
            height = canvasHeight * scale;
        }
        else
        {
            var f = Math.Min(outWidth / (float)canvasWidth, outHeight / (float)canvasHeight);
            width = Math.Max(1, (int)(canvasWidth * f));
            height = Math.Max(1, (int)(canvasHeight * f));
        }
        return new Letterbox((outWidth - width) / 2, (outHeight - height) / 2, width, height);
    }

    /// <summary>Maps an output-surface pixel position to canvas pixel coordinates.</summary>
    public Vector2 ToCanvas(Vector2 surfacePixel, int canvasWidth, int canvasHeight) =>
        new(
            (surfacePixel.X - X) * canvasWidth / Width,
            (surfacePixel.Y - Y) * canvasHeight / Height
        );
}

/// <summary>Hub Settings "PLAY AREA" (saved): how much of the screen's long side the game uses.</summary>
public enum PlayArea
{
    Full,
    Large,
    Medium,
    Small,
}

/// <summary>
/// Fractions of the output kept clear of the game at each edge (PLAY AREA). Only the long side shrinks, so the canvas'
/// short side (and with it the UI's 270 px minimum) is untouched: in portrait the room is under the game, where the
/// thumbs rest; in landscape it's split left and right.
/// </summary>
public readonly record struct PlayMargins(float Left, float Top, float Right, float Bottom)
{
    public static PlayMargins None => default;

    /// <summary>The share of the long side the game keeps for each <see cref="PlayArea"/>.</summary>
    public static float Kept(PlayArea area) => area switch
    {
        PlayArea.Large => 0.9f,
        PlayArea.Medium => 0.8f,
        PlayArea.Small => 0.7f,
        _ => 1f,
    };

    public static PlayMargins For(PlayArea area, int outWidth, int outHeight)
    {
        var clear = 1f - Kept(area);
        if (clear <= 0f || outWidth <= 0 || outHeight <= 0)
            return None;
        return outHeight > outWidth ? new PlayMargins(0f, 0f, 0f, clear) : new PlayMargins(clear / 2, 0f, clear / 2, 0f);
    }

    /// <summary>The region left for the game, in output pixels.</summary>
    public (int X, int Y, int Width, int Height) Region(int outWidth, int outHeight)
    {
        var x = (int)MathF.Round(outWidth * Left);
        var y = (int)MathF.Round(outHeight * Top);
        var w = Math.Max(1, outWidth - x - (int)MathF.Round(outWidth * Right));
        var h = Math.Max(1, outHeight - y - (int)MathF.Round(outHeight * Bottom));
        return (x, y, w, h);
    }
}
