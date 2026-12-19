using System.Numerics;

namespace PocketSpace.Game;

/// <summary>Draws the game state into a <see cref="Canvas"/> as wrapped pixel lines.</summary>
public static class GameRenderer
{
    // GDD 12.2 palette
    public static readonly uint Background = Canvas.Rgb(0, 0, 0);
    public static readonly uint ShipColor = Canvas.ParseHex("#e8ecf4");
    public static readonly uint TextColor = Canvas.ParseHex("#e8ecf4");
    public static readonly uint DimColor = Canvas.ParseHex("#8a93b8");
    public static readonly uint PanelColor = Canvas.ParseHex("#2a2f45");
    public static readonly uint FlameColor = Canvas.ParseHex("#e07a3a");
    public static readonly uint BulletColor = Canvas.ParseHex("#fff6a8");
    public static readonly uint HighlightColor = Canvas.ParseHex("#ffd24a");
    public static readonly uint WarningColor = Canvas.ParseHex("#ff5a5a");
    public static readonly uint FlashColor = Canvas.Rgb(255, 255, 255);

    /// <summary>A hit flash on <paramref name="color"/>: white, or only part way there with Reduce Flashes on.</summary>
    public static uint HitFlash(uint color, bool reduce) => reduce ? Lerp(color, FlashColor, PocketSpaceGame.ReducedFlash) : FlashColor;

    /// <summary>
    /// Draws the main screen: the whole game, or in split mode (<see cref="PocketSpaceGame.SplitScreen"/>) only the
    /// playfield (world, ship, effects, stars, in-world prompts and warnings), the rest going to
    /// <see cref="SecondScreenRenderer"/>.
    /// </summary>
    public static void Draw(PocketSpaceGame game, Canvas canvas, RenderHistory? history = null, float alpha = 1)
    {
        var frame = new RenderFrame(game, history, alpha);
        game.ApplyTextSize();
        canvas.Clear(Background);
        var split = game.SplitScreen;
        if (game.Phase == GamePhase.Summary)
        {
            if (split)
                ScreenRenderer.DrawSummarySky(game, canvas);
            else
                ScreenRenderer.DrawSummary(game, canvas);
            JuiceRenderer.DrawWhite(game, canvas); // out of the warp home
            return;
        }
        // Stars first, under everything (hub and wormhole sectors)
        if (game.Phase is GamePhase.Home or GamePhase.Countdown or GamePhase.Playing or GamePhase.RoundEnd)
            game.Stars.Draw(canvas, game.Config.Starfield, frame.Time, frame);
        if (game.Phase == GamePhase.Home)
            ScreenRenderer.DrawHubBackdrop(game, canvas);

        var fade = 1f - game.FieldFade;
        var chillColor = game.ModOf(ModKind.Cryo)?.Def.ColorValue ?? ShieldColorFallback;
        var burnColor = game.ModOf(ModKind.Incendiary)?.Def.ColorValue ?? WarningColor;
        var bossEntering = game.Boss is { Entering: true };
        foreach (var a in game.Asteroids)
            if (a.Elite == null)
                DrawAsteroid(canvas, a, frame.Rock(a), frame.Rotation(a), frame.Time, fade, chillColor, burnColor, game.ReduceFlashes, wrap: !(bossEntering && a.BossPart != BossPart.None));
        if (game.Boss is { } boss)
            BossRenderer.DrawCore(game, canvas, boss, fade, frame.Rock(boss.Core), frame.Rotation(boss.Core));
        if (game.Phase == GamePhase.Playing)
            DrawExpedition(game, canvas, frame);

        var coil = game.CoilActive;
        if (game.Designated is { } marked)
        {
            var p = frame.Rock(marked);
            var r = marked.Radius + 4f;
            for (var i = -1; i <= 1; i += 2)
                for (var j = -1; j <= 1; j += 2)
                {
                    var x = p.X + i * r;
                    var y = p.Y + j * r;
                    canvas.Line(x, y, x - i * 3, y, PocketSpaceGame.MarkColor, wrap: true);
                    canvas.Line(x, y, x, y - j * 3, PocketSpaceGame.MarkColor, wrap: true);
                }
        }
        var xpColor = game.Config.Xp.OrbColorValue;
        var blink = game.Config.Asteroids.Drops.BlinkTime;
        foreach (var p in game.Pickups)
        {
            var position = frame.Position(p.Previous, p.Position);
            if (p.Drone is { } drone)
            {
                drone = frame.Position(p.PreviousDrone, drone);
                int dx = (int)drone.X, dy = (int)drone.Y;
                uint light = p.Carried ? HighlightColor : PocketSpaceGame.ShieldColor;
                canvas.Line(dx - 2, dy - 1, dx + 2, dy - 1, light, wrap: true);
                canvas.PlotWrapped(dx - 2, dy, ShipColor);
                canvas.PlotWrapped(dx + 2, dy, ShipColor);
                canvas.PlotWrapped(dx, dy - 2, (int)(game.Time * 12) % 2 == 0 ? light : FlashColor);
            }
            // Blink during the last seconds before expiry
            if (p.Life < blink && (int)(p.Life * 8f) % 2 == 0)
                continue;
            if (fade < 1f && (fade < 0.4f || (int)(game.Time * 20f) % 2 == 0))
                continue; // warp-out: pickups flicker away
            int x = (int)position.X,
                y = (int)position.Y;
            if (p.Kind == PickupKind.Xp)
            {
                // Small green diamond
                canvas.PlotWrapped(x, y - 1, xpColor);
                canvas.PlotWrapped(x - 1, y, xpColor);
                canvas.PlotWrapped(x + 1, y, xpColor);
                canvas.PlotWrapped(x, y + 1, xpColor);
                if (p.Value >= 3)
                    canvas.PlotWrapped(x, y, xpColor);
            }
            else
            {
                if (coil && p.Spark && game.CoilCharge < PocketSpaceGame.CoilCapacity)
                    canvas.PlotWrapped(x, y - 2, PocketSpaceGame.CoilColor);
                // Evolved weapons trail their own ore in its resource colour.
                var color = game.Config.Resources.Resources[p.Resource].ColorValue;
                if (p.Pull > 0f && p.Velocity.LengthSquared() > 900f && game.Phase == GamePhase.Playing)
                {
                    var tail = position - p.Velocity * 0.035f;
                    canvas.Line(tail.X, tail.Y, position.X, position.Y, Scale(color, 0.75f), wrap: true);
                }
                canvas.PlotWrapped(x, y, color);
                canvas.PlotWrapped(x + 1, y, color);
                canvas.PlotWrapped(x, y + 1, color);
                canvas.PlotWrapped(x + 1, y + 1, color);
            }
        }

        DrawWeapons(game, canvas, frame);

        foreach (var p in game.Particles)
        {
            var position = frame.Position(p.Previous?.Position, p.Position, p.Color == 0);
            if (p.Length <= 0f)
                canvas.PlotWrapped(
                    (int)position.X, (int)position.Y,
                    p.Color == 0u ? DimColor : Scale(p.Color, MathF.Min(1f, 0.35f + p.Life * 1.6f))); // tails / embers fade
            else
            {
                float angle = frame.Angle(p.Previous?.Angle, p.Angle);
                var half = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * (p.Length * 0.5f);
                var a = position - half;
                var b = position + half;
                canvas.Line(a.X, a.Y, b.X, b.Y, ShipColor, wrap: true);
            }
        }

        var ship = game.Ship;
        if (game.Phase == GamePhase.RoundEnd && game.LastResult?.Outcome != RoundOutcome.Died)
            DrawWarpOut(game, canvas, frame);
        else if (game.Departing)
        {
            // Pulled into the wormhole: the ship shrinks and spins in
            var k = 1f - game.DepartProgress;
            if (k > 0.05f)
                foreach (var (a, b) in game.ShipSegments)
                    DrawSegment(canvas, frame.Ship, frame.Heading, a * k, b * k, game.HullColor);
            if (game.DepartingWormhole is var i and >= 0 && i < game.WormholePositions.Count)
            {
                var def = game.Wormholes[i];
                WrappedCircle(canvas, game.WormholePositions[i], def.Size + 2f + game.DepartProgress * 60f, Scale(def.ColorValue, k), 32);
            }
        }
        else if (game.Phase is GamePhase.Playing or GamePhase.Countdown or GamePhase.Home && ship.Alive)
        {
            var visible = ship.Invulnerable <= 0f || (int)(game.Time * 10f) % 2 == 0;
            if (game.FleeCharging)
                DrawFleeCharge(game, canvas, frame.Ship);
            if (visible && frame.BayScale > 0)
            {
                var hull = game.Config.Ship;
                float size = frame.BayScale;
                foreach (var (a, b) in game.ShipSegments)
                    DrawSegment(canvas, frame.Ship, frame.Heading, a * size, b * size, game.HullColor);
                if ((ship.Thrusting || game.Launching) && (int)(game.Time * 30f) % 2 == 0)
                    foreach (var nozzle in hull.Nozzles)
                    {
                        Vector2 l = nozzle + new Vector2(-2.5f, 0f),
                            tip = nozzle + new Vector2(0f, 5f),
                            r = nozzle + new Vector2(2.5f, 0f);
                        DrawSegment(canvas, frame.Ship, frame.Heading, l * size, tip * size, game.EngineFlameColor);
                        DrawSegment(canvas, frame.Ship, frame.Heading, tip * size, r * size, game.EngineFlameColor);
                    }
            }
        }

        if (game.ShowHoldZone)
            WrappedCircle(canvas, new Vector2(game.Width / 2f, game.Height / 2f), PocketSpaceGame.HoldZoneRadius, Scale(HighlightColor, 0.4f), 24);
        EncounterRenderer.Field(game, canvas, frame);
        if (game.Phase == GamePhase.Playing && ship.Alive)
            EncounterRenderer.ShipVitals(game, canvas, frame.Ship);

        // Keep the charge in the pilot's line of sight, including on the split-screen field.
        if (coil && game.Ship.Alive)
        {
            var pos = frame.Ship;
            for (var i = 0; i < PocketSpaceGame.CoilCapacity; i++)
            {
                var x = (int)pos.X + 3 * i - 8;
                var y = (int)(pos.Y + game.VitalsRadius) + 4;
                var color = i < game.CoilCharge ? PocketSpaceGame.CoilColor : PanelColor;
                canvas.PlotWrapped(x, y, color);
                canvas.PlotWrapped(x + 1, y, color);
                if (game.CoilCharge == PocketSpaceGame.CoilCapacity)
                    canvas.PlotWrapped(x, y + 1, FlashColor);
            }
        }
        JuiceRenderer.DrawLevelUpPulse(game, canvas, frame.Ship);
        if (split)
            DrawFieldHud(game, canvas);
        else
            DrawHud(game, canvas);
        JuiceRenderer.DrawWarp(game, canvas, frame.Ship, frame.Time);
        if (game.Phase == GamePhase.Playing && !game.Paused)
        {
            if (game.Cards != null && split)
                canvas.Dim(JuiceRenderer.CardBackdrop(game)); // the hand is on the second screen
            else if (game.Cards is { } cards)
                DrawCards(game, cards, canvas);
            else if (game.LevelUpStage == LevelUpStage.Outro)
                canvas.Dim(JuiceRenderer.CardBackdrop(game)); // the backdrop lifts as the sim eases back up
        }
        ScreenRenderer.DrawRoundOverlays(game, canvas);
        // Draw last so the HUD and touch targets never displace or hide an entry point.
        if (game.Phase == GamePhase.Playing && !game.Paused && game.Cards == null && !game.ControlsHintOpen)
            DrawRockWarnings(game, canvas, frame);
    }

