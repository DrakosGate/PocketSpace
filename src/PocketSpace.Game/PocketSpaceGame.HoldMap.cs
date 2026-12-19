using System.Numerics;
using PocketSpace.Game.Audio;
using static PocketSpace.Game.HoldMapLayout;

namespace PocketSpace.Game;

public sealed partial class PocketSpaceGame
{
    // On desktop an opening click can remain down over a control in the new section.
    private bool _waitForMapRelease;
    public bool HoldMapOpen => WorkshopOpen && _wsPage == WorkshopPage.Map;
    private int _port;
    public string HoldSelection => Ports[_port].Id;
    // The initial focus and a finger landing on a port aren't completed taps.
    internal bool HoldPortTapped { get; private set; }
    public HoldMapLayout HoldMap
    {
        get
        {
            var safe = UiSafe;
            int width = UiWidth - safe.Left - safe.Right;
            int w = Math.Min(560, width - 10);
            int y = safe.Top + ScreenRenderer.HubStripHeight(this) + 4;
            return new(safe.Left + (width - w) / 2, y, w, UiHeight - safe.Bottom - y - 4);
        }
    }

    // Suggest useful early repairs first. Keep the independent purchases of existing saves.
    private static readonly string[] RepairOrder =
    [
        Facilities.Exchange, Fittings, Facilities.Livery, Facilities.Yard, Facilities.Hangar, Facilities.Office,
        Facilities.Museum, Facilities.Lab, Facilities.Recovery, Facilities.Reactor, Facilities.Academy
    ];

    public UpgradeDef? NextFacility
    {
        get
        {
            foreach (var id in RepairOrder)
                if (Upgrades[id] == 0 && Config.Hold.Find(id) is { } def)
                    return def;
            return null;
        }
    }

    // The construction finishes before the camera finishes pulling back.
    private float _mapGrowth, _mapZoom;
    public HubLayout.Result MapHull => HoldMap.Hull(_mapGrowth, _mapZoom);
    internal float MapZoom => _mapZoom;
    private float TargetZoom => 1f / (0.5f + HoldScale * 0.5f);

    private void OpenHoldMap()
    {
        OpenPanel(HubPanel.Workshop);
        _wsPage = WorkshopPage.Map;
        HoldPortTapped = false;
        _undockReady = _undockPointer = false;
        _undockTime = 0;
        _replacement = null;
        _wsRow = 0;
        ResetPurchase();
    }

    private void ResetPurchase()
    {
        _pointerDown = _holdingButton = false;
        _heldNode = null;
        _buyHold = 0;
        _buyLatched = true;
        _deniedFlash = _boughtFlash = 0;
    }

    private void EnterSection()
    {
        if (!HoldMapOpen)
            return;
        string id = HoldSelection;
        if (id != HoldMapLayout.Ships && Upgrades[id] == 0)
            return;

        switch (id)
        {
            case Fittings:
                OpenDock(HubPanel.Modules);
                return;
            case HoldMapLayout.Ships: _wsPage = WorkshopPage.Upgrades; break;
            case Facilities.Hangar: _wsPage = WorkshopPage.Fleet; break;
            case Facilities.Academy: _wsPage = WorkshopPage.Mastery; break;
            case Facilities.Livery: _wsPage = WorkshopPage.Paint; break;
            default:
                EnterFacility(id);
                return;
        }
        OpenPanel(HubPanel.Workshop);
        ResetPurchase();
        SelectWorkshopNode(0, 0);
        Audio.Play(Sfx.MenuConfirm);
    }

    private int PortAt(Vector2 point)
    {
        var map = HoldMap;
        int closest = -1;
        float distance = 10 * 10;
        var hull = MapHull;
        for (int i = 0; i < Ports.Length; i++)
        {
            if (map.Callout(i).Contains(point))
                return i;
            var d = Vector2.DistanceSquared(point, Anchor(hull, i));
            if (d < distance)
            {
                distance = d;
                closest = i;
            }
        }
        return closest;
    }

