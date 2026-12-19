using System.Numerics;
using static PocketSpace.Game.GameRenderer;

namespace PocketSpace.Game;

/// <summary>Menus and full screens (GDD 10.1 / 11): The Hold, round summary, countdown, pause, debug overlay.</summary>
public static class ScreenRenderer
{
    private static readonly uint StarDim = Canvas.ParseHex("#2a2f45");
    private static readonly uint StarBright = Canvas.ParseHex("#8a93b8");
    private static readonly uint Panel = Canvas.ParseHex("#1a1d2e");
    private const string ShipLost = "Ship and Cargo lost";

    // ---------------------------------------------------------------- shared

    internal static string ConfirmPrompt(PocketSpaceGame game, string action) =>
        game.TouchUi ? $"TAP TO {action}" : game.ActiveDevice == InputDevice.Gamepad ? $"PRESS {game.PadLabels.Confirm} TO {action}" : $"PRESS ENTER TO {action}";

    public static void DrawMenu(Canvas canvas, Menu menu, bool touch = false)
    {
        for (var i = 0; i < menu.Items.Length; i++)
        {
            var r = menu.ItemRect(i);
            var selected = !touch && i == menu.Selection;
            canvas.FillRect(r.X, r.Y, r.W, r.H, selected ? Panel : Background);
            canvas.Rect(r.X, r.Y, r.W, r.H, selected ? HighlightColor : PanelColor);
            var ty = r.Y + (r.H - PixelFont.Height(2)) / 2;
            var marker = PixelFont.Measure(">", 2) + 8;
            if (selected)
            {
                canvas.Rect(r.X + 1, r.Y + 1, r.W - 2, r.H - 2, HighlightColor);
                canvas.Text(">", r.X + 6, ty, HighlightColor, 2);
            }
            var color = !menu.Enabled[i] ? PanelColor : touch || selected ? TextColor : DimColor;
            CenterText(canvas, menu.Items[i], r.X + marker, r.W - 2 * marker, ty, color, 2);
        }
    }

    private static void Prompt(PocketSpaceGame game, Canvas canvas, Menu menu, int y, string text = "CONTINUE")
    {
        if (menu.Armed && (int)(game.Time * 2f) % 2 == 0)
            canvas.TextCentered(ConfirmPrompt(game, text), y, TextColor, 2);
    }

    // The round summary's sky (the hub and the rounds use the layered Starfield component instead)
    private static void Starfield(PocketSpaceGame game, Canvas canvas)
    {
        // Fixed hashed star positions; a few twinkle
        for (var i = 0; i < 90; i++)
        {
            var h = (uint)(i * 2654435761u);
            var x = (int)(h % (uint)canvas.Width);
            var y = (int)((h >> 9) % (uint)canvas.Height);
            var bright = i % 7 == 0 && (int)(game.Time * 1.5f + i) % 4 != 0;
            canvas.Plot(x, y, bright ? StarBright : StarDim);
        }
    }

    private static string Clock(float seconds)
    {
        var s = (int)seconds;
        return $"{s / 60}:{s % 60:00}";
    }

    // ---------------------------------------------------------------- The Hold (GDD 10.1)

    /// <summary>Hub scenery under the world (over the stars): the mothership and the wormholes with their labels.</summary>
    public static void DrawHubBackdrop(PocketSpaceGame game, Canvas canvas)
    {
        DrawMothership(game, canvas, game.Layout);
        if (game.Bank.Visitor is { } trader)
            DockRenderer.DrawTrader(game, canvas, trader);
        var positions = game.WormholePositions;
        for (var i = 0; i < positions.Count && i < game.Wormholes.Count; i++)
        {
            var def = game.Wormholes[i];
            var c = positions[i];
            DrawWormhole(game, canvas, c, def, i);
            if (!game.CanLaunch(i))
            {
                int x = (int)c.X, y = (int)c.Y;
                canvas.FillRect(x - 6, y - 7, 13, 14, Background);
                canvas.Rect(x - 2, y - 5, 5, 6, DimColor);
                canvas.FillRect(x - 4, y - 1, 9, 6, DimColor);
                canvas.FillRect(x, y + 1, 1, 2, Background);
            }
            if (game.NearbyWormhole == i && !game.Departing && !game.Paused)
                continue; // the prompt already names this sector
            var labelY = (int)(c.Y + HubLayout.WormholeLabelBottom(def.Size)) - 5;
            CenterText(canvas, def.Label, (int)c.X - 30, 60, labelY, Scale(def.ColorValue, 0.7f));
        }
    }

    // Mothership palette: the hull stays around the bloom threshold (crt.json 0.2 = #33); only the small lights glow
    private static readonly uint HullFill = Canvas.ParseHex("#0a0c13");
    private static readonly uint HullLine = Canvas.ParseHex("#2f3550");
    private static readonly uint HullDetail = Canvas.ParseHex("#1b1f30");
    private static readonly uint HullWindow = Canvas.ParseHex("#30290f");
    private static readonly uint HangarGlow = Canvas.ParseHex("#2c2410");
    private static readonly uint HangarDeep = Canvas.ParseHex("#3a2f12");
    private static readonly uint EngineGlow = Canvas.ParseHex("#4fe3e0");
    private static readonly uint EngineDim = Canvas.ParseHex("#1d4a55");
    private static readonly uint LightRed = Canvas.ParseHex("#e8463e");
    private static readonly uint LightGreen = Canvas.ParseHex("#6cf06a");

    // Hull profile (u along the length, -1 stern .. 1 bow; v across, -1 deck side .. 1 bay side), as fractions
    private static readonly Vector2[] s_deckProfile = [new(-1f, -0.7f), new(-0.85f, -1f), new(0.45f, -1f), new(0.8f, -0.55f), new(1f, -0.1f)];
    private static readonly float[] s_turrets = [0.05f, 0.28f];
    private static readonly Vector2[] s_bayProfile = [new(-1f, 0.7f), new(-0.85f, 1f), new(0.55f, 1f), new(0.75f, 0.6f), new(1f, 0.15f)];

    private static float Profile(Vector2[] profile, float u)
    {
        for (var i = 1; i < profile.Length; i++)
            if (u <= profile[i].X)
            {
                var a = profile[i - 1];
                var b = profile[i];
                return a.Y + (b.Y - a.Y) * ((u - a.X) / MathF.Max(0.0001f, b.X - a.X));
            }
        return profile[^1].Y;
    }