    /// <summary>Scales a colour's brightness by k (0..1); used for fades.</summary>
    public static uint Scale(uint color, float k)
    {
        k = Math.Clamp(k, 0f, 1f);
        var r = (byte)((color & 0xFF) * k);
        var g = (byte)(((color >> 8) & 0xFF) * k);
        var b = (byte)(((color >> 16) & 0xFF) * k);
        return Canvas.Rgb(r, g, b);
    }

    internal static uint Lerp(uint a, uint b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        byte C(int shift) => (byte)(((a >> shift) & 0xFF) + ((((b >> shift) & 0xFF) - (float)((a >> shift) & 0xFF)) * t));
        return Canvas.Rgb(C(0), C(8), C(16));
    }

    // Warp-out (GDD 7.1): the ship shrinks into a streak along its heading inside an expanding ring
    private static void DrawWarpOut(PocketSpaceGame game, Canvas canvas, in RenderFrame frame)
    {
        var t = game.FieldFade;
        var forward = new Vector2(MathF.Sin(frame.Heading), -MathF.Cos(frame.Heading));
        var scale = 1f - t;
        if (scale > 0.05f)
            foreach (var (a, b) in game.ShipSegments)
                DrawSegment(canvas, frame.Ship, frame.Heading, a * scale, b * scale, game.HullColor);
        var length = 6f + t * 140f;
        var tail = frame.Ship - forward * (length * 0.2f);
        var head = frame.Ship + forward * length;
        canvas.Line(tail.X, tail.Y, head.X, head.Y, FlashColor, wrap: true);
        var side = new Vector2(-forward.Y, forward.X) * 2f;
        canvas.Line(tail.X + side.X, tail.Y + side.Y, head.X + side.X, head.Y + side.Y, PocketSpaceGame.ShieldColor, wrap: true);
        canvas.Line(tail.X - side.X, tail.Y - side.Y, head.X - side.X, head.Y - side.Y, PocketSpaceGame.ShieldColor, wrap: true);
        WrappedCircle(canvas, frame.Ship, 4f + t * 40f, Scale(PocketSpaceGame.ShieldColor, 1f - t), 24);
    }

    // Hold-Interact flee: a countdown arc fills clockwise around the ship, with the seconds left above it
    private static void DrawExpedition(PocketSpaceGame g, Canvas c, in RenderFrame frame)
    {
        if (g.Stats[Stat.Gravity] > 0)
            foreach (var rock in g.Asteroids)
                if (rock.Orbit != 0)
                    WrappedCircle(c, frame.Rock(rock), rock.Radius + 2, PocketSpaceGame.ShieldColor, 14);
        if (g.StandBonus > 0)
            WrappedCircle(c, frame.Ship, g.Config.Ship.Extent + 4, WarningColor, 16);
        if (!g.WreckVisible)
            return;
        var p = g.WreckPosition;
        var near = g.NearWreck;
        var tint = near ? HighlightColor : DimColor;
        DrawShipIcon(c, g.Config.FindShip(g.Bank.Hold.WreckHull).Handling, p, tint, 8);
        WrappedCircle(c, p, 14, HighlightColor, 16);
        if (near)
            WrappedCircle(c, p, 38, Scale(tint, 0.45f), 32);
        var label = g.WreckLabel;
        c.FillRect(label.X, label.Y, label.W, label.H, Background);
        c.TextFixed(near ? PocketSpaceGame.RecoverLabel : "WRECK", label.X + 4, label.Y + 6, HighlightColor);
        if (near)
            c.FillRect(label.X, label.Y + label.H - 2, (int)(label.W * g.RecoveryProgress), 2, HighlightColor);
    }

