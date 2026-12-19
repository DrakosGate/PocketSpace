using System.Numerics;
using static PocketSpace.Game.GameRenderer;

namespace PocketSpace.Game;

/// <summary>
/// The second screen in split mode (<see cref="PocketSpaceGame.SplitScreen"/>): the round HUD laid out for its own
/// canvas (<see cref="SecondScreenLayout"/>), the hub's bank and Workshop, the title prompt, the round summary, and over
/// them the level-up cards, the controls hint and the pause menu / panels. The main screen keeps only the playfield
/// (<see cref="GameRenderer.Draw"/>). Backgrounds stay true black.
/// </summary>
public static class SecondScreenRenderer
{
    private static readonly uint Panel = Canvas.ParseHex("#1a1d2e");

    public static void Draw(PocketSpaceGame game, Canvas canvas)
    {
        game.ApplyTextSize();
        canvas.Clear(Background);
        switch (game.Phase)
        {
            case GamePhase.Title:
                DrawTitle(game, canvas);
                return;
            case GamePhase.Summary:
                ScreenRenderer.DrawSummary(game, canvas);
                return;
            case GamePhase.Home:
                DrawHub(game, canvas);
                break;
            default:
                DrawRoundHud(game, canvas);
                break;
        }

        if (game.Phase == GamePhase.Playing && !game.Paused && game.Cards is { } cards)
            DrawCards(game, cards, canvas);
        if (game.ControlsHintOpen && !game.Paused)
            ScreenRenderer.DrawControlsHint(game, canvas);
        if (game.Paused)
            ScreenRenderer.DrawPause(game, canvas);
    }

    // ---------------------------------------------------------------- title

    private static void DrawTitle(PocketSpaceGame game, Canvas canvas)
    {
        var y = Math.Max(8, canvas.Height / 6);
        canvas.TextCentered("POCKET SPACE", y, TextColor, 3);
        y += PixelFont.Height(3) + 6;
        canvas.TextCentered("SECOND SCREEN", y, DimColor);
        if (game.RunOffered)
            ScreenRenderer.DrawMenu(canvas, game.ResumeMenu, game.TouchUi);
        else if ((int)(game.Time * 2f) % 2 == 0)
            canvas.TextCentered(ScreenRenderer.ConfirmPrompt(game, "START"), canvas.Height / 2 - PixelFont.Height(2) / 2, TextColor, 2);

        // Controls for the input in use, one per line (the narrow screen can't take the main title's long lines)
        var pad = game.PadBindings;
        var labels = game.PadLabels;
        string[] lines = game.ActiveDevice switch
        {
            InputDevice.Gamepad =>
            [
                "STICK-DPAD  TURN-THRUST", $"{labels.Fire(pad)}  FIRE", $"{labels[pad.Leave]}  INTERACT",
                $"{labels.Start}  PAUSE   {labels.Back}  BACK",
            ],
            InputDevice.Touch => ["MAIN SCREEN LEFT: STICK", "MAIN SCREEN RIGHT: HOLD TO FIRE", "ACTION BUTTON  INTERACT", "II  PAUSE"],
            _ => ["ARROWS-WASD  TURN-THRUST", "SPACE  FIRE", "R  INTERACT", "ESC-P  PAUSE   ESC  QUITS"],
        };
        var line = PixelFont.LineHeight() + 2;
        var top = canvas.Height - 8 - lines.Length * line;
        for (var i = 0; i < lines.Length; i++)
            canvas.TextCentered(lines[i], top + i * line, DimColor);
    }

    // ---------------------------------------------------------------- hub

