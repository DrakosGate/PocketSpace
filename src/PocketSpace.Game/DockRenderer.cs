using static PocketSpace.Game.GameRenderer;

namespace PocketSpace.Game;

internal static class DockRenderer
{
    private static readonly uint Common = Canvas.ParseHex("#c1cee5");
    private static readonly uint Green = Canvas.ParseHex("#61e6ad");
    private static readonly uint Blue = Canvas.ParseHex("#64caff");
    private static readonly uint Violet = Canvas.ParseHex("#cc9bff");
    private static readonly uint Midnight = Canvas.ParseHex("#0e1222");

    internal static uint Tint(ModuleRarity rarity) => rarity switch
    {
        ModuleRarity.Common => Common,
        ModuleRarity.Uncommon => Green,
        ModuleRarity.Rare => Blue,
        ModuleRarity.Epic => Violet,
        _ => HighlightColor
    };

    internal static void DrawTrader(PocketSpaceGame g, Canvas c, TraderVisit visitor)
    {
        int x = (int)g.TraderPosition.X, y = (int)g.TraderPosition.Y;
        var tint = visitor.Color;
        var width = visitor.Name switch { "Rivet" => 9, "Kite" => 13, _ => 7 };
        var glow = Scale(tint, 0.7f + 0.25f * MathF.Sin(g.Time * 4));
        c.FillRect(x - width, y - 1, width * 2 + 1, 4, DimColor);
        for (var side = -1; side <= 1; side += 2)
        {
            int sx = x + side * width;
            int sy = visitor.Name == "Kite" ? y + 1 : y - 4;
            c.FillRect(sx - 2, sy + 7, 5, 4, Scale(glow, 0.35f));
            c.FillRect(sx - 1, sy + 7, 3, 3, glow);
            c.FillRect(sx - 2, sy, 5, 8, PanelColor);
            c.Rect(sx - 2, sy, 5, 8, tint);
            c.FillRect(sx - 2, sy + 3, 5, 1, tint);
            if (visitor.Name == "Vesper")
                c.FillRect(sx, sy - 5, 1, 6, glow);
        }
        c.FillRect(x - 4, y - 5, 9, 11, PanelColor);
        c.Rect(x - 4, y - 5, 9, 11, tint);
        c.FillRect(x - 2, y - 8, 5, 5, TextColor);
        c.FillRect(x - 1, y - 7, 3, 2, Scale(tint, 0.6f));
        c.FillRect(x - 1, y - 2, 3, 6, tint);
        c.TextFixed("TRADER", x - PixelFont.MeasurePixels("TRADER", 1) / 2, y + 14, tint);
    }

    private static void Label(Canvas c, UiRect r, string text, uint ink, int size = 1)
    {
        int px = Math.Min(PixelFont.FitPixels(text, size, r.W - 4), Math.Max(1, (r.H - 2) / PixelFont.GlyphHeight));
        PixelFont.DrawPixels(c, text, r.X + (r.W - PixelFont.MeasurePixels(text, px)) / 2,
            r.Y + (r.H - PixelFont.GlyphHeight * px) / 2, ink, px);
    }

    private static void Tile(Canvas c, UiRect r, bool selected, uint tint)
    {
        c.FillRect(r.X, r.Y, r.W, r.H, selected ? Scale(tint, 0.16f) : Midnight);
        if (selected)
            c.Rect(r.X, r.Y, r.W, r.H, tint);
    }

    internal static void Draw(PocketSpaceGame g, Canvas c)
    {
        var l = g.Dock;
        var visitor = g.Panel == HubPanel.Trader ? g.Bank.Visitor : null;
        var tint = visitor?.Color ?? HighlightColor;
        c.Clear(Background);
        Label(c, new(l.X, l.Y, l.Width - 24, 22), visitor == null ? "Modules" : visitor.Name + " / Barter", tint, 2);
        Tile(c, l.Close, false, tint);
        Label(c, l.Close, "X", TextColor, 2);
        if (visitor != null)
            DrawBarter(g, c, l, visitor);
        else
            DrawModules(g, c, l);
    }

