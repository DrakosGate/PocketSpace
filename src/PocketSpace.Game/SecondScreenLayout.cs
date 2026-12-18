namespace PocketSpace.Game;

/// <summary>
/// Where the second screen's round HUD goes (split mode, e.g. the AYN Thor's 1240x1080 lower screen as a 310x270
/// canvas): a header (level, clock, XP bar, lives, sector), the cargo hold in a grid, the loadout (weapons and
/// passives side by side, mods below) and, at the bottom, the boss bar. Everything scales with the text size; when
/// the loadout can't fit with names it drops to an icon grid.
/// </summary>
public readonly record struct SecondScreenLayout(
    int Width,
    int Height,
    int Pad,
    int HeaderY,
    int XpBarY,
    int StatusY,
    int CargoTitleY,
    int CargoY,
    int CargoColumns,
    int CargoRowH,
    int LoadoutTitleY,
    int LoadoutY,
    int ItemH,
    bool ItemNames,
    int ModsY,
    int BossY,
    int Bottom
)
{
    public const int XpBarH = 4;
    public const int IconBox = 12; // the framed 10 px icon

    /// <summary>Width of one cargo column.</summary>
    public int CargoColumnW => (Width - 2 * Pad) / Math.Max(1, CargoColumns);

    /// <summary>Weapons go in the left half of the loadout, passives in the right.</summary>
    public int LoadoutColumnW => (Width - 2 * Pad - 6) / 2;

    /// <summary>Rect of a cargo entry (row-major over <see cref="CargoColumns"/>).</summary>
    public UiRect Cargo(int index) =>
        new(Pad + index % CargoColumns * CargoColumnW, CargoY + index / CargoColumns * CargoRowH, CargoColumnW, CargoRowH);

    /// <summary>
    /// Rect of a loadout entry: column 0 = weapons, 1 = passives, one per row with its name; without names, an icon
    /// grid filling the column.
    /// </summary>
    public UiRect Item(int column, int index)
    {
        var x0 = Pad + column * (LoadoutColumnW + 6);
        if (ItemNames)
            return new UiRect(x0, LoadoutY + index * ItemH, LoadoutColumnW, ItemH);
        var perRow = Math.Max(1, LoadoutColumnW / (IconBox + 3));
        return new UiRect(x0 + index % perRow * (IconBox + 3), LoadoutY + index / perRow * ItemH, IconBox + 3, ItemH);
    }

    /// <summary>Rect of a mod entry in the row under the loadout.</summary>
    public UiRect Mod(int index, int count)
    {
        var w = (Width - 2 * Pad) / Math.Max(1, count);
        return new UiRect(Pad + index * w, ModsY, w, ItemH);
    }

    public static SecondScreenLayout For(int width, int height, int resources, int weapons, int passives, bool hasMods, bool boss)
    {
        var line = PixelFont.LineHeight();
        var pad = Math.Max(6, Math.Min(width, height) / 30);
        var headerY = pad;
        // Header: "LV n" (2x) on the left and the clock (3x) on the right, the XP bar under them, then lives
        var xpBarY = headerY + Math.Max(PixelFont.Height(3), PixelFont.Height(2)) + 4;
        var livesY = xpBarY + XpBarH + 4; // top of the lives / sector row (12 high or a text line)
        var y = livesY + Math.Max(12, line) + 5; // + the separator
        var cargoTitleY = y;
        var cargoColumns = width - 2 * pad >= 3 * PixelFont.Measure("COPPER 9999") + 24 ? 3 : 2;
        var cargoRowH = line + 2;
        var cargoY = cargoTitleY + line + 2;
        var cargoRows = (Math.Max(1, resources) + cargoColumns - 1) / cargoColumns;
        y = cargoY + cargoRows * cargoRowH + 5;
        var loadoutTitleY = y;
        var loadoutY = loadoutTitleY + line + 3;
        var bottom = height - pad;
        var bossY = boss ? bottom - BossFor() : bottom;
        var itemH = Math.Max(IconBox + 3, line + 4);
        var rows = Math.Max(1, Math.Max(weapons, passives));
        var modsH = hasMods ? itemH + 2 : 0;
        // Names need a row per item; otherwise an icon grid
        var names = loadoutY + rows * itemH + modsH <= bossY;
        var probe = new SecondScreenLayout(width, height, pad, headerY, xpBarY, livesY, cargoTitleY, cargoY, cargoColumns, cargoRowH,
            loadoutTitleY, loadoutY, itemH, names, 0, bossY, bottom);
        var used = names ? rows : Math.Max(Rows(probe, weapons), Rows(probe, passives));
        var modsY = loadoutY + Math.Max(1, used) * itemH + 2;
        return probe with { ModsY = modsY };

        static int BossFor() => PixelFont.Height() + 3 + 5 + 3 + 4 + PixelFont.LineHeight();
        static int Rows(SecondScreenLayout l, int count)
        {
            var perRow = Math.Max(1, l.LoadoutColumnW / (IconBox + 3));
            return (count + perRow - 1) / perRow;
        }
    }
}