    private static void DrawHub(PocketSpaceGame game, Canvas canvas)
    {
        var strip = ScreenRenderer.DrawHubStrip(game, canvas);
        var line = PixelFont.LineHeight();
        var y = strip + 8;
        canvas.TextCentered(PocketSpaceGame.HoldName, y, TextColor, 2);
        y += PixelFont.Height(2) + 6;
        if (game.LastResult is { } last && game.PhaseTime < 4f && last.Banked.Sum() > 0)
            canvas.TextCentered($"+{last.Banked.Sum()} ORE BANKED", y, HighlightColor);
        y += line + 6;

        // What to do here
        string hint;
        uint hintColor = HighlightColor;
        if (game.Departing)
        {
            var d = game.DepartingWormhole;
            var departing = d >= 0 && d < game.Wormholes.Count ? game.Wormholes[d] : null;
            hint = departing != null ? $"{PocketSpaceGame.BeltName}   {departing.Label}" : PocketSpaceGame.BeltName;
            hintColor = departing?.ColorValue ?? HighlightColor;
        }
        else
            hint = game.NearbyTarget switch
            {
                HubTarget.Trader => "BARTER",
                HubTarget.Base => game.Docking ? "DOCKING" : "HOLD TO DOCK",
                HubTarget.Wormhole when game.NearbyWormhole is var i and >= 0 && i < game.Wormholes.Count =>
                    game.CanLaunch(i) ? $"HOLD TO LAUNCH {game.Wormholes[i].Label}" : game.RiskRequirement(i),
                _ => "FLY TO A WORMHOLE TO LAUNCH",
            };
        if (game.NearbyTarget == HubTarget.None && !game.Departing)
            hintColor = DimColor;
        if (game.SecondWarpPrompt is { W: > 0 } prompt)
        {
            canvas.Rect(prompt.X, prompt.Y, prompt.W, prompt.H, PanelColor);
            var progress = game.Docking ? game.DockProgress : game.LaunchHoldProgress;
            canvas.FillRect(prompt.X, prompt.Y + prompt.H - 2, (int)(prompt.W * progress), 2, HighlightColor);
        }
        canvas.TextCentered(hint, y, hintColor);
        y += line + 10;

        // The sectors on offer
        foreach (var w in game.Wormholes)
        {
            var label = $"{w.Label}  SPEED X{w.SpeedMul:0.0#}";
            canvas.TextCentered(label, y, w.ColorValue);
            y += line + 2;
        }

        var bank = game.Bank;
        var bottom = canvas.Height - PixelFont.Height() - 6;
        canvas.TextCentered($"BEST LV {bank.BestLevel}   BOSSES {bank.MotherlodesCracked}", bottom, DimColor);
        canvas.TextCentered($"ROUNDS {bank.RoundsPlayed}  SURVIVED {bank.RoundsSurvived}", bottom - line - 2, DimColor);

        if (game.WorkshopOpen)
            MetaRenderer.DrawWorkshop(game, canvas);
        else if (game.Panel is HubPanel.Trader or HubPanel.Modules or HubPanel.Facility)
            DockRenderer.Draw(game, canvas);
    }

    // ---------------------------------------------------------------- round HUD

    /// <summary>The layout for the current loadout on this canvas.</summary>
    public static SecondScreenLayout LayoutFor(PocketSpaceGame game, Canvas canvas) =>
        SecondScreenLayout.For(
            canvas.Width,
            canvas.Height,
            game.Config.Resources.Resources.Count,
            game.Loadout.Weapons.Count,
            game.Loadout.Passives.Count(p => p.Def.UsesSlot),
            game.Loadout.Mods.Count > 0,
            game.Boss != null && game.Phase == GamePhase.Playing
        );

