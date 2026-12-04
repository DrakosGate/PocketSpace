using System.Numerics;
using static PocketSpace.Game.GameRenderer;

namespace PocketSpace.Game;

/// <summary>Menus and full screens (GDD 10.1 / 11): home base, round summary, countdown, pause, debug overlay.</summary>
public static class ScreenRenderer
{
    private static readonly uint StarDim = Canvas.ParseHex("#2a2f45");
    private static readonly uint StarBright = Canvas.ParseHex("#8a93b8");
    private static readonly uint Panel = Canvas.ParseHex("#1a1d2e");

    // ---------------------------------------------------------------- shared

    public static void DrawMenu(Canvas canvas, Menu menu)
    {
        for (var i = 0; i < menu.Items.Length; i++)
        {
            var r = menu.ItemRect(i);
            var selected = i == menu.Selection;
            canvas.FillRect(r.X, r.Y, r.W, r.H, selected ? Panel : Background);
            canvas.Rect(r.X, r.Y, r.W, r.H, selected ? HighlightColor : PanelColor);
            if (selected)
            {
                canvas.Rect(r.X + 1, r.Y + 1, r.W - 2, r.H - 2, HighlightColor);
                canvas.Text(">", r.X + 6, r.Y + 4, HighlightColor, 2);
            }
            var color = !menu.Enabled[i] ? PanelColor : selected ? TextColor : DimColor;
            CenterText(canvas, menu.Items[i], r.X, r.W, r.Y + 4, color, 2);
        }
    }

