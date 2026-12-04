using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

/// <summary>A full-screen panel over the hub: the Workshop (base station) or Stats / Settings (hub pause menu).</summary>
public enum HubPanel
{
    None,
    Workshop,
    Stats,
    Settings,
}

/// <summary>Rows of the Settings panel.</summary>
public enum SettingsRow
{
    Master,
    Music,
    Sfx,
    MusicMuted,
    Controls,
    Crt,
    ShowFps,
    Parallax,
    ScreenShake,
    Back,
}

// Meta progression (GDD 10.2 / 13.5, Phase 5): Workshop upgrades applied at round start, save.json autosaves,
// the Stats and Settings panels, Starting Cache and level-up rerolls.
public sealed partial class PocketSpaceGame
{
    private const float VolumeStep = 0.05f;

    private int _wsBranch;
    private int _wsRow;
    private float _buyHold;
    private bool _buyLatched; // fire / Buy must be released after opening, a purchase or a refusal
    private float _deniedFlash;
    private float _boughtFlash;
    private readonly NavRepeat _navX = new();
    private readonly NavRepeat _navY = new();
    private bool _panelArmed;
    private bool _previousPanelPress;
    private bool _previousBack;
    private bool _settingsDirty;
    private WorkshopLayout? _workshopLayout;

    /// <summary>Workshop levels owned (GDD 10.2).</summary>
    public UpgradeLevels Upgrades { get; } = new();

    /// <summary>Player settings (overrides of the data defaults), saved in save.json.</summary>
    public GameSettings Settings { get; } = new();

    /// <summary>save.json; null (tests, no storage) means nothing is written.</summary>
    public SaveSystem? Saves { get; set; }

    /// <summary>Raised when a setting changes (the platform applies volumes / CRT).</summary>
    public event Action? SettingsChanged;

    /// <summary>The CRT filter is on (kept in sync by the platform; the Settings panel shows and toggles it).</summary>
    public bool CrtActive { get; set; } = true;

    public HubPanel Panel { get; private set; }

    /// <summary>The Workshop is open in the hub.</summary>
    public bool WorkshopOpen => Panel == HubPanel.Workshop;

    /// <summary>Level-up rerolls left this round (Level-Up Reroll).</summary>
    public int RerollsLeft { get; private set; }

    /// <summary>The hand on screen is the Starting Cache choice (not a level-up; can't be rerolled).</summary>
    public bool CacheHand { get; private set; }

    public bool CanReroll => _cards != null && !CacheHand && RerollsLeft > 0;

    public SettingsRow SettingsSelection { get; private set; }

    /// <summary>Fraction of each ore kept on death this round: base + Emergency Beacon, capped (GDD 9.1).</summary>
    public float DeathKeep =>
        MathF.Max(
            Config.Difficulty.DeathCargoKeep,
            MathF.Min(Config.Upgrades.MaxDeathKeep, Config.Difficulty.DeathCargoKeep + Stats.DeathKeep)
        );

    // ---------------------------------------------------------------- saving

    /// <summary>Loads save.json (or its backup) into the bank, upgrades and settings.</summary>
    public void LoadSave()
    {
        if (Saves == null)
            return;
        Saves.Load(Config, Bank, Upgrades, Settings);
        ApplyPermanent();
        RebuildStats();
        SettingsChanged?.Invoke();
    }

    /// <summary>Autosave (hub entry, round end, purchases, settings). Never includes in-round cargo.</summary>
    public bool Save() => Saves?.Save(Config, Bank, Upgrades, Settings) ?? false;

    /// <summary>
    /// The app is closing. Out of a round this saves (hub Iron, settings); in a round there's nothing new to save,
    /// since cargo only reaches the bank when the round ends, so quitting mid-round banks nothing.
    /// </summary>
    public void SaveOnExit()
    {
        if (Phase is GamePhase.Title or GamePhase.Home or GamePhase.Summary)
            Save();
    }

    /// <summary>Feeds the owned Workshop upgrades into the loadout's stat pipeline.</summary>
    private void ApplyPermanent()
    {
        Loadout.Permanent.Clear();
        Loadout.Permanent.AddRange(Upgrades.Owned(Config.Upgrades));
    }

    // ---------------------------------------------------------------- settings

    public AudioSettings EffectiveAudio => Settings.Resolve(Config.Audio);

    public void ToggleMusicMute()
    {
        Settings.MusicMuted = !EffectiveAudio.MusicMuted;
        SettingsChanged?.Invoke();
        Save();
    }

    /// <summary>The FPS counter is on (hub Settings, saved; default off).</summary>
    public bool ShowFps => Settings.ShowFps ?? false;

    /// <summary>Background stars drift with the ship's velocity (hub Settings, saved; on by default).</summary>
    public bool Parallax => Settings.Parallax ?? true;

