using System.Numerics;
using static PocketSpace.Game.GameRenderer;

namespace PocketSpace.Game;

internal static partial class DockRenderer
{
    private static void DrawModules(PocketSpaceGame g, Canvas c, ModuleLayout l)
    {
        Tile(c, l.SwitchRack, g.SwitchingRack, Blue);
        Label(c, l.SwitchRack, g.HoldModules ? "< SHIP" : "HOLD >", Blue);
        Label(c, new(l.X + 66, l.Y, l.Width - 93, 22), g.HoldModules ? "HOLD MODULES" : "SHIP MODULES", HighlightColor, Heading);
        DrawMapBack(g, c, l.Close);
        DrawRack(g, c, l, g.HoldModules);

        var header = l.Inventory;
        int count = g.ModuleCount;
        var pages = g.ModulePages;
        Label(c, header with { W = Math.Min(142, l.Width - 96) }, $"INVENTORY  {count}", TextColor);
        if (pages > 1)
        {
            for (int step = -1; step <= 1; step += 2)
            {
                var button = l.PageButton(step);
                Tile(c, button, false, DimColor);
                Label(c, button, step < 0 ? "<" : ">", TextColor, Heading);
            }
            Label(c, new(header.X + header.W - 68, header.Y, 42, header.H), $"{g.ModulePage + 1}/{pages}", DimColor);
        }
        else if (count > 0)
            Label(c, new(header.X + header.W - 95, header.Y, 95, header.H), "By rarity", DimColor);

        if (count == 0)
        {
            var empty = new UiRect(l.X, header.Y + header.H, l.Width, l.Details.Y - header.Y - header.H - 4);
            if (!g.IsFitted)
                empty = empty with { H = l.Action.Y + l.Action.H - empty.Y };
            Tile(c, empty, false, DimColor);
            if (g.IsFitted)
                Label(c, empty, "No spare modules", DimColor);
            else
            {
                int y = empty.Y + empty.H / 2;
                Label(c, new(empty.X, y - 30, empty.W, 21), "No modules yet", TextColor);
                Label(c, new(empty.X, y, empty.W, 15), g.Upgrades[Facilities.Exchange] > 0 ?
                    "Trade with visitors or bring" : "Repair the Exchange or bring", DimColor);
                Label(c, new(empty.X, y + 15, empty.W, 15), "Boss salvage back to The Hold.", DimColor);
            }
        }
        else
        {
            int start = g.ModulePage * l.PageSize;
            for (int i = 0; i < l.PageSize; i++)
            {
                var cell = l.Cell(i);
                if (start + i < count)
                    DrawChip(c, cell, g.ModuleSpare(start + i), g.SpareIndex == start + i);
                else
                    c.Rect(cell.X, cell.Y, cell.W, cell.H, Midnight);
            }
        }
        DrawModuleDetails(g, c, l);
        if (g.DragPosition is { } p && g.SelectedModule is { } drag &&
            (g.IsFitted || !l.Cell(g.SpareIndex % l.PageSize).Contains(p)))
        {
            if (g.IsFitted)
            {
                var area = l.DropArea;
                c.Rect(area.X, area.Y, area.W, area.H, area.Contains(p) ? Green : HighlightColor);
                Tile(c, l.Action, true, Green);
                Label(c, l.Action, "Drop in Inventory to remove", Green);
            }
            int size = l.SlotSize;
            DrawChip(c, new((int)p.X - size / 2, (int)p.Y - size / 2, size, size), drag, true);
        }
    }

