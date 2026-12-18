using System.Numerics;
using static PocketSpace.Game.GameRenderer;

namespace PocketSpace.Game;

internal static class EncounterRenderer
{
    private static readonly uint Hull = Canvas.ParseHex("#80edb3");
    private static readonly uint Bolt = Canvas.ParseHex("#ff7565");
    private static readonly uint Wing = Canvas.ParseHex("#bb5066");
    private static readonly uint Rail = Canvas.ParseHex("#182438");

    private static void Meter(Canvas canvas, int x, int y, int width, float hp, float max, uint color)
    {
        canvas.FillRect(x, y, width, 2, Rail);
        if (hp > 0 && max > 0)
            canvas.FillRect(x, y, Math.Clamp((int)MathF.Ceiling(width * hp / max), 1, width), 2, color);
    }

    // Screen-aligned arcs stay legible while the ship spins. Leave the nose, trail
    // and coil pips clear, and wrap each pixel when the hull crosses an edge.
    public static void ShipVitals(PocketSpaceGame game, Canvas canvas)
    {
        var p = game.Ship.Position;
        var radius = MathF.Max(11f, game.Config.Ship.Extent + 4f);
        Arc(-1, radius, game.HullHp, game.Stats.Hull, game.HullCritical ? WarningColor : Hull);
        Arc(1, radius, game.ShieldHp, game.MaxShieldHp, PocketSpaceGame.ShieldColor);
        Arc(-1, radius + 3, game.ArmorHp, game.MaxArmorHp, HighlightColor);

        void Arc(int side, float r, float hp, float max, uint color)
        {
            if (max <= 0)
                return;
            if (hp >= max)
            {
                canvas.PlotWrapped((int)MathF.Round(p.X + side * r), (int)MathF.Round(p.Y), Scale(color, 0.78f));
                return;
            }
            var opacity = 0.8f + 0.2f * MathF.Min(1f, game.DamageDisplay / 0.55f);
            var steps = (int)MathF.Ceiling(r * 2);
            var fill = (int)MathF.Ceiling(steps * hp / max);
            for (var i = 0; i <= steps; i++)
            {
                var angle = 0.79f - i * 1.58f / steps;
                var x = (int)MathF.Round(p.X + side * r * MathF.Cos(angle));
                var y = (int)MathF.Round(p.Y + r * MathF.Sin(angle));
                canvas.PlotWrapped(x, y, Scale(i < fill ? color : DimColor, opacity));
            }
        }
    }

    public static void Field(PocketSpaceGame game, Canvas canvas)
    {
        if (game.Phase != GamePhase.Playing)
            return;
        foreach (var a in game.Asteroids)
        {
            if (a.Elite is not { } e)
                continue;
            // Swept pincers flank a single eye that points at the pilot.
            var p = a.Position;
            var angle = a.Angle;
            var edge = a.Flash > 0 ? HitFlash(Bolt, game.ReduceFlashes) : Bolt;
            for (var sign = -1; sign <= 1; sign += 2)
            {
                var rear = new Vector2(4 * sign, 7);
                var elbow = new Vector2(10 * sign, 1);
                var tip = new Vector2(7 * sign, -9);
                DrawSegment(canvas, p, angle, new(0, 5), rear, Wing);
                DrawSegment(canvas, p, angle, rear, elbow, edge);
                DrawSegment(canvas, p, angle, elbow, tip, edge);
                DrawSegment(canvas, p, angle, tip, new(4 * sign, 0), Wing);
                DrawSegment(canvas, p, angle, new(4 * sign, 0), new(0, 5), edge);
            }
            DrawSegment(canvas, p, angle, new(-2, -2), new(2, -2), FlashColor);
            DrawSegment(canvas, p, angle, new(0, -3), new(0, 0), edge);
            if (e.Shield > 0)
                WrappedCircle(canvas, p, 12, Scale(PocketSpaceGame.ShieldColor, 0.78f), 14);
            var x = Math.Clamp((int)p.X - 12, 1, canvas.Width - 25);
            var y = (int)p.Y < 24 ? (int)p.Y + 14 : (int)p.Y - 16;
            if (e.Shield > 0)
                Meter(canvas, x, y - (e.Armor > 0 ? 6 : 3), 24, e.Shield, e.MaxShield, PocketSpaceGame.ShieldColor);
            if (e.Armor > 0)
                Meter(canvas, x, y - 3, 24, e.Armor, game.Config.Difficulty.Combat.EliteArmor, HighlightColor);
            Meter(canvas, x, y, 24, a.Hp, e.MaxHull, edge);
            Tell(canvas, p, e.Gun);
        }
        if (game.Boss is { } boss)
            for (int i = 0; i < game.BossVolley; i++)
            {
                var gun = game.BossGun;
                gun.Direction = game.BossShot(gun.Direction, i);
                Tell(canvas, boss.Centre, gun);
            }
        foreach (var shot in game.EnemyShots)
        {
            var p = shot.Position;
            var tail = p - Vector2.Normalize(shot.Velocity) * 5;
            canvas.Line(tail.X, tail.Y, p.X, p.Y, Wing);
            canvas.Circle((int)p.X, (int)p.Y, 2, Bolt);
            canvas.Plot((int)p.X, (int)p.Y, FlashColor);
        }
    }

    private static void Tell(Canvas canvas, Vector2 origin, EnemyGun gun)
    {
        if (gun.Windup <= 0)
            return;
        for (int i = 0; i < 4; i++)
        {
            var p = origin + gun.Direction * (14 + i * 7);
            var q = p + gun.Direction * 2;
            canvas.Line(p.X, p.Y, q.X, q.Y, gun.Windup < 0.25f ? FlashColor : Bolt);
        }
    }
}
