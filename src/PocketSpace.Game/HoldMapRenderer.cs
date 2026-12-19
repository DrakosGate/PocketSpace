using static PocketSpace.Game.GameRenderer;
using static PocketSpace.Game.HoldMapLayout;

namespace PocketSpace.Game;

internal static partial class DockRenderer
{
    private static readonly uint Grid = Canvas.ParseHex("#111c2b");
    private static readonly uint Blueprint = Canvas.ParseHex("#516481");

    internal static void DrawHoldMap(PocketSpaceGame g, Canvas c)
    {
        var l = g.HoldMap;
        int top = l.Y - 3;
        c.FillRect(0, top, c.Width, c.Height - top, Background);
        var ship = g.MapHull;
        int cx = (int)ship.Base.X, cy = l.CentreY;
        // Registration marks move with the camera. The controls stay in screen space.
        float pitch = g.MapZoom * 17;
        for (int i = 0; i * pitch < l.W / 2; i++)
        for (int j = 0; j * pitch < cy - l.Top; j++)
        {
            int x = (int)MathF.Round(i * pitch), y = (int)MathF.Round(j * pitch);
            c.Plot(cx - x, cy - y, Blueprint);
            c.Plot(cx - x, cy + y, Blueprint);
            c.Plot(cx + x, cy - y, Blueprint);
            c.Plot(cx + x, cy + y, Blueprint);
        }
        c.FillRect(l.X, cy, l.W, 1, Grid);
        c.FillRect(cx, l.Top, 1, l.Bottom - l.Top, Grid);

        Label(c, new(l.X, l.Y, 70, 22), "THE HOLD", HighlightColor, 2);
        int slots = g.Bank.Modules.HoldSlots;
        Label(c, new(l.X + 71, l.Y, l.W - 135, 22), $"MODULE SLOTS  {slots}/{Modules.HoldSlots}", DimColor);
        var exit = l.Exit;
        Tile(c, exit, false, Blue);
        string back = g.TouchUi ? "<" : g.ActiveDevice == InputDevice.Gamepad ? g.PadLabels.Back : "ESC";
        Label(c, exit, $"{back}  UNDOCK", TextColor);

        ScreenRenderer.DrawMothership(g, c, ship, schematic: true);
        var next = g.NextFacility;
        for (int i = 0; i < Ports.Length; i++)
        {
            string id = Ports[i].Id;
            var def = g.Config.Hold.Find(id);
            bool built = def == null || g.Upgrades[id] > 0;
            bool selected = id == g.HoldSelection && (!built || !g.TouchUi || g.HoldPortTapped);
            bool ready = !built && g.WorkshopStatus(def!) == PurchaseStatus.Ok;
            uint ink = selected ? HighlightColor : built ? PortColor(g, def) : ready ? Green : DimColor;
            var box = l.Callout(i);
            var pin = Anchor(ship, i);
            int x = box.X + box.W / 2, y = i < Columns ? box.Y + box.H : box.Y;
            int px = (int)pin.X, py = (int)pin.Y;
            int elbow = (2 * y + py) / 3;
            uint wire = selected ? ink : Scale(ink, built ? 0.65f : 0.42f);
            c.Line(x, y, x, elbow, wire);
            c.Line(x, elbow, px, py, wire);
            c.FillRect(px - 2, py - 2, 5, 5, Background);
            c.Rect(px - 2, py - 2, 5, 5, ink);
            if (built)
                c.FillRect(px - 1, py - 1, 3, 3, ink);
            if (selected)
                c.Rect(px - 4, py - 4, 9, 9, Scale(ink, 0.7f + 0.25f * MathF.Sin(g.Time * 4)));

            c.FillRect(box.X, box.Y, box.W, box.H, selected ? Scale(ink, 0.15f) : Midnight);
            uint edge = selected || built ? ink : ready ? Green : PanelColor;
            c.Rect(box.X, box.Y, box.W, box.H, edge);
            if (selected && ready && g.BuyProgress > 0)
                c.FillRect(box.X, box.Y + box.H - 3, (int)(box.W * g.BuyProgress), 3, Green);

            string name = def?.Name ?? (id == Ships ? "SHIPS" : "MODULES");
            int split = name.IndexOf(' ');
            bool twoLines = box.H >= 34 && box.W < 54 && split > 0 && PixelFont.MeasurePixels(name[..split], 1) <= box.W - 4;
            int iconY = box.Y + (box.H - (twoLines ? 28 : 20)) / 2;
            if (next != null && def == next)
            {
                int badge = Math.Min(x - 10, box.X + box.W - 33);
                c.FillRect(badge, iconY, 20, 9, ready ? Green : HighlightColor);
                c.TextFixed("NEXT", badge + 3, iconY + 2, Midnight);
            }
            else if (id == Ships)
                DrawShipIcon(c, g.Config.Ship, new(x, iconY + 4), g.HullColor, 5, false);
            else
                DrawPortIcon(c, id, x, iconY, ink);
            if (!built)
            {
                int sx = box.X + box.W - 10, sy = box.Y + 4;
                if (ready)
                    c.TextFixed("+", sx, sy, Green);
                else
                {
                    c.Rect(sx, sy, 4, 4, Blueprint);
                    c.FillRect(sx - 1, sy + 3, 6, 4, Blueprint);
                }
            }
            uint text = built || selected ? TextColor : ink;
            if (twoLines)
            {
                Label(c, new(box.X, iconY + 11, box.W, 8), name[..split], text);
                Label(c, new(box.X, iconY + 19, box.W, 8), name[(split + 1)..], text);
            }
            else
            {
                if (def is { Short.Length: > 0 } && PixelFont.MeasurePixels(name, 1) > box.W - 4)
                    name = def.Short;
                Label(c, new(box.X, iconY + 10, box.W, 11), name, text);
            }
        }
        DrawPortDetails(g, c, l);
    }