    private static void DrawRoundHud(PocketSpaceGame game, Canvas canvas)
    {
        var l = LayoutFor(game, canvas);
        var pad = l.Pad;
        var line = PixelFont.LineHeight();

        // Header: level (left), clock (right)
        canvas.Text("LV", pad, l.HeaderY, DimColor);
        canvas.Text(NumberText(game.Level), pad + PixelFont.Measure("LV ") + 1, l.HeaderY, TextColor, 2);
        var remaining = game.RoundRemaining;
        var seconds = (int)MathF.Ceiling(remaining - 0.0001f);
        var clockColor = remaining <= 10f ? ((int)(game.Time * 4f) % 2 == 0 ? WarningColor : TextColor)
            : remaining <= 30f ? HighlightColor
            : TextColor;
        var clock = $"{seconds / 60}:{seconds % 60:00}";
        canvas.Text(clock, canvas.Width - pad - PixelFont.Measure(clock, 3), l.HeaderY, clockColor, 3);
        if (game.ActiveContract != Contract.None)
        {
            string status = game.ContractStatus;
            int left = pad + PixelFont.Measure("LV ") + PixelFont.Measure(NumberText(game.Level), 2) + 6;
            int right = canvas.Width - pad - PixelFont.Measure(clock, 3) - 4;
            int width = PixelFont.MeasurePixels(status, 1);
            if (width <= right - left)
                canvas.TextFixed(status, (left + right - width) / 2, l.HeaderY + 4, HighlightColor);
        }

        // XP bar across the screen
        var barW = canvas.Width - 2 * pad;
        canvas.FillRect(pad, l.XpBarY, barW, SecondScreenLayout.XpBarH, PanelColor);
        var fill = (int)(barW * Math.Clamp(game.Xp / (float)Math.Max(1, game.XpToNext), 0f, 1f));
        canvas.FillRect(pad, l.XpBarY, fill, SecondScreenLayout.XpBarH, game.Config.Xp.OrbColorValue);

        // Hull, shield charges, and the sector on the right
        var rowMid = l.StatusY + Math.Max(12, line) / 2;
        var x = pad + 6;
        if (game.ShieldCharges > 0)
        {
            x += 4;
            canvas.Circle(x + 4, rowMid, 4, PocketSpaceGame.ShieldColor);
            canvas.Text($"X{game.ShieldCharges}", x + 11, rowMid - PixelFont.Height() / 2, PocketSpaceGame.ShieldColor);
        }
        var sector = game.Sector;
        canvas.Text(sector.Label, canvas.Width - pad - PixelFont.Measure(sector.Label), rowMid - PixelFont.Height() / 2, sector.ColorValue);
        canvas.FillRect(pad, l.CargoTitleY - 4, barW, 1, PanelColor);

        // Cargo hold: every ore type in a grid, with names
        canvas.Text($"STOW  {game.HoldCapacity} PER ORE", pad, l.CargoTitleY, DimColor);
        var total = NumberText(game.Cargo.Sum());
        canvas.Text(total, canvas.Width - pad - PixelFont.Measure(total), l.CargoTitleY, DimColor);
        var resources = game.Config.Resources.Resources;
        for (var i = 0; i < resources.Count && i < game.Cargo.Length; i++)
        {
            var r = l.Cargo(i);
            var res = resources[i];
            var amount = game.Cargo[i];
            var color = amount > 0 ? res.ColorValue : Scale(res.ColorValue, 0.45f);
            canvas.FillRect(r.X, r.Y + (PixelFont.Height() - 3) / 2, 3, 3, color);
            var text = NumberText(amount);
            var nameW = r.W - 6 - PixelFont.Measure(text) - 6;
            if (PixelFont.Measure(res.Name) <= nameW)
                canvas.Text(res.Name, r.X + 5, r.Y, color);
            canvas.Text(text, r.X + r.W - 6 - PixelFont.Measure(text), r.Y, amount > 0 ? TextColor : DimColor);
        }
        canvas.FillRect(pad, l.LoadoutTitleY - 4, barW, 1, PanelColor);

        // Loadout: weapons (left) and passives (right), mods under them
        canvas.Text("WEAPONS", pad, l.LoadoutTitleY, DimColor);
        canvas.Text("PASSIVES", pad + l.LoadoutColumnW + 6, l.LoadoutTitleY, DimColor);
        var weapons = game.Loadout.Weapons;
        for (var i = 0; i < weapons.Count; i++)
        {
            var w = weapons[i];
            var branch = w.BranchDef;
            DrawItem(canvas, l, l.Item(0, i), branch is { Icon.Length: > 0 } ? branch.Icon : w.Def.Icon, w.Def.ColorValue,
                branch?.Name ?? w.Def.Name, w.Def.EvolutionOnly ? 5 : w.Level, w.Def.EvolutionOnly);
        }
        var p = 0;
        foreach (var passive in game.Loadout.Passives)
            if (passive.Def.UsesSlot)
                DrawItem(canvas, l, l.Item(1, p++), passive.Def.Icon, passive.Def.ColorValue, passive.Def.Name, passive.Level, false);
        var mods = game.Loadout.Mods;
        for (var i = 0; i < mods.Count; i++)
        {
            var m = mods[i];
            var r = l.Mod(i, mods.Count);
            canvas.Rect(r.X, r.Y, SecondScreenLayout.IconBox, SecondScreenLayout.IconBox, m.Def.ColorValue);
            DrawIcon(canvas, m.Def.Icon, r.X + 1, r.Y + 1, 10f, m.Def.ColorValue);
            var label = $"{m.Def.Name} {NumberText(m.Level)}";
            if (PixelFont.Measure(label) <= r.W - 18)
                canvas.Text(label, r.X + 15, r.Y + (SecondScreenLayout.IconBox - PixelFont.Height()) / 2, m.Def.ColorValue);
            else if (PixelFont.Measure(NumberText(m.Level)) <= r.W - 18)
                canvas.Text(NumberText(m.Level), r.X + 15, r.Y + (SecondScreenLayout.IconBox - PixelFont.Height()) / 2, TextColor);
        }

        if (game.Boss is { } boss && game.Phase == GamePhase.Playing)
            BossRenderer.DrawBarAt(game, canvas, boss, pad, l.BossY, canvas.Width - 2 * pad);
        else if (game.Phase == GamePhase.Countdown && !game.ControlsHintOpen)
            canvas.TextCentered("GET READY", l.Bottom - PixelFont.Height(2), HighlightColor, 2);
    }

    // An icon in its frame with level pips under it, and (room permitting) the name beside it
    private static void DrawItem(Canvas canvas, SecondScreenLayout l, UiRect r, float[][] icon, uint color, string name, int level, bool evolved)
    {
        canvas.Rect(r.X, r.Y, SecondScreenLayout.IconBox, SecondScreenLayout.IconBox, PanelColor);
        DrawIcon(canvas, icon, r.X + 1, r.Y + 1, 10f, color);
        for (var i = 0; i < level; i++)
            canvas.Plot(r.X + 1 + i * 2, r.Y + SecondScreenLayout.IconBox + 1, color);
        if (!l.ItemNames)
            return;
        var ty = r.Y + (SecondScreenLayout.IconBox - PixelFont.Height()) / 2;
        var tag = evolved ? "EVO" : $"L{NumberText(level)}";
        var tagX = r.X + r.W - PixelFont.Measure(tag);
        canvas.Text(tag, tagX, ty, evolved ? HighlightColor : DimColor);
        var room = tagX - 4 - (r.X + 15);
        if (PixelFont.Measure(name) <= room)
            canvas.Text(name, r.X + 15, ty, color);
        else if (room > 0)
            canvas.TextIn(name, r.X + 15, room, ty, color);
    }

    private static void DrawCards(PocketSpaceGame game, IReadOnlyList<Card> cards, Canvas canvas) => GameRenderer.DrawCards(game, cards, canvas);
}
