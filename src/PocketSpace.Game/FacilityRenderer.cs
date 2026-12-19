using static PocketSpace.Game.GameRenderer;

namespace PocketSpace.Game;

internal static partial class DockRenderer
{
    private static void DrawFacility(PocketSpaceGame g, Canvas c)
    {
        var l = g.FacilityLayout;
        var tabs = g.FacilityTabs;
        var title = g.Config.Hold.Find(g.FacilityId)!.Name;
        Label(c, new(l.X, l.Y, l.W - 24, 22), title, HighlightColor, 2);
        DrawClose(g, c, l.Close);
        for (int i = 0; i < tabs.Length; i++)
        {
            var tab = l.Tab(i, tabs.Length);
            Tile(c, tab, i == g.FacilityTab, Blue);
            Label(c, tab, tabs[i], i == g.FacilityTab ? Blue : TextColor);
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
        uint ink = g.FacilityId == Facilities.Yard && g.FacilityTab == 0 ? WarningColor : Green;
        Tile(c, action, true, ink);
        c.FillRect(action.X, action.Y + action.H - 4, (int)(action.W * g.FacilityProgress), 4, ink);
        Label(c, action, HoldPrompt(g) + " to " + entry.Action, ink, 2);
    }
}
