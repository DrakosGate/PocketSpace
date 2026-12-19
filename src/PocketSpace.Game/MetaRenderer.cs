using static PocketSpace.Game.GameRenderer;

namespace PocketSpace.Game;

/// <summary>Phase 5 screens: the Workshop (GDD 10.2), the Stats and Settings panels.</summary>
public static class MetaRenderer
{
    private static readonly uint Panel = Canvas.ParseHex("#1a1d2e");
    private static readonly uint LockedColor = Canvas.ParseHex("#4a5070");
    private static readonly uint GoColor = Canvas.ParseHex("#6cf06a");

    // ---------------------------------------------------------------- Workshop

    public static void DrawWorkshop(PocketSpaceGame game, Canvas canvas)
    {
        var l = game.WorkshopLayout;
        var tree = game.WorkshopTree;
        var below = ScreenRenderer.HubStripHeight(game) + 1 + game.UiSafe.Top; // the inventory strip stays visible above
        canvas.FillRect(0, below, canvas.Width, canvas.Height - below, Background);

        int titleScale = PixelFont.Measure("WORKSHOP", 2) < l.Ship.X - l.Left && PixelFont.Height(2) < l.TabY - l.TitleY ? 2 : 1;
        canvas.Text("WORKSHOP", l.Left + 1, l.TitleY, HighlightColor, titleScale);
        DrawShipPicker(game, canvas, l);
        DrawTabs(game, canvas, l);
        if (game.TouchUi)
            DrawClose(canvas, l.Close);

        var selected = game.WorkshopSelected;
        for (var b = 0; b < tree.Branches.Count; b++)
        {
            var branch = tree.Branches[b];
            var x = l.Left + b * l.ColumnWidth;
            var header = Fit(branch.Name, branch.Name, l.ColumnWidth - 2, fixedSize: true);
            canvas.TextFixed(header, x + (l.ColumnWidth - PixelFont.MeasurePixels(header, 1)) / 2, l.HeaderY, branch.ColorValue);
            canvas.FillRect(x + 2, l.HeaderY + 7, l.ColumnWidth - 4, 1, Scale(branch.ColorValue, 0.45f));
            for (var r = 0; r < branch.Nodes.Count; r++)
                DrawNode(game, canvas, l.Node(b, r), branch, branch.Nodes[r], branch.Nodes[r] == selected);
        }

        if (game.WorkshopPageShown == WorkshopPage.Hold)
            DrawHold(game, canvas, l, selected);
        if (selected != null)
            PixelFont.WithSizeFitting(() => DetailsFit(game, l, selected), () => DrawDetails(game, canvas, l, selected));
        else if (game.WorkshopShipRow)
            PixelFont.WithSizeFitting(() => ShipDetailsFit(game, l), () => DrawShipDetails(game, canvas, l));
        else if (game.WorkshopTabsRow)
            PixelFont.WithSizeFitting(() => PageDetailsFit(game, l), () => DrawPageDetails(game, canvas, l));

        var labels = game.PadLabels;
        // Leave also closes the Workshop unless it doubles as Confirm or Back.
        var close = game.PadBindings.Leave is PadButton.A or PadButton.B
            ? labels.Back : $"{labels[game.PadBindings.Leave]}/{labels.Back}";
        var hint = game.ActiveDevice switch
        {
            InputDevice.Touch => "TAP TO INSPECT   HOLD TO BUY",
            InputDevice.Gamepad => $"STICK MOVE   HOLD {labels.Confirm} TO BUY   {close} CLOSE",
            _ => "ARROWS MOVE   HOLD SPACE TO BUY   R-ESC CLOSE",
        };
        if (game.TouchUi && game.ActiveDevice != InputDevice.Touch)
            hint = "HOLD TO BUY  " + hint;
        if (PixelFont.Measure(hint) > canvas.Width - 4)
            hint = game.TouchUi ? "HOLD TO BUY   X CLOSES" : game.ActiveDevice == InputDevice.Gamepad
                ? $"HOLD {labels.Confirm} TO BUY   {labels.Back} CLOSES" : "HOLD SPACE TO BUY   ESC CLOSES";
        if (l.HintY + PixelFont.Height() >= canvas.Height - game.UiSafe.Bottom)
            canvas.TextFixed(hint, (canvas.Width - PixelFont.MeasurePixels(hint, 1)) / 2, l.HintY, DimColor);
        else
            canvas.TextCentered(hint, l.HintY, DimColor);
    }

    private static void DrawHold(PocketSpaceGame game, Canvas canvas, WorkshopLayout l, UpgradeDef? selected)
    {
        int y = l.GridY + l.RowHeight + WorkshopLayout.CellHeight + 3;
        int height = l.DetailY - y - 3;
        int cx = l.Left + l.Width / 2;
        void Line(string text, int top, uint color) =>
            canvas.TextFixed(text, cx - PixelFont.MeasurePixels(text, 1) / 2, top, color);
        if (selected?.Id == Facilities.Lab)
        {
            var recipes = EvolutionRecipes(game.Config).ToList();
            int pitch = Math.Clamp(height / Math.Max(1, recipes.Count), 6, 11);
            int i = 0;
            foreach (var (text, color) in recipes)
                Line(text, y + i++ * pitch, color);
            return;
        }
        int slots = game.Bank.Modules.HoldSlots;
        float half = Math.Min(l.Width * 0.38f, 104) * game.HoldScale;
        float depth = Math.Clamp(half * 0.2f, 7, Math.Max(7, height / 2 - 13));
        ScreenRenderer.DrawMothership(game, canvas, new(new(cx + 3, y + (height - 8) / 2), [], new(half, depth)));
        Line($"THE HOLD    /    {slots} OF {Modules.HoldSlots} MODULE SLOTS", y + height - 6, DimColor);
    }