    /// <summary>The steering scheme (hub Settings, saved; Classic by default).</summary>
    public ControlScheme Controls => Settings.Controls ?? ControlScheme.Classic;

    /// <summary>Smoothed frame rate for the FPS counter; the platform ticks it once per presented frame.</summary>
    public FpsCounter Fps { get; } = new();

    public void ToggleCrt()
    {
        CrtActive = !CrtActive;
        Settings.Crt = CrtActive;
        SettingsChanged?.Invoke();
        Save();
    }

    private void AdjustSetting(SettingsRow row, int direction)
    {
        var audio = EffectiveAudio;
        float Step(float value) => MathF.Round(Math.Clamp(value + direction * VolumeStep, 0f, 1f) * 100f) / 100f;
        switch (row)
        {
            case SettingsRow.Master:
                Settings.Master = Step(audio.Master);
                break;
            case SettingsRow.Music:
                Settings.Music = Step(audio.Music);
                break;
            case SettingsRow.Sfx:
                Settings.Sfx = Step(audio.Sfx);
                break;
            case SettingsRow.MusicMuted:
                Settings.MusicMuted = !audio.MusicMuted;
                break;
            case SettingsRow.Crt:
                CrtActive = !CrtActive;
                Settings.Crt = CrtActive;
                break;
            case SettingsRow.ShowFps:
                Settings.ShowFps = !ShowFps;
                break;
            case SettingsRow.Parallax:
                Settings.Parallax = !Parallax;
                break;
            case SettingsRow.ScreenShake:
                Settings.ScreenShake = !ScreenShake;
                break;
            case SettingsRow.Controls:
                Settings.Controls = Controls == ControlScheme.Classic ? ControlScheme.Directional : ControlScheme.Classic;
                break;
            default:
                return;
        }
        _settingsDirty = true;
        SettingsChanged?.Invoke();
        Audio.Play(Sfx.MenuMove);
    }

    /// <summary>Settings panel row rectangles (touch: tap the left half of a slider to lower it, the right to raise it).</summary>
    public UiRect SettingsRowRect(int row)
    {
        var count = Enum.GetValues<SettingsRow>().Length;
        var w = Math.Min(260, Width - 16);
        var h = 16;
        var top = Height / 2 - count * (h + 3) / 2 + 8;
        return new UiRect((Width - w) / 2, top + row * (h + 3), w, h);
    }

    // ---------------------------------------------------------------- panels

    private void OpenPanel(HubPanel panel)
    {
        Panel = panel;
        _panelArmed = false;
        _previousPanelPress = true;
        _previousBack = true;
        _navX.Reset();
        _navY.Reset();
        if (panel == HubPanel.Settings)
        {
            SettingsSelection = SettingsRow.Master;
            _settingsDirty = false;
        }
    }

    private void ClosePanel()
    {
        if (Panel == HubPanel.Settings && _settingsDirty)
            Save();
        Panel = HubPanel.None;
        _fireLatched = true;
        Audio.Play(Sfx.MenuMove);
    }

    /// <summary>Stats / Settings, opened from the hub pause menu; closing returns to it.</summary>
    private void StepPausePanel(in InputState input, float dt, bool pausePressed, bool interactPressed)
    {
        var press = input.Fire || input.Confirm;
        var pressed = press && !_previousPanelPress;
        _previousPanelPress = press;
        var backPressed = input.Back && !_previousBack;
        _previousBack = input.Back;
        if (!press)
            _panelArmed = true;
        if (pausePressed || backPressed || interactPressed)
        {
            ClosePanel();
            return;
        }
        if (Panel == HubPanel.Stats)
        {
            if ((pressed && _panelArmed) || input.Tap)
                ClosePanel();
            return;
        }

        // Settings: up/down choose a row, left/right (or fire on a toggle) change it
        var rows = Enum.GetValues<SettingsRow>().Length;
        var dy = _navY.Step(input.Vertical, dt);
        if (dy != 0)
        {
            SettingsSelection = (SettingsRow)(((int)SettingsSelection + dy + rows) % rows);
            Audio.Play(Sfx.MenuMove);
        }
        var dx = _navX.Step(input.Turn, dt);
        if (dx != 0 && SettingsSelection != SettingsRow.Back)
            AdjustSetting(SettingsSelection, dx);
        if (input.Tap)
        {
            for (var i = 0; i < rows; i++)
            {
                var r = SettingsRowRect(i);
                if (!r.Contains(input.TapPosition))
                    continue;
                SettingsSelection = (SettingsRow)i;
                if (SettingsSelection == SettingsRow.Back)
                    ClosePanel();
                else
                    AdjustSetting(SettingsSelection, input.TapPosition.X < r.X + r.W / 2f ? -1 : 1);
                return;
            }
        }
        else if (pressed && _panelArmed)
        {
            if (SettingsSelection == SettingsRow.Back)
                ClosePanel();
            else if (SettingsSelection is SettingsRow.MusicMuted or SettingsRow.Crt or SettingsRow.ShowFps or SettingsRow.Parallax
                or SettingsRow.ScreenShake or SettingsRow.Controls)
                AdjustSetting(SettingsSelection, 1);
        }
    }

