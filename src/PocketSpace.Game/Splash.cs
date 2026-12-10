using System.IO.Compression;

namespace PocketSpace.Game;

/// <summary>
/// The startup splash (BRUTAL License 2.2): the official Brutal logo, centred on black, fading in and out over about
/// 2 s, skippable with any button or tap after <see cref="SkipAfter"/>. This is only the timing; the platform draws
/// the logo itself at output resolution, outside the pixel canvas and the CRT post-process, so it is never altered.
/// </summary>
public sealed class SplashSequence
{
    public const float FadeIn = 0.4f;
    public const float FadeOut = 0.4f;
    public const float Duration = 2.0f;

    /// <summary>Presses before this many seconds are ignored (the logo stays legible for at least this long).</summary>
    public const float SkipAfter = 1.0f;

    /// <summary>A skip fades out over this long instead of cutting.</summary>
    public const float SkipFade = 0.25f;

    /// <summary>Longest step counted (a stall, e.g. the pre-warm, holds the logo instead of jumping past the fades).</summary>
    public const float MaxStep = 0.1f;

    private float _end = Duration;
    private float _fadeOut = FadeOut;

    public float Time { get; private set; }
    public bool Skipped { get; private set; }
    public bool Done => Time >= _end;

    /// <summary>Logo opacity 0..1: fade in, hold, fade out.</summary>
    public float Alpha => Math.Clamp(MathF.Min(Time / FadeIn, (_end - Time) / _fadeOut), 0f, 1f);

    /// <param name="pressed">Any button, key or tap this frame.</param>
    public void Update(float dt, bool pressed)
    {
        if (Done)
            return;
        Time += Math.Clamp(dt, 0f, MaxStep);
        if (pressed && !Skipped && Time >= SkipAfter && _end - Time > SkipFade)
        {
            Skipped = true;
            _end = Time + SkipFade;
            _fadeOut = SkipFade;
        }
    }
}

/// <summary>The embedded Brutal logo, decoded once, and its exact-size downscales for the splash.</summary>
public sealed class SplashLogo
{
    /// <summary>Logo width as a fraction of the output's shorter side.</summary>
    public const float WidthFraction = 0.5f;

    /// <summary>Minimum gap to the output's sides in pixels.</summary>
    public const int SideMargin = 16;

    public int Width { get; }
    public int Height { get; }

    /// <summary>Source pixels, RGBA bytes (straight alpha), exactly as in the PNG.</summary>
    public byte[] Rgba { get; }

    public SplashLogo(int width, int height, byte[] rgba)
    {
        Width = width;
        Height = height;
        Rgba = rgba;
    }

    /// <summary>Decodes the logo embedded in this assembly (brutal-logo.png).</summary>
    public static SplashLogo LoadEmbedded()
    {
        var (w, h, rgba) = PngDecoder.Decode(EmbeddedBytes());
        return new SplashLogo(w, h, rgba);
    }