    public static IEnumerable<(string Text, uint Color)> EvolutionRecipes(GameConfig config)
    {
        foreach (var weapon in config.Weapons.Weapons)
        {
            if (weapon.EvolutionOnly || weapon.Weight <= 0 && weapon.Id != config.LevelUp.StartingWeapon)
                continue;
            foreach (var evo in new[] { weapon.Evolution, weapon.AlternateEvolution })
            {
                if (evo == null || config.FindPassive(evo.RequiresPassive) is not { } support ||
                    config.FindWeapon(evo.Result) is not { } result)
                    continue;
                var name = weapon.Name;
                if (evo.Branches.Count > 0)
                    name += " / " + string.Join(" OR ", weapon.Branches.Where(b => evo.Branches.Contains(b.Id)).Select(b => b.Name));
                yield return ($"{name} + {support.Name} > {result.Name}", weapon.ColorValue);
            }
        }
    }

    // The ship picker on the title line: < icon NAME >, framed when highlighted (fixed-size text, like the cells)
    private static void DrawShipPicker(PocketSpaceGame game, Canvas canvas, WorkshopLayout l)
    {
        var r = l.Ship;
        var ship = game.PickerShip;
        var focused = game.WorkshopShipRow;
        canvas.FillRect(r.X, r.Y, r.W, r.H, focused ? Panel : Background);
        canvas.Rect(r.X, r.Y, r.W, r.H, focused ? HighlightColor : PanelColor);
        var many = game.ShipsUnlocked > 1;
        var arrow = many ? (focused ? HighlightColor : TextColor) : LockedColor;
        var ty = r.Y + (r.H - 5) / 2;
        canvas.TextFixed("<", r.X + (WorkshopLayout.ArrowWidth - PixelFont.MeasurePixels("<", 1)) / 2, ty, arrow);
        canvas.TextFixed(">", r.X + r.W - WorkshopLayout.ArrowWidth + (WorkshopLayout.ArrowWidth - PixelFont.MeasurePixels(">", 1)) / 2, ty, arrow);
        var inner = r.W - 2 * WorkshopLayout.ArrowWidth;
        var name = Fit(ship.Name, ship.Name, inner - 14, fixedSize: true);
        var w = 12 + PixelFont.MeasurePixels(name, 1);
        var x = r.X + WorkshopLayout.ArrowWidth + (inner - w) / 2;
        DrawShipIcon(canvas, ship.Handling, new System.Numerics.Vector2(x + 4, r.Y + r.H / 2f), game.HullColor, 5f, wrap: false);
        canvas.TextFixed(name, x + 12, ty, ship.Handling.ColorValue);
    }

    // The page tabs under the title: the page shown is filled; framed in the highlight colour while the tabs are focused
    private static void DrawTabs(PocketSpaceGame game, Canvas canvas, WorkshopLayout l)
    {
        if (l.Tabs < 2)
            return;
        var pages = game.WorkshopPages;
        for (var i = 0; i < pages.Count && i < l.Tabs; i++)
        {
            var r = l.Tab(i);
            var shown = pages[i] == game.WorkshopPageShown;
            canvas.FillRect(r.X, r.Y, r.W, r.H, shown ? Panel : Background);
            canvas.Rect(r.X, r.Y, r.W, r.H, shown ? (game.WorkshopTabsRow ? HighlightColor : TextColor) : PanelColor);
            var label = PocketSpaceGame.PageLabel(pages[i]);
            if (PixelFont.MeasurePixels(label, 1) > r.W - 4)
                label = label[..Math.Min(label.Length, 4)];
            var locked = game.TreeFor(pages[i]).Facility is { } facility && game.Upgrades[facility.Id] == 0 ||
                pages[i] == WorkshopPage.Mastery && !game.Config.Upgrades.Complete(game.Upgrades);
            var color = shown ? HighlightColor : locked ? LockedColor : DimColor;
            canvas.TextFixed(label, r.X + (r.W - PixelFont.MeasurePixels(label, 1)) / 2, r.Y + (r.H - 5) / 2, color);
        }
    }

    /// <summary>What a Workshop page is for (the tabs highlighted).</summary>
    public static string PageText(PocketSpaceGame game, WorkshopPage page)
    {
        var ship = game.CurrentShip.Name;
        if (game.TreeFor(page).Facility is { } facility && game.Upgrades[facility.Id] == 0)
            return $"Build the {facility.Name} on the HOLD tab to unlock this page";
        switch (page)
        {
            case WorkshopPage.Hold:
                return "Top row expands the hull and adds slots. Open a built service on the bottom row.";
            case WorkshopPage.Mastery:
            {
                var tree = game.Config.Upgrades;
                var done = tree.Upgrades.Count(u => game.Upgrades[u.Id] >= u.MaxLevel);
                return tree.Complete(game.Upgrades)
                    ? "Up to 15 ranks per Mastery"
                    : $"Max all {PocketSpaceGame.DisplayName(ship)} Upgrades ({done}/{tree.Upgrades.Count})";
            }
            case WorkshopPage.Fleet:
                return $"All Ships share {PocketSpaceGame.HoldName} ({game.Stats.BaseCapacity} per Ore)";
            case WorkshopPage.Paint:
                return "Cosmetic. Each Ship owns its Paint";
            default:
                return $"{PocketSpaceGame.DisplayName(ship)} loses Upgrades and Paint on destruction";
        }
    }

    private static bool PageDetailsFit(PocketSpaceGame game, WorkshopLayout l)
    {
        var maxChars = Math.Max(10, PixelFont.CharsFitting(l.Width - 12));
        var text = Math.Min(3, WrapText(PageText(game, game.WorkshopPageShown), maxChars).Count());
        return l.DetailY + 5 + PixelFont.Height(2) + 9 + text * PixelFont.LineHeight() <= l.Buy.Y - 2;
    }