    /// <summary>
    /// The mothership: a long pixel line-art capital ship (dark filled hull, panel seams, window rows, bridge tower),
    /// flickering engines at the stern, blinking running lights and a lit hangar bay facing the middle of the screen.
    /// Static apart from the lights and a slow 1 px bob. Fits <see cref="HubLayout.HullExtent"/>.
    /// </summary>
    internal static void DrawMothership(PocketSpaceGame game, Canvas canvas, HubLayout.Result layout, bool schematic = false)
    {
        var outline = schematic ? Canvas.Rgb(91, 143, 178) : HullLine;
        var detail = schematic ? Canvas.Rgb(38, 68, 95) : HullDetail;
        var window = schematic ? Canvas.Rgb(151, 189, 205) : HullWindow;
        var t = game.Time;
        var half = layout.Hull;
        float f = layout.Facing,
            d = layout.BayDir;
        var c = schematic ? layout.Base : layout.Base + new Vector2(0f, MathF.Round(MathF.Sin(t * 0.9f))); // slow 1 px bob
        Vector2 P(float u, float v) => new(MathF.Round(c.X + f * u * half.X), MathF.Round(c.Y + d * v * half.Y));

        // Dark fill, column by column, so stars don't show through the hull
        var columns = (int)(half.X * 2f);
        for (var i = 0; i <= columns; i++)
        {
            var u = -1f + 2f * i / columns;
            var a = P(u, Profile(s_deckProfile, u));
            var b = P(u, Profile(s_bayProfile, u));
            canvas.Line(a.X, a.Y, b.X, b.Y, schematic ? Canvas.Rgb(13, 29, 46) : HullFill);
        }

        // Panel seams and the deck line
        for (var k = -2; k <= 2; k++)
        {
            var u = k * 0.3f;
            var a = P(u, Profile(s_deckProfile, u) * 0.8f);
            var b = P(u, Profile(s_bayProfile, u) * 0.8f);
            canvas.Line(a.X, a.Y, b.X, b.Y, detail);
        }
        var deck0 = P(-0.9f, 0.2f);
        var deck1 = P(0.72f, 0.2f);
        canvas.Line(deck0.X, deck0.Y, deck1.X, deck1.Y, detail);

        // Window rows (a few lit a little warmer, steady)
        var step = 6f / half.X;
        var n = 0;
        for (var u = -0.78f; u < 0.5f; u += step, n++)
        {
            var w = P(u, -0.5f);
            canvas.Plot((int)w.X, (int)w.Y, n % 5 == 2 ? (schematic ? HighlightColor : HangarDeep) : window);
            if (half.Y >= 14f && n % 2 == 0)
            {
                var w2 = P(u + step * 0.5f, 0.55f);
                canvas.Plot((int)w2.X, (int)w2.Y, window);
            }
        }

        // The second row of services lights up compartments inside the existing hull.
        foreach (var service in game.Config.Hold.Upgrades)
        {
            if (service.Row != 1 || game.Upgrades[service.Id] == 0)
                continue;
            var port = P(-0.72f + 0.28f * service.BranchIndex, -0.13f);
            int x = (int)port.X, y = (int)port.Y;
            var ink = game.Config.Hold.Branches[service.BranchIndex].ColorValue;
            if (half.X >= 32)
            {
                canvas.Rect(x - 3, y - 2, 7, 5, detail);
                canvas.FillRect(x - 1, y - 1, 3, 3, Scale(ink, 0.6f));
            }
            canvas.Plot(x, y, ink);
        }

        // Outline
        for (var i = 1; i < s_deckProfile.Length; i++)
        {
            var a = P(s_deckProfile[i - 1].X, s_deckProfile[i - 1].Y);
            var b = P(s_deckProfile[i].X, s_deckProfile[i].Y);
            canvas.Line(a.X, a.Y, b.X, b.Y, outline);
            a = P(s_bayProfile[i - 1].X, s_bayProfile[i - 1].Y);
            b = P(s_bayProfile[i].X, s_bayProfile[i].Y);
            canvas.Line(a.X, a.Y, b.X, b.Y, outline);
        }
        var stern0 = P(-1f, -0.7f);
        var stern1 = P(-1f, 0.7f);
        canvas.Line(stern0.X, stern0.Y, stern1.X, stern1.Y, outline);
        var bow0 = P(1f, -0.1f);
        var bow1 = P(1f, 0.15f);
        canvas.Line(bow0.X, bow0.Y, bow1.X, bow1.Y, outline);

        // Bridge tower on the deck side, near the stern, with an antenna and its red beacon
        var bridgeA = P(-0.7f, -1f);
        var bridgeB = P(-0.45f, -1f);
        var up = -d; // deck side, in screen y
        int bx0 = (int)MathF.Min(bridgeA.X, bridgeB.X),
            bx1 = (int)MathF.Max(bridgeA.X, bridgeB.X),
            by = (int)bridgeA.Y;
        canvas.Line(bx0 + 2, by + up * 4, bx1 - 2, by + up * 4, outline);
        canvas.Line(bx0, by, bx0 + 2, by + up * 4, outline);
        canvas.Line(bx1, by, bx1 - 2, by + up * 4, outline);
        canvas.Line(bx0 + 4, by + up * 2, bx1 - 4, by + up * 2, window);
        var mast = (bx0 + bx1) / 2;
        canvas.Line(mast, by + up * 4, mast, by + up * 5, detail);
        if ((int)(t * 1.25f) % 2 == 0)
            canvas.Plot(mast, (int)(by + up * 5), LightRed);

        // Each new facility adds a distinct structure to the silhouette.
        if (game.Upgrades[Facilities.Exchange] > 0)
        {
            var berth = P(0.38f, 1);
            canvas.Line(berth.X - 5, berth.Y, berth.X - 5, berth.Y + d * 4, outline);
            canvas.Line(berth.X + 5, berth.Y, berth.X + 5, berth.Y + d * 4, outline);
            canvas.Line(berth.X - 4, berth.Y + d, berth.X + 4, berth.Y + d, HighlightColor);
        }
        if (game.Upgrades[Facilities.Academy] > 0)
        {
            var tower = P(-0.15f, -1);
            canvas.Line(tower.X - 5, tower.Y, tower.X, tower.Y + up * 5, outline);
            canvas.Line(tower.X + 5, tower.Y, tower.X, tower.Y + up * 5, outline);
            canvas.Line(tower.X - 2, tower.Y + up, tower.X + 2, tower.Y + up, Canvas.Rgb(192, 128, 255));
        }
        if (game.Upgrades[Facilities.Livery] > 0)
            for (int i = 0; i < 3; i++)
            {
                var stripe = P(0.55f + i * 0.07f, 0);
                canvas.Line(stripe.X, stripe.Y - d * 3, stripe.X - f * 3, stripe.Y + d * 3, Canvas.Rgb(255, 122, 217));
            }

        // Dorsal ridge and the Weapons Lab's two test turrets
        var ridge0 = P(-0.3f, -0.78f);
        var ridge1 = P(0.38f, -0.78f);
        canvas.Line(ridge0.X, ridge0.Y, ridge1.X, ridge1.Y, detail);
        if (game.Upgrades[Facilities.Lab] > 0)
        {
            foreach (var u in s_turrets)
            {
                var tp = P(u, -1f);
                canvas.Rect((int)tp.X - 2, (int)(tp.Y + (up < 0 ? -2 : 0)), 4, 3, outline);
                canvas.Line(tp.X, tp.Y + up * 2, tp.X + f * 4, tp.Y + up * 3, detail); // barrel
            }
        }

        // Engines: three nozzles in housings at the stern with a flickering cyan glow
        for (var k = -1; k <= 1; k++)
        {
            var nozzle = P(-1f, k * 0.42f);
            var flicker = 0.5f + 0.5f * MathF.Sin(t * 31f + k * 2.1f) * MathF.Sin(t * 13f + k);
            var length = (3f + 4f * flicker) * (schematic ? 2 : 1);
            var tip = nozzle + new Vector2(-f * length, 0f);
            canvas.Line(nozzle.X + f * 4, nozzle.Y - 2, nozzle.X, nozzle.Y - 2, outline);
            canvas.Line(nozzle.X + f * 4, nozzle.Y + 2, nozzle.X, nozzle.Y + 2, outline);
            canvas.Line(nozzle.X - f, nozzle.Y - 2, nozzle.X - f, nozzle.Y + 2, outline);
            var glow = Scale(EngineGlow, 0.45f + 0.4f * flicker);
            canvas.Line(nozzle.X - f * 2, nozzle.Y, tip.X, tip.Y, glow);
            canvas.Line(nozzle.X - f * 2, nozzle.Y - 1, tip.X + f * 2, tip.Y - 1, EngineDim);
            canvas.Line(nozzle.X - f * 2, nozzle.Y + 1, tip.X + f * 2, tip.Y + 1, EngineDim);
            canvas.Plot((int)(nozzle.X - f * 2), (int)nozzle.Y, EngineGlow);
            canvas.Plot((int)(tip.X - f), (int)tip.Y, EngineDim);
        }

        // Running lights: a white bow strobe, red on the deck edge and green on the bay edge, alternating
        var phase = t % 1.6f;
        if (phase < 0.08f || (phase > 0.2f && phase < 0.28f))
        {
            var bow = P(1f, 0.02f);
            canvas.Plot((int)(bow.X + f), (int)bow.Y, FlashColor);
        }
        var alternate = (int)(t * 1.25f) % 2 == 0;
        var red = P(0.2f, -1f);
        var green = P(0.2f, 1f);
        canvas.Plot((int)red.X, (int)(red.Y + up), alternate ? LightRed : detail);
        canvas.Plot((int)green.X, (int)(green.Y - up), alternate ? detail : LightGreen);
        var sternLight = P(-0.92f, 0.85f);
        canvas.Plot((int)sternLight.X, (int)(sternLight.Y - up), alternate ? detail : LightGreen);

        // Hangar bay: a lit opening on the bay side with door lips and chasing guide lights
        var mouth = layout.Hangar + new Vector2(0f, c.Y - layout.Base.Y - d); // on the hull edge (with the bob)
        int halfMouth = game.Upgrades[Facilities.Hangar] > 0 ? 10 : 5;
        int mx = (int)mouth.X,
            my = (int)mouth.Y;
        for (var depth = 0; depth < 6; depth++)
        {
            var y = (int)(my - d * depth);
            canvas.Line(mx - halfMouth + 1, y, mx + halfMouth - 1, y, depth < 2 ? HangarGlow : HangarDeep);
        }
        canvas.Line(mx - halfMouth, my, mx - halfMouth, my - d * 6, outline);
        canvas.Line(mx + halfMouth, my, mx + halfMouth, my - d * 6, outline);
        canvas.Line(mx - halfMouth, my - d * 6, mx + halfMouth, my - d * 6, outline);
        canvas.Line(mx - halfMouth - 3, my + d * 2, mx - halfMouth, my, outline); // door lips
        canvas.Line(mx + halfMouth + 3, my + d * 2, mx + halfMouth, my, outline);
        var chase = (int)(t * 6f) % 4;
        for (var k = 0; k < 4; k++)
        {
            var lx = mx + (2 * k - 3) * (halfMouth / 4);
            canvas.Plot(lx, my, k == chase ? HighlightColor : Scale(HighlightColor, 0.3f));
        }
        canvas.Plot(mx, (int)(my - d * 4), Scale(HighlightColor, 0.55f));
    }