    private static void DrawRack(PocketSpaceGame g, Canvas c, ModuleLayout l, bool hold)
    {
        var r = l.Rack;
        var inv = g.Bank.Modules;
        var target = g.ModuleTarget(hold);
        var name = hold ? "The Hold" : PocketSpaceGame.DisplayName(g.CurrentShip.Name);
        int slots = hold ? l.HoldSlots : l.ShipSlots;
        var tint = hold ? HighlightColor : Blue;
        var selected = g.SelectedModule;
        c.FillRect(r.X, r.Y, r.W, r.H, Scale(tint, 0.065f));
        c.FillRect(r.X, r.Y, r.W, 17, Scale(tint, 0.15f));
        var caption = hold ? name : $"{name} / {Modules.Specialty(target)}";
        Label(c, r with { H = 17 }, $"{caption}  {inv.Used(target)}/{slots}", tint);

        int cx = r.X + r.W / 2, cy = r.Y + (r.H + 17) / 2;
        int space = r.W / 2 - l.SlotSize - 8;
        for (int i = 0; i < slots; i++)
        {
            var slot = l.Slot(hold, i);
            int x = slot.X + slot.W / 2, y = slot.Y + slot.H / 2;
            int joint = cx + Math.Sign(x - cx) * space * 2 / 3;
            c.Line(x, y, joint, y, PanelColor);
            c.Line(joint, y, cx, cy, PanelColor);
        }
        if (hold)
        {
            int width = Math.Max(12, (int)((space - 5) * g.HoldScale));
            ScreenRenderer.DrawMothership(g, c, new(new(cx + 3, cy), [], new(width, Math.Clamp(width / 3, 6, 15))));
        }
        else
        {
            var ship = g.Config.Ship;
            float k = Math.Min(space - 2, (r.H - 25) / 2) / ship.Extent;
            foreach (var (a, b) in ship.Segments)
                DrawSegment(c, new(cx, cy), 0, a * k, b * k, g.HullColor, wrap: false);
            foreach (var nozzle in ship.Nozzles)
            {
                var p = new Vector2(cx, cy) + nozzle * k;
                c.Line(p.X, p.Y + 1, p.X, p.Y + 4, g.EngineFlameColor);
            }
        }

        for (int i = 0; i < slots; i++)
        {
            var slot = l.Slot(hold, i);
            bool special = !hold && i == slots - 1;
            if (inv.At(target, i) is { } fitted)
                DrawChip(c, slot, fitted.Item, g.Selected(fitted), i != fitted.FirstSlot);
            else
            {
                bool ready = !g.IsFitted && selected != null && inv.CanFit(target, selected.Definition, i);
                var ink = ready ? Green : PanelColor;
                Tile(c, slot, false, ink);
                c.Rect(slot.X, slot.Y, slot.W, slot.H, ink);
                Label(c, slot, "+", ready ? Green : DimColor, Heading);
            }
            if (special)
            {
                c.Rect(slot.X - 1, slot.Y - 1, slot.W + 2, slot.H + 2, HighlightColor);
                c.FillRect(slot.X + slot.W - 5, slot.Y, 5, 3, HighlightColor);
            }
        }
    }