    private static void DrawPageDetails(PocketSpaceGame game, Canvas canvas, WorkshopLayout l)
    {
        var page = game.WorkshopPageShown;
        int x = l.Left,
            w = l.Width,
            y = l.DetailY;
        canvas.FillRect(x, y, w, l.DetailBottom - y, Panel);
        canvas.Rect(x, y, w, l.DetailBottom - y, PanelColor);
        var name = PocketSpaceGame.PageLabel(page);
        canvas.Text(name, x + 6, y + 5, HighlightColor, 2);
        y += PixelFont.Height(2) + 9;
        var maxChars = Math.Max(10, PixelFont.CharsFitting(w - 12));
        foreach (var line in WrapText(PageText(game, page), maxChars).Take(3))
        {
            canvas.Text(line, x + 6, y, TextColor);
            y += PixelFont.LineHeight();
        }
        var buy = l.Buy;
        canvas.FillRect(buy.X, buy.Y, buy.W, buy.H, Background);
        canvas.Rect(buy.X, buy.Y, buy.W, buy.H, GoColor);
        var label = game.ActiveDevice switch
        {
            InputDevice.Touch => "NEXT PAGE",
            InputDevice.Gamepad => $"LEFT-RIGHT OR {game.PadLabels.Confirm}: PAGE",
            _ => "LEFT-RIGHT: CHANGE PAGE",
        };
        if (PixelFont.Measure(label) > buy.W - 4)
            label = "PAGE";
        CenterText(canvas, label, buy.X + 2, buy.W - 4, buy.Y + (buy.H - PixelFont.Height()) / 2, TextColor);
    }

    // Ship details (the picker highlighted): name, description, handling, how the next ship unlocks, and the button
    private static bool ShipDetailsFit(PocketSpaceGame game, WorkshopLayout l)
    {
        var line = PixelFont.LineHeight();
        var maxChars = Math.Max(10, PixelFont.CharsFitting(l.Width - 12));
        var desc = Math.Min(2, WrapText(game.PickerShip.Desc, maxChars).Count());
        var specs = Math.Min(3, Pack(ShipSpecs(game.PickerShip.Handling, game.Stats), maxChars).Count());
        var unlock = Math.Min(3, WrapText(UnlockText(game), maxChars).Count());
        var h = PixelFont.Height(2) + 9 + desc * line + 2 + specs * line + 2 + unlock * line;
        return l.DetailY + 5 + h <= l.Buy.Y - 2;
    }

    private static void DrawShipDetails(PocketSpaceGame game, Canvas canvas, WorkshopLayout l)
    {
        var ship = game.PickerShip;
        int x = l.Left,
            w = l.Width,
            y = l.DetailY;
        canvas.FillRect(x, y, w, l.DetailBottom - y, Panel);
        canvas.Rect(x, y, w, l.DetailBottom - y, PanelColor);
        var count = $"SHIP {ship.Index + 1}/{game.Ships.Count}";
        var nameH = PixelFont.Height(2);
        var nameScale = PixelFont.Measure(ship.Name, 2) <= w - 16 - PixelFont.Measure(count) ? 2 : 1;
        canvas.Text(ship.Name, x + 6, y + 5 + (nameH - PixelFont.Height(nameScale)) / 2, ship.Handling.ColorValue, nameScale);
        canvas.Text(count, x + w - 6 - PixelFont.Measure(count), y + 5 + (nameH - PixelFont.Height()) / 2, DimColor);
        y += nameH + 9;

        var lineH = PixelFont.LineHeight();
        var maxChars = Math.Max(10, PixelFont.CharsFitting(w - 12));
        foreach (var line in WrapText(ship.Desc, maxChars).Take(2))
        {
            canvas.Text(line, x + 6, y, TextColor);
            y += lineH;
        }
        y += 2;
        foreach (var line in Pack(ShipSpecs(ship.Handling, game.Stats), maxChars).Take(3))
        {
            canvas.Text(line, x + 6, y, HighlightColor);
            y += lineH;
        }
        y += 2;
        var buy = l.Buy;
        if (game.NeedsReplacement(ship))
        {
            var price = game.HullPrice(ship);
            var funds = game.ReplacementFunds;
            var color = funds >= price ? GoColor : WarningColor;
            canvas.Text($"{funds} IRON AVAILABLE", x + 6, y, color);
            canvas.Text("SHARED BY ALL SHIPS", x + 6, y + lineH, DimColor);
            canvas.FillRect(buy.X, buy.Y, buy.W, buy.H, Background);
            if (funds >= price)
                canvas.FillRect(buy.X + 1, buy.Y + 1, (int)((buy.W - 2) * game.BuyProgress), buy.H - 2, Scale(GoColor, 0.45f));
            canvas.Rect(buy.X, buy.Y, buy.W, buy.H, color);
            var action = funds >= price ? "HOLD TO REPLACE" : "REPLACEMENT";
            CenterText(canvas, $"{action}  {price} IRON", buy.X + 2, buy.W - 4, buy.Y + (buy.H - PixelFont.Height()) / 2, color);
            return;
        }
        foreach (var line in WrapText(UnlockText(game), maxChars).Take(3))
        {
            canvas.Text(line, x + 6, y, game.NextLockedShip != null ? DimColor : GoColor);
            y += lineH;
        }

        // The button flies the next unlocked ship
        var many = game.ShipsUnlocked > 1;
        canvas.FillRect(buy.X, buy.Y, buy.W, buy.H, Background);
        canvas.Rect(buy.X, buy.Y, buy.W, buy.H, many ? GoColor : PanelColor);
        var label = !many ? "ONLY SHIP UNLOCKED"
            : game.ActiveDevice switch
            {
                InputDevice.Touch => "NEXT SHIP",
                InputDevice.Gamepad => $"LEFT-RIGHT OR {game.PadLabels.Confirm}: CHANGE SHIP",
                _ => "LEFT-RIGHT: CHANGE SHIP",
            };
        if (PixelFont.Measure(label) > buy.W - 4)
            label = many ? "CHANGE SHIP" : "1 SHIP";
        CenterText(canvas, label, buy.X + 2, buy.W - 4, buy.Y + (buy.H - PixelFont.Height()) / 2, many ? TextColor : DimColor);
    }

