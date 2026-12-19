using static PocketSpace.Game.GameRenderer;

namespace PocketSpace.Game;

internal static partial class DockRenderer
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
        var width = visitor.Name switch { "Rivet" => 9, "Kite" => 13, "Nomad" => 11, _ => 7 };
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
            if (visitor.Name == "Nomad")
                c.Line(sx, sy, x, y - 9, glow);
        }
        c.FillRect(x - 4, y - 5, 9, 11, PanelColor);
        c.Rect(x - 4, y - 5, 9, 11, tint);
        c.FillRect(x - 2, y - 8, 5, 5, TextColor);
        c.FillRect(x - 1, y - 7, 3, 2, Scale(tint, 0.6f));
        c.FillRect(x - 1, y - 2, 3, 6, tint);
        c.TextFixed("TRADER", x - PixelFont.MeasurePixels("TRADER", 1) / 2, y + 14, tint);
    }

    private const int Body = 1, Heading = 2;
    private static void Label(Canvas c, UiRect r, string text, uint ink, int size = Body)
    {
        int px = size == Heading && r.H >= 2 * PixelFont.GlyphHeight + 2 && PixelFont.MeasurePixels(text, Heading) <= r.W - 4 ? Heading : Body;
        PixelFont.DrawPixels(c, text, r.X + (r.W - PixelFont.MeasurePixels(text, px)) / 2,
            r.Y + (r.H - PixelFont.GlyphHeight * px) / 2, ink, px);
    }

    private static void Tile(Canvas c, UiRect r, bool selected, uint tint)
    {
        c.FillRect(r.X, r.Y, r.W, r.H, selected ? Scale(tint, 0.16f) : Midnight);
        if (selected)
            c.Rect(r.X, r.Y, r.W, r.H, tint);
    }

    private static void DrawClose(PocketSpaceGame g, Canvas c, UiRect close)
    {
        Tile(c, close, false, DimColor);
        Label(c, close, g.TouchUi ? "X" : g.ActiveDevice == InputDevice.Gamepad ? g.PadLabels.Back : "ESC", TextColor);
    }

    internal static void DrawMapBack(PocketSpaceGame g, Canvas c, UiRect button)
    {
        Tile(c, button, false, Blue);
        Label(c, button, g.ActiveDevice == InputDevice.Gamepad ? g.PadLabels.Back : "< MAP", Blue);
    }

    private static string HoldPrompt(PocketSpaceGame g) =>
        g.TouchUi ? "Hold" : g.ActiveDevice == InputDevice.Gamepad ? $"Hold {g.PadLabels.Confirm}" : "Hold Space";

    internal static void Draw(PocketSpaceGame g, Canvas c)
    {
        var l = g.Dock;
        c.Clear(Background);
        if (g.Panel == HubPanel.Facility)
        {
            DrawFacility(g, c);
            return;
        }
        if (g.Panel == HubPanel.Modules)
        {
            DrawModules(g, c, g.ModuleLayout);
            return;
        }
        var visitor = g.Bank.Visitor!;
        var tint = visitor.Color;
        Label(c, new(l.X, l.Y, l.Width - 24, 22), visitor.Name + " / Barter", tint, Heading);
        if (g.InBay)
            DrawMapBack(g, c, l.Close);
        else
            DrawClose(g, c, l.Close);
        DrawBarter(g, c, l, visitor);
    }

    private static void DrawBarter(PocketSpaceGame g, Canvas c, DockLayout l, TraderVisit v)
    {
        Label(c, l.Tab(0), "Give / Owned", TextColor);
        Label(c, l.Tab(1), "Take / Stock", v.Color);
        int third = l.Width / 3;
        for (int i = 0; i < 6; i++)
        {
            var r = l.Item(i);
            var ore = g.Config.Resources.Resources[i];
            Tile(c, r, g.DockRow == i, ore.ColorValue);
            Label(c, new(l.X + third, r.Y, l.Width - 2 * third, r.H),
                $"{PocketSpaceGame.DisplayName(ore.Name)} x{TraderVisit.Values[i]}", ore.ColorValue);
            for (int side = 0; side < 2; side++)
            {
                int x = side == 0 ? l.X : l.X + l.Width - third;
                var amount = side == 0 ? g.Give[i] : g.Take[i];
                var max = side == 0 ? g.Bank.Amounts[i] : v.Stock[i];
                bool full = side == 1 && g.Bank.Amounts[i] + amount >= g.Stats.BaseCapacity;
                var ink = amount > 0 ? (side == 0 ? HighlightColor : Green) : DimColor;
                Label(c, new(x, r.Y, 15, r.H), "-", amount > 0 ? ink : PanelColor, Heading);
                Label(c, new(x + 14, r.Y, third - 28, r.H), $"{amount}/{max}", ink);
                Label(c, new(x + third - 15, r.Y, 15, r.H), full ? "X" : "+",
                    amount >= max || full ? PanelColor : TextColor, Heading);
            }
        }
        var offer = l.Offer;
        if (v.ForSale is { } item)
        {
            var m = item.Definition;
            var color = Tint(item.Rarity);
            Tile(c, offer, g.RequestModule || g.DockRow == 6, color);
            var name = $"{(g.RequestModule ? "[X]" : "[ ]")} {m.Name}  {m.Price * 5 / 4}";
            int line = offer.H / 3;
            Label(c, offer with { Y = offer.Y + 1, H = line }, name, color);
            Label(c, offer with { Y = offer.Y + line, H = line },
                $"{item.Rarity} / {(m.ForHold ? "The Hold" : "Ship")} / {Slots(m)} / {(m.Unique ? "Unique" : "Stacks")}", color);
            Label(c, offer with { Y = offer.Y + 2 * line - 1, H = offer.H - 2 * line }, item.Benefit, TextColor);
        }
        else
            Label(c, offer, "Sold", DimColor);
        var given = TraderVisit.Value(g.Give);
        var price = v.Price(g.Take, g.RequestModule);
        var valid = price > 0 && given >= price;
        var over = valid && given > price;
        Label(c, new(l.X, offer.Y + offer.H, l.Width, 18), $"Offer {given}   Price {price}",
            valid ? (over ? HighlightColor : Green) : TextColor);
        var action = l.Action();
        Tile(c, action, valid, over ? HighlightColor : Green);
        if (valid && g.TradeProgress > 0)
            c.FillRect(action.X, action.Y, (int)(action.W * g.TradeProgress), action.H, Scale(Green, 0.4f));
        string hold = HoldPrompt(g);
        Label(c, action, over ? $"{hold} to overpay by {given - price}" : $"{hold} to Trade",
            valid ? TextColor : DimColor);
    }

    private static string Slots(ModuleDef m) => m.Slots == 1 ? "1 Slot" : $"{m.Slots} Slots";
}
