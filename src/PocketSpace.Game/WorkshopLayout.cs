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

    public UiRect Node(int branch, int row) =>
        new(Left + branch * ColumnWidth + 1, GridY + row * RowHeight, ColumnWidth - 2, CellHeight);

    public static WorkshopLayout For(int width, int height, int branches, int rows)
    {
        branches = Math.Max(1, branches);
        rows = Math.Max(1, rows);
        var contentWidth = Math.Min(width - 8, 480);
        var column = contentWidth / branches;
        contentWidth = column * branches;
        var spare = Math.Max(0, height - 270);
        var rowHeight = CellHeight + 2 + Math.Min(4, spare / 30);
        var top = 18 + spare / 6;
        var gridY = top + 25;
        var detailY = gridY + rows * rowHeight + 3;
        // The Buy button sits under the details text (about 78 px of it); spare height stays below the panel
        var buyY = Math.Min(height - 36, detailY + 80);
        var detailBottom = buyY + 23;
        var buyWidth = Math.Min(170, contentWidth - 8);
        return new WorkshopLayout
        {
            CanvasWidth = width,
            CanvasHeight = height,
            Left = (width - contentWidth) / 2,
            Width = contentWidth,
            ColumnWidth = column,
            TitleY = top + 2,
            HeaderY = top + 16,
            GridY = gridY,
            RowHeight = rowHeight,
            DetailY = detailY,
            DetailBottom = detailBottom,
            HintY = height - 10,
            Buy = new UiRect((width - buyWidth) / 2, buyY, buyWidth, 17),
            Close = new UiRect(width - 20, 0, 20, 16),
        };
    }
}
