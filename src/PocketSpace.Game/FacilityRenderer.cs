using static PocketSpace.Game.GameRenderer;

namespace PocketSpace.Game;

internal static partial class DockRenderer
{
    private static void DrawFacility(PocketSpaceGame g, Canvas c)
    {
        var l = g.FacilityLayout;
        var title = g.Config.Hold.Find(g.FacilityId)!.Name;
        Label(c, new(l.X, l.Y, l.W - 24, 22), title, HighlightColor, 2);
        DrawMapBack(g, c, l.Close);
        if (g.FacilityId == Facilities.Exchange)
        {
            DrawExchange(g, c, l);
            return;
        }
        if (g.FacilityId == Facilities.Lab)
        {
            DrawRecipes(g, c, l);
            return;
        }
        Label(c, l.Category, g.FacilityCategories[g.FacilityCategory], Blue, 2);
        if (g.FacilityCategories.Length > 1)
            foreach (int step in new[] { -1, 1 })
            {
                var button = l.Arrow(step);
                Tile(c, button, false, Blue);
                Label(c, button, step < 0 ? "<" : ">", Blue, 2);
            }

        if (g.FacilityEntries.Count == 0)
        {
            string empty = g.FacilityId switch
            {
                Facilities.Yard => "No spare modules",
                Facilities.Recovery => "No equipment to recover",
                _ => "No discoveries yet"
            };
            Label(c, l.Row(0), empty, DimColor);
        }
        int start = g.FacilityPage * l.Rows;
        for (int j = 0; j < l.Rows && start + j < g.FacilityEntries.Count; j++)
        {
            var e = g.FacilityEntries[start + j];
            var row = l.Row(j);
            var tint = e.Active ? Green : e.Module is { } part ? Tint(part.Rarity) : Blue;
            Tile(c, row, start + j == g.FacilityRow, tint);
            if (e.Module is { } item)
                DrawChip(c, new(row.X + 3, row.Y + 3, 17, 17), item, false);
            else if (e.Ship is { } ship)
                DrawShipIcon(c, ship.Handling, new(row.X + 12, row.Y + 11), tint, wrap: false);
            else if (e.Active)
                c.FillRect(row.X + 4, row.Y + 4, 3, row.H - 8, tint);
            Label(c, new(row.X + 21, row.Y, row.W - 24, row.H), e.Active ? e.Label + "  /  ACTIVE" : e.Label, tint);
        }

        var pager = l.Page(-1);
        if (g.FacilityPages > 1)
        {
            foreach (int direction in new[] { -1, 1 })
            {
                var page = l.Page(direction);
                Tile(c, page, false, Blue);
                Label(c, page, direction < 0 ? "<" : ">", Blue, 2);
            }
        }
        string notice = g.FacilityNotice;
        if (notice == "" && g.FacilityPages > 1)
            notice = $"{g.FacilityPage + 1} / {g.FacilityPages}";
        Label(c, new(l.X + pager.W, pager.Y, l.W - 2 * pager.W, pager.H), notice, Green);
        if (g.FacilityEntries.Count == 0)
            return;
        var entry = g.FacilityEntries[g.FacilityRow];
        var details = l.Details;
        Tile(c, details, false, DimColor);
        Label(c, new(details.X, details.Y + 2, details.W, 17), entry.Info, TextColor);
        var line = entry.Detail;
        int width = details.W - 8;
        int split = line.Length;
        while (split > 0 && PixelFont.MeasurePixels(line[..split], 1) > width)
            split--;
        if (split < line.Length && line.LastIndexOf(' ', split) is var space && space > 0)
            split = space;
        Label(c, new(details.X, details.Y + 19, details.W, 14), line[..split], HighlightColor);
        if (split < line.Length)
            Label(c, new(details.X, details.Y + 33, details.W, 14), line[split..].Trim(), HighlightColor);
        if (entry.Action == "")
            return;
        var action = l.Action;
        uint ink = g.FacilityId == Facilities.Yard && g.FacilityCategory == 0 ? WarningColor : Green;
        Tile(c, action, true, ink);
        c.FillRect(action.X, action.Y + action.H - 4, (int)(action.W * g.FacilityProgress), 4, ink);
        Label(c, action, HoldPrompt(g) + " to " + entry.Action, ink, 2);
    }

    // With a visitor the Exchange opens the live barter screen instead.
    private static void DrawExchange(PocketSpaceGame g, Canvas c, FacilityLayout l)
    {
        Label(c, l.Category, "No Trader docked", DimColor, 2);
        var values = TraderVisit.Values;
        int width = l.W / 3, pitch = (l.H - 104) / values.Count;
        for (int column = 0; column < 3; column++)
            Label(c, new(l.X + column * width, l.Y + 49, width, 16), column switch
            {
                0 => "ORE",
                1 => "IN THE HOLD",
                _ => "VALUE EACH",
            }, DimColor);
        for (int i = 0; i < values.Count; i++)
        {
            var ore = g.Config.Resources.Resources[i];
            var row = new UiRect(l.X, l.Y + 66 + pitch * i, l.W, pitch - 2);
            Tile(c, row, false, ore.ColorValue);
            c.FillRect(row.X, row.Y, 2, row.H, ore.ColorValue);
            Label(c, row with { W = width }, ore.Name, ore.ColorValue, 2);
            Label(c, row with { X = l.X + width, W = width }, g.Bank.Amounts[i].ToString(), TextColor, 2);
            Label(c, row with { X = l.X + 2 * width, W = width }, values[i].ToString(), HighlightColor, 2);
        }
        Label(c, l.Action, "A Trader may visit after your next run.", Blue, 2);
    }

    private static void DrawRecipes(PocketSpaceGame g, Canvas c, FacilityLayout l)
    {
        int gate = (int)MathF.Ceiling(g.Config.LevelUp.EvolutionTime);
        Label(c, l.Category, $"{g.CurrentShip.Name}  /  Evolutions from {gate / 60}:{gate % 60:00}", Blue, 2);
        var recipes = MetaRenderer.EvolutionRecipes(g.Config).ToArray();
        int pitch = (l.H - 78) / Math.Max(1, recipes.Length);
        for (int i = 0; i < recipes.Length; i++)
        {
            var row = new UiRect(l.X, l.Y + 50 + pitch * i, l.W, pitch - 2);
            Tile(c, row, false, Blue);
            var recipe = recipes[i];
            if (row.H >= 25 && PixelFont.MeasurePixels(recipe.Text, 2) > row.W - 4)
            {
                Label(c, row with { H = row.H / 2 }, recipe.Ingredients, TextColor, 2);
                Label(c, row with { Y = row.Y + row.H / 2, H = row.H / 2 }, recipe.Result, recipe.Color, 2);
            }
            else
                Label(c, row, recipe.Text, recipe.Color, 2);
        }
        Label(c, l.Action, "Max both the Weapon and Support. Follow the listed path.", DimColor);
    }
}