    private static void DrawFleeCharge(PocketSpaceGame game, Canvas canvas, Vector2 centre)
    {
        const float radius = 13f;
        WrappedCircle(canvas, centre, radius, PanelColor, 24);
        var sweep = game.FleeProgress * MathF.Tau;
        var segments = Math.Max(1, (int)MathF.Ceiling(game.FleeProgress * 32f));
        var prev = centre + new Vector2(0f, -radius);
        for (var i = 1; i <= segments; i++)
        {
            var a = -MathF.PI / 2f + sweep * i / segments;
            var p = centre + new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius;
            canvas.Line(prev.X, prev.Y, p.X, p.Y, HighlightColor, wrap: true);
            canvas.Line(prev.X * 0.93f + centre.X * 0.07f, prev.Y * 0.93f + centre.Y * 0.07f,
                p.X * 0.93f + centre.X * 0.07f, p.Y * 0.93f + centre.Y * 0.07f, PocketSpaceGame.ShieldColor, wrap: true);
            prev = p;
        }
        var text = game.FleeRemaining.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        if (game.EmergencyWarp)
            text = "AUTO WARP " + text;
        var y = centre.Y - radius - 10f;
        if (y < 18f)
            y = centre.Y + radius + 4f; // keep it on screen near the top edge
        var x = Math.Clamp((int)centre.X - PixelFont.Measure(text) / 2, 1, canvas.Width - PixelFont.Measure(text) - 1);
        canvas.Text(text, x, (int)y, HighlightColor);
    }

    private static readonly uint ShieldColorFallback = Canvas.ParseHex("#5aa0ff");

    private static void DrawAsteroid(Canvas canvas, Asteroid a, Vector2 position, float angle, float time, float fade, uint chillColor, uint burnColor, bool reduceFlashes, bool wrap = true)
    {
        var type = a.Type;
        var seed = a.GetHashCode() & 0xff;
        var baseColor = type.ColorValue;
        if (type.ParsedStyle == AsteroidStyle.Pulse)
            baseColor = Lerp(baseColor, FlashColor, 0.5f + 0.5f * MathF.Sin(time * 7f + seed));
        // Mod tells: Cryo frosts the outline icy blue, Incendiary flickers it red-orange
        if (a.Chill > 0f)
            baseColor = Lerp(baseColor, chillColor, 0.7f);
        if (a.Burn > 0f)
            baseColor = Lerp(baseColor, burnColor, 0.45f + 0.35f * MathF.Sin(time * 23f + seed));
        var color = Scale(a.Flash > 0f ? HitFlash(baseColor, reduceFlashes) : baseColor, fade);
        var shape = a.Shape;
        var comet = type.Comet;
        if (comet)
        {
            // Comets never wrap: nothing while off screen (the edge warning shows instead), clipped while crossing in
            if (position.X < -a.Radius - 30f || position.Y < -a.Radius - 30f
                || position.X > canvas.Width + a.Radius + 30f || position.Y > canvas.Height + a.Radius + 30f)
                return;
            DrawCometTail(canvas, a, position, fade);
        }
        for (var i = 0; i < shape.Length; i++)
            DrawSegment(canvas, position, angle, shape[i], shape[(i + 1) % shape.Length], color, wrap: wrap && !comet);

        switch (type.ParsedStyle)
        {
            case AsteroidStyle.Double:
                // Thick armour: a second, inset outline
                for (var i = 0; i < shape.Length; i++)
                    DrawSegment(canvas, position, angle, shape[i] * 0.72f, shape[(i + 1) % shape.Length] * 0.72f, color, wrap);
                break;
            case AsteroidStyle.Facets:
                // Gem facets: an inner polygon joined to the outline
                for (var i = 0; i < shape.Length; i++)
                {
                    var inner = shape[i] * 0.45f;
                    DrawSegment(canvas, position, angle, shape[i], inner, color);
                    DrawSegment(canvas, position, angle, inner, shape[(i + 1) % shape.Length] * 0.45f, color);
                }
                break;
            case AsteroidStyle.Pulse:
                // Unstable core that swells and shrinks
                WrappedCircle(canvas, position, a.Radius * (0.28f + 0.14f * MathF.Sin(time * 9f + seed)), color, 10);
                break;
            case AsteroidStyle.Comet:
            {
                // Icy head: a bright white core and a cyan inner ring (the tail is particles)
                int cx = (int)position.X,
                    cy = (int)position.Y;
                var core = Scale(a.Flash > 0f ? HitFlash(PocketSpaceGame.CometCore, reduceFlashes) : PocketSpaceGame.CometCore, fade);
                canvas.Plot(cx, cy, core);
                canvas.Plot(cx + 1, cy, core);
                canvas.Plot(cx, cy + 1, core);
                canvas.Plot(cx + 1, cy + 1, core);
                WrappedCircle(canvas, position, a.Radius * 0.5f, Scale(PocketSpaceGame.CometTail, fade), 10, wrap: false);
                break;
            }
        }
        if (shape.Length > 0 && a.Chill > 0f && (int)(time * 8f + seed) % 3 == 0)
        {
            // Frost glints on the rim
            var v = PocketSpaceGame.Rotate(a.Shape[seed % a.Shape.Length], angle);
            canvas.PlotWrapped((int)(position.X + v.X), (int)(position.Y + v.Y), FlashColor);
        }

        // Glinting types (gold): a brief sparkle cross hops between vertices
        if (shape.Length > 0 && a.Type.Glint && fade >= 1f)
        {
            var t = time * 1.5f + seed * 0.37f;
            if (t - MathF.Floor(t) < 0.25f)
            {
                var vertex = shape[((int)t + seed) % shape.Length];
                var p = position + PocketSpaceGame.Rotate(vertex, angle);
                int x = (int)p.X,
                    y = (int)p.Y;
                canvas.PlotWrapped(x, y, FlashColor);
                canvas.PlotWrapped(x - 1, y, a.Type.ColorValue);
                canvas.PlotWrapped(x + 1, y, a.Type.ColorValue);
                canvas.PlotWrapped(x, y - 1, a.Type.ColorValue);
                canvas.PlotWrapped(x, y + 1, a.Type.ColorValue);
            }
        }
    }

    private static void DrawHud(PocketSpaceGame game, Canvas canvas)
    {
        if (game.Phase == GamePhase.Title)
        {
            var oy = (canvas.Height - PocketSpaceGame.BaseHeight) / 2;
            canvas.TextCentered("POCKET SPACE", oy + 90, TextColor, 5);
            if (game.RunOffered)
                ScreenRenderer.DrawMenu(canvas, game.ResumeMenu, game.TouchUi); // a run the OS closed the app on
            else if ((int)(game.Time * 2f) % 2 == 0)
                canvas.TextCentered(ScreenRenderer.ConfirmPrompt(game, "START"), oy + 150, TextColor, 2);
            // Controls for the input in use (last input wins: keyboard, gamepad or touch)
            var bottom = canvas.Height - game.Safe.Bottom - Math.Max(14, PixelFont.Height() + 4);
            var pad = game.PadBindings;
            var labels = game.PadLabels;
            var (first, second, third) = game.ActiveDevice switch
            {
                InputDevice.Gamepad => (
                    $"STICK-DPAD TURN-THRUST  {labels.Fire(pad)} FIRE  {labels[pad.Leave]} INTERACT",
                    $"{labels.Start} PAUSE   {labels.Back} BACK", $"{labels.Select} QUITS"),
                // iOS has no Back button, and apps there aren't quit from inside
                InputDevice.Touch => ("LEFT SIDE: STICK   RIGHT SIDE: HOLD TO FIRE", "ACTION BUTTON INTERACTS   II PAUSES",
                    OperatingSystem.IsIOS() ? "" : "BACK QUITS"),
                _ => ("ARROWS-WASD TURN-THRUST  SPACE FIRE  R INTERACT",
                    $"GAMEPAD: STICK  {labels.Fire(pad)} FIRE  {labels[pad.Leave]} INTERACT  {labels.Start} PAUSE", "ESC-P PAUSE   ESC QUITS"),
            };
            var line = PixelFont.LineHeight() + 2;
            canvas.TextCentered(first, bottom - 2 * line, DimColor);
            canvas.TextCentered(second, bottom - line, DimColor);
            canvas.TextCentered(third, bottom, PanelColor);
            return;
        }
        if (game.Phase == GamePhase.Home)
        {
            ScreenRenderer.DrawHubHud(game, canvas);
            return;
        }

        DrawRoundHud(game, canvas);
        DrawFieldWarnings(game, canvas);
    }

