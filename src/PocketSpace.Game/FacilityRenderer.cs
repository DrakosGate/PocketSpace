using static PocketSpace.Game.GameRenderer;

namespace PocketSpace.Game;

internal static partial class DockRenderer
{
    private static void DrawFacility(PocketSpaceGame g, Canvas c)
    {
        var l = g.FacilityLayout;
        var title = g.Config.Hold.Find(g.FacilityId)!.Name;
        Label(c, new(l.X, l.Y, l.W - 24, 22), title, HighlightColor, Heading);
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
        Label(c, l.Category, g.FacilityCategories[g.FacilityCategory], Blue);
        if (g.FacilityCategories.Length > 1)
            foreach (int step in new[] { -1, 1 })
            {
                var button = l.Arrow(step);
                Tile(c, button, false, Blue);
                Label(c, button, step < 0 ? "<" : ">", Blue, Heading);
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
                Label(c, page, direction < 0 ? "<" : ">", Blue);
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
        Label(c, action, HoldPrompt(g) + " to " + entry.Action, ink);
    }

    private static void DrawExchange(PocketSpaceGame g, Canvas c, FacilityLayout l)
    {
        var schedule = g.Bank.Hold.Traders;
        int beacon = (int)g.Stats[Stat.TraderChance];
        int selected = g.FacilityRow, oreIndex = g.FacilityCategory;
        double interval = g.Config.Difficulty.TraderRotationSeconds;
        int left = (int)Math.Ceiling(interval - schedule.Seconds);
        var timer = l.Category;
        Tile(c, timer, false, Blue);
        string due = schedule.NomadDue ? "Nomad arrives" : "Next draw";
        Label(c, timer, $"{due} after {left / 60}:{left % 60:00} more in The Belt", TextColor);
        c.FillRect(timer.X, timer.Y + timer.H - 2, (int)(timer.W * schedule.Seconds / interval), 2, Blue);

        for (int i = 0; i < 3; i++)
        {
            var row = l.Trader(i);
            uint ink = i switch { 0 => HighlightColor, 1 => Green, _ => Violet };
            Tile(c, row, selected == i, ink);
            c.FillRect(row.X, row.Y, 3, row.H, ink);
            string items = i switch
            {
                0 => "Hull Brace / Ore Locker",
                1 => "Vector Vanes / Freight Rig",
                _ => "Distress Beacon / Star Forge"
            };
            int side = row.W / 4;
            Label(c, row with { W = side }, TraderSchedule.Names[i], ink);
            Label(c, row with { X = row.X + side, W = row.W - side * 2 }, items, TextColor);
            Label(c, row with { X = row.X + row.W - side, W = side }, $"{schedule.Percent(i, beacon):0.##}%", ink);
        }

        var berth = l.Trader(3);
        if (g.Bank.Visitor is { } visitor)
        {
            Tile(c, berth, selected == 3, visitor.Color);
            Label(c, berth, $"{visitor.Name} docked    BARTER >", visitor.Color);
        }
        else
            Label(c, berth, "Dock empty    /    Nomad visits by bounty", DimColor);

        var first = l.Ore(0);
        Label(c, new(l.X, first.Y - 18, l.W, 16),
            $"Regular draw   /   Empty {schedule.Percent(3, beacon):0.##}%   /   Offers {schedule.Offers}/{TraderSchedule.MaxOffers}", TextColor);
        for (int i = 0; i < 6; i++)
        {
            var box = l.Ore(i);
            var ore = g.Config.Resources.Resources[i];
            Tile(c, box, selected < 3 && oreIndex == i, ore.ColorValue);
            Label(c, box with { H = 13 }, ore.Name, ore.ColorValue);
            Label(c, box with { Y = box.Y + 12, H = 10 }, $"{g.Bank.Amounts[i]} held", TextColor);
            Label(c, box with { Y = box.Y + 22, H = 11 }, $"Cost {TraderSchedule.Cost(i)}", DimColor);
        }

        string hint = g.TouchUi ? "Choose a Trader and Ore" : "Up/down Trader    Left/right Ore";
        if (schedule.NomadDue)
            hint = "Offers apply after Nomad";
        Label(c, new(l.X, l.Action.Y - 22, l.W, 21), hint, DimColor);
        string action;
        uint color = Green;
        if (selected == 3)
            action = $"Barter with {g.Bank.Visitor!.Name}";
        else if (schedule.Offers >= TraderSchedule.MaxOffers)
        {
            color = DimColor;
            action = "Offer limit reached for this draw";
        }
        else
        {
            int cost = TraderSchedule.Cost(oreIndex);
            bool enough = g.Bank.Amounts[oreIndex] >= cost;
            if (!enough)
                color = DimColor;
            string payment = $"{cost} {g.Config.Resources.Resources[oreIndex].Name}";
            string verb = enough ? $"{HoldPrompt(g)} to offer" : "Need";
            action = $"{verb} {payment}    {TraderSchedule.Names[selected]} > {schedule.Percent(selected, beacon, selected):0.##}%";
        }
        Tile(c, l.Action, true, color);
        Label(c, l.Action, action, color);
        c.FillRect(l.Action.X, l.Action.Y + l.Action.H - 3, (int)(l.Action.W * g.FacilityProgress), 3, Green);
    }

    private static void DrawRecipes(PocketSpaceGame g, Canvas c, FacilityLayout l)
    {
        int gate = (int)MathF.Ceiling(g.Config.LevelUp.EvolutionTime);
        Label(c, l.Category, $"{g.CurrentShip.Name}  /  Evolutions from {gate / 60}:{gate % 60:00}", Blue);
        var recipes = MetaRenderer.EvolutionRecipes(g.Config).ToArray();
        int pitch = (l.H - 78) / Math.Max(1, recipes.Length);
        for (int i = 0; i < recipes.Length; i++)
        {
            var row = new UiRect(l.X, l.Y + 50 + pitch * i, l.W, pitch - 2);
            Tile(c, row, false, Blue);
            var recipe = recipes[i];
            if (row.H >= 25 && PixelFont.MeasurePixels(recipe.Text, 2) > row.W - 4)
            {
                Label(c, row with { H = row.H / 2 }, recipe.Ingredients, TextColor);
                Label(c, row with { Y = row.Y + row.H / 2, H = row.H / 2 }, recipe.Result, recipe.Color);
            }
            else
                Label(c, row, recipe.Text, recipe.Color);
        }
        Label(c, l.Action, "Max both the Weapon and Support. Follow the listed path.", DimColor);
    }
}
