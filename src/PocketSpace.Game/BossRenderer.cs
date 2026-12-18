using System.Numerics;

namespace PocketSpace.Game;

/// <summary>The Motherlode's extras: the core's armour / exposed glow, the warning banner and edge marker, the HUD bar.</summary>
public static class BossRenderer
{
    private static readonly Vector2[] Cracks =
    [
        new(0.15f, -0.1f), new(0.45f, -0.3f), new(0.78f, -0.22f),
        new(-0.1f, 0.18f), new(-0.35f, 0.5f), new(-0.3f, 0.8f),
        new(-0.12f, -0.15f), new(-0.5f, -0.25f), new(-0.8f, -0.45f),
        new(0.12f, 0.15f), new(0.5f, 0.3f), new(0.72f, 0.55f),
    ];

    /// <summary>Armour bolts while the core is shielded; a pulsing glow and cracks once it's exposed.</summary>
    public static void DrawCore(PocketSpaceGame game, Canvas canvas, BossState boss, float fade)
    {
        var core = boss.Core;
        var r = core.Radius;
        var wrap = !boss.Entering;
        var cfg = game.Config.Boss;
        if (!boss.CoreExposed)
        {
            // Armour plates: bolted radial seams
            var plate = GameRenderer.Scale(core.Type.ColorValue, 0.6f * fade);
            for (var i = 0; i < 6; i++)
            {
                var a = i * MathF.Tau / 6f;
                var dir = new Vector2(MathF.Cos(a), MathF.Sin(a));
                GameRenderer.DrawSegment(canvas, core.Position, boss.Angle, dir * r * 0.3f, dir * r * 0.62f, plate, wrap);
            }
            GameRenderer.WrappedCircle(canvas, core.Position, r * 0.3f, plate, 8, wrap);
            return;
        }
        // Exposed: a hot pulsing heart that beats faster as it weakens, and glowing cracks out to the rim
        var weakness = 1f - Math.Clamp(core.Hp / MathF.Max(1f, boss.CoreHpMax), 0f, 1f);
        var pulse = 0.5f + 0.5f * MathF.Sin(game.Time * (6f + 10f * weakness));
        var hot = GameRenderer.Scale(core.Flash > 0f ? GameRenderer.HitFlash(cfg.ExposedColorValue, game.ReduceFlashes) : cfg.ExposedColorValue, fade);
        GameRenderer.WrappedCircle(canvas, core.Position, r * (0.22f + 0.12f * pulse), hot, 10, wrap);
        GameRenderer.WrappedCircle(canvas, core.Position, r * (0.42f + 0.06f * pulse), GameRenderer.Scale(cfg.ExposedColorValue, (0.45f + 0.4f * pulse) * fade), 12, wrap);
        for (var i = 0; i + 2 < Cracks.Length; i += 3)
        {
            GameRenderer.DrawSegment(canvas, core.Position, boss.Angle, Cracks[i] * r, Cracks[i + 1] * r, hot, wrap);
            GameRenderer.DrawSegment(canvas, core.Position, boss.Angle, Cracks[i + 1] * r, Cracks[i + 2] * r, hot, wrap);
        }
    }

    /// <summary>The warning banner and entry marker, and the health bar unless <paramref name="bar"/> is false (split mode: it's on the second screen).</summary>
    public static void DrawHud(PocketSpaceGame game, Canvas canvas, bool bar = true)
    {
        if (game.Phase != GamePhase.Playing)
            return;
        var cfg = game.Config.Boss;
        if (game.BossWarningActive)
        {
            var blink = (int)(game.Time * 4f) % 2 == 0;
            var bannerY = BannerY(game, canvas);
            if (blink)
                canvas.TextCentered($"{game.BossName} INBOUND", bannerY, GameRenderer.WarningColor, 2);
            var left = (int)MathF.Ceiling(cfg.SpawnTime - game.StageTime);
            canvas.TextCentered($"ENTERING IN {GameRenderer.NumberText(Math.Max(0, left))}", bannerY + PixelFont.Height(2) + 4, GameRenderer.DimColor);
            DrawEntryMarker(game, canvas);
        }
        if (bar && game.Boss is { } boss)
            DrawBar(game, canvas, boss);
    }

    // A pulsing arc on the edge where it will enter and three chevrons pointing along its path
    private static void DrawEntryMarker(PocketSpaceGame game, Canvas canvas)
    {
        var entry = game.BossEntry;
        var dir = game.BossDirection;
        var m = new Vector2(Math.Clamp(entry.X, 0f, canvas.Width - 1f), Math.Clamp(entry.Y, 0f, canvas.Height - 1f));
        var pulse = game.Time * 2f - MathF.Floor(game.Time * 2f);
        var exposed = game.Config.Boss.ExposedColorValue;
        GameRenderer.WrappedCircle(canvas, m, 8f + 14f * pulse, GameRenderer.Scale(exposed, 1f - pulse), 20, wrap: false);
        GameRenderer.WrappedCircle(canvas, m, 6f, GameRenderer.WarningColor, 12, wrap: false);
        var side = new Vector2(-dir.Y, dir.X) * 5f;
        for (var k = 0; k < 3; k++)
        {
            var lit = (int)(game.Time * 6f) % 3 == k;
            var color = lit ? GameRenderer.WarningColor : GameRenderer.Scale(GameRenderer.WarningColor, 0.65f);
            var back = m + dir * (10f + k * 6f);
            var tip = back + dir * 5f;
            canvas.Line(back.X + side.X, back.Y + side.Y, tip.X, tip.Y, color);
            canvas.Line(back.X - side.X, back.Y - side.Y, tip.X, tip.Y, color);
        }
    }