    /// <summary>"SPEED 260" style lines for a ship's handling.</summary>
    public static List<string> ShipSpecs(ShipConfig ship, ShipStats? stats = null)
    {
        var lines = new List<string>
        {
            $"STOW {stats?.HoldCapacity(ship) ?? (int)MathF.Round(99 * ship.CargoMultiplier, MidpointRounding.AwayFromZero)} PER ORE",
            $"HULL {ship.HullHp}",
            $"SPEED {WeaponStats.Format(ship.MaxSpeed)}",
            $"THRUST {WeaponStats.Format(ship.ThrustAccel)}",
            $"TURN {WeaponStats.Format(ship.TurnSpeed)}",

        };
        if (ship.Armor > 0)
            lines.Add($"ARMOUR {ship.Armor}");
        if (ship.Shield > 0)
            lines.Add($"SHIELD {ship.Shield}");
        if (ship.Anchored)
            lines.Add("TURN ONLY");
        if (ship.MinSpeed > 0f)
            lines.Add("NEVER STOPS");
        if (ship.RamArc > 0f && ship.RamDamage > 0f)
            lines.Add($"RAM {WeaponStats.Format(ship.RamDamage)}");
        if (ship.TurnAccel > 0f)
            lines.Add("HEAVY TURNING");
        if (ship.GunMounts is { Length: > 1 } guns)
            lines.Add($"{guns.Length} GUNS");
        return lines;
    }

    /// <summary>How the next ship unlocks (or that they all are).</summary>
    public static string UnlockText(PocketSpaceGame game)
    {
        if (game.NextLockedShip is not { } next)
            return game.FeatHint;
        var goal = game.FeatHint.Replace('\n', ' ');
        var methods = next.Id == "hauler" ? "" : ". Two returns, different methods";
        return $"{goal}{methods}. Or win High Risk with {PocketSpaceGame.DisplayName(game.NewestShip.Name)}";
    }

    private static void DrawNode(PocketSpaceGame game, Canvas canvas, UiRect r, BranchDef branch, UpgradeDef def, bool selected)
    {
        var level = Math.Min(game.Upgrades[def.Id], def.MaxLevel);
        var status = game.WorkshopStatus(def);
        canvas.FillRect(r.X, r.Y, r.W, r.H, selected ? Panel : Background);
        if (selected && game.BuyProgress > 0f && (status == PurchaseStatus.Ok || game.IsPaint(def) && level > 0))
            canvas.FillRect(r.X + 1, r.Y + 1, (int)((r.W - 2) * game.BuyProgress), r.H - 2, Scale(GoColor, 0.5f));
        var border = selected ? HighlightColor : status == PurchaseStatus.Locked ? PanelColor : Scale(branch.ColorValue, 0.5f);
        canvas.Rect(r.X, r.Y, r.W, r.H, border);
        var textColor = status switch
        {
            PurchaseStatus.Maxed => HighlightColor,
            PurchaseStatus.Ok => TextColor,
            PurchaseStatus.TooExpensive => DimColor,
            _ => LockedColor,
        };
        var hasMarker = status is PurchaseStatus.Ok or PurchaseStatus.Locked;
        // Fixed-size cells: node names stay 1x whatever the text size (the details panel below shows them big)
        canvas.TextFixed(Fit(def.Name, def.Short, r.W - 6 - (hasMarker ? 5 : 0), fixedSize: true), r.X + 3, r.Y + 3, textColor);

        var mx = r.X + r.W - 6;
        if (game.IsPaint(def))
        {
            // Paint: a swatch of its colour; worn: a green square
            canvas.FillRect(r.X + 3, r.Y + 10, Math.Min(24, r.W - 6), 2, def.ColorValue);
            if (game.IsWorn(def))
                canvas.FillRect(mx - 1, r.Y + 4, 4, 4, GoColor);
        }
        else if (def.MaxLevel * 5 > r.W - 6)
        {
            // Too many levels for pips (masteries): a bar
            var bar = r.W - 6;
            canvas.FillRect(r.X + 3, r.Y + 10, bar, 2, PanelColor);
            canvas.FillRect(r.X + 3, r.Y + 10, bar * level / def.MaxLevel, 2, branch.ColorValue);
        }
        else
            // Level pips, filled in the branch colour
            for (var i = 0; i < def.MaxLevel; i++)
            {
                var px = r.X + 3 + i * 5;
                if (i < level)
                    canvas.FillRect(px, r.Y + 10, 4, 2, branch.ColorValue);
                else
                    canvas.FillRect(px, r.Y + 10, 4, 2, PanelColor);
            }
        // Affordable now: a green plus; locked: a small padlock
        if (status == PurchaseStatus.Ok)
            canvas.TextFixed("+", mx - 1, r.Y + 3, GoColor);
        else if (status == PurchaseStatus.Locked)
        {
            canvas.Rect(mx - 1, r.Y + 5, 5, 4, LockedColor);
            canvas.Rect(mx, r.Y + 3, 3, 3, LockedColor);
        }
    }

    // The details text above the Buy button: name, 2 description lines, 2 preview lines, cost (and a requirement)
    private static bool DetailsFit(PocketSpaceGame game, WorkshopLayout l, UpgradeDef def)
    {
        var line = PixelFont.LineHeight();
        var maxChars = Math.Max(10, PixelFont.CharsFitting(l.Width - 12));
        var desc = Math.Min(2, WrapText(def.Desc, maxChars).Count());
        var preview = Math.Min(2, Pack(Preview(game, def), maxChars).Count());
        var h = PixelFont.Height(2) + 9 + desc * line + 2 + preview * line + 2 + line + 2 + PixelFont.Height();
        return l.DetailY + 5 + h <= (game.ShowWorkshopButton ? l.Buy.Y : l.DetailBottom) - 2;
    }