    private static void DrawModuleDetails(PocketSpaceGame g, Canvas c, ModuleLayout l)
    {
        var r = l.Details;
        if (g.SelectedModule is not { } item)
            return;
        var def = item.Definition;
        var inv = g.Bank.Modules;
        bool hold = g.HoldModules;
        string target = g.ModuleTarget(hold);
        string name = hold ? "The Hold" : PocketSpaceGame.DisplayName(g.CurrentShip.Name);
        var tint = Tint(item.Rarity);
        c.FillRect(r.X, r.Y, r.W, r.H, Scale(tint, 0.09f));
        c.FillRect(r.X, r.Y, 2, r.H, tint);
        int line = r.H / 4;
        string title = $"{def.Name}  /  {item.Rarity}";
        Label(c, r with { H = line + 1 }, item.Corrupted ? "CORRUPTED  " + title : title, item.Corrupted ? WarningColor : tint);
        Label(c, r with { Y = r.Y + line + 1, H = line + 1 }, item.Benefit, TextColor);
        Label(c, r with { Y = r.Y + 2 * line + 2, H = line },
            $"{name} / {Slots(def)} / {(def.Unique ? "Unique" : "Stacks")} / {def.Source}", Common);
        var (min, max) = def.Range(item.Rarity);
        string note = item.Amount == 0 ? "Original fitting" : $"Range {def.Number(min)} - {def.Number(max)}";
        if (item.Id == Modules.Beacon)
            note += "  /  Elite kill rerolls empty Boss loot";
        if (item.Id == "diadem")
            note += "  /  Support if all Weapons fit";
        if (item.Id == "focus")
            note += $"  /  -{item.FocusPenalty} points per extra Weapon, min 0";
        if (item.Id == "drones")
            note += $"  /  {item.IronDrones} drones collect loose Iron";
        if (item.Id == "trade")
            note += "  /  Can turn an empty visit into Rivet";
        if (item.Id == "supply")
            note += "  /  Applies on next arrival";
        if (item.Id is "trade" or "supply" && g.Upgrades[Facilities.Exchange] == 0)
            note = $"Range {def.Number(min)} - {def.Number(max)}  /  Repair the Exchange";
        if (item.Id == "plating")
            note += "  /  Boss contact stays lethal";
        if (item.Id == "escape")
            note += "  /  Vulnerable during charge";
        note = item.Id switch
        {
            "box" => "Saves highest rarities first / Box consumed",
            "stand" => "Active below 25% Hull",
            "salvage" => $"+1 Plate / {Modules.PlateCost(item.Amount / 100f)} Iron per repair after 6s safe",
            "horizon" => "Shots lose speed and damage in flight",
            "gravity" => "Captures up to 3 rocks for orbital strikes",
            "broadside" => "Copies forward weapons to both sides",
            _ => note
        };
        if (item.Corrupted)
            note = "Drawback active while fitted";
        Label(c, r with { Y = r.Y + 3 * line + 1, H = r.H - 3 * line - 1 }, note, DimColor);

        bool enabled = g.IsFitted || inv.CanFit(target, def);
        string action = g.IsFitted ? $"Remove from {name}" :
            item.Id == "drones" && inv.Installed("carrier", "drones") > 0 ? "Fitted to Carrier" :
            item.Id == "drones" && inv.Installed(Modules.Hold, "drones") > 0 ? "Fitted to The Hold" :
            enabled ? $"Fit to {name}" : def.Unique && inv.Installed(target, def.Id) > 0 ?
                "Already fitted" : def.ForHold && def.Slots > inv.HoldSlots ? $"Expand The Hold to {def.Slots} slots" :
                $"Needs {def.Slots} free {(def.Slots == 1 ? "slot" : "slots")}";
        var color = !enabled ? DimColor : g.IsFitted ? HighlightColor : Green;
        Tile(c, l.Action, enabled, color);
        if (enabled && !g.TouchUi)
            action = (g.ActiveDevice == InputDevice.Gamepad ? $"{g.PadLabels.Confirm}  " : "ENTER  ") + action;
        Label(c, l.Action, action, color);
    }

