using System.Numerics;

namespace PocketSpace.Game;

/// <summary>starfield.json: the background stars of the hub and the rounds (wormhole sectors).</summary>
public sealed class StarfieldConfig
{
    /// <summary>Back to front (far first). At most <see cref="Starfield.MaxLayers"/>.</summary>
    public List<StarLayer> Layers { get; set; } =
    [
        new() { Density = 4f, Color = "#101219", Parallax = 0.02f },
        new() { Density = 2.5f, Color = "#181b24", Parallax = 0.05f },
        new() { Density = 1.2f, Color = "#20232e", TwinkleColor = "#252832", Twinkle = 0.15f, Parallax = 0.1f },
    ];

    /// <summary>Twinkle cycles per second; a twinkling star shows its twinkle colour a quarter of each cycle.</summary>
    public float TwinkleRate { get; set; } = 1.5f;

    /// <summary>Each round (sector) gets its own star layout; off = every sector looks like the hub.</summary>
    public bool SectorSeeds { get; set; } = true;
}

public sealed class StarLayer
{
    /// <summary>Stars per 100x100 canvas pixels (the count scales with the canvas area).</summary>
    public float Density { get; set; } = 2f;

    public string Color { get; set; } = "#181b24";

    /// <summary>Colour at a twinkle's peak (empty = no twinkle).</summary>
    public string TwinkleColor { get; set; } = "";

    /// <summary>Fraction of this layer's stars that twinkle.</summary>
    public float Twinkle { get; set; }

    /// <summary>Drift opposite to the ship as a fraction of its velocity (far layers smaller).</summary>
    public float Parallax { get; set; } = 0.05f;

    public uint ColorValue { get; internal set; }
    public uint TwinkleColorValue { get; internal set; }

    internal void Resolve()
    {
        ColorValue = Canvas.ParseHex(Color);
        TwinkleColorValue = string.IsNullOrEmpty(TwinkleColor) ? ColorValue : Canvas.ParseHex(TwinkleColor);
    }
}

/// <summary>
/// Layered background stars at fixed hashed positions. The playfield wraps and never scrolls, so parallax comes from
/// the ship's velocity: each layer drifts the opposite way at its own fraction of it, accumulated in floats (slow
/// drift stays smooth) and wrapped to the canvas, then drawn at whole pixels. No allocations per frame.
/// </summary>
public sealed class Starfield
{
    public const int MaxLayers = 4;

    private readonly Vector2[] _offsets = new Vector2[MaxLayers];

    /// <summary>Picks the star layout (0 = the hub's).</summary>
    public int Seed { get; set; }

    /// <summary>Layer <paramref name="layer"/>'s drift in canvas pixels, always within [0, width) x [0, height).</summary>
    public Vector2 Offset(int layer) => _offsets[layer];

    /// <summary>Moves every layer against <paramref name="velocity"/> (px/s), wrapping at the canvas size.</summary>
    public void Update(StarfieldConfig config, Vector2 velocity, float dt, int width, int height)
    {
        if (width <= 0 || height <= 0)
            return;
        var layers = config.Layers;
        for (var i = 0; i < layers.Count && i < MaxLayers; i++)
        {
            var o = _offsets[i] - velocity * (layers[i].Parallax * dt);
            _offsets[i] = new Vector2(Wrap(o.X, width), Wrap(o.Y, height));
        }
    }

    /// <summary>Back to the layout's rest position (no drift).</summary>
    public void ResetDrift() => Array.Clear(_offsets);

    public void Draw(Canvas canvas, StarfieldConfig config, float time) => Draw(canvas, config, time, default);

    internal void Draw(Canvas canvas, StarfieldConfig config, float time, in RenderFrame frame)
    {
        int w = canvas.Width,
            h = canvas.Height;
        var area = w * h / 10000f;
        var layers = config.Layers;
        var tick = (int)(time * config.TwinkleRate);
        for (var l = 0; l < layers.Count && l < MaxLayers; l++)
        {
            var layer = layers[l];
            var count = (int)(layer.Density * area);
            // The offset is in [0, w) x [0, h) unless the canvas just shrank; the modulo below copes either way
            var offset = frame.Star(l, _offsets[l]);
            int ox = (int)offset.X, oy = (int)offset.Y;
            var twinkle = (uint)(Math.Clamp(layer.Twinkle, 0f, 1f) * 1024f);
            for (var i = 0; i < count; i++)
            {
                var hash = Hash((uint)Seed, (uint)l, (uint)i);
                var x = (int)((hash % (uint)w + (uint)ox) % (uint)w);
                var y = (int)(((hash >> 11) % (uint)h + (uint)oy) % (uint)h);
                var color = layer.ColorValue;
                // Twinkling stars peak for a quarter of each cycle, each on its own phase
                if (((hash >> 22) & 1023) < twinkle && ((tick + (int)(hash >> 3)) & 3) == 0)
                    color = layer.TwinkleColorValue;
                canvas.Plot(x, y, color);
            }
        }
    }

    /// <summary>Wraps into [0, size).</summary>
    public static float Wrap(float value, int size)
    {
        var r = value % size;
        if (r < 0f)
            r += size;
        return r >= size ? 0f : r; // -tiny % size + size rounds up to size
    }

    /// <summary>A well-mixed 32-bit hash (lowbias32) of seed, layer and index.</summary>
    internal static uint Hash(uint seed, uint layer, uint index)
    {
        var x = seed * 0x9E3779B9u ^ layer * 0x85EBCA6Bu ^ index * 0xC2B2AE35u;
        x ^= x >> 16;
        x *= 0x7FEB352Du;
        x ^= x >> 15;
        x *= 0x846CA68Bu;
        x ^= x >> 16;
        return x;
    }
}