    private static void DrawDetails(PocketSpaceGame game, Canvas canvas, WorkshopLayout l, UpgradeDef def)
    {
        var tree = game.TreeOf(def);
        var paint = game.IsPaint(def);
        var owned = game.Upgrades[def.Id] > 0;
        var branch = tree.Branches[Math.Clamp(def.BranchIndex, 0, tree.Branches.Count - 1)];
        var level = Math.Min(game.Upgrades[def.Id], def.MaxLevel);
        var status = game.WorkshopStatus(def);
        int x = l.Left,
            w = l.Width,
            y = l.DetailY;
        canvas.FillRect(x, y, w, l.DetailBottom - y, Panel);
        canvas.Rect(x, y, w, l.DetailBottom - y, game.DeniedFlash > 0f ? WarningColor : PanelColor);

        var levelText = paint ? (game.IsWorn(def) ? "WORN" : owned ? "OWNED" : "") : $"LV {level}/{def.MaxLevel}";
        var nameRoom = w - 16 - PixelFont.Measure(levelText);
        var nameScale = PixelFont.Measure(def.Name, 2) <= nameRoom ? 2 : 1;
        var nameH = PixelFont.Height(2);
        canvas.Text(def.Name, x + 6, y + 5 + (nameH - PixelFont.Height(nameScale)) / 2, paint ? def.ColorValue : branch.ColorValue, nameScale);
        canvas.Text(levelText, x + w - 6 - PixelFont.Measure(levelText), y + 5 + (nameH - PixelFont.Height()) / 2,
            level >= def.MaxLevel ? HighlightColor : TextColor);
        y += nameH + 9;

        var lineH = PixelFont.LineHeight();
        var maxChars = Math.Max(10, PixelFont.CharsFitting(w - 12));
        string description = def.Desc;
        if (def.Id == Facilities.Lab)
        {
            int gate = (int)MathF.Ceiling(game.Config.LevelUp.EvolutionTime);
            description = $"Max weapon + support. Evolution cards from {gate / 60}:{gate % 60:00}. Adds one Hold slot.";
        }
        foreach (var line in WrapText(description, maxChars).Take(2))
        {
            canvas.Text(line, x + 6, y, TextColor);
            y += lineH;
        }
        y += 2;

        if (status != PurchaseStatus.Maxed)
        {
            foreach (var line in Pack(Preview(game, def), maxChars).Take(2))
            {
                canvas.Text(line, x + 6, y, HighlightColor);
                y += lineH;
            }
            y += 2;

            // Cost in each resource's colour; short ones in red with what you have
            var cost = UpgradeRules.NextCost(tree, def, game.Upgrades);
            var resources = game.Config.Resources.Resources;
            var cx = x + 6;
            canvas.Text("COST", cx, y, DimColor);
            cx += PixelFont.Measure("COST") + 6;
            for (var i = 0; i < cost.Length && i < resources.Count; i++)
            {
                if (cost[i] <= 0)
                    continue;
                var have = game.Bank.Amounts[i];
                var text = have >= cost[i] ? $"{cost[i]} {resources[i].Name}" : $"{cost[i]} {resources[i].Name} ({have})";
                canvas.FillRect(cx, y + (PixelFont.Height() - 3) / 2, 3, 3, resources[i].ColorValue);
                canvas.Text(text, cx + 5, y, have >= cost[i] ? resources[i].ColorValue : WarningColor);
                cx += 5 + PixelFont.Measure(text) + 8;
            }
            y += lineH + 2;
        }
        else
        {
            canvas.Text(Facilities.Interactive(def.Id) ? ScreenRenderer.ConfirmPrompt(game, "OPEN") :
                paint ? (game.IsWorn(def) ? "PRESS TO TAKE IT OFF" : "PRESS TO WEAR IT") : "FULLY UPGRADED", x + 6, y, HighlightColor);
            y += lineH + 2;
        }
        if (tree.Facility is { } facility && game.Upgrades[facility.Id] == 0)
            canvas.Text($"BUILD {facility.Name} ON THE HOLD TAB", x + 6, y, WarningColor);
        else if (status == PurchaseStatus.Locked && tree.Find(def.Prereq) is { } prereq && game.Upgrades[prereq.Id] < def.PrereqLevel)
            canvas.Text($"REQUIRES {prereq.Name} LV {def.PrereqLevel}", x + 6, y, WarningColor);
        else if (status == PurchaseStatus.Locked && tree.RequiresMaxed != null)
            canvas.Text("REQUIRES EVERY UPGRADE ON THIS SHIP MAXED", x + 6, y, WarningColor);

        if (!game.ShowWorkshopButton)
            return;

        // Hold-to-buy button: fills while held
        var buy = l.Buy;
        var bought = game.BoughtFlash > 0f;
        var ready = status == PurchaseStatus.Ok;
        canvas.FillRect(buy.X, buy.Y, buy.W, buy.H, Background);
        if (ready && game.BuyProgress > 0f)
            canvas.FillRect(buy.X + 1, buy.Y + 1, (int)((buy.W - 2) * game.BuyProgress), buy.H - 2, Scale(GoColor, 0.45f));
        var frame = bought ? HighlightColor : game.DeniedFlash > 0f ? WarningColor : ready || (paint && owned) ? GoColor : PanelColor;
        canvas.Rect(buy.X, buy.Y, buy.W, buy.H, frame);
        var label = bought ? "BOUGHT!"
            : status switch
            {
                PurchaseStatus.Ok => game.ActiveDevice switch
                {
                    InputDevice.Gamepad => $"HOLD {game.PadLabels.Confirm} TO BUY",
                    _ => "HOLD SPACE TO BUY",
                },
                PurchaseStatus.TooExpensive => "NEED MORE ORE",
                PurchaseStatus.Locked => "LOCKED",
                _ when Facilities.Interactive(def.Id) => "OPEN",
                _ when paint => game.IsWorn(def) ? "TAKE IT OFF" : "WEAR IT",
                _ => "MAXED",
            };
        var labelColor = bought ? HighlightColor : ready ? TextColor : status == PurchaseStatus.Maxed ? HighlightColor : DimColor;
        CenterText(canvas, label, buy.X + 2, buy.W - 4, buy.Y + (buy.H - PixelFont.Height()) / 2, labelColor);
    }

    /// <summary>Preview the next level using the same stats as flight.</summary>
    public static List<string> Preview(PocketSpaceGame game, UpgradeDef def)
    {
        var config = game.Config;
        if (Facilities.Interactive(def.Id))
            return ["PERMANENT HOLD SERVICE"];
        if (config.Hold.Contains(def))
            return [$"HOLD SLOTS {game.Bank.Modules.HoldSlots}>{game.Bank.Modules.HoldSlots + 1}"];
        var owned = game.OwnedPermanent().ToList();
        var level = game.Upgrades[def.Id];
        var next = owned.Where(o => o.Def != def).Append((Def: def, Level: level + 1)).ToList();
        var before = ShipStats.Build(config.Ship, owned.Select(o => ((IEffectSource)o.Def, o.Level)));
        var after = ShipStats.Build(config.Ship, next.Select(o => ((IEffectSource)o.Def, o.Level)));
        var lines = new List<string>();
        foreach (var stat in Enum.GetValues<Stat>())
        {
            if (MathF.Abs(before[stat] - after[stat]) < 0.0001f)
                continue;
            if (stat is Stat.StartingCache or Stat.WeaponSlots or Stat.PassiveSlots or Stat.ModSlots)
                continue; // Cache explains its ranks in the description. Slots depend on the available weapons.
            CardRoller.AddStatDelta(lines, stat, before, after, config.Ship);
        }
        var current = before.DraftSlots(config);
        var nextSlots = after.DraftSlots(config);
        if (current.Weapons != nextSlots.Weapons)
            lines.Add($"WEAPON SLOTS {current.Weapons}>{nextSlots.Weapons}");
        if (current.Passives != nextSlots.Passives)
            lines.Add($"SUPPORT SLOTS {current.Passives}>{nextSlots.Passives}");
        if (current.Mods != nextSlots.Mods)
            lines.Add($"MOD SLOTS {current.Mods}>{nextSlots.Mods}");
        return lines;
    }