    // Animated swirl in the wormhole's colour: spiral arms turning inward around a bright core, inside a pulsing
    // rim; size (radius) by tier, bigger swirls get more arms and sparks. Stays within HubLayout.WormholeExtent.
    private static void DrawWormhole(PocketSpaceGame game, Canvas canvas, Vector2 c, WormholeDef def, int index)
    {
        var t = game.Time + index * 1.7f;
        var size = def.Size;
        var outer = def.ColorValue;
        var mid = Lerp(outer, FlashColor, 0.45f);
        var rim = size + MathF.Sin(t * 3f) * size * 0.075f;
        var segments = Math.Clamp((int)(size * 1.8f), 20, 40);
        WrappedCircle(canvas, c, rim, outer, segments);
        WrappedCircle(canvas, c, rim + 3f, Scale(outer, 0.45f), segments + 4);
        var arms = size >= 18f ? 5 : size >= 13f ? 4 : 3;
        var spin = 2.2f * 16f / MathF.Max(8f, size); // small swirls spin a little faster
        var twist = 0.22f * 16f / MathF.Max(8f, size);
        for (var arm = 0; arm < arms; arm++)
        {
            var prev = c;
            for (var step = 1; step <= 10; step++)
            {
                var r = step * rim / 10f;
                var angle = arm * MathF.Tau / arms + t * spin - r * twist;
                var p = c + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * r;
                var color = step < 4 ? FlashColor : step < 7 ? mid : outer;
                canvas.Line(prev.X, prev.Y, p.X, p.Y, color, wrap: true);
                prev = p;
            }
        }
        // Infalling sparks
        var sparks = (int)(size * 0.4f);
        for (var i = 0; i < sparks; i++)
        {
            var phase = (t * 0.6f + i / (float)sparks) % 1f;
            var angle = i * 2.1f + t * 1.5f;
            var p = c + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * (rim * 1.45f) * (1f - phase);
            canvas.PlotWrapped((int)p.X, (int)p.Y, phase > 0.6f ? FlashColor : Scale(outer, 0.6f));
        }
    }

    /// <summary>The button glyph for Interact on the active device: [R] keycap, bound gamepad button, touch button.</summary>
    public static int DrawInteractGlyph(PocketSpaceGame game, Canvas canvas, int x, int y)
    {
        switch (game.ActiveDevice)
        {
            case InputDevice.Gamepad:
            {
                // The Leave / Interact binding in a ring, or a wider pill for two-letter buttons.
                var label = game.PadLabels[game.PadBindings.Leave];
                if (label.Length <= 1)
                {
                    canvas.Circle(x + 4, y + 2, 5, HighlightColor);
                    canvas.TextFixed(label, x + 4 - PixelFont.MeasurePixels(label, 1) / 2, y, HighlightColor);
                    return 11;
                }
                canvas.Rect(x - 1, y - 2, 13, 9, HighlightColor);
                canvas.TextFixed(label, x + 2, y, HighlightColor);
                return 14;
            }
            case InputDevice.Touch:
                DrawTouchInteractIcon(canvas, x + 4, y + 2, 5, HighlightColor);
                return 11;
            default:
                canvas.Rect(x - 1, y - 2, 9, 9, HighlightColor);
                canvas.TextFixed("R", x + 2, y, HighlightColor);
                return 10;
        }
    }

