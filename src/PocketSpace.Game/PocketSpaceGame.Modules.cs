using System.Numerics;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

// The same rectangles drive touch, keyboard focus and rendering on either display.
public readonly record struct ModuleLayout(int X, int Y, int Width, int Height, int ShipSlots, int HoldSlots)
{
    public UiRect Close => new(X + Width - 24, Y, 24, 22);
    public UiRect Rack(bool hold) => new(X + (hold ? (Width + 4) / 2 : 0), Y + 24,
        (Width - 4) / 2, Math.Clamp(Height / 3 - 9, 64, 124));
    public int SlotSize => Math.Min((Rack(false).H - 24) / 2, (Rack(false).W - 12) / 4);
    public UiRect Slot(bool hold, int i)
    {
        var r = Rack(hold);
        int slots = hold ? HoldSlots : ShipSlots;
        int size = slots > 4 ? Math.Min(SlotSize, (r.H - 24) / 3) : SlotSize;
        int x = i % 2 == 0 ? r.X + 5 : r.X + r.W - size - 5;
        int rows = (slots + 1 - i % 2) / 2;
        int y = r.Y + 17 + (r.H - 17 - size) / 2;
        y += (2 * (i / 2) - (rows - 1)) * (size + 3) / 2;
        return new(x, y, size, size);
    }

    public UiRect Inventory => new(X, Rack(false).Y + Rack(false).H, Width, 23);
    public UiRect PageButton(int step) => new(X + Width - (step < 0 ? 94 : 26), Inventory.Y + 1, 26, Inventory.H - 2);
    private int ActionHeight => Math.Clamp(Height / 12, 22, 32);
    public UiRect Action => new(X, Y + Height - ActionHeight, Width, ActionHeight);
    public UiRect Details => new(X, Action.Y - DetailHeight - 3, Width, DetailHeight);
    private int DetailHeight => Math.Clamp(Height / 5, 46, 66);
    private int GridHeight => Details.Y - (Inventory.Y + Inventory.H) - 4;
    private int Pitch => Math.Clamp(Height / 10, 29, 40);
    public int Columns => Math.Max(1, Width / Pitch);
    public int Rows => Math.Max(1, GridHeight / Math.Max(28, Pitch - 3));
    public int PageSize => Rows * Columns;
    public UiRect Cell(int i)
    {
        int step = Math.Min(Width / Columns, GridHeight / Rows);
        int x = X + (Width - Columns * step) / 2;
        int y = Inventory.Y + Inventory.H + (GridHeight - Rows * step) / 2;
        return new(x + i % Columns * step + 1, y + i / Columns * step + 1, step - 2, step - 2);
    }
}

public sealed partial class PocketSpaceGame
{
    public ModuleLayout ModuleLayout
    {
        get
        {
            int width = UiWidth - UiSafe.Left - UiSafe.Right, height = UiHeight - UiSafe.Top - UiSafe.Bottom;
            int w = Math.Min(504, width - 12), h = Math.Min(516, height - 8);
            return new(UiSafe.Left + (width - w) / 2, UiSafe.Top + (height - h) / 2, w, h,
                Modules.ShipSlots(CurrentShip.Id) + 1, Bank.Modules.HoldSlots);
        }
    }

    private int _spareIndex;
    private ModuleFitting? _selectedFitting;
    internal Vector2? DragPosition { get; private set; }
    internal int SpareIndex => _selectedFitting == null ? _spareIndex : -1;
    internal ModuleRoll? SelectedModule => _selectedFitting?.Item ?? Bank.Modules.Spares.ElementAtOrDefault(_spareIndex);
    internal bool IsFitted => _selectedFitting != null;
    internal bool Selected(ModuleFitting fitting) => _selectedFitting == fitting;
    internal int ModulePage => _spareIndex / ModuleLayout.PageSize;
    internal int ModulePages => Math.Max(1, (Bank.Modules.Spares.Count + ModuleLayout.PageSize - 1) / ModuleLayout.PageSize);
    internal string ModuleTarget(bool hold) => hold ? Modules.Hold : CurrentShip.Id;

    private void OpenModules()
    {
        _spareIndex = 0;
        _selectedFitting = null;
        DragPosition = null;
        if (Bank.Modules.Spares.Count == 0)
            _selectedFitting = Bank.Modules.Fitted(CurrentShip.Id).FirstOrDefault() ?? Bank.Modules.Fitted(Modules.Hold).FirstOrDefault();
    }

    private void SelectSpare(int index)
    {
        if ((uint)index >= Bank.Modules.Spares.Count)
            return;
        _spareIndex = index;
        _selectedFitting = null;
    }