    private static uint PortColor(PocketSpaceGame g, UpgradeDef? def) =>
        def == null ? Blue : g.Config.Hold.Branches[def.BranchIndex].ColorValue;

    // Nine by seven pixel silhouettes for each place on the ship.
    private static void DrawPortIcon(Canvas c, string id, int x, int y, uint color)
    {
        ReadOnlySpan<int> rows = id switch
        {
            Fittings => [0x054, 0x0fe, 0x183, 0x1bb, 0x183, 0x0fe, 0x054],
            Facilities.Reactor => [0x038, 0x044, 0x092, 0x1ff, 0x092, 0x044, 0x038],
            Facilities.Hangar => [0x038, 0x0c6, 0x101, 0x17d, 0x145, 0x145, 0x1c7],
            Facilities.Academy => [0x010, 0x07c, 0x1ff, 0x000, 0x0aa, 0x0aa, 0x1ff],
            Facilities.Lab => [0x003, 0x007, 0x00e, 0x05c, 0x038, 0x068, 0x0c0],
            Facilities.Livery => [0x022, 0x066, 0x0cc, 0x198, 0x132, 0x066, 0x0cc],
            Facilities.Exchange => [0x004, 0x1fe, 0x004, 0x000, 0x040, 0x0ff, 0x040],
            Facilities.Recovery => [0x038, 0x028, 0x0ee, 0x082, 0x0ee, 0x028, 0x038],
            Facilities.Yard => [0x005, 0x105, 0x0c7, 0x06c, 0x038, 0x06c, 0x0c6],
            Facilities.Office => [0x038, 0x054, 0x082, 0x1d7, 0x082, 0x054, 0x038],
            _ => [0x0fe, 0x082, 0x1c7, 0x0ee, 0x038, 0x010, 0x07c],
        };
        for (int row = 0; row < rows.Length; row++)
        for (int bit = 0; bit < 9; bit++)
            if ((rows[row] & (1 << bit)) != 0)
                c.Plot(x + 4 - bit, y + row, color);
    }

