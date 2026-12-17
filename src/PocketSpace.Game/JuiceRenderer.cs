using System.Numerics;

namespace PocketSpace.Game;

/// <summary>Draws the Phase 6b transitions: the level-up pulse and backdrop, warp streaks and white-outs.</summary>
public static class JuiceRenderer
{
    private const uint CardDim = 90; // the open hand's backdrop (Canvas.Dim factor)

    /// <summary>
    /// Rings leaving the ship as the level-up starts (the CRT adds a shockwave in the same colour); without the white
    /// flash ring at their centre when Reduce Flashes is on.
    /// </summary>
    public static void DrawLevelUpPulse(PocketSpaceGame game, Canvas canvas)
    {
        var t = game.LevelUpPulse;
        if (t < 0f)
            return;
        var color = game.Config.Xp.OrbColorValue;
        var max = game.Config.Juice.LevelUp.PulseRadius;
        var ease = 1f - (1f - t) * (1f - t);
        var fade = (1f - t) * (1f - t);
        var centre = game.Ship.Position;
        GameRenderer.WrappedCircle(canvas, centre, 6f + ease * max, GameRenderer.Scale(color, fade), 40);
        GameRenderer.WrappedCircle(canvas, centre, 4f + ease * max * 0.62f, GameRenderer.Scale(color, fade * 0.6f), 32);
        if (t < 0.25f && !game.ReduceFlashes)
            GameRenderer.WrappedCircle(canvas, centre, 3f + t * 24f, GameRenderer.Scale(GameRenderer.FlashColor, 1f - t * 4f), 16);
    }

    /// <summary>The backdrop dim behind the cards: ramps in over the intro and reveal, out over the outro.</summary>
    public static uint CardBackdrop(PocketSpaceGame game)
    {
        var p = game.LevelUpStageProgress;
        var k = game.LevelUpStage switch
        {
            LevelUpStage.Intro => p * 0.45f,
            LevelUpStage.Reveal => game.ChainedReveal ? 1f : 0.45f + p * 0.55f,
            LevelUpStage.Open => 1f,
            LevelUpStage.Outro => 1f - p,
            _ => 0f,
        };
        return (uint)(256f - (256f - CardDim) * Math.Clamp(k, 0f, 1f));
    }

    /// <summary>
    /// Vertical offset (canvas px) of card <paramref name="index"/> as the hand slides in: from below the screen,
    /// staggered left to right, with a small overshoot ("pop"). 0 once in.
    /// </summary>
    public static int CardSlide(PocketSpaceGame game, int index, int count, int height)
    {
        if (game.LevelUpStage != LevelUpStage.Reveal)
            return 0;
        const float stagger = 0.18f;
        var span = 1f - stagger * Math.Max(0, count - 1);
        var t = Math.Clamp((game.LevelUpStageProgress - index * stagger) / MathF.Max(0.05f, span), 0f, 1f);
        return (int)MathF.Round((1f - EaseOutBack(t)) * height);
    }

    // Overshoots ~10% then settles at 1
    private static float EaseOutBack(float t)
    {
        const float c1 = 1.4f;
        const float c3 = c1 + 1f;
        var u = t - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }

    /// <summary>Warp streaks and white-outs: into a wormhole, home at the round end, and the arrivals.</summary>
    public static void DrawWarp(PocketSpaceGame game, Canvas canvas)
    {
        var warp = game.Config.Juice.Warp;
        if (game.Departing && game.DepartingWormhole is var i and >= 0 && i < game.WormholePositions.Count)
        {
            // Into the wormhole: streaks rush toward it, faster and brighter, then the screen whites out
            var p = game.DepartProgress;
            var color = GameRenderer.Lerp(game.Wormholes[i].ColorValue, GameRenderer.FlashColor, p);
            Streaks(canvas, game.WormholePositions[i], game.Time, p * p, 0.35f + 0.65f * p, inward: true, color, warp.Streaks);
        }
        else if (game.Phase == GamePhase.RoundEnd && game.LastResult?.Outcome != RoundOutcome.Died)
        {
            // Warping home: a radial zoom out of the ship
            var p = game.FieldFade;
            Streaks(canvas, game.Ship.Position, game.Time, p * p, 0.45f + 0.55f * p, inward: false, PocketSpaceGame.ShieldColor, warp.Streaks);
        }
        else if (game.ArriveProgress is var a and >= 0f && game.Phase is GamePhase.Countdown or GamePhase.Playing or GamePhase.Home)
        {
            // Arrival: the streaks fly outward and fade as the ship drops out of the warp
            var k = (1f - a) * (1f - a);
            Streaks(canvas, game.Ship.Position, game.Time, k, k, inward: false, GameRenderer.FlashColor, warp.Streaks);
        }
        DrawWhite(game, canvas);
    }

    /// <summary>
    /// The white-out at the end of a warp, and the white clearing after one. With Reduce Flashes on it fades to the
    /// background instead (dark, never a full-screen white).
    /// </summary>
    public static void DrawWhite(PocketSpaceGame game, Canvas canvas)
    {
        var white = game.WhiteOut;
        if (game.ArriveProgress is var a and >= 0f)
        {
            var k = 1f - a;
            white = MathF.Max(white, Math.Clamp(game.Config.Juice.Warp.WhiteOut, 0f, 1f) * k * k * k);
        }
        if (white > 0.004f)
            canvas.FadeTo(game.ReduceFlashes ? GameRenderer.Background : GameRenderer.FlashColor, white);
    }

    // Radial pixel streaks around a centre. Inward: they converge on it (pulled in); outward: they fly from it
    // (radial zoom). Each streak has a fixed hashed angle, speed and phase, so the pattern is stable frame to frame.
    // Intensity drives speed and length; brightness the colour.
    private static void Streaks(Canvas canvas, Vector2 centre, float time, float intensity, float brightness, bool inward, uint color, int count)
    {
        if (intensity <= 0.01f || brightness <= 0.01f || count <= 0)
            return;
        var reach = MathF.Sqrt(canvas.Width * canvas.Width + canvas.Height * canvas.Height) * 0.6f;
        for (var i = 0; i < count; i++)
        {
            var h1 = Hash(i, 1);
            var h2 = Hash(i, 2);
            var h3 = Hash(i, 3);
            var angle = (i + (h1 - 0.5f) * 0.8f) * MathF.Tau / count;
            var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            var f = Fract(h3 + time * (0.9f + h2 * 0.8f) * (0.6f + intensity * 1.6f));
            var distance = inward ? reach * (1f - f) : reach * f;
            var length = (4f + 46f * intensity) * (0.4f + (inward ? 1f - f : f));
            var near = MathF.Max(4f + 10f * (1f - intensity), inward ? distance : distance - length);
            var far = inward ? distance + length : distance;
            if (far <= near)
                continue;
            var shade = brightness * (inward ? 0.35f + 0.65f * f : 1f - 0.6f * f);
            var a = centre + dir * near;
            var b = centre + dir * far;
            canvas.Line(a.X, a.Y, b.X, b.Y, GameRenderer.Scale(color, shade));
        }
    }

    private static float Hash(int i, int salt)
    {
        var h = (uint)(i * 374761393 + salt * 668265263);
        h = (h ^ (h >> 13)) * 1274126177u;
        h ^= h >> 16;
        return (h & 0xFFFF) / 65535f;
    }

    private static float Fract(float x) => x - MathF.Floor(x);
}
