using System.Numerics;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

public readonly record struct DockLayout(int X, int Y, int Width, int Row)
{
    public UiRect Close => new(X + Width - 24, Y, 24, 22);
    public UiRect Tab(int side) => new(X + side * (Width / 2), Y + 23, Width / 2 - 1, Row);
    public UiRect Item(int i) => new(X, Y + 24 + (i + 1) * Row, Width, Row - 1);
    public UiRect Adjust(int i, int column)
    {
        var side = column / 2;
        var x = side == 0 ? X : X + Width - Width / 3;
        return new(x + (column % 2) * (Width / 6), Item(i).Y, Width / 6, Row);
    }
    internal int AdjustmentAt(Vector2 point)
    {
        for (int i = 0; i < 6; i++)
            for (int c = 0; c < 4; c++)
                if (Adjust(i, c).Contains(point))
                    return i * 4 + c;
        return -1;
    }
    public UiRect Offer => new(X, Item(6).Y, Width, Row + 5);
    public UiRect Action() => new(X, Offer.Y + Offer.H + 18, Width, Row + 4);
}

public sealed partial class PocketSpaceGame
{
    private Vector2 _berth;
    public Vector2 TraderPosition { get { _ = Layout; return _berth; } }

    // Choose open space in the current layout without moving existing hangars or wormholes.
    private Vector2 TraderBerth(HubLayout.Result layout)
    {
        var best = float.NegativeInfinity;
        var spot = Centre;
        for (int y = Safe.Top + 52; y <= Height - Safe.Bottom - 38; y += 10)
        for (int x = Safe.Left + 22; x <= Width - Safe.Right - 22; x += 10)
        {
            var p = new Vector2(x, y);
            var gap = MathF.Min(layout.HullDistance(p), WrappedDelta(Centre, p).Length() - 26);
            if (y > Height - Safe.Bottom - 56 && x > Width - Safe.Right - 108)
                continue;
            for (int i = 0; i < layout.Wormholes.Length; i++)
            {
                var delta = WrappedDelta(p, layout.Wormholes[i]);
                gap = MathF.Min(gap, delta.Length() - HubLayout.WormholeExtent(Wormholes[i].Size));
            }
            if (gap <= best)
                continue;
            best = gap;
            spot = p;
        }
        return spot;
    }

    public DockLayout Dock
    {
        get
        {
            var w = Math.Min(348, UiWidth - UiSafe.Left - UiSafe.Right - 12);
            int top = UiSafe.Top + 4, h = UiHeight - UiSafe.Bottom - top - 4;
            int row = Math.Clamp((h - 52) / 9, 15, 33);
            return new(UiSafe.Left + (UiWidth - UiSafe.Left - UiSafe.Right - w) / 2,
                top + Math.Max(0, h - (9 * row + 51)) / 2, w, row);
        }
    }

    private readonly int[] _give = new int[6], _take = new int[6];
    public IReadOnlyList<int> Give => _give;
    public IReadOnlyList<int> Take => _take;
    public bool RequestModule { get; private set; }
    public int DockRow { get; private set; }
    private float _tradeTime, _repeatTime, _axisTime;
    private int _axisDirection;
    private bool _tradeLatched;
    private int _dockContact = -1;
    internal float TradeProgress => Math.Clamp(_tradeTime / 0.5f, 0f, 1f);

    private bool _dockFromMap;

    private void OpenDock(HubPanel panel)
    {
        _dockFromMap = HoldMapOpen || (Panel == HubPanel.Facility && FacilityId == Facilities.Exchange);
        OpenPanel(panel);
        if (panel == HubPanel.Trader && Bank.Visitor is { } visitor)
            visitor.Opened = true;
        _axisDirection = 0;
        _axisTime = 0;
        DockRow = 0;
        if (panel == HubPanel.Modules)
            OpenModules();
        _dockContact = -1;
        _tradeLatched = true;
        ClearOffer();
        Audio.Play(Sfx.MenuConfirm);
    }

    private void ClearOffer()
    {
        Array.Clear(_give);
        Array.Clear(_take);
        _tradeTime = 0;
        RequestModule = false;
    }

    private static int RepeatAmount(float time) => time > 2 ? 50 : time > 1 ? 5 : 1;