    private static void DrawBarter(PocketSpaceGame g, Canvas c, DockLayout l, TraderVisit v)
    {
        Label(c, l.Tab(0), "Give / Owned", TextColor, 2);
        Label(c, l.Tab(1), "Take / Stock", v.Color, 2);
        int third = l.Width / 3;
        for (int i = 0; i < 6; i++)
        {
            var r = l.Item(i);
            var ore = g.Config.Resources.Resources[i];
            Tile(c, r, g.DockRow == i, ore.ColorValue);
            Label(c, new(l.X + third, r.Y, l.Width - 2 * third, r.H),
                $"{PocketSpaceGame.DisplayName(ore.Name)} x{TraderVisit.Values[i]}", ore.ColorValue, 2);
            for (int side = 0; side < 2; side++)
            {
                int x = side == 0 ? l.X : l.X + l.Width - third;
                var amount = side == 0 ? g.Give[i] : g.Take[i];
                var max = side == 0 ? g.Bank.Amounts[i] : v.Stock[i];
                bool full = side == 1 && g.Bank.Amounts[i] + amount >= g.Stats.BaseCapacity;
                var ink = amount > 0 ? (side == 0 ? HighlightColor : Green) : DimColor;
                Label(c, new(x, r.Y, 15, r.H), "-", amount > 0 ? ink : PanelColor, 2);
                Label(c, new(x + 14, r.Y, third - 28, r.H), $"{amount}/{max}", ink, 2);
                Label(c, new(x + third - 15, r.Y, 15, r.H), full ? "X" : "+",
                    amount >= max || full ? PanelColor : TextColor, 2);
            }
        }
        var offer = l.Offer;
        if (v.ForSale is { } m)
        {
            var color = Tint(m.Rarity);
            Tile(c, offer, g.RequestModule || g.DockRow == 6, color);
            var name = $"{(g.RequestModule ? "[X]" : "[ ]")} {m.Name}  {m.Price * 5 / 4}";
            int line = offer.H / 3;
            Label(c, offer with { Y = offer.Y + 1, H = line }, name, color, 2);
            Label(c, offer with { Y = offer.Y + line, H = line },
                $"{m.Rarity} / {(m.ForHold ? "The Hold" : "Ship")} / {Slots(m)} / {(m.Unique ? "Unique" : "Stacks")}", color);
            Label(c, offer with { Y = offer.Y + 2 * line - 1, H = offer.H - 2 * line }, m.Benefit, TextColor, 2);
        }
        else
            Label(c, offer, "Sold", DimColor);
        var given = TraderVisit.Value(g.Give);
        var price = v.Price(g.Take, g.RequestModule);
        var valid = price > 0 && given >= price;
        var over = valid && given > price;
        Label(c, new(l.X, offer.Y + offer.H, l.Width, 18), $"Offer {given}   Price {price}",
            valid ? (over ? HighlightColor : Green) : TextColor, 2);
        var action = l.Action();
        Tile(c, action, valid, over ? HighlightColor : Green);
        if (valid && g.TradeProgress > 0)
            c.FillRect(action.X, action.Y, (int)(action.W * g.TradeProgress), action.H, Scale(Green, 0.4f));
        string hold = g.TouchUi ? "Hold" : "Hold Fire";
        Label(c, action, over ? $"{hold} to overpay by {given - price}" : $"{hold} to Trade",
            valid ? TextColor : DimColor, 2);
    }

    private static string Slots(ModuleDef m) => m.Slots == 1 ? "1 Slot" : $"{m.Slots} Slots";

    private static void DrawModules(PocketSpaceGame g, Canvas c, DockLayout l)
    {
        var inv = g.Bank.Modules;
        for (int side = 0; side < 2; side++)
        {
            bool home = side == 1;
            var tab = l.Tab(side);
            Tile(c, tab, home == g.FittingHold, HighlightColor);
            var target = home ? Modules.Hold : g.CurrentShip.Id;
            var name = home ? "The Hold" : PocketSpaceGame.DisplayName(g.CurrentShip.Name);
            Label(c, tab, $"{name} {inv.Used(target)}/{(home ? Modules.HoldSlots : Modules.ShipSlots(target))}",
                home == g.FittingHold ? HighlightColor : DimColor, 2);
        }
        for (int i = 0; i < 6; i++)
        {
            var m = g.Fitting(i);
            var r = l.Item(i);
            var count = inv.Installed(g.Rack, m.Id);
            var spare = inv.Spare(m.Id);
            var ink = Tint(m.Rarity);
            Tile(c, r, g.DockRow == i, ink);
            Label(c, r with { W = r.W / 2 }, m.Name, ink, 2);
            Label(c, r with { X = r.X + r.W / 2, W = r.W / 2 }, count + spare > 0
                ? $"{spare} spare {count} fitted" : m.Source, count > 0 ? Green : DimColor, 2);
        }
        var selected = g.Fitting(g.DockRow);
        var offer = l.Offer;
        var rarity = Tint(selected.Rarity);
        Label(c, offer with { H = offer.H / 2 }, selected.Benefit, TextColor, 2);
        Label(c, offer with { Y = offer.Y + offer.H / 2, H = offer.H / 2 },
            $"{selected.Rarity} / {Slots(selected)} / {(selected.Unique ? "Unique" : "Stacks")}", rarity, 2);
        var detail = selected.Id == Modules.Beacon
            ? "Vesper / Defeat Violet Elite for a Boss loot reroll" : $"Source / {selected.Source}";
        Label(c, new(l.X, offer.Y + offer.H, l.Width, 18), detail, DimColor, 2);
        for (int side = 0; side < 2; side++)
        {
            var action = l.Action(side);
            bool enabled = side == 0 ? inv.CanFit(g.Rack, selected) : inv.Installed(g.Rack, selected.Id) > 0;
            Tile(c, action, g.DockColumn == side, enabled ? Green : DimColor);
            Label(c, action, side == 0 ? "Fit" : "Remove", enabled ? Green : DimColor, 2);
        }
    }
}
