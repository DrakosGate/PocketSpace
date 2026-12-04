using System.Numerics;

namespace PocketSpace.Game;

/// <summary>
/// Where the low-res canvas lands inside the output surface: the largest integer scale that fits,
/// centred, falling back to a fractional fit only when the surface is smaller than the canvas.
/// </summary>
public readonly record struct Letterbox(int X, int Y, int Width, int Height)
{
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