    private void FocusPort(int index)
    {
        if (index != _port)
            Audio.Play(Sfx.MenuMove);
        _port = index;
        HoldPortTapped = false;
        _buyHold = 0;
        _heldNode = null;
        _deniedFlash = _boughtFlash = 0;
    }

    internal UpgradeDef? DamagedSelection => Upgrades[HoldSelection] == 0 ? Config.Hold.Find(HoldSelection) : null;

    private bool _undockReady, _undockPointer;
    private float _undockTime;
    internal float UndockProgress => _undockTime / DockSeconds;

    private bool StepUndock(in InputState input, float dt)
    {
        bool key = input.Back || input.Pause || (input.Interact && !input.Confirm);
        bool inside = input.Pointer && HoldMap.Exit.Contains(input.PointerPosition);
        if (!input.Pointer && !key)
        {
            _undockReady = true;
            _undockTime = 0;
            _undockPointer = false;
            return false;
        }
        if (!_undockReady)
            return key || inside || _undockPointer;
        if (_undockTime == 0)
        {
            if (!key && (!inside || _pointerDown))
                return false;
            _undockPointer = inside;
        }
        if ((_undockPointer ? !inside : !key) || input.InteractCanceled || input.PointerCanceled)
        {
            _undockReady = false;
            _undockTime = 0;
            return true;
        }
        if ((_undockTime += dt) >= DockSeconds - 1e-6f)
        {
            ClosePanel();
            LaunchFromBay();
        }
        return true;
    }

    private void StepHoldMap(in InputState input, float dt)
    {
        _mapGrowth += (HoldScale - _mapGrowth) * Math.Min(1, dt * 7);
        _mapZoom += (TargetZoom - _mapZoom) * Math.Min(1, dt * 1.6f);
        var map = HoldMap;
        bool contact = input.Pointer && !_pointerDown;
        bool consumed = _pointerDown && _buyLatched && !input.Pointer;
        _pointerDown = input.Pointer;
        bool confirm = !input.Pointer && (input.Fire || input.Confirm);
        if (!input.Pointer && !confirm)
        {
            _buyLatched = false;
            _buyHold = 0;
            _heldNode = null;
        }
        if (consumed)
            return;
        int dx = _navX.Step(input.Turn, dt), dy = _navY.Step(input.Vertical, dt);
        if (!input.Pointer && (dx != 0 || dy != 0))
        {
            int col = (_port % Columns + dx + Columns) % Columns;
            int row = (_port / Columns + dy + 2) % 2;
            FocusPort(row * Columns + col);
            _buyLatched = confirm;
            return;
        }

        // Touch taps arrive on release, desktop clicks may arrive together with first contact.
        // A completed purchase consumes its release and cannot open the newly repaired section.
        if (contact || input.Tap)
        {
            var point = contact ? input.PointerPosition : input.TapPosition;
            int hit = PortAt(point);
            _holdingButton = map.Action.Contains(point);
            if (hit < 0 && !_holdingButton)
            {
                HoldPortTapped = false;
                return;
            }
            if (hit >= 0 && hit != _port)
                FocusPort(hit);
            if (contact)
            {
                _buyLatched = false;
                _heldNode = Config.Hold.Find(HoldSelection);
            }
        }

        if (DamagedSelection is not { } def)
        {
            if (!_buyLatched && (input.Tap || confirm))
            {
                if (input.Tap && !HoldPortTapped)
                {
                    HoldPortTapped = true;
                    return;
                }
                _waitForMapRelease = input.Pointer;
                EnterSection();
            }
            return;
        }
        if (input.Pointer && (_holdingButton ? !map.Action.Contains(input.PointerPosition) : PortAt(input.PointerPosition) != _port))
            _heldNode = null;
        if (_buyLatched || !(input.Pointer ? _heldNode == def : confirm))
        {
            _buyHold = 0;
            return;
        }
        if ((_buyHold += dt) < Config.Hold.HoldSeconds - 1e-4f)
            return;
        _buyHold = 0;
        _buyLatched = true;
        Buy(def);
    }
}