    /// <summary>Split mode's main-screen HUD: only what belongs to the field (title logo, hub prompts, edge warnings).</summary>
    private static void DrawFieldHud(PocketSpaceGame game, Canvas canvas)
    {
        switch (game.Phase)
        {
            case GamePhase.Title:
                canvas.TextCentered("POCKET SPACE", (canvas.Height - PixelFont.Height(5)) / 2, TextColor, 5);
                return;
            case GamePhase.Home:
                ScreenRenderer.DrawHubPrompts(game, canvas);
                return;
            default:
                DrawFieldWarnings(game, canvas, bossBar: false);
                return;
        }
    }

    // Top-left: level and XP bar; top-centre: the clock; top-right: cargo; bottom-left: the loadout
    private static void DrawRoundHud(PocketSpaceGame game, Canvas canvas)
    {
        var safe = game.Safe;
        canvas.Text($"LV {game.Level}", 6 + safe.Left, 6 + safe.Top, TextColor);
        const int barW = 90,
            barH = 3;
        int barX = 6 + safe.Left,
            barY = XpBarY(game);
        canvas.FillRect(barX, barY, barW, barH, PanelColor);
        var fill = (int)(barW * Math.Clamp(game.Xp / (float)game.XpToNext, 0f, 1f));
        canvas.FillRect(barX, barY, fill, barH, game.Config.Xp.OrbColorValue);
        if (game.ActiveContract != Contract.None)
            canvas.TextFixed(game.ContractStatus, barX, barY + 5, HighlightColor);

        // Top-centre: round timer counting down; warns in the last 30 s
        var remaining = game.RoundRemaining;
        var seconds = (int)MathF.Ceiling(remaining - 0.0001f);
        var clockColor = remaining <= 10f ? ((int)(game.Time * 4f) % 2 == 0 ? WarningColor : TextColor)
            : remaining <= 30f ? HighlightColor
            : DimColor;
        canvas.TextCentered($"{seconds / 60}:{seconds % 60:00}", 6 + safe.Top, clockColor, remaining <= 30f ? 2 : 1);

        // Top-right: cargo counts in resource colours (left of the touch pause button)
        DrawCargo(game, canvas, game.Cargo, canvas.Width - 6 - safe.Right - (game.TouchUi ? 22 : 0), 6 + safe.Top, rightAlign: true);

        DrawLoadout(game, canvas);
    }

    /// <summary>A ship's outline at rest (nose up), scaled to fit about 12 px (the Workshop).</summary>
    internal static void DrawShipIcon(Canvas canvas, ShipConfig ship, Vector2 at, uint color, float size = 6f, bool wrap = true)
    {
        var k = MathF.Min(1f, size / MathF.Max(1f, ship.Extent - 1f));
        foreach (var (a, b) in ship.Segments)
            DrawSegment(canvas, at, 0f, a * k, b * k, color, wrap);
    }

    private static void DrawFieldWarnings(PocketSpaceGame game, Canvas canvas, bool bossBar = true)
    {
        BossRenderer.DrawHud(game, canvas, bossBar);
        if (game.RecentDrop is { } drop)
            canvas.TextCentered($"+ {drop.Rarity} {drop.Definition.Name}", canvas.Height / 2 - 44, DockRenderer.Tint(drop.Rarity), 2);
        if (game.SwarmMarkers.Count > 0 && (int)(game.Time * 6f) % 2 == 0)
            canvas.TextCentered("SWARM INCOMING", BossRenderer.BannerY(game, canvas), WarningColor, 2);
    }

    private static void DrawRockWarnings(PocketSpaceGame game, Canvas canvas, in RenderFrame frame)
    {
        const float lead = PocketSpaceGame.ApproachSeconds;
        for (var i = 0; i < game.Approaches.Count; i++)
        {
            var entry = game.Approaches[i];
            Mark(entry.Rock.Position, entry.Rock.Size, 1 - entry.Remaining / lead);
        }
        for (var i = 0; i < game.SwarmMarkers.Count; i++)
            Mark(game.SwarmMarkers[i], game.SwarmSizes[i], game.SwarmProgress);

        foreach (var rock in game.Asteroids)
        {
            var p = frame.Rock(rock);
            var v = rock.Velocity;
            if (rock.Type.Comet)
            {
                if (!game.CometIncoming(rock))
                    continue;
                // A comet crosses once. Both coordinates must be inside for an oblique entry.
                static float Entry(float x, float dx, int limit) =>
                    x < 0 && dx > 0 ? -x / dx : x > limit && dx < 0 ? (limit - x) / dx : 0;
                var eta = MathF.Max(Entry(p.X, v.X, game.Width), Entry(p.Y, v.Y, game.Height));
                var warning = rock.Type.WarnSeconds + (rock.Radius + 2) / MathF.Max(1, v.Length());
                Mark(p + v * eta, rock.Size, 1 - eta / warning);
                continue;
            }
            if (rock.Elite != null || rock.BossPart != BossPart.None)
                continue;

            // Follow the current heading to the seam. Use the *opposite* edge and retain
            // the crossing coordinate. Recompute every frame as a rock turns or slows.
            static float Exit(float x, float dx, int limit) =>
                dx < 0 ? -x / dx : dx > 0 ? (limit - x) / dx : float.PositiveInfinity;
            var tx = Exit(p.X, v.X, game.Width);
            var ty = Exit(p.Y, v.Y, game.Height);
            var distanceTime = MathF.Min(tx, ty);
            if (distanceTime > lead || distanceTime < 0)
                continue;
            var chill = Math.Max(0, rock.Chill);
            var seconds = distanceTime < chill * rock.ChillMul
                ? distanceTime / rock.ChillMul
                : distanceTime + chill * (1 - rock.ChillMul);
            if (seconds > lead)
                continue;
            var point = p + v * distanceTime;
            var direction = Vector2.Zero;
            if (tx <= ty)
            {
                point.X = v.X > 0 ? 0 : game.Width - 1;
                direction.X = MathF.Sign(v.X);
            }
            if (ty <= tx)
            {
                point.Y = v.Y > 0 ? 0 : game.Height - 1;
                direction.Y = MathF.Sign(v.Y);
            }
            Mark(point, rock.Size, 1 - seconds / lead, direction);
        }

        // The wings stay on the edge. Width conveys size and brightness conveys proximity.
        void Mark(Vector2 p, AsteroidSize size, float progress, Vector2 dir = default)
        {
            if (dir == Vector2.Zero)
                dir = Math.Min(p.X, game.Width - p.X) < Math.Min(p.Y, game.Height - p.Y)
                    ? (p.X < game.Width / 2 ? Vector2.UnitX : -Vector2.UnitX)
                    : (p.Y < game.Height / 2 ? Vector2.UnitY : -Vector2.UnitY);
            var span = size switch { AsteroidSize.Small => 2, AsteroidSize.Medium => 4, _ => 6 };
            var side = new Vector2(-dir.Y, dir.X) * span;
            var edge = new Vector2(Math.Clamp(MathF.Round(p.X), 0, game.Width - 1),
                Math.Clamp(MathF.Round(p.Y), 0, game.Height - 1));
            var tip = edge + dir * span;
            var ink = Scale(WarningColor, 0.55f + 0.45f * Math.Clamp(progress, 0, 1));
            // An exact corner crossing has two inward axes and a single diagonal chevron.
            if (dir.X != 0 && dir.Y != 0)
            {
                canvas.Line(edge.X, tip.Y, tip.X, tip.Y, ink);
                canvas.Line(tip.X, edge.Y, tip.X, tip.Y, ink);
                return;
            }
            canvas.Line(edge.X + side.X, edge.Y + side.Y, tip.X, tip.Y, ink);
            canvas.Line(edge.X - side.X, edge.Y - side.Y, tip.X, tip.Y, ink);
        }
    }

