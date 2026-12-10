using System.Buffers.Binary;
using System.IO.Compression;
using PocketSpace.Game;

namespace PocketSpace.Platform;

/// <summary>
/// --capture &lt;dir&gt;: saves the CPU canvas (before the CRT pass) as PNG shortly after every phase change and
/// every few seconds, plus "warp" shots while a big shockwave is expanding and a burst of shots through each
/// transition (level-up stages, warps into / out of a sector, arrivals; tagged with the stage), for smoke-test inspection. Capped so
/// soak runs don't fill the disk. <see cref="Update"/> returns the shot's path so the caller can also save the
/// presented (post-CRT) frame next to it.
/// </summary>
public sealed class CanvasCapture(string directory, int maxFrames = 80, double interval = 1.0)
{
    /// <summary>Folder the shots go to.</summary>
    public string Folder => directory;

    private (GamePhase, HubPanel)? _phase;
    private double _phaseStart;
    private bool _phaseShot;
    private double _lastShot = double.NegativeInfinity;
    private int _count;
    private double _lastWarpShot = double.NegativeInfinity;
    private double _lastTransitionShot = double.NegativeInfinity;

    public string? Update(PocketSpaceGame game, Canvas canvas, double now)
    {
        if (_count >= maxFrames)
            return null;
        if ((game.Phase, game.Panel) != _phase) // hub panels (Workshop, Stats, Settings) count as screens
        {
            _phase = (game.Phase, game.Panel);
            _phaseStart = now;
            _phaseShot = false;
        }
        var wave = now - _lastWarpShot >= 0.5 ? BigWaveExpanding(game) : null;
        var warp = wave != null;
        var stage = now - _lastTransitionShot >= 0.1 ? Transition(game) : null;
        var due = (!_phaseShot && now - _phaseStart >= 0.6) || now - _lastShot >= interval;
        if (!due && !warp && stage == null)
            return null;
        if (stage != null)
        {
            _lastTransitionShot = now;
            wave = null;
        }
        else if (warp)
            _lastWarpShot = now;
        else
        {
            _phaseShot = true;
            _lastShot = now;
        }
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{_count++:000}_{game.Phase}{(game.Panel != HubPanel.None ? "_" + game.Panel : "")}{(wave is { } c ? $"_warp{c.X:0}x{c.Y:0}" : "")}{(stage != null ? "_" + stage : "")}_{canvas.Width}x{canvas.Height}.png");
        File.WriteAllBytes(path, EncodePng(canvas));
        // Active rings (canvas px: x y radius half-width), so a checker can test that everything outside is black
        var rings = new System.Text.StringBuilder();
        foreach (ref readonly var w in game.Shockwaves.Slots)
            if (w.Active && game.CrtActive && game.Config.Crt.Shockwave.Enabled)
            {
                var st = ShockwaveBuffer.Evaluate(w, game.Config.Crt.Shockwave);
                rings.AppendLine(FormattableString.Invariant($"{w.Position.X:0.##} {w.Position.Y:0.##} {st.Radius:0.##} {st.Thickness:0.##}"));
            }
        File.WriteAllText(Path.ChangeExtension(path, ".waves.txt"), rings.ToString());
        return path;
    }

    // The transition in progress, for the file name: e.g. "lvlIntro50" (stage and percent), "depart80", "arrive30"
    private static string? Transition(PocketSpaceGame game)
    {
        if (game.Paused)
            return null;
        if (game.LevelUpStage is LevelUpStage.Intro or LevelUpStage.Reveal or LevelUpStage.Outro && game.Phase == GamePhase.Playing)
            return $"lvl{game.LevelUpStage}{(int)(game.LevelUpStageProgress * 100)}";
        if (game.Departing)
            return $"depart{(int)(game.DepartProgress * 100)}";
        if (game.Phase == GamePhase.RoundEnd && game.WhiteOut + game.FieldFade > 0f)
            return $"warphome{(int)(game.FieldFade * 100)}";
        if (game.ArriveProgress >= 0f)
            return $"arrive{(int)(game.ArriveProgress * 100)}";
        return null;
    }

    // A medium-or-larger wave a quarter to half way through its life: the ring is wide and still strong
    // (its centre goes in the file name, for cropping)
    private static System.Numerics.Vector2? BigWaveExpanding(PocketSpaceGame game)
    {
        var medium = game.Config.Crt.Shockwave.Medium.Strength;
        foreach (ref readonly var w in game.Shockwaves.Slots)
            if (w.Active && w.Strength >= medium && w.Progress is >= 0.2f and <= 0.45f)
                return w.Position;
        return null;
    }

    /// <summary>Minimal RGB PNG (filter 0 per row, zlib-compressed).</summary>
    public static byte[] EncodePng(Canvas canvas) => EncodePng(canvas.Width, canvas.Height, canvas.Pixels);

    /// <summary>Pixels are 0xAABBGGRR (the canvas layout).</summary>
    public static byte[] EncodePng(int w, int h, ReadOnlySpan<uint> pixels)
    {
        var raw = new byte[h * (w * 3 + 1)];
        var o = 0;
        for (var y = 0; y < h; y++)
        {
            raw[o++] = 0;
            for (var x = 0; x < w; x++)
            {
                var p = pixels[y * w + x]; // 0xAABBGGRR
                raw[o++] = (byte)p;
                raw[o++] = (byte)(p >> 8);
                raw[o++] = (byte)(p >> 16);
            }
        }
        using var idat = new MemoryStream();
        using (var z = new ZLibStream(idat, CompressionLevel.Fastest, leaveOpen: true))
            z.Write(raw);

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, w);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), h);
        header[8] = 8; // bit depth
        header[9] = 2; // RGB
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", idat.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(b, data.Length);
        s.Write(b);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);
        var crc = Crc(typeBytes, data);
        BinaryPrimitives.WriteUInt32BigEndian(b, crc);
        s.Write(b);
    }

    private static uint Crc(byte[] type, byte[] data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var part in new[] { type, data })
            foreach (var x in part)
            {
                c ^= x;
                for (var k = 0; k < 8; k++)
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }
        return c ^ 0xFFFFFFFFu;
    }
}