    // ---------------------------------------------------------------- Stats panel

    public static void DrawStats(PocketSpaceGame game, Canvas canvas) =>
        PixelFont.WithSizeFitting(() => StatsHeight(game) <= canvas.Height - 4, () => DrawStatsPanel(game, canvas));

    // Title band, rows, the lifetime-ore heading and the close prompt (66 + rows x 9 at normal size)
    private static int StatsHeight(PocketSpaceGame game)
    {
        var rows = 8 + game.Config.Resources.Resources.Count;
        return PixelFont.Height(2) + 16 + rows * (PixelFont.LineHeight() + 1) + 2 * PixelFont.LineHeight() + 24;
    }

    private static void DrawStatsPanel(PocketSpaceGame game, Canvas canvas)
    {
        var bank = game.Bank;
        var resources = game.Config.Resources.Resources;
        var w = Math.Min(300 * PixelFont.Scaled(1), canvas.Width - 16);
        var rowH = PixelFont.LineHeight() + 1; // 9 at normal size
        var h = StatsHeight(game);
        var x = (canvas.Width - w) / 2;
        var y = Math.Max(Math.Min(18, Math.Max(2, canvas.Height - h - 2)), (canvas.Height - h) / 2);
        canvas.FillRect(x, y, w, h, Panel);
        canvas.Rect(x, y, w, h, HighlightColor);
        canvas.TextCentered("STATS", y + 7, HighlightColor, 2);
        y += PixelFont.Height(2) + 16;
        var labelX = x + 16;
        var valueX = x + w - 16;
        void Row(string label, string value, uint color)
        {
            canvas.Text(label, labelX, y, DimColor);
            canvas.Text(value, valueX - PixelFont.Measure(value), y, color);
            y += rowH;
        }
        var best = (int)bank.BestSeconds;
        Row("ROUNDS PLAYED", bank.RoundsPlayed.ToString(), TextColor);
        Row("SURVIVED TO THE END", bank.RoundsSurvived.ToString(), TextColor);
        Row("EARLY RETURNS", bank.RoundsReturned.ToString(), TextColor);
        Row("SHIPS LOST", bank.RoundsDied.ToString(), TextColor);
        Row("BEST LEVEL", bank.BestLevel.ToString(), TextColor);
        Row("BOSSES CRACKED", bank.MotherlodesCracked.ToString(), bank.MotherlodesCracked > 0 ? game.Config.Boss.ExposedColorValue : TextColor);
        Row("LONGEST ROUND", $"{best / 60}:{best % 60:00}", TextColor);
        // Rounds per wormhole sector, each count in its wormhole's colour (right-aligned like the other values)
        canvas.Text("RUNS BY RISK", labelX, y, DimColor);
        var sx = valueX;
        var sectors = game.Config.Difficulty.Wormholes;
        for (var i = sectors.Count - 1; i >= 0; i--)
        {
            var text = $"{sectors[i].Label[..Math.Min(4, sectors[i].Label.Length)]} {bank.RoundsBySector.GetValueOrDefault(sectors[i].Id)}";
            sx -= PixelFont.Measure(text);
            canvas.Text(text, sx, y, sectors[i].ColorValue);
            sx -= 8;
        }
        y += rowH;
        y += 4;
        canvas.Text("LIFETIME ORE BANKED", labelX, y, HighlightColor);
        y += rowH + 1;
        for (var i = 0; i < resources.Count && i < bank.LifetimeOre.Length; i++)
            Row(resources[i].Name, bank.LifetimeOre[i].ToString(), resources[i].ColorValue);
        y += 4;
        if ((int)(game.Time * 2f) % 2 == 0)
            canvas.TextCentered(ScreenRenderer.ConfirmPrompt(game, "CLOSE"), y, TextColor);
    }

    // ---------------------------------------------------------------- Settings panel

    private static void DrawClose(Canvas canvas, UiRect c)
    {
        canvas.Rect(c.X + 1, c.Y + 1, c.W - 2, c.H - 2, PanelColor);
        canvas.Line(c.X + 6, c.Y + 4, c.X + c.W - 7, c.Y + c.H - 5, TextColor);
        canvas.Line(c.X + c.W - 7, c.Y + 4, c.X + 6, c.Y + c.H - 5, TextColor);
    }

    // The panel box, title and scroll arrows around a row list; returns where the hint line goes
    private static int DrawListFrame(Canvas canvas, RowListLayout l, string title, bool touch)
    {
        var boxX = l.X - 8;
        var boxW = l.W + 16;
        var boxY = l.Top - l.HeaderH;
        var boxH = l.HeaderH + (l.Bottom - l.Top) + l.FooterH;
        canvas.FillRect(boxX, boxY, boxW, boxH, Panel);
        canvas.Rect(boxX, boxY, boxW, boxH, HighlightColor);
        var inset = touch ? l.Close.W + 6 : 0;
        CenterText(canvas, title, boxX + inset, boxW - 2 * inset, boxY + 7, HighlightColor, 2);
        if (touch)
            DrawClose(canvas, l.Close);
        // More rows above / below: small arrows at the box's right edge
        var ax = boxX + boxW - 10;
        if (l.ScrolledUp)
            for (var i = 0; i < 3; i++)
                canvas.FillRect(ax + 2 - i, l.Top - 7 + i, 1 + 2 * i, 1, HighlightColor);
        if (l.MoreBelow)
            for (var i = 0; i < 3; i++)
                canvas.FillRect(ax + 2 - i, l.Bottom + 6 - i, 1 + 2 * i, 1, HighlightColor);
        return l.Bottom + 6;
    }