    /// <summary>The embedded PNG file, byte for byte.</summary>
    public static byte[] EmbeddedBytes()
    {
        using var stream = typeof(SplashLogo).Assembly.GetManifestResourceStream("brutal-logo.png")
            ?? throw new InvalidOperationException("The Brutal logo resource is missing.");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>
    /// Logo size in output pixels: <see cref="WidthFraction"/> of the shorter side, never wider than the output minus
    /// the margins and never upscaled past the source, keeping the aspect ratio.
    /// </summary>
    public (int W, int H) FitSize(int outputWidth, int outputHeight)
    {
        var w = (int)MathF.Round(Math.Min(outputWidth, outputHeight) * WidthFraction);
        w = Math.Min(w, Math.Min(outputWidth - 2 * SideMargin, Width));
        w = Math.Max(1, w);
        var h = Math.Max(1, (int)MathF.Round(w * (float)Height / Width));
        if (h > outputHeight - 2 * SideMargin && outputHeight > 2 * SideMargin)
        {
            h = outputHeight - 2 * SideMargin;
            w = Math.Max(1, (int)MathF.Round(h * (float)Width / Height));
        }
        return (w, h);
    }

    /// <summary>
    /// The logo area-averaged (box filter with fractional coverage, in premultiplied alpha) to exactly w x h and
    /// composited on black: opaque pixels in the canvas layout (0xAABBGGRR, i.e. RGBA bytes). At the source size it
    /// is the source composited on black, pixel for pixel.
    /// </summary>
    public uint[] Scaled(int w, int h)
    {
        int sw = Width, sh = Height;
        var src = Rgba;
        // Horizontal pass: premultiplied RGB, w x sh
        var (xStart, xCount, xWeights) = BoxWeights(sw, w);
        var tmp = new float[w * sh * 3];
        for (var y = 0; y < sh; y++)
        {
            var row = y * sw * 4;
            for (var x = 0; x < w; x++)
            {
                float r = 0, g = 0, b = 0;
                var weights = xWeights[x];
                for (var k = 0; k < xCount[x]; k++)
                {
                    var i = row + (xStart[x] + k) * 4;
                    var a = src[i + 3] * (1f / 255f) * weights[k];
                    r += src[i] * a;
                    g += src[i + 1] * a;
                    b += src[i + 2] * a;
                }
                var t = (y * w + x) * 3;
                tmp[t] = r;
                tmp[t + 1] = g;
                tmp[t + 2] = b;
            }
        }
        // Vertical pass, then onto black
        var (yStart, yCount, yWeights) = BoxWeights(sh, h);
        var output = new uint[w * h];
        for (var y = 0; y < h; y++)
        {
            var weights = yWeights[y];
            for (var x = 0; x < w; x++)
            {
                float r = 0, g = 0, b = 0;
                for (var k = 0; k < yCount[y]; k++)
                {
                    var t = ((yStart[y] + k) * w + x) * 3;
                    r += tmp[t] * weights[k];
                    g += tmp[t + 1] * weights[k];
                    b += tmp[t + 2] * weights[k];
                }
                output[y * w + x] = Pack(r, g, b);
            }
        }
        return output;
    }

    /// <summary>Copies <paramref name="source"/> scaled by <paramref name="alpha"/> (the fade toward black).</summary>
    public static void Fade(ReadOnlySpan<uint> source, Span<uint> destination, float alpha)
    {
        if (alpha >= 1f)
        {
            source.CopyTo(destination);
            return;
        }
        var a = (uint)Math.Clamp((int)MathF.Round(alpha * 256f), 0, 256);
        for (var i = 0; i < source.Length; i++)
        {
            var p = source[i];
            var r = (p & 0xFF) * a >> 8;
            var g = ((p >> 8) & 0xFF) * a >> 8;
            var b = ((p >> 16) & 0xFF) * a >> 8;
            destination[i] = 0xFF000000u | (b << 16) | (g << 8) | r;
        }
    }

    private static uint Pack(float r, float g, float b)
    {
        static uint C(float v) => (uint)Math.Clamp((int)MathF.Round(v), 0, 255);
        return 0xFF000000u | (C(b) << 16) | (C(g) << 8) | C(r);
    }

    // For each output pixel: the source pixels it covers and each one's share (overlap / footprint, summing to 1)
    private static (int[] Start, int[] Count, float[][] Weights) BoxWeights(int sourceSize, int outputSize)
    {
        var scale = sourceSize / (double)outputSize;
        var start = new int[outputSize];
        var count = new int[outputSize];
        var weights = new float[outputSize][];
        for (var o = 0; o < outputSize; o++)
        {
            double from = o * scale, to = (o + 1) * scale;
            if (scale <= 1.0) // upscale (not used by FitSize): nearest
            {
                start[o] = Math.Min(sourceSize - 1, (int)((o + 0.5) * scale));
                count[o] = 1;
                weights[o] = [1f];
                continue;
            }
            var first = (int)Math.Floor(from);
            var last = Math.Min(sourceSize - 1, (int)Math.Ceiling(to) - 1);
            start[o] = first;
            count[o] = last - first + 1;
            weights[o] = new float[count[o]];
            for (var s = first; s <= last; s++)
            {
                var overlap = Math.Min(to, s + 1) - Math.Max(from, s);
                weights[o][s - first] = (float)(Math.Max(0.0, overlap) / scale);
            }
        }
        return (start, count, weights);
    }
}

/// <summary>A minimal PNG decoder for 8-bit RGB / RGBA, non-interlaced images (the embedded splash logo).</summary>
public static class PngDecoder
{
    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    /// <summary>Returns the size and RGBA bytes (straight alpha; RGB gets alpha 255).</summary>
    public static (int Width, int Height, byte[] Rgba) Decode(byte[] png)
    {
        if (png.Length < 8 || !png.AsSpan(0, 8).SequenceEqual(Signature))
            throw new InvalidDataException("Not a PNG file.");
        int width = 0, height = 0, channels = 0;
        using var idat = new MemoryStream();
        var offset = 8;
        while (offset + 12 <= png.Length)
        {
            var length = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset));
            var type = System.Text.Encoding.ASCII.GetString(png, offset + 4, 4);
            var data = offset + 8;
            if (length < 0 || data + length > png.Length)
                throw new InvalidDataException("Truncated PNG chunk.");
            switch (type)
            {
                case "IHDR":
                    width = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(data));
                    height = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(data + 4));
                    var depth = png[data + 8];
                    var colour = png[data + 9];
                    var interlace = png[data + 12];
                    channels = colour switch
                    {
                        6 => 4,
                        2 => 3,
                        _ => 0,
                    };
                    if (depth != 8 || channels == 0 || interlace != 0 || width <= 0 || height <= 0)
                        throw new InvalidDataException("Only 8-bit, non-interlaced RGB / RGBA PNGs are supported.");
                    break;
                case "IDAT":
                    idat.Write(png, data, length);
                    break;
                case "IEND":
                    offset = png.Length;
                    continue;
            }
            offset = data + length + 4; // skip the CRC
        }
        if (channels == 0)
            throw new InvalidDataException("PNG has no IHDR.");

        var stride = width * channels;
        var raw = new byte[(stride + 1) * height];
        idat.Position = 0;
        using (var z = new ZLibStream(idat, CompressionMode.Decompress))
            z.ReadExactly(raw);

        var pixels = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            var filter = raw[y * (stride + 1)];
            var line = raw.AsSpan(y * (stride + 1) + 1, stride);
            var current = pixels.AsSpan(y * stride, stride);
            var previous = y > 0 ? pixels.AsSpan((y - 1) * stride, stride) : Span<byte>.Empty;
            for (var i = 0; i < stride; i++)
            {
                int left = i >= channels ? current[i - channels] : 0;
                int up = y > 0 ? previous[i] : 0;
                int upLeft = y > 0 && i >= channels ? previous[i - channels] : 0;
                current[i] = filter switch
                {
                    0 => line[i],
                    1 => (byte)(line[i] + left),
                    2 => (byte)(line[i] + up),
                    3 => (byte)(line[i] + ((left + up) >> 1)),
                    4 => (byte)(line[i] + Paeth(left, up, upLeft)),
                    _ => throw new InvalidDataException($"Bad PNG filter {filter}."),
                };
            }
        }
        if (channels == 4)
            return (width, height, pixels);
        var rgba = new byte[width * height * 4];
        for (int i = 0, o = 0; i < pixels.Length; i += 3, o += 4)
        {
            rgba[o] = pixels[i];
            rgba[o + 1] = pixels[i + 1];
            rgba[o + 2] = pixels[i + 2];
            rgba[o + 3] = 255;
        }
        return (width, height, rgba);
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