    private void NavigateModules(int dx, int dy)
    {
        int count = Bank.Modules.Spares.Count;
        int columns = ModuleLayout.Columns;
        if (!IsFitted && count > 0)
        {
            if (dx != 0)
                SelectSpare((_spareIndex + dx + count) % count);
            else if (dy > 0)
                SelectSpare((_spareIndex / columns + 1) * columns >= count
                    ? _spareIndex % columns : Math.Min(count - 1, _spareIndex + columns));
            else if (_spareIndex >= columns)
                SelectSpare(_spareIndex - columns);
            else
                _selectedFitting = Fittings().FirstOrDefault();
        }
        else if (dy != 0 && count > 0)
            SelectSpare(_spareIndex);
        else
        {
            var fitted = Fittings().ToList();
            if (fitted.Count > 0)
                _selectedFitting = fitted[(fitted.IndexOf(_selectedFitting!) + (dx != 0 ? dx : dy) + fitted.Count) % fitted.Count];
        }

        IEnumerable<ModuleFitting> Fittings() =>
            Bank.Modules.Fitted(CurrentShip.Id).OrderBy(f => f.FirstSlot)
                .Concat(Bank.Modules.Fitted(Modules.Hold).OrderBy(f => f.FirstSlot));
    }

    internal bool OnCarrier(ModuleRoll item) => item.Id == "drones" && CurrentShip.Id == "carrier" &&
        (_selectedFitting != null ? Bank.Modules.Fitted("carrier").Contains(_selectedFitting) :
            Bank.Modules.CanFit("carrier", item.Definition));

    private void MoveModule(int slot = -1, bool? hold = null)
    {
        if (SelectedModule is not { } item)
            return;
        var inv = Bank.Modules;
        string target = ModuleTarget(hold ?? (item.Definition.ForHold && !OnCarrier(item)));
        if (_selectedFitting is { } fitted)
        {
            int index = inv.Remove(target, fitted);
            if (index < 0)
                return;
            SelectSpare(index);
        }
        else
        {
            _selectedFitting = inv.Fit(target, _spareIndex, slot);
            if (_selectedFitting == null)
            {
                Audio.Play(Sfx.Denied);
                return;
            }
            _spareIndex = Math.Clamp(_spareIndex, 0, Math.Max(0, inv.Spares.Count - 1));
        }
        ApplyPermanent();
        Stats = Loadout.BuildStats(Config.Ship);
        Save();
        Audio.Play(Sfx.MenuConfirm);
    }

    private void StepModules(in InputState input, int dx, int dy, bool confirm)
    {
        var layout = ModuleLayout;
        if (dx != 0 || dy != 0)
            NavigateModules(dx, dy);
        if (confirm)
        {
            _tradeLatched = true;
            MoveModule();
            return;
        }

        int HitSpare(Vector2 p)
        {
            for (int i = 0; i < layout.PageSize; i++)
                if (layout.Cell(i).Contains(p))
                    return ModulePage * layout.PageSize + i;
            return -1;
        }

        if (input.Pointer)
        {
            if (_dockContact == -1)
            {
                int index = HitSpare(input.PointerPosition);
                _dockContact = (uint)index < Bank.Modules.Spares.Count ? index : -2;
                if (_dockContact >= 0)
                    SelectSpare(index);
            }
            if (_dockContact >= 0)
                DragPosition = input.PointerPosition;
            return;
        }
        var drag = DragPosition;
        DragPosition = null;
        if (!input.Tap && drag == null)
            return;
        var point = input.Tap ? input.TapPosition : drag!.Value;
        if (input.Tap)
        {
            if (layout.Action.Contains(point))
            {
                MoveModule();
                return;
            }
            if (ModulePages > 1)
                for (int step = -1; step <= 1; step += 2)
                    if (layout.PageButton(step).Contains(point))
                    {
                        SelectSpare(((ModulePage + step + ModulePages) % ModulePages) * layout.PageSize);
                        return;
                    }
            SelectSpare(HitSpare(point));
        }
        for (int side = 0; side < 2; side++)
        {
            bool hold = side == 1;
            for (int i = 0; i < (hold ? layout.HoldSlots : layout.ShipSlots); i++)
            {
                if (!layout.Slot(hold, i).Contains(point))
                    continue;
                if (Bank.Modules.At(ModuleTarget(hold), i) is { } fitted)
                {
                    if (input.Tap)
                        _selectedFitting = fitted;
                }
                else if (!IsFitted && SelectedModule is { } spare &&
                    Bank.Modules.CanFit(ModuleTarget(hold), spare.Definition, i))
                    MoveModule(i, hold);
                else
                    Audio.Play(Sfx.Denied);
                return;
            }
        }
    }
}
