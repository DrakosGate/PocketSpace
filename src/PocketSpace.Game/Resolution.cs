namespace PocketSpace.Game;

/// <summary>
/// Internal canvas size policy (GDD 14.4): pick the largest integer scale that puts the window's shorter side
/// at 270..360 canvas pixels, then canvas = window / scale (floored), so the canvas fills the window exactly and
/// only a sub-scale remainder is letterboxed. 1920x1080 -> x4 480x270, 720x720 -> x2 360x360,
/// 2400x1080 -> x4 600x270, 2560x1440 -> x5 512x288.
/// </summary>
public readonly record struct Resolution(int Width, int Height, int Scale)
{
    public const int MinShort = 270;
    public const int MaxShort = 360;

    /// <summary>The canvas' long side is capped at this multiple of the short side (extreme aspects letterbox).</summary>
    public const float MaxAspect = 3f;

    public static Resolution Choose(int windowWidth, int windowHeight)
    {
        windowWidth = Math.Max(1, windowWidth);
        windowHeight = Math.Max(1, windowHeight);
        var shortSide = Math.Min(windowWidth, windowHeight);

        int scale;
        if (shortSide < MinShort)
            scale = 1; // tiny window: keep a usable canvas below and fit it fractionally
        else
        {
            // Largest scale whose short side is still >= 270
            scale = shortSide / MinShort;
            // Gap between ranges (e.g. 500 px: x1 = 500, x2 = 250): take whichever is closer to 270..360
            if (shortSide / scale > MaxShort)
            {
                var above = shortSide / scale - MaxShort;
                var below = MinShort - shortSide / (scale + 1);
                if (below < above)
                    scale++;
            }
        }

        var width = windowWidth / scale;
        var height = windowHeight / scale;
        if (shortSide < MinShort)
        {
            // Smaller than the minimum canvas: keep the window's aspect at a 270 short side (presenter downsamples)
            var k = MinShort / (float)Math.Min(width, height);
            width = (int)MathF.Round(width * k);
            height = (int)MathF.Round(height * k);
        }
        var maxLong = (int)(Math.Min(width, height) * MaxAspect);
        width = Math.Min(width, maxLong);
        height = Math.Min(height, maxLong);
        return new Resolution(width, height, scale);
    }
}