    private void AdjustOffer(int column, int step)
    {
        if (Bank.Visitor is not { } visit || DockRow >= 6)
            return;
        int i = DockRow;
        bool paying = column < 2;
        int max = paying ? Bank.Amounts[i] : Math.Min(visit.Stock[i], Math.Max(0, Stats.BaseCapacity - Bank.Amounts[i]));
        var target = paying ? _give : _take;
        if (column % 2 == 0)
            target[i] = Math.Max(0, target[i] - step);
        else
        {
            target[i] = (int)Math.Min(max, (long)target[i] + step);
            if (target[i] > 0)
                (paying ? _take : _give)[i] = 0;
        }
        _tradeTime = 0;
    }

    private void ConfirmOffer()
    {
        if (Bank.Visitor?.Trade(Bank, Stats.BaseCapacity, _give, _take, RequestModule) != true)
        {
            Audio.Play(Sfx.Denied);
            return;
        }
        ClearOffer();
        Save();
        Audio.Play(Sfx.MenuConfirm);
    }

    private void StepDock(in InputState input, float dt, bool pausePressed, bool interactPressed)
    {
        var layout = Dock;
        bool parts = Panel == HubPanel.Modules;
        bool facility = Panel == HubPanel.Facility;
        bool back = input.Back && !_previousBack;
        _previousBack = input.Back;
        if (back || pausePressed || (interactPressed && !input.Confirm) ||
            (input.Tap && (parts || facility ? ModuleLayout.Close : layout.Close).Contains(input.TapPosition)))
        {
            if (_dockFromMap)
            {
                OpenHoldMap();
                Audio.Play(Sfx.MenuMove);
            }
            else
                ClosePanel();
            return;
        }
        bool quickTap = input.Tap && !input.Pointer && _dockContact == -1;
        bool press = !input.Pointer && (input.Confirm || input.Fire);
        if (!press && !input.Pointer)
        {
            _tradeLatched = false;
            _dockContact = -1;
        }
        int dy = _navY.Step(input.Vertical, dt), dx = _navX.Step(input.Turn, dt);
        if (facility)
        {
            StepFacility(input, dx, dy, press, dt);
            return;
        }
        if (parts)
        {
            StepModules(input, dx, dy, press && !_tradeLatched);
            return;
        }
        if (dy != 0)
            DockRow = (DockRow + dy + 7) % 7;

        // Barter with the stick: Up/Down selects Ore, Left/Right sets a signed amount.
        // Touch uses separate minus and plus targets, with a faster repeat for large offers.
        var visitor = Bank.Visitor!;
        int direction = Math.Abs(input.Turn) > 0.5f ? Math.Sign(input.Turn) : 0;
        _axisTime = direction != 0 && direction == _axisDirection && dy == 0 ? _axisTime + dt : 0;
        _axisDirection = direction;
        if (dx != 0)
        {
            if (DockRow == 6)
                RequestModule = visitor.ForSale != null && dx > 0;
            else
                AdjustOffer(dx < 0 ? (_take[DockRow] > 0 ? 2 : 1) : (_give[DockRow] > 0 ? 0 : 3), RepeatAmount(_axisTime));
        }
        if (input.Tap && layout.Offer.Contains(input.TapPosition) && visitor.ForSale != null)
        {
            RequestModule = !RequestModule;
            _tradeTime = 0;
        }

        int tap = quickTap ? layout.AdjustmentAt(input.TapPosition) : -1;
        if (tap >= 0)
        {
            DockRow = tap / 4;
            AdjustOffer(tap % 4, 1);
        }

        if (input.Pointer)
        {
            int hit = layout.Action().Contains(input.PointerPosition) ? 24 : layout.AdjustmentAt(input.PointerPosition);
            if (_dockContact == -1)
            {
                _dockContact = hit < 0 ? -2 : hit;
                _repeatTime = 0;
            }
            if (_dockContact != hit)
                _dockContact = -2; // sliding off cancels until release
            if (_dockContact is >= 0 and < 24)
            {
                DockRow = hit / 4;
                var before = _repeatTime;
                _repeatTime += dt;
                if (before == 0 || (_repeatTime >= 0.38f && (int)(before * 12) != (int)(_repeatTime * 12)))
                    AdjustOffer(hit % 4, RepeatAmount(_repeatTime));
            }
        }
        bool holding = input.Pointer ? _dockContact == 24 : press;
        if (!holding || dx != 0 || dy != 0)
            _tradeTime = 0;
        else if (!_tradeLatched && (_tradeTime += dt) >= 0.5f)
        {
            _tradeLatched = true;
            _tradeTime = 0;
            ConfirmOffer();
        }
    }
}