    /// <summary>Top centre, under the timer: the name, one block per segment (its HP), the core bar and a hint.</summary>
    public static (int X, int Y, int W) BarRect(PocketSpaceGame game, Canvas canvas)
    {
        var w = Math.Clamp((int)(canvas.Width * 0.34f), 80, 160);
        // Under the round timer (20 at normal text size); narrow (portrait) canvases: below the lives row, which
        // reaches the middle there
        var y = canvas.Width >= 330 ? 6 + PixelFont.Height(2) + 4 + game.Safe.Top : GameRenderer.StatusY(game) + 13;
        return ((canvas.Width - w) / 2, y, w);
    }

    // Bar rows below the name: segments, then the core (8 and 13 at normal text size)
    private static int SegmentsY(int y) => y + PixelFont.Height() + 3;
    private static int CoreY(int y) => SegmentsY(y) + 5;

    /// <summary>Top of a centre banner (boss / swarm warnings): 40 at normal text size, below the boss bar.</summary>
    public static int BannerY(PocketSpaceGame game, Canvas canvas)
    {
        if (game.Boss == null)
            return Math.Max(40, PixelFont.Height(2) + 30); // under the timer
        var (_, y, _) = BarRect(game, canvas);
        return Math.Max(40, CoreY(y) + 7);
    }

    private static void DrawBar(PocketSpaceGame game, Canvas canvas, BossState boss)
    {
        var (x, y, w) = BarRect(game, canvas);
        DrawBarAt(game, canvas, boss, x, y, w);
    }

    /// <summary>The boss bar with its top-left at (x, y), <paramref name="w"/> wide (also the second screen's HUD).</summary>
    public static void DrawBarAt(PocketSpaceGame game, Canvas canvas, BossState boss, int x, int y, int w)
    {
        var cfg = game.Config.Boss;
        canvas.TextCentered(game.BossName, y, boss.CoreExposed ? cfg.ExposedColorValue : GameRenderer.TextColor);

        // Segments: a block each, filled by its remaining HP in its rock's colour
        var n = boss.AllSegments.Count;
        const int gap = 2;
        var block = Math.Max(2, (w - gap * (n - 1)) / Math.Max(1, n));
        var rowW = block * n + gap * (n - 1);
        var bx = x + (w - rowW) / 2;
        for (var i = 0; i < n; i++)
        {
            var s = boss.AllSegments[i];
            var attached = boss.Segments.Contains(s);
            var sx = bx + i * (block + gap);
            canvas.FillRect(sx, SegmentsY(y), block, 3, GameRenderer.PanelColor);
            if (attached)
            {
                var fill = (int)MathF.Ceiling(block * Math.Clamp(s.Hp / MathF.Max(1f, boss.SegmentHpMax), 0f, 1f));
                canvas.FillRect(sx, SegmentsY(y), fill, 3, s.Flash > 0f ? GameRenderer.HitFlash(s.Type.ColorValue, game.ReduceFlashes) : s.Type.ColorValue);
            }
        }

        // Core: dim and locked while shielded, hot once exposed
        var coreFill = (int)MathF.Ceiling(rowW * Math.Clamp(boss.Core.Hp / MathF.Max(1f, boss.CoreHpMax), 0f, 1f));
        canvas.FillRect(bx, CoreY(y), rowW, 3, GameRenderer.PanelColor);
        var coreColor = boss.CoreExposed
            ? (boss.Core.Flash > 0f ? GameRenderer.HitFlash(cfg.ExposedColorValue, game.ReduceFlashes) : cfg.ExposedColorValue)
            : GameRenderer.Scale(boss.Core.Type.ColorValue, 0.5f);
        canvas.FillRect(bx, CoreY(y), coreFill, 3, coreColor);

        if (game.SwarmMarkers.Count > 0)
            return; // the swarm banner sits just below
        if (!boss.CoreExposed)
        {
            var more = boss.ExposeAfter - boss.SegmentsDestroyed;
            canvas.TextCentered($"CORE ARMOURED: BREAK {GameRenderer.NumberText(more)} MORE", CoreY(y) + 6, GameRenderer.DimColor);
        }
        else if ((int)(game.Time * 3f) % 2 == 0)
            canvas.TextCentered("CORE EXPOSED", CoreY(y) + 6, cfg.ExposedColorValue);
    }
}