    /// <summary>The HUD's XP bar, under the level text (13 at normal text size).</summary>
    internal static int XpBarY(PocketSpaceGame game) => 6 + PixelFont.Height() + 2 + game.Safe.Top;

    /// <summary>Vertical anchor below the XP bar.</summary>
    internal static int StatusY(PocketSpaceGame game) => XpBarY(game) + 14;

    private static bool UsedByAnyType(List<AsteroidTypeDef> types, int resource)
    {
        foreach (var t in types)
            if (t.ResourceIndex == resource)
                return true;
        return false;
    }

    private static readonly string?[] s_numbers = new string?[10000];

    /// <summary>int.ToString() cached for 0-9999, so per-frame HUD counters don't allocate.</summary>
    internal static string NumberText(int value) =>
        (uint)value < (uint)s_numbers.Length ? s_numbers[value] ??= value.ToString() : value.ToString();

    // Lists the resources used by any asteroid type (or anything carried)
    internal static void DrawCargo(
        PocketSpaceGame game, Canvas canvas, int[] amounts, int x, int y, bool rightAlign, bool showNames = false)
    {
        var resources = game.Config.Resources.Resources;
        for (var i = 0; i < resources.Count && i < amounts.Length; i++)
        {
            if (amounts[i] == 0 && !UsedByAnyType(game.Config.Asteroids.Types, i))
                continue;
            var text = showNames ? $"{resources[i].Name} {amounts[i]}" : NumberText(amounts[i]);
            if (amounts == game.Cargo && amounts[i] >= game.HoldCapacity)
                text += " FULL";
            var width = 5 + PixelFont.Measure(text);
            var left = rightAlign ? x - width : x;
            canvas.FillRect(left, y + (PixelFont.Height() - 3) / 2, 3, 3, resources[i].ColorValue);
            canvas.Text(text, left + 5, y, resources[i].ColorValue);
            y += PixelFont.LineHeight();
        }
    }

    // ---------------------------------------------------------------- weapons

