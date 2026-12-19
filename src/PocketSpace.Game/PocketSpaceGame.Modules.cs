using System.Numerics;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

// The same rectangles drive touch, keyboard focus and rendering on either display.
public readonly record struct ModuleLayout(int X, int Y, int Width, int Height, int ShipSlots, int HoldSlots)
{
    public UiRect Close => new(X + Width - 24, Y, 24, 22);
    public UiRect SwitchRack => new(X, Y, 65, 22);
    public UiRect Rack => new(X, Y + 24, Width, Math.Clamp(Height / 3 - 9, 64, 124));
    public UiRect DropArea => new(X, Inventory.Y, Width, Details.Y - Inventory.Y);
    public int SlotSize => Math.Min((Rack.H - 24) / 2, (Rack.W - 12) / 4);
    public UiRect Slot(bool hold, int i)
    {
        var r = Rack;
        int slots = hold ? HoldSlots : ShipSlots;
        int size = slots > 4 ? Math.Min(SlotSize, (r.H - 24) / 3) : SlotSize;
        int x = i % 2 == 0 ? r.X + 5 : r.X + r.W - size - 5;
        int rows = (slots + 1 - i % 2) / 2;
        int y = r.Y + 17 + (r.H - 17 - size) / 2;
        y += (2 * (i / 2) - (rows - 1)) * (size + 3) / 2;
        return new(x, y, size, size);
    }

    public UiRect Inventory => new(X, Rack.Y + Rack.H, Width, 23);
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

    // Page indices map back to individual rolls in the shared, sorted inventory.
    private readonly List<int> _moduleSpares = [];
    public bool ModulesUnlocked => Upgrades[HoldMapLayout.Fittings] > 0;
    public bool HoldModules { get; private set; }
    internal bool SwitchingRack { get; private set; }
    public int ModuleCount => _moduleSpares.Count;
    public ModuleRoll ModuleSpare(int index) => Bank.Modules.Spares[_moduleSpares[index]];
    private int _spareIndex;
    private ModuleFitting? _selectedFitting;
    internal Vector2? DragPosition { get; private set; }
    internal int SpareIndex => _selectedFitting == null ? _spareIndex : -1;
    internal ModuleRoll? SelectedModule => _selectedFitting?.Item ?? (ModuleCount > 0 ? ModuleSpare(_spareIndex) : null);
    internal bool IsFitted => _selectedFitting != null;
    internal bool Selected(ModuleFitting fitting) => _selectedFitting == fitting;
    internal int ModulePage => _spareIndex / ModuleLayout.PageSize;
    internal int ModulePages => Math.Max(1, (ModuleCount + ModuleLayout.PageSize - 1) / ModuleLayout.PageSize);
    internal string ModuleTarget(bool hold) => hold ? Modules.Hold : CurrentShip.Id;

    private string CurrentRack => ModuleTarget(HoldModules);

    private void OpenModules()
    {
        ShowRack(false);
        if (SelectedModule == null && (Bank.Modules.Spares.Count != 0 || Bank.Modules.Used(Modules.Hold) != 0))
            ShowRack(true);
    }

    private void ShowRack(bool hold)
    {
        HoldModules = hold;
        DragPosition = null;
        _spareIndex = 0;
        FilterSpares();
        _selectedFitting = ModuleCount == 0 ? Bank.Modules.Fitted(CurrentRack).FirstOrDefault() : null;
        SwitchingRack = SelectedModule == null;
    }

    private void FilterSpares()
    {
        _moduleSpares.Clear();
        var spares = Bank.Modules.Spares;
        for (int i = 0; i < spares.Count; i++)
        {
            var def = spares[i].Definition;
            if (def.ForHold == HoldModules || (!HoldModules && Modules.SpecialtyFits(CurrentShip.Id, def.Id)))
                _moduleSpares.Add(i);
        }
    }

    private void SelectSpare(int index)
    {
        if ((uint)index >= ModuleCount)
            return;
        SwitchingRack = false;
        _spareIndex = index;
        _selectedFitting = null;
    }

    private void NavigateModules(int dx, int dy)
    {
        if (SwitchingRack)
        {
            if (dx != 0)
                ShowRack(!HoldModules);
            else if (SelectedModule != null)
                SwitchingRack = false;
            return;
        }
        int count = ModuleCount;
        int columns = ModuleLayout.Columns;
        if (IsFitted)
        {
            if (dy < 0)
                SwitchingRack = true;
            else if (dy > 0)
                SelectSpare(_spareIndex);
            else
            {
                var fitted = Bank.Modules.Fitted(CurrentRack).OrderBy(f => f.FirstSlot).ToList();
                _selectedFitting = fitted[(fitted.IndexOf(_selectedFitting!) + dx + fitted.Count) % fitted.Count];
            }
        }
        else if (count > 0)
        {
            if (dx != 0)
                SelectSpare((_spareIndex + dx + count) % count);
            else if (dy > 0)
                SelectSpare((_spareIndex / columns + 1) * columns >= count
                    ? _spareIndex % columns : Math.Min(count - 1, _spareIndex + columns));
            else if (_spareIndex >= columns)
                SelectSpare(_spareIndex - columns);
            else
            {
                _selectedFitting = Bank.Modules.Fitted(CurrentRack).FirstOrDefault();
                SwitchingRack = !IsFitted;
            }
        }
    }

    private void MoveModule(int slot = -1)
    {
        if (!ModulesUnlocked || SelectedModule == null)
            return;
        var inv = Bank.Modules;
        if (_selectedFitting is { } fitted)
        {
            int index = inv.Remove(CurrentRack, fitted);
            if (index < 0)
                return;
            FilterSpares();
            SelectSpare(_moduleSpares.IndexOf(index));
        }
        else
        {
            _selectedFitting = inv.Fit(CurrentRack, _moduleSpares[_spareIndex], slot);
            if (_selectedFitting == null)
            {
                Audio.Play(Sfx.Denied);
                return;
            }
            FilterSpares();
            _spareIndex = Math.Min(_spareIndex, Math.Max(0, ModuleCount - 1));
        }
        ApplyPermanent();
        Stats = Loadout.BuildStats(Config.Ship);
        Save();
        Audio.Play(Sfx.MenuConfirm);
    }

    private void StepModules(in InputState input, int dx, int dy, bool confirm)
    {
        var layout = ModuleLayout;
        if (input.PointerCanceled)
        {
            DragPosition = null;
            return;
        }
        if (!input.Pointer && (dx != 0 || dy != 0))
        {
            DragPosition = null;
            NavigateModules(dx, dy);
            return;
        }
        if (confirm || (input.Tap && layout.SwitchRack.Contains(input.TapPosition)))
        {
            _tradeLatched = true;
            if (!confirm || SwitchingRack)
                ShowRack(!HoldModules);
            else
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

        int HitSlot(Vector2 p)
        {
            for (int i = 0; i < (HoldModules ? layout.HoldSlots : layout.ShipSlots); i++)
                if (layout.Slot(HoldModules, i).Contains(p))
                    return i;
            return -1;
        }

        if (input.Pointer && _dockContact == -1)
        {
            var point = input.PointerPosition;
            int index = HitSpare(point);
            int socket = HitSlot(point);
            _dockContact = -2;
            if ((uint)index < ModuleCount)
            {
                SelectSpare(index);
                _dockContact = 0;
            }
            else if (socket >= 0 && Bank.Modules.At(CurrentRack, socket) is { } fitting)
            {
                SwitchingRack = false;
                _selectedFitting = fitting;
                _dockContact = 0;
            }
        }
        if (input.Pointer && _dockContact == 0)
        {
            DragPosition = input.PointerPosition;
            return;
        }
        var drag = DragPosition;
        DragPosition = null;
        if (!input.Tap && drag == null)
            return;
        var at = input.Tap ? input.TapPosition : drag!.Value;
        SwitchingRack = SelectedModule == null;
        if (!input.Tap && IsFitted)
        {
            if (layout.DropArea.Contains(at))
                MoveModule();
            return;
        }
        if (input.Tap)
        {
            if (layout.Action.Contains(at))
            {
                MoveModule();
                return;
            }
            if (ModulePages > 1)
                for (int step = -1; step <= 1; step += 2)
                    if (layout.PageButton(step).Contains(at))
                    {
                        SelectSpare(((ModulePage + step + ModulePages) % ModulePages) * layout.PageSize);
                        return;
                    }
            SelectSpare(HitSpare(at));
        }

        int slot = HitSlot(at);
        if (slot < 0)
            return;
        if (Bank.Modules.At(CurrentRack, slot) is { } fitted)
        {
            if (input.Tap)
                _selectedFitting = fitted;
        }
        else if (!IsFitted)
            MoveModule(slot);
    }
}