    private static void DrawRowFrame(Canvas canvas, UiRect r, bool selected)
    {
        canvas.FillRect(r.X, r.Y, r.W, r.H, selected ? Background : Panel);
        canvas.Rect(r.X, r.Y, r.W, r.H, selected ? HighlightColor : PanelColor);
    }

    public static void DrawSettings(PocketSpaceGame game, Canvas canvas)
    {
        var audio = game.EffectiveAudio;
        var l = game.SettingsLayout;
        var rows = game.SettingsRows;
        var hintY = DrawListFrame(canvas, l, "SETTINGS", game.TouchUi);
        for (var i = 0; i < l.Count && i < rows.Count; i++)
        {
            if (!l.IsVisible(i))
                continue;
            var row = rows[i];
            var r = l.Row(i);
            var ty = RowListLayout.TextY(r);
            var selected = row == game.SettingsSelection;
            DrawRowFrame(canvas, r, selected);
            var color = selected ? TextColor : DimColor;
            var (label, value) = row switch
            {
                SettingsRow.Master => ("MASTER VOLUME", (float?)audio.Master),
                SettingsRow.Music => ("MUSIC VOLUME", audio.Music),
                SettingsRow.Sfx => ("EFFECTS VOLUME", audio.Sfx),
                SettingsRow.MusicMuted => ("MUSIC", null),
                SettingsRow.Crt => ("CRT FILTER", null),
                SettingsRow.FrameRate => ("FRAME RATE", null),
                SettingsRow.SecondScreen => ("SECOND SCREEN", null),
                SettingsRow.ShowFps => ("SHOW FPS", null),
                SettingsRow.Parallax => ("PARALLAX", null),
                SettingsRow.ScreenShake => ("SCREEN SHAKE", null),
                SettingsRow.ReduceFlashes => ("REDUCE FLASHES", null),
                SettingsRow.Haptics => ("HAPTICS", null),
                SettingsRow.Controls => ("CONTROLS", null),
                SettingsRow.AutoFire => ("BELT AUTO FIRE", null),
                SettingsRow.ControllerType => (Fit("CONTROLLER TYPE", "CONTROLLER", r.W - 20 - PixelFont.Measure("NINTENDO")), null),
                SettingsRow.Buttons => (Fit("CONTROLLER BUTTONS", "BUTTONS", r.W - 20 - PixelFont.Measure("CUSTOM >")), null),
                SettingsRow.TextSize => ("TEXT SIZE", null),
                SettingsRow.StickSize => ("STICK SIZE", null),
                SettingsRow.PlayArea => ("PLAY AREA", null),
                SettingsRow.ResetProgress => ("RESET PROGRESS", null),
                _ => ("BACK", null),
            };
            if (row is SettingsRow.Back or SettingsRow.ResetProgress)
            {
                CenterText(canvas, label, r.X, r.W, ty, row == SettingsRow.ResetProgress ? WarningColor : color);
                continue;
            }
            canvas.Text(label, r.X + 6, ty, color);
            var right = r.X + r.W - 6;
            if (value is { } v)
            {
                // < [bar] 49% >; the bar narrows (or goes) when big text leaves no room for it
                var pct = $"{MathF.Round(v * 100f)}%";
                var arrowW = PixelFont.Measure(">");
                canvas.Text(">", right - arrowW, ty, selected ? HighlightColor : PanelColor);
                canvas.Text(pct, right - arrowW - 5 - PixelFont.Measure(pct), ty, color);
                var pctLeft = right - arrowW - 11 - PixelFont.Measure("100%");
                var labelRight = r.X + 6 + PixelFont.Measure(label) + 6;
                var barW = Math.Min(Math.Min(60, r.W / 4), pctLeft - labelRight - arrowW - 4);
                if (barW >= 12)
                {
                    var barX = pctLeft - barW;
                    var barY = r.Y + (r.H - 3) / 2;
                    canvas.Text("<", barX - 4 - arrowW, ty, selected ? HighlightColor : PanelColor);
                    canvas.FillRect(barX, barY, barW, 3, PanelColor);
                    canvas.FillRect(barX, barY, (int)(barW * v), 3, selected ? HighlightColor : DimColor);
                }
            }
            else if (row == SettingsRow.Controls)
            {
                var text = game.Controls == ControlScheme.Directional ? "DIRECTIONAL" : "CLASSIC";
                canvas.Text(text, right - PixelFont.Measure(text), ty, HighlightColor);
            }
            else if (row == SettingsRow.FrameRate)
            {
                var text = FrameRateName(game.FrameRate);
                canvas.Text(text, right - PixelFont.Measure(text), ty, HighlightColor);
            }
            else if (row == SettingsRow.TextSize)
            {
                var text = TextSizeName(game.TextSize);
                canvas.Text(text, right - PixelFont.Measure(text), ty, HighlightColor);
            }
            else if (row == SettingsRow.PlayArea)
            {
                var text = game.PlayArea == PlayArea.Full ? "FULL" : $"{PlayMargins.Kept(game.PlayArea) * 100:0}%";
                canvas.Text(text, right - PixelFont.Measure(text), ty, HighlightColor);
            }
            else if (row == SettingsRow.StickSize)
            {
                var text = game.StickSize.ToString().ToUpperInvariant();
                canvas.Text(text, right - PixelFont.Measure(text), ty, HighlightColor);
            }
            else if (row == SettingsRow.ControllerType)
            {
                var text = game.ControllerType.ToString().ToUpperInvariant();
                canvas.Text(text, right - PixelFont.Measure(text), ty, HighlightColor);
            }
            else if (row == SettingsRow.Buttons)
            {
                var text = game.PadBindings.IsDefault ? ">" : "CUSTOM >";
                canvas.Text(text, right - PixelFont.Measure(text), ty, selected ? HighlightColor : DimColor);
            }
            else
            {
                var on = row switch
                {
                    SettingsRow.MusicMuted => !audio.MusicMuted,
                    SettingsRow.ShowFps => game.ShowFps,
                    SettingsRow.Parallax => game.Parallax,
                    SettingsRow.ScreenShake => game.ScreenShake,
                    SettingsRow.ReduceFlashes => game.ReduceFlashes,
                    SettingsRow.Haptics => game.Haptics,
                    SettingsRow.AutoFire => game.Settings.AutoFire == true,
                    SettingsRow.SecondScreen => game.SecondScreenEnabled,
                    _ => game.CrtActive,
                };
                var text = on ? "ON" : "OFF";
                canvas.Text(text, right - PixelFont.Measure(text), ty, on ? GoColor : WarningColor);
            }
        }
        var hint = game.TouchUi ? TouchListHint(l) : game.ActiveDevice == InputDevice.Gamepad
            ? $"UP-DOWN CHOOSE   LEFT-RIGHT CHANGE   {game.PadLabels.Back} BACK" : "UP-DOWN CHOOSE   LEFT-RIGHT CHANGE   ESC BACK";
        CenterText(canvas, hint, l.X, l.W, hintY, DimColor);
    }