    /// <summary>The touch AUTO FIRE button: a ring with three bolts flying up, lit while auto fire is on.</summary>
    public static void DrawAutoFireButton(Canvas canvas, UiRect b, bool on)
    {
        var color = on ? HighlightColor : DimColor;
        int cx = b.X + b.W / 2, cy = b.Y + b.H / 2, radius = b.W / 2 - 1;
        canvas.Circle(cx, cy, radius, color);
        for (var i = -1; i <= 1; i++)
            canvas.FillRect(cx - 1 + i * 4, cy - 4 + Math.Abs(i) * 2, 2, 5, color);
    }

    /// <summary>The touch Interact button's icon: a ring with a diamond inside.</summary>
    public static void DrawTouchInteractIcon(Canvas canvas, int cx, int cy, int radius, uint color)
    {
        canvas.Circle(cx, cy, radius, color);
        var d = Math.Max(1, radius / 2);
        canvas.Line(cx - d, cy, cx, cy - d, color);
        canvas.Line(cx, cy - d, cx + d, cy, color);
        canvas.Line(cx + d, cy, cx, cy + d, color);
        canvas.Line(cx, cy + d, cx - d, cy, color);
    }

    private static void InteractPrompt(PocketSpaceGame game, Canvas canvas, Vector2 at, string label)
    {
        int width = PixelFont.Measure(label) + 18;
        int x = Math.Clamp((int)at.X - width / 2, 2, canvas.Width - width - 2), y = Math.Max(20, (int)at.Y);
        var h = PixelFont.Height() + 9;
        canvas.FillRect(x - 3, y - 4, width + 6, h, Background);
        canvas.Rect(x - 3, y - 4, width + 6, h, PanelColor);
        var w = DrawInteractGlyph(game, canvas, x, y);
        canvas.Text(label, x + w + 3, y + 2 - (PixelFont.Height() - 1) / 2, TextColor);
    }

    private static void LaunchPrompt(PocketSpaceGame game, Canvas canvas, int index)
    {
        var def = game.Wormholes[index];
        var box = game.LaunchBox(index);
        var seed = game.SeedButton(index);
        canvas.FillRect(box.X, box.Y, box.W, box.H, Background);
        canvas.Rect(box.X, box.Y, box.W, box.H, PanelColor);
        if (!game.CanLaunch(index))
        {
            CenterText(canvas, def.Label, box.X, box.W, box.Y + 4, def.ColorValue);
            CenterText(canvas, game.RiskRequirement(index), box.X, box.W, seed.Y + 6, HighlightColor);
            return;
        }
        var label = $"HOLD TO LAUNCH {def.Label}  {Clock(game.Config.Difficulty.RoundSeconds * def.Stages)}  +{def.Bonus(game.Config.Difficulty) * 100:F0}%";
        if (PixelFont.Measure(label) + 16 > box.W)
            label = $"HOLD  {def.Label}  {Clock(game.Config.Difficulty.RoundSeconds * def.Stages)}  +{def.Bonus(game.Config.Difficulty) * 100:F0}%";
        var pixels = PixelFont.FitPixels(label, 1, box.W - 20);
        var x = box.X + (box.W - PixelFont.MeasurePixels(label, pixels) - 16) / 2;
        DrawInteractGlyph(game, canvas, x, box.Y + 5);
        canvas.TextFixed(label, x + 16, box.Y + 5, def.ColorValue, pixels);
        var hint = game.ActiveDevice switch
        {
            InputDevice.Touch => "TAP TO SET SEED",
            InputDevice.Gamepad => $"{game.PadLabels.Back} TO SET SEED",
            _ => "BACKSPACE TO SET SEED",
        };
        canvas.FillRect(seed.X, seed.Y, seed.W, seed.H, Panel);
        CenterText(canvas, game.NextRoundSeed?.ToString() ?? hint, seed.X, seed.W, seed.Y + (seed.H - PixelFont.Height()) / 2, HighlightColor);
        canvas.FillRect(seed.X, seed.Y + seed.H, (int)(seed.W * Math.Clamp(game.LaunchHoldProgress, 0, 1)), 2, HighlightColor);
    }

    /// <summary>Hub HUD: banked inventory across the top, the Interact prompt, stats and the Workshop panel.</summary>
    public static void DrawHubHud(PocketSpaceGame game, Canvas canvas)
    {
        var safe = game.Safe;
        var strip = DrawHubStrip(game, canvas);
        canvas.TextCentered(PocketSpaceGame.HoldName, strip + 5 + safe.Top, DimColor);
        if (game.LastResult is { } last && game.PhaseTime < 4f && last.Banked.Sum() > 0)
            canvas.TextCentered($"+{last.Banked.Sum()} ORE BANKED", strip + 7 + PixelFont.LineHeight() + safe.Top, HighlightColor);

        var bank = game.Bank;
        canvas.TextCentered($"ROUNDS {bank.RoundsPlayed}  SURVIVED {bank.RoundsSurvived}  BEST LV {bank.BestLevel}",
            canvas.Height - PixelFont.Height() - 4 - safe.Bottom, DimColor);

        DrawHubPrompts(game, canvas);
        if (game.Departing)
            return; // streaks and the white-out into The Belt: JuiceRenderer.DrawWarp
        if (game.NearbyTarget == HubTarget.None && game.PhaseTime < 6f && !game.Paused)
            canvas.TextCentered("FLY TO A WORMHOLE TO LAUNCH", canvas.Height - 2 * PixelFont.Height() - 10 - safe.Bottom, DimColor);
        if (game.WorkshopOpen)
            MetaRenderer.DrawWorkshop(game, canvas);
        else if (game.Panel is HubPanel.Trader or HubPanel.Modules or HubPanel.Facility)
            DockRenderer.Draw(game, canvas);
    }

    /// <summary>
    /// The hub strip's height below the safe-area top: room for the text, and on the main screen in touch play for
    /// the pause button too (2 px above and below it), so the button sits inside the strip rather than hanging off it.
    /// </summary>
    public static int HubStripHeight(PocketSpaceGame game)
    {
        var text = PixelFont.Height() + 10; // 15 at normal text size
        // Keep workshop tiles under the first fingertip when the close button replaces controller hints.
        return game.WorkshopOpen || (game.TouchUi && !game.SplitScreen) ? Math.Max(text, game.PauseButton.H + 4) : text;
    }