    private static void DrawWeapons(PocketSpaceGame game, Canvas canvas, in RenderFrame frame)
    {
        var ricochetColor = game.ModOf(ModKind.Ricochet)?.Def.ColorValue ?? HighlightColor;
        foreach (var b in game.Bullets)
        {
            var color = b.Tint != 0u ? b.Tint : b.Bounced ? ricochetColor : b.Source?.Def.ColorValue ?? BulletColor;
            var position = frame.Position(b.Previous, b.Position);
            int x = (int)position.X,
                y = (int)position.Y;
            float extra = b.ExtraRadius(game.Stats);
            if (extra > 0 && b.Kind != ProjectileKind.Mine)
            {
                int radius = Math.Max(1, (int)MathF.Round(b.Size + extra));
                for (int row = -radius; row <= radius; row++)
                {
                    int half = (int)MathF.Sqrt(radius * radius - row * row);
                    canvas.Line(x - half, y + row, x + half, y + row, Scale(color, 0.8f), wrap: true);
                }
            }
            switch (b.Kind)
            {
                case ProjectileKind.Missile:
                {
                    // Torpedoes (size > 0) are longer and fatter
                    var dir = Vector2.Normalize(b.Velocity + new Vector2(0.001f, 0f));
                    var tail = position - dir * (4f + (b.Size + extra) * 2f);
                    canvas.Line(tail.X, tail.Y, position.X, position.Y, color, wrap: true);
                    if (b.Size > 0f)
                    {
                        var side = new Vector2(-dir.Y, dir.X);
                        canvas.Line(tail.X + side.X, tail.Y + side.Y, position.X + side.X, position.Y + side.Y, color, wrap: true);
                        canvas.PlotWrapped((int)(tail.X - dir.X), (int)(tail.Y - dir.Y), (int)(game.Time * 20f) % 2 == 0 ? FlameColor : HighlightColor);
                    }
                    canvas.PlotWrapped(x, y, FlashColor);
                    break;
                }
                case ProjectileKind.Shrapnel:
                    canvas.PlotWrapped(x, y, color);
                    break;
                case ProjectileKind.Mine:
                {
                    // Dim until armed, then a blinking core
                    var armed = b.Arm <= 0f;
                    var c = armed ? color : DimColor;
                    int rim = 2 + (int)MathF.Round(extra);
                    canvas.PlotWrapped(x, y - rim, c);
                    canvas.PlotWrapped(x - rim, y, c);
                    canvas.PlotWrapped(x + rim, y, c);
                    canvas.PlotWrapped(x, y + rim, c);
                    if (extra > 0)
                        WrappedCircle(canvas, position, rim + 2, Scale(c, 0.6f), 12);
                    if (b.Push > 0f)
                    {
                        // Charge mine: a bigger diamond
                        canvas.Line(x, y - 4, x + 4, y, c, wrap: true);
                        canvas.Line(x + 4, y, x, y + 4, c, wrap: true);
                        canvas.Line(x, y + 4, x - 4, y, c, wrap: true);
                        canvas.Line(x - 4, y, x, y - 4, c, wrap: true);
                    }
                    if (armed && (int)(game.Time * 6f) % 2 == 0)
                        canvas.PlotWrapped(x, y, FlashColor);
                    break;
                }
                default:
                    if (b.SmallPierce > 0)
                    {
                        // Piercing mod: a white streak behind the shot
                        var tail = position - Vector2.Normalize(b.Velocity + new Vector2(0.001f, 0f)) * 4f;
                        canvas.Line(tail.X, tail.Y, position.X, position.Y, Scale(TextColor, 0.6f), wrap: true);
                    }
                    canvas.PlotWrapped(x, y, color);
                    if (b.Size > 0f)
                    {
                        // Heavy slugs / charged bolts: 2x2 (3x3 with a bright core at size 2+)
                        canvas.PlotWrapped(x + 1, y, color);
                        canvas.PlotWrapped(x, y + 1, color);
                        canvas.PlotWrapped(x + 1, y + 1, color);
                        if (b.Size >= 2f)
                        {
                            canvas.PlotWrapped(x - 1, y, color);
                            canvas.PlotWrapped(x, y - 1, color);
                            canvas.PlotWrapped(x, y, FlashColor);
                        }
                    }
                    break;
            }
        }

        if (game.Phase == GamePhase.Playing && game.Ship.Alive)
            foreach (var w in game.Loadout.Weapons)
            {
                var color = w.Def.ColorValue;
                if (w.Def.ParsedKind == WeaponKind.Drones)
                    for (int i = 0; i < w.DroneCount; i++)
                    {
                        var d = frame.Position(i < w.PreviousDroneCount ? w.PreviousDrones[i] : null, w.Drones[i]);
                        int x = (int)d.X,
                            y = (int)d.Y;
                        canvas.PlotWrapped(x - 1, y, color);
                        canvas.PlotWrapped(x + 1, y, color);
                        canvas.PlotWrapped(x, y - 1, color);
                        canvas.PlotWrapped(x, y + 1, color);
                        canvas.PlotWrapped(x, y, w.Cooldown > 0f ? FlashColor : color);
                    }
                else if (w.Def.ParsedKind == WeaponKind.Beam && w.Active > 0f)
                {
                    var half = Math.Max(0, (int)(w.Stats.Width / 2f));
                    for (int lane = 0; lane < (game.Stats[Stat.Broadside] > 0 ? 3 : 1); lane++)
                    {
                        float sweep = w.Stats.Sweep > 0 ? frame.Angle(w.PreviousPhase, w.Phase) : 0;
                        var forward = PocketSpaceGame.Barrel(new(MathF.Sin(frame.Heading + sweep), -MathF.Cos(frame.Heading + sweep)), lane);
                        var start = frame.Ship + forward * 7;
                        var end = start + forward * w.EffectiveStats(game.Stats).Length;
                        var side = new Vector2(-forward.Y, forward.X);
                        for (var i = -half; i <= half; i++)
                        {
                            var o = side * i;
                            var c = i == 0 ? FlashColor : color;
                            canvas.Line(start.X + o.X, start.Y + o.Y, end.X + o.X, end.Y + o.Y, c, wrap: true);
                        }
                    }
                }
            }

        // Nova Echo: primed rocks wear a flickering ring that tightens as the fuse runs down (steady with Reduce Flashes)
        foreach (var f in game.EchoFuses)
        {
            var left = f.Delay > 0f ? Math.Clamp(f.Timer / f.Delay, 0f, 1f) : 0f;
            var r = (f.Rock.Hp > 0f ? f.Rock.Radius : 3f) + 2f + 4f * left;
            var c = !game.ReduceFlashes && ((int)(f.Timer * 24f) & 1) == 0 ? FlashColor : f.Color;
            WrappedCircle(canvas, f.Rock.Hp > 0 ? frame.Rock(f.Rock) : f.Position, r, c, 16);
        }

        foreach (var e in game.Effects)
        {
            var t = 1f - e.Life / e.Duration; // 0 -> 1 over the effect's life
            switch (e.Kind)
            {
                case EffectKind.Ring:
                    WrappedCircle(canvas, e.A, MathF.Max(1f, e.Radius * (0.4f + 0.6f * t)), e.Color, 24);
                    break;
                case EffectKind.Airburst:
                {
                    // Flak airburst: a ring easing out to the shrapnel's reach as it fades, around a bright core that
                    // only goes part way to white with Reduce Flashes
                    var ease = 1f - (1f - t) * (1f - t);
                    WrappedCircle(canvas, e.A, MathF.Max(1f, e.Radius * ease), Scale(e.Color, 1f - t * 0.7f), 24);
                    if (t < 0.4f)
                    {
                        var core = Scale(HitFlash(e.Color, game.ReduceFlashes), 1f - t / 0.4f);
                        WrappedCircle(canvas, e.A, 1.5f + t * 10f, core, 12);
                        canvas.PlotWrapped((int)e.A.X, (int)e.A.Y, core);
                    }
                    break;
                }
                case EffectKind.Shatter:
                    EncounterRenderer.Shatter(canvas, e);
                    break;
                case EffectKind.CargoHook:
                {
                    // Reel the ore-coloured spark into the moving ship, even if it crosses a screen edge.
                    var ship = e.B + game.WrappedDelta(e.B, frame.Ship);
                    var spark = Vector2.Lerp(e.A, ship, t);
                    var fade = 1f - t * t;
                    var tint = Scale(e.Color, fade);
                    canvas.Line(spark.X - 1, spark.Y, spark.X + 1, spark.Y, tint, wrap: true);
                    canvas.Line(spark.X, spark.Y - 1, spark.X, spark.Y + 1, tint, wrap: true);
                    canvas.Line(spark.X, spark.Y, ship.X, ship.Y, Scale(HitFlash(e.Color, game.ReduceFlashes), fade), wrap: true);
                    break;
                }
                case EffectKind.Crit:
                {
                    // Critical: a white four-point star with a tinted cross that grows and fades
                    var r = e.Radius * (0.5f + t);
                    var c = t < 0.5f ? FlashColor : e.Color;
                    canvas.Line(e.A.X - r, e.A.Y, e.A.X + r, e.A.Y, c, wrap: true);
                    canvas.Line(e.A.X, e.A.Y - r, e.A.X, e.A.Y + r, c, wrap: true);
                    var d = r * 0.45f;
                    canvas.Line(e.A.X - d, e.A.Y - d, e.A.X + d, e.A.Y + d, e.Color, wrap: true);
                    canvas.Line(e.A.X - d, e.A.Y + d, e.A.X + d, e.A.Y - d, e.Color, wrap: true);
                    break;
                }
                case EffectKind.Arc:
                {
                    // Jagged lightning: a few random-offset kinks along the segment
                    var rng = new Random(((int)(e.A.X * 31 + e.B.Y) ^ (int)(e.Life * 40f)) & 0x7fffffff);
                    var dir = e.B - e.A;
                    var normal = Vector2.Normalize(new Vector2(-dir.Y, dir.X) + new Vector2(0.0001f, 0f));
                    var prev = e.A;
                    const int kinks = 5;
                    for (var i = 1; i <= kinks; i++)
                    {
                        var p = e.A + dir * (i / (float)kinks);
                        if (i < kinks)
                            p += normal * (float)(rng.NextDouble() * 8.0 - 4.0);
                        canvas.Line(prev.X, prev.Y, p.X, p.Y, i % 2 == 0 ? FlashColor : e.Color, wrap: true);
                        prev = p;
                    }
                    break;
                }
            }
        }
    }

    // Comet tail: a glowing streak behind the head (white near it, cyan, then dim), under the particle trail
    private static void DrawCometTail(Canvas canvas, Asteroid a, Vector2 position, float fade)
    {
        var speed = a.Velocity.Length();
        if (speed < 1f)
            return;
        var back = -a.Velocity / speed;
        var side = new Vector2(-back.Y, back.X);
        var length = a.Radius * 4f;
        var start = position + back * a.Radius * 0.7f;
        var mid = start + back * length * 0.35f;
        var end = start + back * length;
        canvas.Line(start.X, start.Y, mid.X, mid.Y, Scale(PocketSpaceGame.CometCore, fade * 0.85f));
        canvas.Line(mid.X, mid.Y, end.X, end.Y, Scale(PocketSpaceGame.CometTail, fade * 0.7f));
        // Fainter edges that fan out a little behind the head
        for (var k = -1; k <= 1; k += 2)
        {
            var from = start + side * (k * a.Radius * 0.35f);
            var to = start + back * length * 0.75f + side * (k * a.Radius * 0.7f);
            canvas.Line(from.X, from.Y, to.X, to.Y, Scale(PocketSpaceGame.CometTail, fade * 0.35f));
        }
    }