    private static void DrawPortDetails(PocketSpaceGame g, Canvas c, HoldMapLayout l)
    {
        var box = l.Details;
        var button = l.Action;
        string id = g.HoldSelection;
        var def = g.Config.Hold.Find(id);
        bool built = def == null || g.Upgrades[id] > 0;
        bool ready = built || g.WorkshopStatus(def!) == PurchaseStatus.Ok;
        uint tint = PortColor(g, def);
        c.FillRect(box.X, box.Y, box.W, box.H, Midnight);
        c.FillRect(box.X, box.Y, 2, box.H, tint);
        int x = box.X + 7, width = button.X - x - 4;
        string title = def?.Name ?? (id == Ships ? "SHIPS + UPGRADES" : "MODULES");
        string text = id switch
        {
            Ships => $"Change ship or upgrade {PocketSpaceGame.DisplayName(g.CurrentShip.Name)}.",
            Fittings => "Fit spare Modules to your Ship or The Hold.",
            Facilities.Exchange when built => g.Bank.Visitor is { } trader
                ? $"{trader.Name} is here. Open the Exchange to barter." : "No Trader docked. Check Ore values and reserves.",
            Facilities.Hangar when built => "Research Fleet upgrades for every Ship.",
            Facilities.Academy when built => $"Master {PocketSpaceGame.DisplayName(g.CurrentShip.Name)} after maxing its upgrades.",
            Facilities.Lab when built => $"View Evolution recipes for {PocketSpaceGame.DisplayName(g.CurrentShip.Name)}.",
            Facilities.Livery when built => "Choose paint for the hull, engine flames and trail.",
            _ => def!.Desc,
        };
        int size = Math.Min(2, PixelFont.FitPixels(title, 2, width));
        int body = box.H >= 60 && PixelFont.MeasurePixels(text, 2) <= width * 1.7f ? 2 : 1;
        var lines = MetaRenderer.WrapText(text, width / (4 * body)).ToArray();
        int y = box.Y + Math.Max(3, (box.H - size * 5 - 4 - lines.Length * (6 * body + 1)) / 2);
        PixelFont.DrawPixels(c, title, x, y, tint, size);
        y += 4 + size * 5;
        foreach (var line in lines)
        {
            PixelFont.DrawPixels(c, line, x, y, TextColor, body);
            y += body * 6 + 1;
        }

        uint ink = g.DeniedFlash > 0 ? WarningColor : ready ? Green : DimColor;
        Tile(c, button, true, ink);
        if (ready)
            c.FillRect(button.X, button.Y + button.H - 3, (int)(button.W * g.BuyProgress), 3, Green);
        if (!built)
        {
            DrawBuildButton(g, c, button, def!, ready, ink);
            return;
        }

        if (g.HoldPortTapped)
        {
            Label(c, button with { H = button.H / 2 }, g.TouchUi ? "Tap again" : "Click again", ink);
            Label(c, button with { Y = button.Y + button.H / 2 - 2, H = button.H / 2 }, "OPEN", ink, 2);
            return;
        }
        string open = g.TouchUi ? "SELECT" :
            g.ActiveDevice == InputDevice.Gamepad ? $"{g.PadLabels.Confirm}  OPEN" : "ENTER  OPEN";
        Label(c, button, open, ink, 2);
    }

    private static void DrawBuildButton(PocketSpaceGame g, Canvas c, UiRect button, UpgradeDef def, bool ready, uint ink)
    {
        // Stack the price under BUILD in portrait. Short screens fit both side by side.
        bool stack = button.H >= 54;
        var title = stack ? button with { H = button.H / 2 } : button with { W = button.W / 2 };
        var price = stack ? button with { Y = button.Y + title.H, H = button.H - title.H } :
            button with { X = button.X + title.W, W = button.W - title.W };
        Label(c, title with { H = title.H / 2 }, ready ? HoldPrompt(g) : "NEED ORE", ink);
        Label(c, title with { Y = title.Y + title.H / 2 - 2, H = title.H / 2 + 1 }, "BUILD", ink, 2);

        var costs = UpgradeRules.NextCost(g.Config.Hold, def, g.Upgrades);
        int rows = costs.Count(amount => amount > 0);
        if (rows == 0)
            return;
        int spacing = Math.Min(9, (price.H - 4) / rows);
        int x = price.X + (price.W - 49) / 2 - (stack ? 0 : 3);
        int y = price.Y + (price.H - 5 - (rows - 1) * spacing) / 2 - 1;
        for (int i = 0; i < costs.Length; i++)
        {
            if (costs[i] == 0)
                continue;
            var ore = g.Config.Resources.Resources[i];
            c.FillRect(x, y + 1, 3, 3, ore.ColorValue);
            c.TextFixed(ore.Name, x + 6, y, ore.ColorValue);
            string amount = costs[i].ToString();
            c.TextFixed(amount, x + 49 - PixelFont.MeasurePixels(amount, 1), y,
                g.Bank.Amounts[i] >= costs[i] ? TextColor : WarningColor);
            y += spacing;
        }
    }
}