    /// <summary>The hub's top strip: banked ore per type (UI canvas). Returns its height below the safe-area top.</summary>
    public static int DrawHubStrip(PocketSpaceGame game, Canvas canvas)
    {
        var resources = game.Config.Resources.Resources;
        var amounts = game.Bank.Amounts;
        var safe = game.UiSafe;
        var right = (game.WorkshopOpen ? (game.HoldMapOpen ? 0 : 32) : game.TouchUi && !game.SplitScreen ? 22 : 0) + safe.Right;
        var slot = (canvas.Width - right - safe.Left) / Math.Max(1, resources.Count);
        var strip = HubStripHeight(game);
        var textY = (strip - PixelFont.Height()) / 2 + safe.Top;
        canvas.FillRect(0, 0, canvas.Width, strip + safe.Top, Panel); // up to the screen's edge, past the safe area
        canvas.FillRect(0, strip + safe.Top, canvas.Width, 1, PanelColor);
        for (var i = 0; i < resources.Count && i < amounts.Length; i++)
        {
            var text = slot >= 5 + PixelFont.Measure($"{resources[i].Name} {amounts[i]}") + 4
                ? $"{resources[i].Name} {amounts[i]}"
                : amounts[i].ToString();
            var x = safe.Left + i * slot + (slot - 5 - PixelFont.Measure(text)) / 2;
            canvas.FillRect(x, textY + (PixelFont.Height() - 3) / 2, 3, 3, resources[i].ColorValue);
            canvas.Text(text, x + 5, textY, resources[i].ColorValue);
            if (amounts[i] >= game.Stats.BaseCapacity)
                canvas.FillRect(x, textY + PixelFont.Height() + 1, PixelFont.Measure(text) + 5, 1, HighlightColor);
        }
        return strip;
    }

    /// <summary>The hub's in-world text: the interact prompts by the hangar and wormholes, and the departure banner.</summary>
    public static void DrawHubPrompts(PocketSpaceGame game, Canvas canvas)
    {
        if (game.Departing)
        {
            var departing = game.DepartingWormhole is var d and >= 0 && d < game.Wormholes.Count ? game.Wormholes[d] : null;
            canvas.TextCentered(PocketSpaceGame.BeltName, canvas.Height / 2 - 60, TextColor, 2);
            if (departing != null)
                canvas.TextCentered(departing.Label, canvas.Height / 2 - 60 + PixelFont.Height(2) + 4, departing.ColorValue);
            return;
        }

        if (game.InBay)
            return;
        switch (game.NearbyTarget)
        {
            case HubTarget.Trader:
                InteractPrompt(game, canvas, game.TraderPosition - new Vector2(0, 24), "BARTER");
                break;
            case HubTarget.Base when !game.Launching:
                // Over the hull just inside the hangar, so it never covers the ship approaching the bay
                InteractPrompt(game, canvas, game.MothershipPosition with { X = game.BasePosition.X }, "DOCK AT THE HOLD");
                break;
            case HubTarget.Base:
                break;
            case HubTarget.Wormhole when game.NearbyWormhole is var i and >= 0 && i < game.WormholePositions.Count:
            {
                LaunchPrompt(game, canvas, i);
                break;
            }
        }
    }

    // ---------------------------------------------------------------- round summary

    /// <summary>Split mode's main screen during the summary (the table is on the second screen).</summary>
    public static void DrawSummarySky(PocketSpaceGame game, Canvas canvas) => Starfield(game, canvas);

    public static void DrawSummary(PocketSpaceGame game, Canvas canvas)
    {
        Starfield(game, canvas);
        if (game.LastResult is not { } r)
            return;
        var (title, color, note) = r.Outcome switch
        {
            RoundOutcome.Survived => ("ROUND COMPLETE", HighlightColor, $"COMPLETION +{r.CompletionBonus * 100:F0}%"),
            RoundOutcome.ReturnedEarly => ($"Returned to {PocketSpaceGame.HoldName}", TextColor, ""),
            _ => (ShipLost, WarningColor, ""),
        };
        if (r.Overflow > 0)
            note = $"{PocketSpaceGame.HoldName} full. {r.Overflow} Ore left behind";
        if (PocketSpaceGame.IsWin(r))
        {
            title = "HIGH RISK BEATEN";
            if (r.Overflow == 0)
                note = $"BOSSES CRACKED {r.MotherlodesCracked}  COMPLETION +{r.CompletionBonus * 100:F0}%";
        }
        var hints = game.NextLockedShip == null ? Array.Empty<string>() : game.FeatHint.Split('\n');
        if (r.Salvage.Length > 0)
        {
            var prefix = r.Outcome == RoundOutcome.Died ? "Lost: " : "Recovered: ";
            string names = string.Join(", ", r.Salvage.Select(item => item.Definition.Name));
            if (PixelFont.MeasurePixels(prefix + names, 1) > canvas.Width - 12)
                names = $"{r.Salvage.Length} modules";
            hints = [prefix + names, .. hints];
        }
        if (r.BlackBoxSaved + r.WreckCount > 0)
            hints = [$"Saved {r.BlackBoxSaved} fittings / Wreck {r.WreckCount}", .. hints];
        if (r.ContractReward != "")
            hints = [r.ContractReward, .. hints];
        if (game.ActiveExperiment != Experiment.Off && r.Outcome != RoundOutcome.Died)
            hints = ["Reactor bonus +100% cargo", .. hints];
        var rows = r.Banked.Where((banked, i) => banked != 0 || r.Collected[i] != 0).Count();
        // Keep the Total and Continue prompt clear of even a six-ore cargo on a short screen.
        int SummaryHeight()
        {
            var line = PixelFont.LineHeight();
            var header = line + 4 + PixelFont.Height(3) + 9 + (note.Length > 0 ? line + 8 : 0)
                + (hints.Length > 0 ? hints.Length * line + 8 : 0) + line + 12;
            var table = line + 4 + Math.Max(1, rows) * (line + 2) + (r.ChestAmount > 0 ? line + 6 : 0);
            return header + table + 6 + PixelFont.Height(2) + 8 + PixelFont.Height(2);
        }
        var bottom = canvas.Height - game.UiSafe.Bottom - 3;
        PixelFont.WithSizeFitting(() => SummaryHeight() + game.UiSafe.Top + 2 <= bottom, () =>
        {
            var top = Math.Max(2 + game.UiSafe.Top, Math.Min((canvas.Height - PocketSpaceGame.BaseHeight) / 2 + 6,
                bottom - SummaryHeight()));
            DrawSummaryContents(game, canvas, r, top, title, color, note, hints);
        });
    }

