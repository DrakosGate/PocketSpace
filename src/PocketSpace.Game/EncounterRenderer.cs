using System.Numerics;
using static PocketSpace.Game.GameRenderer;

namespace PocketSpace.Game;

internal static class EncounterRenderer
{
    internal static readonly uint Hull = Canvas.ParseHex("#80edb3");
    internal static readonly uint Bolt = Canvas.ParseHex("#ff7565");
    private static readonly uint Wing = Canvas.ParseHex("#bb5066");
    private static readonly uint Rail = Canvas.ParseHex("#182438");

    internal static Vector2 EliteBarOrigin(PocketSpaceGame game, Vector2 p) =>
        new(Math.Clamp((int)p.X - 12, 1, game.Width - 25), (int)p.Y < 24 ? (int)p.Y + 14 : (int)p.Y - 16);

    // Split the original pool into bars without changing the damage or the total.
    internal static void Meter(Canvas canvas, int x, int y, int width, float hp, float max, uint color,
        int layers, int height = 2)
    {
        var filled = max > 0 ? Math.Clamp(hp / max, 0, 1) * layers : 0;
        for (int i = 0; i < layers; i++)
        {
            var start = i * (width + 1) / layers;
            var w = (i + 1) * (width + 1) / layers - start - 1;
            canvas.FillRect(x + start, y, w, height, height == 2 ? Rail : PanelColor);
            var pixels = (int)MathF.Ceiling(w * Math.Clamp(filled - i, 0f, 1f));
            canvas.FillRect(x + start, y, pixels, height, color);
        }
    }

    // Only the damaged layer needs an arc. Full layers sit under the Ship in a stable order.
    public static void ShipVitals(PocketSpaceGame game, Canvas canvas, Vector2 p)
    {
        var radius = game.VitalsRadius;
        var hull = game.HullLayers.Filled(game.HullHp);
        var shield = game.ShieldLayers.Filled(game.ShieldHp);
        var armor = game.ArmorLayers.Filled(game.ArmorHp);
        var count = (int)hull + (int)shield + (int)armor;
        var dotX = (int)MathF.Round(p.X - (count - 1) * 1.5f);
        var dotY = (int)MathF.Round(p.Y + radius);
        Layer(-1, radius, hull, game.HullHp < game.Stats.Hull, game.HullCritical ? WarningColor : Hull);
        Layer(1, radius, shield, game.ShieldHp < game.MaxShieldHp, PocketSpaceGame.ShieldColor);
        Layer(-1, radius + 3, armor, game.ArmorHp < game.MaxArmorHp, HighlightColor);

        void Layer(int side, float r, float layers, bool damaged, uint color)
        {
            for (int i = 0; i < (int)layers; i++)
            {
                canvas.PlotWrapped(dotX, dotY, color);
                canvas.PlotWrapped(dotX + 1, dotY, color);
                canvas.PlotWrapped(dotX, dotY + 1, color);
                canvas.PlotWrapped(dotX + 1, dotY + 1, color);
                dotX += 3;
            }
            if (!damaged)
                return;
            var opacity = 0.8f + 0.2f * MathF.Min(1f, game.DamageDisplay / 0.55f);
            var steps = (int)MathF.Ceiling(r * 2);
            var fill = (int)MathF.Ceiling((steps + 1) * (layers - (int)layers));
            for (var i = 0; i <= steps; i++)
            {
                var angle = 0.79f - i * 1.58f / steps;
                var x = (int)MathF.Round(p.X + side * r * MathF.Cos(angle));
                var y = (int)MathF.Round(p.Y + r * MathF.Sin(angle));
                canvas.PlotWrapped(x, y, Scale(i < fill ? color : DimColor, opacity));
            }
        }
    }

    public static void Shatter(Canvas canvas, Effect e)
    {
        if (e.Life > PocketSpaceGame.ShatterSeconds)
            return;
        var t = 1f - e.Life / PocketSpaceGame.ShatterSeconds;
        var ink = Scale(e.Color, 1f - t * t);
        var vertical = e.Radius != 0;
        var normal = vertical ? new Vector2(MathF.Sign(e.Radius), 0) : -Vector2.UnitY;
        var tangent = vertical ? Vector2.UnitY : Vector2.UnitX;
        for (int i = 0; i < 6; i++)
        {
            float u = (i + 0.5f) / 6, offset = 2 * u - 1;
            var origin = Vector2.Lerp(e.A, e.B, u) + normal * (MathF.Abs(e.Radius) * (1 - offset * offset));
            var speed = 5 + (i * 5 % 7);
            var p = origin + normal * (speed * t) + tangent * (offset * 7 * t) + Vector2.UnitY * (5 * t * t);
            var angle = (i % 2 == 0 ? 1 : -1) * t * (i + 2);
            var shard = (tangent * MathF.Cos(angle) + normal * MathF.Sin(angle)) * (1.6f - t);
            canvas.Line(p.X - shard.X, p.Y - shard.Y, p.X + shard.X, p.Y + shard.Y, ink, wrap: true);
        }
    }

    public static void Field(PocketSpaceGame game, Canvas canvas, in RenderFrame frame)
    {
        if (game.Phase != GamePhase.Playing)
            return;
        foreach (var a in game.Asteroids)
        {
            if (a.Elite is not { } e)
                continue;
            // Swept pincers flank a single eye that points at the pilot.
            var p = frame.Rock(a);
            var angle = frame.Rotation(a);
            var outline = e.BeaconStage >= 0 ? DockRenderer.Tint(ModuleRarity.Epic) : Bolt;
            var edge = a.Flash > 0 ? HitFlash(outline, game.ReduceFlashes) : outline;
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
            var origin = EliteBarOrigin(game, p);
            int x = (int)origin.X, y = (int)origin.Y;
            if (e.Shield > 0)
                Meter(canvas, x, y - (e.Armor > 0 ? 6 : 3), 24, e.Shield, e.MaxShield, PocketSpaceGame.ShieldColor, game.EnemyLayers);
            if (e.Armor > 0)
                Meter(canvas, x, y - 3, 24, e.Armor, game.Config.Difficulty.Combat.EliteArmor, HighlightColor, game.EnemyLayers);
            Meter(canvas, x, y, 24, a.Hp, e.MaxHull, edge, game.EnemyLayers);
            Tell(canvas, p, e.Gun);
        }
        if (game.Boss is { } boss)
            for (int i = 0; i < game.BossVolley; i++)
            {
                var gun = game.BossGun;
                gun.Direction = game.BossShot(gun.Direction, i);
                Tell(canvas, frame.Rock(boss.Core), gun);
            }
        foreach (var shot in game.EnemyShots)
        {
            var p = frame.Position(shot.Previous, shot.Position, wrap: false);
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