    // ---------------------------------------------------------------- Workshop (GDD 10.2)

    public WorkshopLayout WorkshopLayout
    {
        get
        {
            var branches = Config.Upgrades.Branches;
            var rows = branches.Count == 0 ? 1 : branches.Max(b => b.Nodes.Count);
            if (_workshopLayout is not { } l || l.CanvasWidth != Width || l.CanvasHeight != Height
                || l.ColumnWidth * Math.Max(1, branches.Count) != l.Width || l.DetailY != l.GridY + rows * l.RowHeight + 3)
                _workshopLayout = WorkshopLayout.For(Width, Height, branches.Count, rows);
            return _workshopLayout;
        }
    }

    /// <summary>The highlighted node, or null if upgrades.json is empty.</summary>
    public UpgradeDef? WorkshopSelected
    {
        get
        {
            var branches = Config.Upgrades.Branches;
            if (branches.Count == 0)
                return null;
            var branch = branches[Math.Clamp(_wsBranch, 0, branches.Count - 1)];
            return branch.Nodes[Math.Clamp(_wsRow, 0, branch.Nodes.Count - 1)];
        }
    }

    public PurchaseStatus WorkshopStatus(UpgradeDef def) => UpgradeRules.Status(Config.Upgrades, def, Upgrades, Bank.Amounts);

    /// <summary>0..1 of the hold-to-buy charge.</summary>
    public float BuyProgress => Math.Clamp(_buyHold / MathF.Max(0.01f, Config.Upgrades.HoldSeconds), 0f, 1f);

    /// <summary>Seconds left of the red "can't buy" flash / the purchase flash.</summary>
    public float DeniedFlash => _deniedFlash;
    public float BoughtFlash => _boughtFlash;

    /// <summary>The last node bought (console log, demo pilot).</summary>
    public UpgradeDef? LastBought { get; private set; }

    /// <summary>Moves the Workshop highlight (also used by tests and the demo pilot).</summary>
    public void SelectWorkshopNode(int branch, int row)
    {
        var branches = Config.Upgrades.Branches;
        if (branches.Count == 0)
            return;
        _wsBranch = Math.Clamp(branch, 0, branches.Count - 1);
        _wsRow = Math.Clamp(row, 0, branches[_wsBranch].Nodes.Count - 1);
        _buyHold = 0f;
    }

    private void OpenWorkshop()
    {
        OpenPanel(HubPanel.Workshop);
        _buyHold = 0f;
        _buyLatched = true;
        _deniedFlash = _boughtFlash = 0f;
        SelectWorkshopNode(_wsBranch, _wsRow);
        Audio.Play(Sfx.MenuConfirm);
    }

    /// <summary>Buys the next level of a node (the hold-to-buy completes here). Returns why if it can't.</summary>
    public PurchaseStatus Buy(UpgradeDef def)
    {
        var status = UpgradeRules.TryBuy(Config.Upgrades, def, Upgrades, Bank);
        if (status != PurchaseStatus.Ok)
        {
            _deniedFlash = 0.35f;
            Audio.Play(Sfx.Denied);
            return status;
        }
        LastBought = def;
        _boughtFlash = 0.5f;
        ApplyPermanent();
        RebuildStats();
        Audio.Play(Sfx.Purchase);
        Event?.Invoke(GameEvent.UpgradeBought, BasePosition);
        Save();
        return status;
    }