    private static void DrawSummaryContents(PocketSpaceGame game, Canvas canvas, RoundResult r, int y,
        string title, uint color, string note, string[] hints)
    {
        var oy = (canvas.Height - PocketSpaceGame.BaseHeight) / 2;
        var line = PixelFont.LineHeight();
        if (r.UnlockedShip != null)
            canvas.TextCentered($"UNLOCKED  {r.UnlockedShip.Name}", y, HighlightColor);
        else if (r.SectorLabel.Length > 0)
        {
            var sector = game.Config.Difficulty.Wormholes.Find(w => w.Id == r.Sector);
            canvas.TextCentered($"{PocketSpaceGame.BeltShortName}   {r.SectorLabel}", y, sector?.ColorValue ?? DimColor);
        }
        y += line + 4;
        canvas.TextCentered(title, y, color, 3);
        y += PixelFont.Height(3) + 9;
        if (note.Length > 0)
        {
            canvas.TextCentered(note, y, DimColor);
            y += line + 8;
        }
        if (hints.Length > 0)
        {
            foreach (var row in hints)
            {
                canvas.TextCentered(row, y, HighlightColor);
                y += line;
            }
            y += 8;
        }
        canvas.TextCentered($"TIME {Clock(r.Seconds)}   ASTEROIDS {r.AsteroidsBroken}   LEVEL {r.Level}", y, TextColor);
        y += line + 12;

        // Ore table with a count-up of the banked column
        var resources = game.Config.Resources.Resources;
        var progress = Math.Clamp((game.PhaseTime - 0.3f) / 1.5f, 0f, 1f);
        var bonus = r.Outcome == RoundOutcome.Survived;
        var columns = bonus ? 4 : 3;
        var cell = Math.Min((canvas.Width - 12) / columns, PixelFont.Measure("CRYSTAL") + 36);
        var left = (canvas.Width - columns * cell) / 2;
        void Column(int column, string text, uint ink) => canvas.TextIn(text, left + column * cell, cell, y, ink, margin: 2);
        Column(0, "ORE", DimColor);
        Column(1, "STOW", DimColor);
        if (bonus)
            Column(2, "BONUS", DimColor);
        Column(columns - 1, "BANKED", DimColor);
        y += line + 4;
        var rows = 0;
        for (var i = 0; i < resources.Count && i < r.Banked.Length; i++)
        {
            if (r.Collected[i] == 0 && r.Banked[i] == 0)
                continue;
            var c = resources[i].ColorValue;
            Column(0, resources[i].Name, c);
            Column(1, r.Collected[i].ToString(), DimColor);
            if (bonus)
                Column(2, $"+{r.BonusOre(i)}", HighlightColor);
            Column(columns - 1, $"+{(int)MathF.Round(r.Banked[i] * progress)}", c);
            y += line + 2;
            rows++;
        }
        if (rows == 0)
        {
            canvas.TextCentered("NO ORE THIS ROUND", y, DimColor);
            y += line + 2;
        }
        if (r.ChestAmount > 0 && r.ChestResource >= 0 && r.ChestResource < resources.Count)
        {
            y += 4;
            var res = resources[r.ChestResource];
            canvas.TextCentered($"Bonus includes +{r.ChestAmount} {PocketSpaceGame.DisplayName(res.Name)} from Chest", y, res.ColorValue);
            y += line + 2;
        }
        y += 6;
        canvas.TextCentered($"TOTAL BANKED +{(int)MathF.Round(r.Banked.Sum() * progress)}", y, TextColor, 2);
        y += PixelFont.Height(2);

        // The prompt at +236, or below the total if big text pushed it down (kept on screen)
        var promptY = Math.Max(oy + 236, y + 8);
        Prompt(game, canvas, game.SummaryMenu, Math.Min(promptY, canvas.Height - PixelFont.Height(2) - 3 - game.UiSafe.Bottom));
    }

    // ---------------------------------------------------------------- in-round overlays

    public static void DrawRoundOverlays(PocketSpaceGame game, Canvas canvas)
    {
        var oy = (canvas.Height - PocketSpaceGame.BaseHeight) / 2;
        switch (game.Phase)
        {
            case GamePhase.Countdown:
            {
                var n = (int)MathF.Ceiling(game.CountdownRemaining);
                if (n > 0 && !game.ControlsHintOpen)
                {
                    canvas.TextCentered("GET READY", oy + 96, DimColor, 2);
                    canvas.TextCentered(n.ToString(), oy + 116, HighlightColor, 6);
                    if (game.SeedSelected && game.RoundSeed is { } seed)
                        canvas.TextCentered($"SEED {seed}", oy + 116 + PixelFont.Height(6) + 8, TextColor, 2);
                }
                break;
            }
            case GamePhase.Playing when game.RoundTime < 0.7f && !game.Paused && !game.LevelUpOpen:
                canvas.TextCentered("GO!", oy + 116, HighlightColor, 6);
                break;
            case GamePhase.RoundEnd when game.LastResult is { } r:
                var (text, color) = r.Outcome switch
                {
                    RoundOutcome.Survived => ("ROUND COMPLETE", HighlightColor),
                    RoundOutcome.ReturnedEarly => ($"Returning to {PocketSpaceGame.HoldName}", TextColor),
                    _ => (ShipLost, WarningColor),
                };
                canvas.TextCentered(text, oy + 100, color, 3);
                break;
            case GamePhase.Title:
                return;
        }

        if (game.ShowDebug)
            DrawDebug(game, canvas);

        if (game.TouchUi && game.PauseButtonAvailable)
        {
            var b = game.PauseButton;
            canvas.Rect(b.X, b.Y, b.W, b.H, PanelColor);
            canvas.FillRect(b.X + 6, b.Y + 4, 2, b.H - 8, DimColor);
            canvas.FillRect(b.X + b.W - 8, b.Y + 4, 2, b.H - 8, DimColor);
        }
        if (game.InteractButtonVisible)
        {
            var b = game.InteractButton;
            var lit = game.FleeCharging || game.NearWreck || game.NearbyTarget != HubTarget.None;
            DrawTouchInteractIcon(canvas, b.X + b.W / 2, b.Y + b.H / 2, b.W / 2 - 1, lit ? HighlightColor : DimColor);
            DrawAutoFireButton(canvas, game.AutoFireButton, game.AutoFire);
            if (game.BrakeButtonVisible)
            {
                var stop = game.BrakeButton;
                int x = stop.X + stop.W / 2, y = stop.Y + stop.H / 2;
                var color = game.Braking ? HighlightColor : DimColor;
                var half = stop.W / 8;
                canvas.Circle(x, y, stop.W / 2 - 2, color);
                canvas.Rect(x - half, y - half, 2 * half + 1, 2 * half + 1, color);
                if (game.Braking)
                    canvas.FillRect(x - half + 1, y - half + 1, 2 * half - 1, 2 * half - 1, color);
                for (var side = -1; side <= 1; side += 2)
                    canvas.FillRect(x + side * (half + 3), y - half - 1, 1, 2 * half + 3, color);
            }
        }

        if (game.SplitScreen)
            return; // the hint and the pause menu are on the second screen
        if (game.ControlsHintOpen && !game.Paused)
            DrawControlsHint(game, canvas);
        if (game.Paused)
            DrawPause(game, canvas);
    }