    // A 7x7 pictogram, socket cost and actual roll stay legible even on the compact screen.
    private static void DrawChip(Canvas c, UiRect r, ModuleRoll item, bool selected, bool linked = false)
    {
        var color = Tint(item.Rarity);
        c.FillRect(r.X, r.Y, r.W, r.H, Scale(color, selected ? 0.27f : 0.08f));
        c.Rect(r.X, r.Y, r.W, r.H, color);
        if (selected)
            c.Rect(r.X + 1, r.Y + 1, r.W - 2, r.H - 2, FlashColor);
        if (linked)
        {
            int x = r.X + r.W / 2, y = r.Y + r.H / 2;
            c.Rect(x - 7, y - 3, 7, 7, color);
            c.Rect(x + 1, y - 3, 7, 7, color);
            c.Line(x - 3, y, x + 3, y, color);
            return;
        }
        ReadOnlySpan<byte> icon = item.Id switch
        {
            "bulkhead" => [0x7F,0x49,0x49,0x7F,0x49,0x49,0x7F],
            "vanes" => [0x01,0x07,0x1E,0x79,0x67,0x1E,0x78],
            Modules.Beacon => [0x22,0x49,0x55,0x49,0x2A,0x08,0x1C],
            "shell" => [0x3E,0x7F,0x7F,0x7F,0x3E,0x1C,0x08],
            "jaw" => [0x22,0x77,0x77,0x22,0x22,0x77,0x77],
            "focus" => [0x08,0x3E,0x22,0x6B,0x22,0x3E,0x08],
            "rapid" => [0x08,0x1C,0x3E,0x08,0x1C,0x3E,0x08],
            "bore" => [0x1C,0x3E,0x77,0x63,0x77,0x3E,0x1C],
            "evasion" => [0x01,0x12,0x34,0x68,0x34,0x12,0x01],
            "plating" => [0x41,0x63,0x36,0x1C,0x7F,0x00,0x7F],
            "drones" => [0x08,0x1C,0x08,0x00,0x22,0x77,0x22],
            "trade" => [0x22,0x49,0x49,0x22,0x08,0x1C,0x3E],
            "supply" => [0x1C,0x14,0x1C,0x00,0x77,0x55,0x77],
            "escape" => [0x1C,0x22,0x49,0x5D,0x49,0x08,0x08],
            "box" => [0x3E,0x41,0x5D,0x55,0x5D,0x41,0x3E],
            "glass" => [0x1C,0x22,0x4A,0x14,0x29,0x12,0x0C],
            "broadside" => [0x08,0x1C,0x2A,0x7F,0x2A,0x08,0x1C],
            "kinetic" => [0x12,0x09,0x3F,0x7E,0x3F,0x09,0x12],
            "gravity" => [0x0C,0x32,0x41,0x5D,0x41,0x26,0x18],
            "stand" => [0x36,0x49,0x41,0x7F,0x22,0x14,0x08],
            "salvage" => [0x3E,0x49,0x49,0x7F,0x2A,0x1C,0x08],
            "horizon" => [0x1C,0x22,0x4D,0x7F,0x59,0x22,0x1C],
            "prospector" => [0x49,0x2A,0x08,0x3E,0x63,0x36,0x1C],
            "diadem" => [0x08,0x49,0x5D,0x77,0x3E,0x00,0x3E],
            "locker" => [0x7F,0x63,0x55,0x49,0x55,0x63,0x7F],
            "freight" => [0x1C,0x14,0x7F,0x55,0x7F,0x55,0x7F],
            "foundry" => [0x08,0x2A,0x1C,0x77,0x1C,0x2A,0x08],
            "vein" => [0x0E,0x13,0x21,0x49,0x42,0x64,0x38],
            "relay" => [0x44,0x66,0x33,0x19,0x33,0x66,0x44],
            "court" => [0x3C,0x42,0x01,0x07,0x41,0x22,0x1C],
            _ => []
        };
        if (item.Corrupted)
            c.Line(r.X + r.W - 7, r.Y + 1, r.X + r.W - 2, r.Y + 6, WarningColor);
        var value = item.Amount > 0 ? item.Definition.Number(item.Power) : "+1";
        int labelWidth = PixelFont.MeasurePixels(value, 1);
        bool showValue = r.H >= 19 && labelWidth <= r.W - 3;
        int scale = Math.Clamp((r.H - (showValue ? 10 : 4)) / 7, 1, 3);
        int x0 = r.X + (r.W - 7 * scale) / 2, y0 = r.Y + (r.H - (showValue ? 6 : 0) - 7 * scale) / 2;
        for (int y = 0; y < icon.Length; y++)
        for (int x = 0; x < 7; x++)
            if ((icon[y] & (64 >> x)) != 0)
                c.FillRect(x0 + x * scale, y0 + y * scale, scale, scale, y < 2 ? Lerp(color, FlashColor, 0.5f) : color);
        if (x0 >= r.X + 5)
            for (int i = 0; i < item.Definition.Slots; i++)
                c.FillRect(r.X + 2, r.Y + 3 + 3 * i, 2, 2, color);
        if (showValue)
            c.TextFixed(value, r.X + (r.W - labelWidth) / 2, r.Y + r.H - 8, TextColor);
    }
}