    private static void Prompt(PocketSpaceGame game, Canvas canvas, Menu menu, int y, string text = "CONTINUE")
    {
        if (menu.Armed && (int)(game.Time * 2f) % 2 == 0)
            canvas.TextCentered(game.TouchUi ? $"TAP TO {text}" : $"PRESS FIRE TO {text}", y, TextColor, 2);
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

    // ---------------------------------------------------------------- home base hub (GDD 10.1)

    /// <summary>Hub scenery under the world (over the stars): the base station and the wormholes with their labels.</summary>
    public static void DrawHubBackdrop(PocketSpaceGame game, Canvas canvas)
    {
        DrawBaseStation(game, canvas, game.BasePosition);
        var r = (int)PocketSpaceGame.BaseRadius;
        CenterText(canvas, "BASE", (int)game.BasePosition.X - 30, 60, (int)game.BasePosition.Y + r + 8, DimColor);
        var positions = game.WormholePositions;
        for (var i = 0; i < positions.Count && i < game.Wormholes.Count; i++)
        {
            var def = game.Wormholes[i];
            var c = positions[i];
            DrawWormhole(game, canvas, c, def, i);
            var labelY = (int)(c.Y + HubLayout.WormholeLabelBottom(def.Size)) - 5;
            CenterText(canvas, def.Label, (int)c.X - 30, 60, labelY, Scale(def.ColorValue, 0.7f));
        }
    }

    // Pixel line-art station: octagonal hull, core, docking arms, solar wings, blinking beacons
    private static void DrawBaseStation(PocketSpaceGame game, Canvas canvas, Vector2 c)
    {
        int x = (int)c.X,
            y = (int)c.Y;
        // Solar wings on struts
        canvas.Line(x - 14, y, x - 20, y, PanelColor);
        canvas.Line(x + 14, y, x + 20, y, PanelColor);
        foreach (var side in new[] { -1, 1 })
        {
            var px = side < 0 ? x - 36 : x + 21;
            canvas.Rect(px, y - 7, 16, 15, DimColor);
            for (var i = 1; i < 4; i++)
                canvas.Line(px + i * 4, y - 6, px + i * 4, y + 6, PanelColor);
            canvas.Line(px + 1, y, px + 14, y, PanelColor);
        }
        // Octagonal hull and a rotating inner ring
        var hull = new Vector2[8];
        for (var i = 0; i < 8; i++)
            hull[i] = new Vector2(MathF.Cos((i + 0.5f) * MathF.Tau / 8f), MathF.Sin((i + 0.5f) * MathF.Tau / 8f)) * 14f;
        for (var i = 0; i < 8; i++)
            DrawSegment(canvas, c, 0f, hull[i], hull[(i + 1) % 8], TextColor);
        for (var i = 0; i < 8; i++)
            DrawSegment(canvas, c, game.Time * 0.4f, hull[i] * 0.6f, hull[(i + 1) % 8] * 0.6f, DimColor);
        canvas.Rect(x - 2, y - 2, 5, 5, HighlightColor);
        // Docking bay (bottom) and antenna (top)
        canvas.Line(x - 4, y + 13, x - 4, y + 19, TextColor);
        canvas.Line(x + 4, y + 13, x + 4, y + 19, TextColor);
        canvas.Line(x - 6, y + 19, x + 6, y + 19, TextColor);
        canvas.Line(x, y - 14, x, y - 22, DimColor);
        canvas.Line(x - 3, y - 19, x + 3, y - 19, DimColor);
        var blink = (int)(game.Time * 2f) % 2 == 0;
        canvas.Plot(x, y - 23, blink ? WarningColor : PanelColor);
        canvas.Plot(x - 36, y - 8, blink ? PanelColor : HighlightColor);
        canvas.Plot(x + 36, y - 8, blink ? PanelColor : HighlightColor);
        for (var i = 0; i < 3; i++)
            canvas.Plot(x - 2 + i * 2, y + 17, (int)(game.Time * 3f) % 3 == i ? HighlightColor : PanelColor);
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

    /// <summary>The button glyph for Interact on the active device: [R] keycap, (Y) gamepad button, touch button.</summary>
    public static int DrawInteractGlyph(PocketSpaceGame game, Canvas canvas, int x, int y)
    {
        switch (game.ActiveDevice)
        {
            case InputDevice.Gamepad:
                canvas.Circle(x + 4, y + 2, 5, HighlightColor);
                canvas.Text("Y", x + 3, y, HighlightColor);
                return 11;
            case InputDevice.Touch:
                DrawTouchInteractIcon(canvas, x + 4, y + 2, 5, HighlightColor);
                return 11;
            default:
                canvas.Rect(x - 1, y - 2, 9, 9, HighlightColor);
                canvas.Text("R", x + 2, y, HighlightColor);
                return 10;
        }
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

    private static void InteractPrompt(PocketSpaceGame game, Canvas canvas, Vector2 at, string label, string extra = "", uint extraColor = 0)
    {
        var labelWidth = PixelFont.Measure(label);
        var textWidth = PixelFont.Measure(label + extra);
        var total = 11 + 3 + textWidth;
        var x = Math.Clamp((int)at.X - total / 2, 2, canvas.Width - total - 2);
        var y = Math.Max(20, (int)at.Y);
        canvas.FillRect(x - 3, y - 4, total + 6, 13, Background);
        canvas.Rect(x - 3, y - 4, total + 6, 13, PanelColor);
        var w = DrawInteractGlyph(game, canvas, x, y);
        canvas.Text(label, x + w + 3, y, TextColor);
        if (extra.Length > 0)
            canvas.Text(extra, x + w + 3 + labelWidth + 1, y, extraColor);
    }

    /// <summary>Hub HUD: banked inventory across the top, the Interact prompt, stats and the Workshop panel.</summary>
    public static void DrawHubHud(PocketSpaceGame game, Canvas canvas)
    {
        var resources = game.Config.Resources.Resources;
        var amounts = game.Bank.Amounts;
        var safe = game.Safe;
        var right = (game.TouchUi ? 22 : 0) + safe.Right;
        var slot = (canvas.Width - right - safe.Left) / Math.Max(1, resources.Count);
        canvas.FillRect(0, safe.Top, canvas.Width, 15, Panel);
        canvas.FillRect(0, 15 + safe.Top, canvas.Width, 1, PanelColor);
        for (var i = 0; i < resources.Count && i < amounts.Length; i++)
        {
            var text = slot >= 5 + PixelFont.Measure($"{resources[i].Name} {amounts[i]}") + 4
                ? $"{resources[i].Name} {amounts[i]}"
                : amounts[i].ToString();
            var x = safe.Left + i * slot + (slot - 5 - PixelFont.Measure(text)) / 2;
            canvas.FillRect(x, 6 + safe.Top, 3, 3, resources[i].ColorValue);
            canvas.Text(text, x + 5, 5 + safe.Top, resources[i].ColorValue);
        }

        canvas.TextCentered("HOME BASE", 20 + safe.Top, DimColor);
        if (game.LastResult is { } last && game.PhaseTime < 4f && last.Banked.Sum() > 0)
            canvas.TextCentered($"+{last.Banked.Sum()} ORE BANKED", 30 + safe.Top, HighlightColor);

        var bank = game.Bank;
        canvas.TextCentered($"ROUNDS {bank.RoundsPlayed}  SURVIVED {bank.RoundsSurvived}  BEST LV {bank.BestLevel}", canvas.Height - 9 - safe.Bottom, DimColor);

        if (game.Departing)
        {
            var departing = game.DepartingWormhole is var d and >= 0 && d < game.Wormholes.Count ? game.Wormholes[d] : null;
            canvas.TextCentered(
                departing != null ? $"WARPING TO {departing.Label} SECTOR" : "WARPING TO SECTOR",
                canvas.Height / 2 - 60, departing?.ColorValue ?? HighlightColor, 2);
            var flash = MathF.Max(0f, game.DepartProgress - 0.75f) * 4f; // fade to black into the sector
            if (flash > 0f)
                canvas.Dim((uint)(255 * (1f - flash)));
            return;
        }

        switch (game.NearbyTarget)
        {
            case HubTarget.Base:
                InteractPrompt(game, canvas, game.BasePosition - new Vector2(0, PocketSpaceGame.BaseRadius + 18), "UPGRADES");
                break;
            case HubTarget.Wormhole when game.NearbyWormhole is var i and >= 0 && i < game.WormholePositions.Count:
            {
                var def = game.Wormholes[i];
                var at = game.WormholePositions[i] - new Vector2(0, HubLayout.WormholeExtent(def.Size) + 10);
                InteractPrompt(game, canvas, at, "LAUNCH ", def.Label, def.ColorValue);
                break;
            }
            default:
                if (game.PhaseTime < 6f && !game.Paused)
                    canvas.TextCentered("FLY TO A WORMHOLE TO LAUNCH", canvas.Height - 20, DimColor);
                break;
        }

        if (game.WorkshopOpen)
            MetaRenderer.DrawWorkshop(game, canvas);
    }

    // ---------------------------------------------------------------- round summary

    public static void DrawSummary(PocketSpaceGame game, Canvas canvas)
    {
        Starfield(game, canvas);
        if (game.LastResult is not { } r)
            return;
        var diff = game.Config.Difficulty;
        var keep = (int)MathF.Round(r.DeathKeep * 100f);
        var (title, color, note) = r.Outcome switch
        {
            RoundOutcome.Survived => ("ROUND COMPLETE", HighlightColor,
                $"FULL SURVIVE  CARGO +{(int)MathF.Round(diff.SurviveBonus * 100f)}% BONUS"),
            RoundOutcome.ReturnedEarly => ("RETURNED TO BASE", TextColor, "WARPED HOME EARLY  100% CARGO BANKED"),
            _ => ("SHIP LOST", WarningColor, $"OUT OF LIVES  {keep}% OF CARGO KEPT"),
        };
        var oy = (canvas.Height - PocketSpaceGame.BaseHeight) / 2;
        var ox = (canvas.Width - PocketSpaceGame.BaseWidth) / 2;
        if (r.SectorLabel.Length > 0)
        {
            var sector = game.Config.Difficulty.Wormholes.Find(w => w.Id == r.Sector);
            canvas.TextCentered($"SECTOR: {r.SectorLabel}", oy + 6, sector?.ColorValue ?? DimColor);
        }
        canvas.TextCentered(title, oy + 18, color, 3);
        canvas.TextCentered(note, oy + 42, DimColor);

        canvas.TextCentered($"TIME {Clock(r.Seconds)}   ASTEROIDS {r.AsteroidsBroken}   LEVEL {r.Level}", oy + 58, TextColor);

        // Ore table with a count-up of the banked column
        var resources = game.Config.Resources.Resources;
        var progress = Math.Clamp((game.PhaseTime - 0.3f) / 1.5f, 0f, 1f);
        int nameX = ox + 140,
            holdX = ox + 236,
            bankX = ox + 300;
        var y = oy + 78;
        canvas.Text("ORE", nameX, y, DimColor);
        canvas.Text("HOLD", holdX, y, DimColor);
        canvas.Text("BANKED", bankX, y, DimColor);
        y += 12;
        var rows = 0;
        for (var i = 0; i < resources.Count && i < r.Banked.Length; i++)
        {
            if (r.Collected[i] == 0 && r.Banked[i] == 0)
                continue;
            var c = resources[i].ColorValue;
            canvas.FillRect(nameX - 6, y + 1, 3, 3, c);
            canvas.Text(resources[i].Name, nameX, y, c);
            canvas.Text(r.Collected[i].ToString(), holdX, y, DimColor);
            canvas.Text($"+{(int)MathF.Round(r.Banked[i] * progress)}", bankX, y, c);
            y += 10;
            rows++;
        }
        if (rows == 0)
        {
            canvas.TextCentered("NO ORE THIS ROUND", y, DimColor);
            y += 10;
        }
        if (r.ChestResource >= 0 && r.ChestResource < resources.Count)
        {
            y += 4;
            var res = resources[r.ChestResource];
            canvas.TextCentered($"SURVIVOR CHEST: +{r.ChestAmount} {res.Name} (INCLUDED)", y, res.ColorValue);
            y += 10;
        }
        y += 6;
        canvas.TextCentered($"TOTAL BANKED +{(int)MathF.Round(r.Banked.Sum() * progress)}", y, TextColor, 2);

        Prompt(game, canvas, game.SummaryMenu, oy + 236);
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
                if (n > 0)
                {
                    canvas.TextCentered("GET READY", oy + 96, DimColor, 2);
                    canvas.TextCentered(n.ToString(), oy + 116, HighlightColor, 6);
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
                    RoundOutcome.ReturnedEarly => ("RETURNING TO BASE", TextColor),
                    _ => ("SHIP LOST", WarningColor),
                };
                canvas.TextCentered(text, oy + 100, color, 3);
                break;
            case GamePhase.Title:
                return;
        }

        if (game.ShowDebug)
            DrawDebug(game, canvas);

        if (game.TouchUi && game.Phase is GamePhase.Countdown or GamePhase.Playing or GamePhase.Home && !game.Paused
            && !game.WorkshopOpen && !game.Departing)
        {
            var b = game.PauseButton;
            canvas.Rect(b.X, b.Y, b.W, b.H, PanelColor);
            canvas.FillRect(b.X + 6, b.Y + 4, 2, b.H - 8, DimColor);
            canvas.FillRect(b.X + b.W - 8, b.Y + 4, 2, b.H - 8, DimColor);
        }
        if (game.InteractButtonVisible)
        {
            var b = game.InteractButton;
            var lit = game.FleeCharging || game.NearbyTarget != HubTarget.None;
            DrawTouchInteractIcon(canvas, b.X + b.W / 2, b.Y + b.H / 2, b.W / 2 - 1, lit ? HighlightColor : DimColor);
        }

        if (game.Paused)
            DrawPause(game, canvas);
    }

    private static void DrawPause(PocketSpaceGame game, Canvas canvas)
    {
        canvas.Dim(90);
        switch (game.Panel)
        {
            case HubPanel.Stats:
                MetaRenderer.DrawStats(game, canvas);
                return;
            case HubPanel.Settings:
                MetaRenderer.DrawSettings(game, canvas);
                return;
        }
        var menu = game.PauseMenu;
        var top = menu.ItemRect(0).Y;
        var last = menu.ItemRect(menu.Items.Length - 1);
        var bottom = last.Y + last.H;
        canvas.TextCentered("PAUSED", Math.Max(2, top - 40), TextColor, 3);
        var diff = game.Config.Difficulty;
        string note;
        if (game.Phase == GamePhase.Home)
        {
            canvas.TextCentered("HOME BASE", Math.Max(20, top - 18), DimColor);
            note = menu.Selection == 3 ? "BANKED ORE AND UPGRADES ARE SAVED" : "";
        }
        else
        {
            var remaining = (int)MathF.Ceiling(game.RoundRemaining);
            canvas.TextCentered($"{remaining / 60}:{remaining % 60:00} LEFT   CARGO {game.Cargo.Sum()}", Math.Max(20, top - 18), DimColor);
            var hold = game.ActiveDevice switch
            {
                InputDevice.Gamepad => "Y",
                InputDevice.Touch => "THE ACTION BUTTON",
                _ => "R",
            };
            note = $"HOLD {hold} FOR {diff.FleeHoldSeconds:0} S TO WARP HOME WITH ALL CARGO";
        }
        DrawMenu(canvas, menu);
        canvas.TextCentered(note, bottom + 8, HighlightColor);
        canvas.TextCentered(
            game.TouchUi ? "TAP TO CHOOSE"
            : game.ActiveDevice == InputDevice.Gamepad
                ? game.Phase == GamePhase.Home ? "UP-DOWN CHOOSE   A SELECT   START-B RESUME" : "A-START RESUME"
            : game.Phase == GamePhase.Home ? "UP-DOWN CHOOSE   FIRE-ENTER SELECT   ESC-P-START RESUME" : "FIRE-ENTER-ESC-P-START RESUME",
            Math.Min(canvas.Height - 10, bottom + 22),
            DimColor
        );
    }

    // F3: escalation readout (GDD 15 Phase 4 acceptance: spawn counts, speed and type mix over the round)
    private static void DrawDebug(PocketSpaceGame game, Canvas canvas)
    {
        var x = 6;
        var y = 40;
        void Line(string text, uint color)
        {
            canvas.FillRect(x - 1, y - 1, PixelFont.Measure(text) + 2, 7, Background);
            canvas.Text(text, x, y, color);
            y += 8;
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