    /// <summary>The first-zone controls list (current bindings) with how to dismiss it.</summary>
    internal static void DrawControlsHint(PocketSpaceGame game, Canvas canvas)
    {
        canvas.Dim(110);
        var box = game.ControlsHintBox;
        canvas.FillRect(box.X, box.Y, box.W, box.H, Panel);
        canvas.Rect(box.X, box.Y, box.W, box.H, HighlightColor);
        var y = box.Y + 8;
        CenterText(canvas, "CONTROLS", box.X, box.W, y, HighlightColor, 2);
        y += PixelFont.Height(2) + 8;
        var lines = game.ControlsHintLines();
        var line = PixelFont.LineHeight() + 3;
        // Two columns: the input (right-aligned to the middle) and what it does
        var mid = box.X + box.W / 2;
        foreach (var (keys, action) in lines)
        {
            var keysW = PixelFont.Measure(keys);
            var actionW = PixelFont.Measure(action);
            if (keysW + actionW + 12 > box.W - 12)
            {
                // Too wide for two columns: "KEYS  ACTION" centred, shrinking if needed
                CenterText(canvas, $"{keys}  {action}", box.X + 4, box.W - 8, y, TextColor);
            }
            else
            {
                var kx = Math.Max(box.X + 6, mid - 6 - keysW);
                canvas.Text(keys, kx, y, HighlightColor);
                canvas.Text(action, Math.Max(mid + 6, kx + keysW + 12), y, TextColor);
            }
            y += line;
        }
        if (game.TouchUi)
        {
            var (ok, hide) = game.ControlsHintButtons;
            canvas.Rect(ok.X, ok.Y, ok.W, ok.H, HighlightColor);
            CenterText(canvas, "OK", ok.X, ok.W, ok.Y + (ok.H - PixelFont.Height()) / 2, TextColor);
            canvas.Rect(hide.X, hide.Y, hide.W, hide.H, PanelColor);
            CenterText(canvas, "NEVER SHOW AGAIN", hide.X + 2, hide.W - 4, hide.Y + (hide.H - PixelFont.Height()) / 2, DimColor);
        }
        else
            CenterText(canvas, game.ControlsHintFooter, box.X + 4, box.W - 8, box.Y + box.H - PixelFont.Height() - 9, DimColor);
    }

    private static void DrawSeedPanel(PocketSpaceGame game, Canvas canvas)
    {
        var first = game.SeedKeyRect(0);
        var last = game.SeedKeyRect(PocketSpaceGame.SeedKeys.Length - 1);
        var top = first.Y - PixelFont.Height(2) * 2 - 10;
        var width = last.X + last.W - first.X;
        canvas.FillRect(first.X - 4, top - 4, width + 8, last.Y + last.H - top + 8, Background);
        var title = game.SeedWormhole is { } sector && (uint)sector < (uint)game.Wormholes.Count
            ? $"{game.Wormholes[sector].Label} SEED" : "NEXT ROUND SEED";
        CenterText(canvas, title, first.X, width, top, TextColor, 2);
        CenterText(canvas, game.SeedDigits.Length == 0 ? "RANDOM" : game.SeedDigits,
            first.X, width, first.Y - PixelFont.Height(2) - 5, HighlightColor, 2);
        for (var i = 0; i < PocketSpaceGame.SeedKeys.Length; i++)
        {
            var rect = game.SeedKeyRect(i);
            var selected = !game.TouchUi && i == game.SeedKey;
            var enabled = game.SeedKeyEnabled(i);
            var key = PocketSpaceGame.SeedKeys[i];
            var color = !enabled ? DimColor : key == "SET" ? HighlightColor : TextColor;
            var scale = key.Length == 1 || PixelFont.Measure(key, 2) <= rect.W - 6 ? 2 : 1;
            canvas.FillRect(rect.X, rect.Y, rect.W, rect.H, enabled ? Panel : Background);
            canvas.Rect(rect.X, rect.Y, rect.W, rect.H, selected ? HighlightColor : PanelColor);
            CenterText(canvas, key, rect.X, rect.W, rect.Y + (rect.H - PixelFont.Height(scale)) / 2, color, scale);
        }
    }

    private static void DrawProgressConfirmation(PocketSpaceGame game, Canvas canvas)
    {
        var menu = game.ResetMenu;
        var line = PixelFont.LineHeight() + 2;
        var top = menu.ItemRect(0).Y - 9 - 3 * line;
        var title = top - PixelFont.Height(2) - 7;
        var bottom = menu.ItemRect(1).Y + Menu.ItemHeight + 9;
        var width = Math.Min(canvas.Width - 8, Math.Max(menu.ItemWidth + 16, PixelFont.Measure("ALL SHIPS, ORE, UPGRADES AND STATS") + 22));
        var x = (canvas.Width - width) / 2;
        canvas.FillRect(x, title - 9, width, bottom - title + 9, Background);
        canvas.Rect(x, title - 9, width, bottom - title + 9, PanelColor);
        canvas.TextIn(game.ResetFailed ? "RESET FAILED" : "RESET PROGRESS?", x, width, title, WarningColor, 2, 5);
        canvas.TextIn(game.ResetFailed ? "SAVE FAILED. PROGRESS KEPT." : "ERASE ORE, UPGRADES AND STATS.", x, width, top, TextColor, margin: 5);
        canvas.TextIn("RELOCK SHIPS AND ERASE PAINT.", x, width, top + line, TextColor, margin: 5);
        canvas.TextIn("KEEP SETTINGS. CANNOT UNDO.", x, width, top + line * 2, HighlightColor, margin: 5);
        DrawMenu(canvas, menu, game.TouchUi);
    }