    private void StepWorkshop(in InputState input, float dt, bool pausePressed, bool interactPressed)
    {
        var layout = WorkshopLayout;
        var backPressed = input.Back && !_previousBack;
        _previousBack = input.Back;
        _deniedFlash = MathF.Max(0f, _deniedFlash - dt);
        _boughtFlash = MathF.Max(0f, _boughtFlash - dt);
        if (pausePressed || interactPressed || backPressed || (input.Tap && layout.Close.Contains(input.TapPosition)))
        {
            ClosePanel();
            return;
        }
        var branches = Config.Upgrades.Branches;
        if (branches.Count == 0)
            return;

        // Touch: tap a node to select it
        if (input.Tap)
            for (var b = 0; b < branches.Count; b++)
                for (var r = 0; r < branches[b].Nodes.Count; r++)
                    if (layout.Node(b, r).Contains(input.TapPosition) && (b != _wsBranch || r != _wsRow))
                    {
                        SelectWorkshopNode(b, r);
                        Audio.Play(Sfx.MenuMove);
                    }

        // Stick / D-pad / arrows: left-right between branches, up-down within one (hold to repeat)
        var dx = _navX.Step(input.Turn, dt);
        var dy = dx != 0 ? 0 : _navY.Step(input.Vertical, dt);
        if (dx != 0 || dy != 0)
        {
            var branch = (_wsBranch + dx + branches.Count) % branches.Count;
            var count = branches[branch].Nodes.Count;
            var row = dy != 0 ? (_wsRow + dy + count) % count : Math.Min(_wsRow, count - 1);
            SelectWorkshopNode(branch, row);
            Audio.Play(Sfx.MenuMove);
        }

        // Hold fire (or press and hold the touch Buy button) to buy. A finger anywhere else never buys.
        var holding = input.Pointer ? layout.Buy.Contains(input.PointerPosition) : input.Fire || input.Confirm;
        if (!holding)
        {
            _buyLatched = false;
            _buyHold = 0f;
            return;
        }
        if (_buyLatched || WorkshopSelected is not { } def)
            return;
        if (WorkshopStatus(def) != PurchaseStatus.Ok)
        {
            Buy(def); // refused: the denied sound and flash
            _buyLatched = true;
            return;
        }
        _buyHold += dt;
        if (_buyHold >= Config.Upgrades.HoldSeconds - 1e-4f)
        {
            _buyHold = 0f;
            _buyLatched = true;
            Buy(def);
        }
    }

    // ---------------------------------------------------------------- round start effects

    /// <summary>Starting Cache (Workshop): a random weapon (L1), at level 2 (L2), or a choice of two at level 2 (L3).</summary>
    private void GrantStartingCache()
    {
        var level = Stats.StartingCache;
        if (level <= 0)
            return;
        var pool = Config.Weapons.Weapons.Where(w => !w.EvolutionOnly && w.Weight > 0f && Loadout.Weapon(w.Id) == null).ToList();
        if (pool.Count == 0 || Loadout.Weapons.Count >= Config.LevelUp.MaxWeapons + Stats.WeaponSlots)
            return;
        var weaponLevel = level >= 2 ? 2 : 1;
        var picks = new List<WeaponDef>();
        for (var i = 0; i < (level >= 3 ? 2 : 1) && pool.Count > 0; i++)
        {
            var total = pool.Sum(w => w.Weight);
            var roll = (float)_cardRng.NextDouble() * total;
            var index = pool.Count - 1;
            for (var j = 0; j < pool.Count; j++)
            {
                roll -= pool[j].Weight;
                if (roll < 0f)
                {
                    index = j;
                    break;
                }
            }
            picks.Add(pool[index]);
            pool.RemoveAt(index);
        }
        if (picks.Count == 1)
        {
            var def = picks[0];
            Loadout.Weapons.Add(new WeaponInstance(def, Math.Min(weaponLevel, def.MaxLevel)));
            RebuildStats();
            return;
        }
        // Choose one of two new weapons: shown like a level-up hand (exempt from the level-up owned-upgrade rule)
        _cards = picks
            .Select(d => new Card(CardKind.NewWeapon, d.Id, d.Name, Math.Min(weaponLevel, d.MaxLevel), d.Desc, [], d.ColorValue, d.Icon))
            .ToList();
        CacheHand = true;
        PendingLevelUps++;
        BeginReveal(chain: false); // the round has only just started: the cache slides in without the intro
        CardSelection = 0;
        _cardGuard = Config.LevelUp.InputGuard;
        _cardArmed = false;
        _navDirection = 0;
    }

    /// <summary>Spends a reroll on a new level-up hand (Interact on the cards, or the touch Interact button).</summary>
    public bool Reroll()
    {
        if (!CanReroll)
            return false;
        RerollsLeft--;
        OpenCards();
        _fleeLatched = true; // the Interact press must not start charging a warp home
        Audio.Play(Sfx.MenuConfirm);
        return true;
    }
}

/// <summary>Turns a held axis into steps: one on the press, then repeats after a delay (menus, Workshop).</summary>
internal sealed class NavRepeat
{
    private int _direction;
    private float _timer;

    public void Reset()
    {
        _direction = 0;
        _timer = 0f;
    }

    public int Step(float axis, float dt)
    {
        var direction = axis > 0.5f ? 1 : axis < -0.5f ? -1 : 0;
        if (direction == 0)
        {
            _direction = 0;
            return 0;
        }
        if (direction != _direction)
        {
            _direction = direction;
            _timer = 0.4f;
            return direction;
        }
        _timer -= dt;
        if (_timer > 0f)
            return 0;
        _timer = 0.15f;
        return direction;
    }
}