    public static string FrameRateName(int fps) => fps == FrameRates.Max ? "MAX" : $"{fps} FPS";

    public static string TextSizeName(TextSize size) =>
        size switch
        {
            TextSize.Small => "SMALL",
            TextSize.Large => "LARGE",
            TextSize.ExtraLarge => "EXTRA LARGE",
            _ => "NORMAL",
        };

    // ---------------------------------------------------------------- controller buttons panel

    public static void DrawButtons(PocketSpaceGame game, Canvas canvas)
    {
        var l = game.ButtonsLayout;
        var hintY = DrawListFrame(canvas, l, "CONTROLLER BUTTONS", game.TouchUi);
        var pad = game.PadBindings;
        var blink = (int)(game.Time * 3f) % 2 == 0;
        for (var i = 0; i < l.Count; i++)
        {
            if (!l.IsVisible(i))
                continue;
            var row = (ButtonsRow)i;
            var r = l.Row(i);
            var ty = RowListLayout.TextY(r);
            var selected = row == game.ButtonsSelection;
            DrawRowFrame(canvas, r, selected);
            var color = selected ? TextColor : DimColor;
            var (label, action) = row switch
            {
                ButtonsRow.Thrust => ("THRUST", (PadAction?)PadAction.Thrust),
                ButtonsRow.Shoot => ("SHOOT", PadAction.Shoot),
                ButtonsRow.Leave => ("LEAVE EARLY (HOLD)", PadAction.Leave),
                ButtonsRow.Reset => ("RESET TO DEFAULTS", null),
                _ => ("BACK", null),
            };
            if (action is not { } a)
            {
                CenterText(canvas, label, r.X, r.W, ty, row == ButtonsRow.Reset && pad.IsDefault ? PanelColor : color);
                continue;
            }
            canvas.Text(label, r.X + 6, ty, color);
            var right = r.X + r.W - 6;
            string value;
            uint valueColor = HighlightColor;
            if (game.ListeningFor == a)
            {
                value = blink ? "PRESS A BUTTON" : "";
                valueColor = TextColor;
            }
            else
            {
                var b = pad[a];
                value = b == PadButton.None ? "STICK UP" : a == PadAction.Thrust ? $"STICK UP + {game.PadLabels[b]}" : game.PadLabels[b];
                if (selected)
                    value = $"< {value} >";
            }
            if (value.Length > 0)
            {
                // Keep clear of the label: shrink to fit the space right of it
                var room = right - (r.X + 6 + PixelFont.Measure(label) + 8);
                var px = PixelFont.FitPixels(value, 1, room);
                canvas.TextFixed(value, right - PixelFont.MeasurePixels(value, px), ty + (PixelFont.Height() - PixelFont.GlyphHeight * px) / 2, valueColor, px);
            }
        }
        string hint;
        if (game.RebindDenied > 0f)
            hint = "SHOOT AND LEAVE NEED A BUTTON";
        else if (game.ListeningFor != null)
            hint = $"PRESS THE NEW BUTTON   {game.PadLabels.Start} CANCELS   {(int)MathF.Ceiling(game.ListenRemaining)}";
        else if (game.TouchUi)
            hint = TouchListHint(l);
        else if (game.ActiveDevice == InputDevice.Gamepad)
            hint = $"{game.PadLabels.Confirm} REBIND   LEFT-RIGHT CHANGE   {game.PadLabels.Back} BACK";
        else
            hint = "LEFT-RIGHT CHANGE   ESC BACK";
        CenterText(canvas, hint, l.X, l.W, hintY, game.RebindDenied > 0f ? WarningColor : DimColor);
    }

    // ---------------------------------------------------------------- helpers

    private static string TouchListHint(RowListLayout l) =>
        l.ScrolledUp || l.MoreBelow ? "TAP A SIDE TO CHANGE   DRAG TO SCROLL" : "TAP LEFT-RIGHT SIDE TO CHANGE";

    /// <summary>The full name if it fits, else the short one, else the short one truncated.</summary>
    private static string Fit(string name, string shortName, int width, bool fixedSize = false)
    {
        int Measure(string text) => fixedSize ? PixelFont.MeasurePixels(text, 1) : PixelFont.Measure(text);
        if (Measure(name) <= width)
            return name;
        var s = string.IsNullOrEmpty(shortName) ? name : shortName;
        while (s.Length > 1 && Measure(s) > width)
            s = s[..^1];
        return s.TrimEnd();
    }

    /// <summary>Joins items with gaps into lines of at most maxChars (an item is never split).</summary>
    private static IEnumerable<string> Pack(IEnumerable<string> items, int maxChars)
    {
        var line = "";
        foreach (var item in items)
        {
            if (line.Length > 0 && line.Length + 3 + item.Length > maxChars)
            {
                yield return line;
                line = item;
            }
            else
                line = line.Length == 0 ? item : line + "   " + item;
        }
        if (line.Length > 0)
            yield return line;
    }

    internal static IEnumerable<string> WrapText(string text, int maxChars)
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
}