    internal static void DrawPause(PocketSpaceGame game, Canvas canvas)
    {
        canvas.Dim(90);
        switch (game.Panel)
        {
            case HubPanel.RoundSeed:
                DrawSeedPanel(game, canvas);
                return;
            case HubPanel.Stats:
                MetaRenderer.DrawStats(game, canvas);
                return;
            case HubPanel.ResetProgress:
                DrawProgressConfirmation(game, canvas);
                return;
            case HubPanel.Settings:
                MetaRenderer.DrawSettings(game, canvas);
                return;
            case HubPanel.Buttons:
                MetaRenderer.DrawButtons(game, canvas);
                return;
        }
        var menu = game.PauseMenu;
        var top = menu.ItemRect(0).Y;
        var last = menu.ItemRect(menu.Items.Length - 1);
        var bottom = last.Y + last.H;
        // Title and subtitle above the menu (normal text size: top - 40 and top - 18)
        var subY = Math.Max(20, top - PixelFont.Height() - 13);
        canvas.TextCentered("PAUSED", Math.Max(2, subY - PixelFont.Height(3) - 7), TextColor, 3);
        var diff = game.Config.Difficulty;
        string note;
        if (game.Phase == GamePhase.Home)
        {
            canvas.TextCentered(PocketSpaceGame.HoldName, subY, DimColor);
            note = !game.TouchUi && menu.Selection == menu.Items.Length - 1 ? "BANKED ORE AND UPGRADES ARE SAVED" : "";
        }
        else
        {
            var remaining = (int)MathF.Ceiling(game.RoundRemaining);
            canvas.TextCentered($"{PocketSpaceGame.BeltShortName}   {remaining / 60}:{remaining % 60:00} LEFT   STOW {game.Cargo.Sum()}   {game.HoldCapacity} PER ORE", subY, DimColor);
            var hold = game.ActiveDevice switch
            {
                InputDevice.Gamepad => game.PadLabels[game.PadBindings.Leave],
                InputDevice.Touch => "DIAMOND",
                _ => "R",
            };
            note = $"Hold {hold} for {game.WarpSeconds:0.#}s to return to {PocketSpaceGame.HoldName}";
        }
        DrawMenu(canvas, menu, game.TouchUi);
        canvas.TextCentered(note, bottom + 8, HighlightColor);
        var hintY = Math.Min(canvas.Height - PixelFont.Height() - 5, bottom + 8 + PixelFont.LineHeight() + 6);
        canvas.TextCentered(
            game.TouchUi ? "TAP TO CHOOSE"
            : game.ActiveDevice == InputDevice.Gamepad
                ? game.Phase == GamePhase.Home
                    ? $"UP-DOWN CHOOSE   {game.PadLabels.Confirm} SELECT   {game.PadLabels.Start}/{game.PadLabels.Back} RESUME"
                    : $"{game.PadLabels.Confirm}/{game.PadLabels.Start} RESUME"
            : game.Phase == GamePhase.Home ? "UP-DOWN CHOOSE   ENTER SELECT   ESC RESUME" : "ENTER OR ESC TO RESUME",
            hintY,
            DimColor
        );
        if (game.Phase == GamePhase.Home)
            return;
        var row = hintY + PixelFont.LineHeight() + 4;
        if (game.Loadout.Mods.Count > 0)
        {
            DrawModsRow(game, canvas, Math.Min(canvas.Height - 22, row));
            row += Math.Max(14, PixelFont.LineHeight() + 3);
        }
        void Hint(string hint, uint color)
        {
            if (row + PixelFont.Height() > canvas.Height - game.UiSafe.Bottom - 3)
                return;
            canvas.TextCentered(hint, row, color);
            row += PixelFont.LineHeight() + 1;
        }
        if (game.ActiveContract != Contract.None)
            Hint("BOUNTY / " + game.ContractStatus, HighlightColor);
        if (game.ActiveExperiment != Experiment.Off)
            Hint($"{game.ActiveExperiment} / DOUBLE CARGO ON SAFE RETURN", WarningColor);
        if (game.WreckRecovered)
            Hint("WRECK RECOVERED / RETURN SAFELY", HighlightColor);
        if (game.StandBonus > 0)
            Hint("LAST STAND ACTIVE", WarningColor);
        var l = game.Loadout;
        if (game.CoilActive)
            Hint($"ORE SPARKS {game.CoilCharge}/{PocketSpaceGame.CoilCapacity}   AT FULL CHARGE WARHEADS PULL ROCKS IN", PocketSpaceGame.CoilColor);
        if (l.PassiveLevel("heavy") > 0 && l.Weapons.Any(w => w.Warhead != Warhead.Standard))
            Hint($"WARHEADS PASS THROUGH {PocketSpaceGame.WarheadPasses} SMALL ROCKS", WarningColor);
        if (l.PassiveLevel("damper") > 0)
            Hint($"AIMED HITS ECHO AFTER {WeaponStats.Format(PocketSpaceGame.DamperDelay)}S   COOLDOWN {WeaponStats.Format(PocketSpaceGame.DamperCooldown)}S", TextColor);
        if (l.PassiveLevel("servos") > 0)
            Hint($"AIMED HITS MARK FOR {WeaponStats.Format(PocketSpaceGame.MarkSeconds)}S   HOMING FAVOURS MARKED TARGETS", PocketSpaceGame.MarkColor);
        if (!l.EvolutionsUnlocked)
        {
            Hint("BUILD THE WEAPONS LAB IN THE HOLD TO EVOLVE WEAPONS", DimColor);
            return;
        }
        var header = false;
        foreach (var weapon in l.Weapons)
            if (weapon.Def.EvolutionFor(weapon.EffectiveBranch) is { } e)
            {
                if (!header)
                {
                    var gate = (int)MathF.Ceiling(game.Config.LevelUp.EvolutionTime);
                    Hint($"EVOLUTIONS   MAX BOTH FROM {gate / 60}:{gate % 60:00}", DimColor);
                    header = true;
                }
                Hint($"{weapon.BranchDef?.Name ?? weapon.Def.Name} + {game.Config.FindPassive(e.RequiresPassive)!.Name} > {game.Config.FindWeapon(e.Result)!.Name}",
                    weapon.Def.ColorValue);
            }
    }

    /// <summary>Owned weapon mods (round pause): icon, name and level, centred.</summary>
    private static void DrawModsRow(PocketSpaceGame game, Canvas canvas, int y)
    {
        var mods = game.Loadout.Mods;
        var compact = PixelFont.Measure("MODS") + 6;
        var names = 0;
        foreach (var m in mods)
        {
            compact += 12 + PixelFont.Measure(NumberText(m.Level)) + 8;
            names += PixelFont.Measure(m.Def.Name) + 4;
        }
        var showNames = compact + names <= canvas.Width - 4;
        var width = compact + (showNames ? names : 0);
        var x = Math.Max(2, (canvas.Width - width) / 2);
        var ty = y + 2 - (PixelFont.Height() - 5) / 2;
        canvas.Text("MODS", x, ty, DimColor);
        x += PixelFont.Measure("MODS") + 6;
        foreach (var m in mods)
        {
            DrawIcon(canvas, m.Def.Icon, x, y, 9f, m.Def.ColorValue);
            x += 12;
            if (showNames)
            {
                canvas.Text(m.Def.Name, x, ty, m.Def.ColorValue);
                x += PixelFont.Measure(m.Def.Name) + 4;
            }
            canvas.Text(NumberText(m.Level), x, ty, TextColor);
            x += PixelFont.Measure(NumberText(m.Level)) + 8;
        }
    }

    // F3: escalation readout (GDD 15 Phase 4 acceptance: spawn counts, speed and type mix over the round)
    private static void DrawDebug(PocketSpaceGame game, Canvas canvas)
    {
        var x = 6;
        var y = 40;
        void Line(string text, uint color)
        {
            canvas.FillRect(x - 1, y - 1, PixelFont.Measure(text) + 2, PixelFont.Height() + 2, Background);
            canvas.Text(text, x, y, color);
            y += PixelFont.LineHeight();
        }
        var diff = game.Config.Difficulty;
        Line($"T {game.RoundTime:F1}S  ROCKS {game.Asteroids.Count}", TextColor);
        Line($"THREAT {game.ThreatCurrent:F1}/{game.ThreatTarget:F1}", TextColor);
        Line($"SPEED X{game.SpeedMultiplier:F2}  HP X{1f + diff.HpPerMinute * game.RoundMinutes:F2}", TextColor);
        var types = game.Config.Asteroids.Types;
        var total = types.Sum(game.TypeWeight);
        foreach (var t in types)
        {
            var w = game.TypeWeight(t);
            Line($"{t.Id.ToUpperInvariant()} {(total > 0f ? w / total * 100f : 0f):F0}%", w > 0f ? t.ColorValue : PanelColor);
        }
    }
}