    internal static void WrappedCircle(Canvas canvas, Vector2 centre, float radius, uint color, int segments, bool wrap = true)
    {
        var prev = centre + new Vector2(radius, 0f);
        for (var i = 1; i <= segments; i++)
        {
            var a = i * MathF.Tau / segments;
            var p = centre + new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius;
            canvas.Line(prev.X, prev.Y, p.X, p.Y, color, wrap);
            prev = p;
        }
    }

    /// <summary>Draws a 16x16 line icon (segments [x0, y0, x1, y1]) scaled into a size x size box.</summary>
    public static void DrawIcon(Canvas canvas, float[][] icon, int x, int y, float size, uint color)
    {
        var k = size / 16f;
        foreach (var seg in icon)
            if (seg.Length >= 4)
                canvas.Line(x + seg[0] * k, y + seg[1] * k, x + seg[2] * k, y + seg[3] * k, color);
    }

    /// <summary>
    /// The FPS counter (hub Settings "SHOW FPS"): bottom-right inside the safe area, above the touch Interact button
    /// when it's shown. The top-right corner holds the cargo list and the touch pause button.
    /// </summary>
    public static void DrawFps(PocketSpaceGame game, Canvas canvas)
    {
        if (!game.ShowFps || game.Fps.Fps <= 0f)
            return;
        var text = game.Fps.Text;
        var w = PixelFont.Measure(text);
        var x = canvas.Width - 3 - game.Safe.Right - w;
        var y = (game.InteractButtonVisible ? game.InteractButton.Y - 4 : canvas.Height - game.Safe.Bottom) - PixelFont.Height() - 3;
        canvas.FillRect(x - 1, y - 1, w + 2, PixelFont.Height() + 2, Background);
        canvas.Text(text, x, y, game.Fps.Fps < 55f ? WarningColor : DimColor);
    }

    // Bottom-left: owned weapons then passives, small icons with level pips (GDD 11)
    private static void DrawLoadout(PocketSpaceGame game, Canvas canvas)
    {
        var x = 6 + game.Safe.Left;
        var y = canvas.Height - 16 - game.Safe.Bottom;
        void Item(float[][] icon, uint color, int level)
        {
            canvas.Rect(x - 1, y - 1, 12, 12, PanelColor);
            DrawIcon(canvas, icon, x, y, 10f, color);
            for (var i = 0; i < level; i++)
                canvas.Plot(x + i * 2, y + 12, color);
            x += 14;
        }
        foreach (var w in game.Loadout.Weapons)
            Item(w.BranchDef is { Icon.Length: > 0 } b ? b.Icon : w.Def.Icon, w.Def.ColorValue, w.Def.EvolutionOnly ? 5 : w.Level);
        x += 6;
        foreach (var p in game.Loadout.Passives)
            if (p.Def.UsesSlot)
                Item(p.Def.Icon, p.Def.ColorValue, p.Level);
        if (game.Loadout.Mods.Count == 0)
            return;
        x += 6;
        foreach (var m in game.Loadout.Mods)
        {
            // Mods: a diamond-cornered frame so they read apart from weapons and passives
            Item(m.Def.Icon, m.Def.ColorValue, m.Level);
            canvas.Plot(x - 15, y - 1, m.Def.ColorValue);
            canvas.Plot(x - 4, y - 1, m.Def.ColorValue);
        }
    }

    // ---------------------------------------------------------------- level-up cards

    private const int CardMaxW = 136,
        CardH = 150,
        CardGap = 12,
        CardY = 56,
        CardIconH = 54; // icon frame band at the card's top

    // The name's logical size: 2 if it fits the card, else 1
    private static int CardNameScale(Card card, int cardW) => PixelFont.Measure(card.Name, 2) <= cardW - 8 ? 2 : 1;

    // Reserve a line for the weapon family even when the next level only changes numbers.
    private static int CardTextHeight(Card card, int cardW)
    {
        var line = PixelFont.LineHeight();
        var h = PixelFont.Height(CardNameScale(card, cardW)) + 6 + PixelFont.Height() + 9;
        if (card.Kind is CardKind.NewWeapon or CardKind.WeaponUpgrade or CardKind.WeaponBranch or CardKind.Evolution)
            h += line;
        h += Wrap(card.Effect, PixelFont.CharsFitting(cardW - 10)).Count() * line + 4;
        h += Math.Min(3, card.Delta.Count) * line + 4;
        return h;
    }

    // Where the hand goes at the current text size: footer lines from the bottom up, cards between them and the title
    private readonly record struct CardFrame(int SubtitleY, int Hint1Y, int Hint2Y, int RerollY, int CardW, int Left, int CardTop, int TextH, int Room);

    private static CardFrame FrameCards(PocketSpaceGame game, IReadOnlyList<Card> cards, Canvas canvas)
    {
        var oy = (canvas.Height - PocketSpaceGame.BaseHeight) / 2;
        var subtitleY = oy + 22 + PixelFont.Height(3) + 5;
        var line = PixelFont.LineHeight();
        // Big text: the footer moves to the screen's bottom edge to give the cards the height
        var bottomLimit = canvas.Height - PixelFont.Height() - 3 - game.UiSafe.Bottom;
        var hint2Y = PixelFont.Size > TextSize.Normal ? bottomLimit : Math.Min(oy + 232, bottomLimit);
        var hint1Y = hint2Y - line - 2;
        var rerollY = hint1Y - line - 3;
        var cardsBottom = game.CanReroll ? rerollY - 6 : hint1Y - 4;
        // Narrow canvases (portrait / square) shrink the cards to fit
        var cardW = Math.Min(CardMaxW, (canvas.Width - 8 - (cards.Count - 1) * CardGap) / Math.Max(1, cards.Count));
        var total = cards.Count * cardW + (cards.Count - 1) * CardGap;
        var cardTop = Math.Max(oy + CardY, subtitleY + PixelFont.Height() + 9);
        var textH = 0;
        foreach (var card in cards)
            textH = Math.Max(textH, CardTextHeight(card, cardW));
        return new CardFrame(subtitleY, hint1Y, hint2Y, rerollY, cardW, (canvas.Width - total) / 2, cardTop, textH, cardsBottom - cardTop);
    }

    // Big text the cards can't hold even without their icons steps down a size (never below normal)
    internal static void DrawCards(PocketSpaceGame game, IReadOnlyList<Card> cards, Canvas canvas)
    {
        canvas.Dim(JuiceRenderer.CardBackdrop(game));
        if (game.LevelUpStage == LevelUpStage.Intro)
            return; // the hand is rolled but stays hidden while the sim eases down
        PixelFont.WithSizeFitting(
            () => FrameCards(game, cards, canvas) is var f && f.TextH + 8 <= f.Room,
            () => DrawHand(game, cards, canvas));
    }

