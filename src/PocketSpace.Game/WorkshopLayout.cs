namespace PocketSpace.Game;

/// <summary>
/// Where the Workshop's pieces sit for a canvas size (shared by the renderer and touch hit-testing). One column per
/// branch, one cell per node, then a details panel with the hold-to-buy button. Fits 270-px-high canvases from
/// 360 to 600+ wide; taller canvases get more breathing room.
/// </summary>
public sealed class WorkshopLayout
{
    public const int CellHeight = 15;

    public int CanvasWidth { get; private init; }
    public int CanvasHeight { get; private init; }

    /// <summary>The safe area and strip bottom it was laid out for (a change re-lays it out).</summary>
    public (SafeInsets Safe, int StripBottom) Frame { get; private init; }
    public int Left { get; private init; }
    public int Width { get; private init; }
    public int ColumnWidth { get; private init; }
    public int TitleY { get; private init; }
    public int HeaderY { get; private init; }
    public int GridY { get; private init; }
    public int RowHeight { get; private init; }
    public int DetailY { get; private init; }
    public int DetailBottom { get; private init; }
    public int HintY { get; private init; }
    public UiRect Buy { get; private init; }

    /// <summary>Touch close button (where the pause button usually is).</summary>
    public UiRect Close { get; private init; }

    /// <summary>The ship picker on the title line (right): the ship flown, with previous / next arrows at its ends.</summary>
    public UiRect Ship { get; private init; }
    public UiRect ShipPrev => new(Ship.X, Ship.Y, ArrowWidth, Ship.H);
    public UiRect ShipNext => new(Ship.X + Ship.W - ArrowWidth, Ship.Y, ArrowWidth, Ship.H);
    public const int ArrowWidth = 16;

    /// <summary>The page tabs, a line under the title (one per page, left to right).</summary>
    public int Tabs { get; private init; }
    public int TabY { get; private init; }
    public int TabWidth { get; private init; }
    public UiRect Tab(int index) => new(Left + index * TabWidth, TabY, TabWidth - 2, 11);

    public UiRect Node(int branch, int row) =>
        new(Left + branch * ColumnWidth + 1, GridY + row * RowHeight, ColumnWidth - 2, CellHeight);

    /// <param name="safe">Safe-area insets: everything but the full-screen backdrop stays inside them.</param>
    /// <param name="stripBottom">The first row below the hub's inventory strip (16 with no safe area or touch UI).</param>
    public static WorkshopLayout For(int width, int height, int branches, int rows, SafeInsets safe = default, int stripBottom = 16, int tabs = 1)
    {
        var canvasWidth = width;
        var canvasHeight = height;
        width -= safe.Left + safe.Right;
        height -= stripBottom - 16 + safe.Bottom; // the layout below is measured from a 16 px strip
        var dx = safe.Left;
        var dy = stripBottom - 16;
        branches = Math.Max(1, branches);
        rows = Math.Max(1, rows);
        var contentWidth = Math.Min(width - 8, 480);
        var column = contentWidth / branches;
        contentWidth = column * branches;
        var spare = Math.Max(0, height - 270);
        var rowHeight = CellHeight + 2 + Math.Min(4, spare / 30);
        var top = 18 + spare / 6;
        var tabRoom = tabs > 1 ? 12 : 0; // the page tabs' line
        var gridY = top + 25 + tabRoom;
        var detailY = gridY + rows * rowHeight + 3;
        // The Buy button sits under the details text (about 78 px of it); spare height stays below the panel
        var buyY = Math.Min(height - 36, detailY + 80);
        var detailBottom = buyY + 23;
        var buyWidth = Math.Min(170, contentWidth - 8);
        var shipWidth = Math.Clamp(contentWidth - 104, 90, 150);
        var left = dx + (width - contentWidth) / 2;
        return new WorkshopLayout
        {
            CanvasWidth = canvasWidth,
            CanvasHeight = canvasHeight,
            Frame = (safe, stripBottom),
            Left = left,
            Width = contentWidth,
            ColumnWidth = column,
            TitleY = dy + top + 2,
            HeaderY = dy + top + 16 + tabRoom,
            Tabs = tabs,
            TabY = dy + top + 16,
            TabWidth = Math.Min(84, contentWidth / Math.Max(1, tabs)),
            GridY = dy + gridY,
            RowHeight = rowHeight,
            DetailY = dy + detailY,
            DetailBottom = dy + detailBottom,
            HintY = dy + height - 10,
            Buy = new UiRect(dx + (width - buyWidth) / 2, dy + buyY, buyWidth, 17),
            // Where the pause button is, inside the strip
            Close = new UiRect(canvasWidth - 20 - safe.Right, Math.Max(safe.Top, stripBottom - 19), 18, 16),
            Ship = new UiRect(left + contentWidth - shipWidth, dy + top - 2, shipWidth, 17),
        };
    }
}