    private static void DrawHand(PocketSpaceGame game, IReadOnlyList<Card> cards, Canvas canvas)
    {
        var f = FrameCards(game, cards, canvas);
        var oy = (canvas.Height - PocketSpaceGame.BaseHeight) / 2;
        var subtitleY = f.SubtitleY;
        if (game.CacheHand)
        {
            canvas.TextCentered("STARTING CACHE", oy + 22, HighlightColor, 3);
            canvas.TextCentered("PICK ONE WEAPON TO START WITH", subtitleY, DimColor);
        }
        else
        {
            canvas.TextCentered(game.EliteHand ? "ELITE DOWN" : "LEVEL UP", oy + 22, HighlightColor, 3);
            if (game.PendingLevelUps > 1)
                canvas.TextCentered($"{game.PendingLevelUps - 1} MORE TO PICK", subtitleY, DimColor);
            else if (game.EliteHand)
                canvas.TextCentered("CHOOSE A BONUS UPGRADE", subtitleY, DimColor);
        }

        var line = PixelFont.LineHeight();
        var (hint1Y, hint2Y, rerollY, cardW, left, cardTop, textH, room) = (f.Hint1Y, f.Hint2Y, f.RerollY, f.CardW, f.Left, f.CardTop, f.TextH, f.Room);
        var iconH = CardIconH + textH <= room || PixelFont.Size <= TextSize.Normal ? CardIconH : 8;
        var cardH = PixelFont.Size <= TextSize.Normal ? CardH : Math.Min(Math.Max(iconH + textH, 60), Math.Max(60, room));

        game.CardRects.Clear();
        for (var i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            var selected = game.CardHighlighted(i);
            var x = left + i * (cardW + CardGap);
            var y = cardTop - (selected ? 4 : 0) + JuiceRenderer.CardSlide(game, i, cards.Count, canvas.Height - cardTop + 4);
            game.CardRects.Add(new UiRect(x, cardTop, cardW, cardH)); // where it rests (touch taps hit-test these)
            canvas.FillRect(x, y, cardW, cardH, Background);
            canvas.Rect(x, y, cardW, cardH, selected ? HighlightColor : PanelColor);
            if (selected)
                canvas.Rect(x + 1, y + 1, cardW - 2, cardH - 2, HighlightColor);
            var bottom = y + cardH - 2;

            if (iconH == CardIconH)
            {
                // Icon (16x16 at 2x) in a frame
                var iconX = x + (cardW - 32) / 2;
                canvas.Rect(iconX - 3, y + 9, 38, 38, PanelColor);
                DrawIcon(canvas, card.Icon, iconX, y + 12, 32f, card.Color);
            }

            var nameScale = CardNameScale(card, cardW);
            var nameY = y + iconH;
            CenterText(canvas, card.Name, x, cardW, nameY, selected ? TextColor : DimColor, nameScale);
            var tagY = nameY + PixelFont.Height(nameScale) + 6;
            if (card.Tag.Length > 0)
                CenterText(canvas, card.Tag, x, cardW, tagY, card.Kind == CardKind.Evolution ? HighlightColor : card.Color);

            var ty = tagY + PixelFont.Height() + 9;
            var keywords = card.WeaponKeywords(game.Config);
            if (keywords.Length > 0)
            {
                CenterText(canvas, keywords, x, cardW, tagY + line, card.Color);
                ty += line;
            }
            foreach (var text in Wrap(card.Effect, PixelFont.CharsFitting(cardW - 10)))
            {
                if (ty + PixelFont.Height() > bottom)
                    break;
                CenterText(canvas, text, x, cardW, ty, TextColor);
                ty += line;
            }
            ty = PixelFont.Size <= TextSize.Normal ? Math.Max(ty + 4, y + 112) : ty + 4;
            foreach (var delta in card.Delta.Take(3))
            {
                if (ty + PixelFont.Height() > bottom)
                    break;
                CenterText(canvas, delta, x, cardW, ty, HighlightColor);
                ty += line;
            }
        }

        // A level-4 branch choice: the two paths sit side by side, joined by a bracket with "OR" in the gap
        for (var i = 0; i + 1 < cards.Count; i++)
        {
            if (cards[i].Kind != CardKind.WeaponBranch || cards[i + 1].Kind != CardKind.WeaponBranch || cards[i].Id != cards[i + 1].Id)
                continue;
            var x0 = left + i * (cardW + CardGap);
            var x1 = left + (i + 1) * (cardW + CardGap);
            var slide = JuiceRenderer.CardSlide(game, i, cards.Count, canvas.Height - cardTop + 4);
            var by = cardTop - 8 + slide;
            var c = cards[i].Color;
            canvas.Line(x0 + cardW / 2, by, x1 + cardW / 2, by, c);
            canvas.Line(x0 + cardW / 2, by, x0 + cardW / 2, by + 3, c);
            canvas.Line(x1 + cardW / 2, by, x1 + cardW / 2, by + 3, c);
            var name = game.Config.FindWeapon(cards[i].Id)?.Name ?? "";
            var label = name.Length > 0 && PixelFont.Measure(name) + 8 <= x1 - x0 + cardW / 2 ? name : "";
            if (label.Length > 0)
            {
                var lw = PixelFont.Measure(label);
                var lx = (x0 + x1 + cardW) / 2 - lw / 2;
                var lh = PixelFont.Height();
                canvas.FillRect(lx - 2, by - lh / 2 - 1, lw + 4, lh + 2, Background);
                canvas.Text(label, lx, by - lh / 2, c);
            }
            // "OR" in the gap (1x if the gap is too narrow for the text size)
            var orPx = PixelFont.FitPixels("OR", 1, CardGap);
            var orW = PixelFont.MeasurePixels("OR", orPx);
            var gx = x0 + cardW + (CardGap - orW) / 2;
            var gy = cardTop + cardH / 2 + slide;
            canvas.FillRect(gx - 1, gy - 2, orW + 2, PixelFont.GlyphHeight * orPx + 4, Background);
            canvas.TextFixed("OR", gx, gy, HighlightColor, orPx);
        }

        game.RerollButton = default;
        if (game.CanReroll)
        {
            // Level-Up Reroll (Workshop): Interact deals a new hand; on touch, a button over the two lines below the cards
            var label = $"REROLL ({game.RerollsLeft} LEFT)";
            if (game.TouchUi)
            {
                var bw = PixelFont.Measure(label) + 20;
                var top = rerollY - 4;
                var button = new UiRect((canvas.Width - bw) / 2, top, bw, hint1Y + PixelFont.Height() + 2 - top);
                game.RerollButton = button;
                canvas.FillRect(button.X, button.Y, button.W, button.H, Background);
                canvas.Rect(button.X, button.Y, button.W, button.H, HighlightColor);
                CenterText(canvas, label, button.X, button.W, button.Y + (button.H - PixelFont.Height()) / 2, HighlightColor);
            }
            else
            {
                var rx = (canvas.Width - 14 - PixelFont.Measure(label)) / 2;
                var w = ScreenRenderer.DrawInteractGlyph(game, canvas, rx, rerollY + (PixelFont.Height() - 5) / 2);
                canvas.Text(label, rx + w + 3, rerollY, HighlightColor);
            }
        }
        if (game.TouchUi)
            canvas.TextCentered("TAP A CARD, TAP AGAIN TO PICK", hint2Y, DimColor);
        else
            canvas.TextCentered(game.ActiveDevice == InputDevice.Gamepad ? $"LEFT-RIGHT CHOOSE   {game.PadLabels.Confirm} PICK" : "LEFT-RIGHT CHOOSE   ENTER PICK", hint2Y, DimColor);
    }

    /// <summary>Centred in [x, x + width), shrinking (never below 1x) if it doesn't fit.</summary>
    internal static void CenterText(Canvas canvas, string text, int x, int width, int y, uint color, int scale = 1) =>
        canvas.TextIn(text, x, width, y, color, scale);

    private static IEnumerable<string> Wrap(string text, int maxChars)
    {
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > maxChars)
            {
                yield return line;
                line = word;
            }
            else
                line = line.Length == 0 ? word : line + " " + word;
        }
        if (line.Length > 0)
            yield return line;
    }

    internal static void DrawSegment(Canvas canvas, Vector2 origin, float angle, Vector2 a, Vector2 b, uint color, bool wrap = true)
    {
        var p0 = origin + PocketSpaceGame.Rotate(a, angle);
        var p1 = origin + PocketSpaceGame.Rotate(b, angle);
        canvas.Line(p0.X, p0.Y, p1.X, p1.Y, color, wrap);
    }
}
