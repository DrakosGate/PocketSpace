using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

/// <summary>A page of the Workshop (GDD 10.3): the ship's tree, its masteries, the Fleet, Paint and Modules.</summary>
public enum WorkshopPage
{
    Upgrades,
    Mastery,
    Fleet,
    Paint,
    Hold,
    Modules,
}

/// <summary>A full-screen panel over the hub: the Workshop (base station) or Stats / Settings (hub pause menu).</summary>
public enum HubPanel
{
    None,
    Workshop,
    Stats,
    Settings,

    /// <summary>Controller button bindings (opened from Settings; closing returns to Settings).</summary>
    Buttons,
    RoundSeed,
    ResetProgress,
    Trader,
    Modules,
    Facility,
}

/// <summary>Rows of the Settings panel.</summary>
public enum SettingsRow
{
    Master,
    Music,
    Sfx,
    MusicMuted,
    Controls,
    AutoFire,
    ControllerType,
    Buttons,
    TextSize,
    StickSize,
    PlayArea,
    Crt,
    FrameRate,

    /// <summary>Second-screen mode; listed only while a second display is available.</summary>
    SecondScreen,
    ShowFps,
    Parallax,
    ScreenShake,
    ReduceFlashes,

    /// <summary>Haptic feedback and gamepad rumble; listed only where the device has haptics or a gamepad is connected.</summary>
    Haptics,
    ResetProgress,
    Back,
}

/// <summary>Rows of the controller buttons panel (Settings, CONTROLLER BUTTONS).</summary>
public enum ButtonsRow
{
    Thrust,
    Shoot,
    Leave,
    Reset,
    Back,
}

/// <summary>
/// Geometry of a Settings-style list panel: a title, rows and a hint line, sized for the text size. Rows that don't
/// fit scroll (<see cref="First"/> is the top visible row); rows out of view have an empty rect.
/// </summary>
public readonly record struct RowListLayout(int X, int W, int RowH, int Gap, int Top, int First, int Visible, int Count, int HeaderH, int FooterH)
{
    public bool IsVisible(int index) => index >= First && index < First + Visible;
    public UiRect Close => new(X + W - 17, Top - HeaderH + 3, 20, 18);

    public UiRect Row(int index) =>
        IsVisible(index) ? new UiRect(X, Top + (index - First) * (RowH + Gap), W, RowH) : default;

    /// <summary>Bottom edge of the last visible row.</summary>
    public int Bottom => Top + Visible * (RowH + Gap) - Gap;

    /// <summary>Y of a row's text (vertically centred).</summary>
    public static int TextY(UiRect row) => row.Y + (row.H - PixelFont.Height()) / 2;

    public bool ScrolledUp => First > 0;
    public bool MoreBelow => First + Visible < Count;
}

/// <summary>The FRAME RATE setting's choices, in frames per second; 0 = no cap (the display's own refresh rate).</summary>
public static class FrameRates
{
    public const int Max = 0;

    /// <summary>In the order the setting steps through them.</summary>
    public static readonly int[] Choices = [30, 60, Max];

    /// <summary>The cap while the device saves power (iOS Low Power Mode or a hot phone).</summary>
    public const int PowerSaving = 30;

    /// <summary>The player's cap held to <see cref="PowerSaving"/> while saving power: never raised above their choice.</summary>
    public static int Effective(int fps, bool powerSaving) =>
        powerSaving && (fps == Max || fps > PowerSaving) ? PowerSaving : fps;
}

// Meta progression (GDD 10.2 / 13.5, Phase 5): Workshop upgrades applied at round start, save.json autosaves,
// the Stats and Settings panels, Starting Cache and level-up rerolls.
public sealed partial class PocketSpaceGame
{
    private const float VolumeStep = 0.05f;

    private int _wsBranch;
    private int _wsRow;
    private float _buyHold;
    private bool _pointerDown, _holdingButton;
    private UpgradeDef? _heldNode;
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

    private readonly Menu _resetMenu = new(0, 180, "CANCEL", "RESET PROGRESS");
    public Menu ResetMenu
    {
        get
        {
            _resetMenu.ScreenWidth = UiWidth;
            _resetMenu.CentreY = UiSafe.Top + (UiHeight - UiSafe.Top - UiSafe.Bottom) / 2 + 34;
            return _resetMenu;
        }
    }
    public bool ResetFailed { get; private set; }

    public SettingsRow SettingsSelection { get; private set; }

    // ---------------------------------------------------------------- saving

    /// <summary>Loads save.json (or its backup) into the bank, upgrades and settings.</summary>
    public void LoadSave()
    {
        if (Saves == null)
            return;
        Saves.Load(Config, Bank, Upgrades, Settings);
        SelectSavedShip();
        ApplyTextSize();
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
        else if (Phase is GamePhase.Countdown or GamePhase.Playing)
            CheckpointRound();
    }

    /// <summary>Feeds the owned Workshop upgrades into the loadout's stat pipeline.</summary>
    private void ApplyPermanent()
    {
        Bank.Modules.HoldSlots = Facilities.Slots(Upgrades);
        Loadout.Permanent.Clear();
        Loadout.Permanent.AddRange(OwnedPermanent());
    }

    /// <summary>Every owned permanent upgrade that applies to the ship flown: its tree, its masteries and the Mothership's.</summary>
    public IEnumerable<(UpgradeDef Def, int Level)> OwnedPermanent()
    {
        foreach (var owned in Upgrades.Owned(Config.Upgrades))
            yield return owned;
        if (Config.Upgrades.Mastery is { } mastery)
            foreach (var owned in Upgrades.Owned(mastery))
                yield return owned;
        foreach (var owned in Upgrades.Owned(Config.Fleet))
            yield return owned;
        foreach (var owned in Upgrades.Owned(Config.Hold))
            yield return owned;
        foreach (var item in Bank.Modules.Active(CurrentShip.Id))
            yield return (item.Upgrade(), 1);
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

    /// <summary>The device has haptics or a gamepad is connected (the platform sets this): the Settings panel lists HAPTICS.</summary>
    public bool HapticsAvailable { get; set; }

    /// <summary>Haptic feedback in touch play and gamepad rumble (hub Settings, saved; on by default).</summary>
    public bool Haptics => Settings.Haptics ?? true;

    /// <summary>The steering scheme (hub Settings, saved; Classic by default).</summary>
    public ControlScheme Controls => Settings.Controls ?? ControlScheme.Classic;

    /// <summary>UI text size (hub Settings, saved; Normal by default).</summary>
    public TextSize TextSize => Settings.TextSize ?? TextSize.Normal;

    /// <summary>Virtual stick size in touch play (hub Settings, saved; Normal by default). The platform reads this.</summary>
    public StickSize StickSize => Settings.StickSize ?? StickSize.Normal;

    // Arriving at The Hold silences the guns without changing the saved preference for The Belt.
    private bool _muteAutoFireAtHold;
    public bool AutoFire => Settings.AutoFire == true && (Phase != GamePhase.Home || !_muteAutoFireAtHold);

    /// <summary>How much of the screen the game uses (hub Settings, saved; Full by default). The platform reads this.</summary>
    public PlayArea PlayArea => Settings.PlayArea ?? PlayArea.Full;

    /// <summary>
    /// The frame-rate cap when FRAME RATE hasn't been set, one of <see cref="FrameRates.Choices"/>; the platform picks it
    /// (60 on iOS, to save power, as the simulation runs at 60 Hz; <see cref="FrameRates.Max"/> elsewhere).
    /// </summary>
    public int DefaultFrameRate { get; set; } = FrameRates.Max;

    /// <summary>Frames per second the platform presents at most (hub Settings, saved); <see cref="FrameRates.Max"/> = no cap.</summary>
    public int FrameRate => Settings.FrameRate ?? DefaultFrameRate;

    /// <summary>Controller bindings for Thrust / Shoot / Leave (hub Settings, saved). The platform reads these.</summary>
    public PadBindings PadBindings => Settings.Pad;

    public ControllerType ControllerType => Settings.ControllerType ?? ControllerType.Nintendo;
    public PadLabels PadLabels => new(ControllerType);

    /// <summary>Makes the pixel font follow the text-size setting (layout and drawing read it).</summary>
    public void ApplyTextSize() => PixelFont.Size = TextSize;

    /// <summary>Smoothed frame rate for the FPS counter; the platform ticks it once per presented frame.</summary>
    public FpsCounter Fps { get; } = new();

    /// <summary>The touch AUTO FIRE button: switches the setting and saves it at once.</summary>
    public void ToggleAutoFire()
    {
        Settings.AutoFire = !AutoFire;
        _muteAutoFireAtHold = false;
        Audio.Play(Sfx.MenuMove);
        SettingsChanged?.Invoke();
        Save();
    }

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
            case SettingsRow.SecondScreen:
                Settings.SecondScreen = !SecondScreenEnabled;
                break;
            case SettingsRow.ShowFps:
                Settings.ShowFps = !ShowFps;
                break;
            case SettingsRow.Parallax:
                Settings.Parallax = !Parallax;
                break;
            case SettingsRow.AutoFire:
                Settings.AutoFire = Settings.AutoFire != true;
                _muteAutoFireAtHold = false;
                break;
            case SettingsRow.ScreenShake:
                Settings.ScreenShake = !ScreenShake;
                break;
            case SettingsRow.ReduceFlashes:
                Settings.ReduceFlashes = !ReduceFlashes;
                break;
            case SettingsRow.Haptics:
                Settings.Haptics = !Haptics;
                break;
            case SettingsRow.Controls:
                Settings.Controls = Controls == ControlScheme.Classic ? ControlScheme.Directional : ControlScheme.Classic;
                break;
            case SettingsRow.ControllerType:
            {
                var types = Enum.GetValues<ControllerType>();
                Settings.ControllerType = types[((int)ControllerType + direction + types.Length) % types.Length];
                break;
            }
            case SettingsRow.FrameRate:
            {
                var index = Array.IndexOf(FrameRates.Choices, FrameRate);
                var next = Math.Clamp(index + direction, 0, FrameRates.Choices.Length - 1);
                if (index >= 0 && next == index)
                    return; // stops at 30 and MAX
                Settings.FrameRate = FrameRates.Choices[next];
                break;
            }
            case SettingsRow.TextSize:
            {
                var sizes = Enum.GetValues<TextSize>();
                var next = Math.Clamp((int)TextSize + direction, 0, sizes.Length - 1);
                if (next == (int)TextSize)
                    return; // pre-defined sizes: stops at Small and Extra Large
                Settings.TextSize = (TextSize)next;
                ApplyTextSize();
                break;
            }
            case SettingsRow.PlayArea:
            {
                var next = Math.Clamp((int)PlayArea + direction, 0, Enum.GetValues<PlayArea>().Length - 1);
                if (next == (int)PlayArea)
                    return; // stops at Full and Small
                Settings.PlayArea = (PlayArea)next;
                break;
            }
            case SettingsRow.StickSize:
            {
                var next = Math.Clamp((int)StickSize + direction, 0, Enum.GetValues<StickSize>().Length - 1);
                if (next == (int)StickSize)
                    return; // stops at Small and Large
                Settings.StickSize = (StickSize)next;
                break;
            }
            default:
                return;
        }
        _settingsDirty = true;
        SettingsChanged?.Invoke();
        Audio.Play(Sfx.MenuMove);
    }

    private int _settingsFirst;
    private int _buttonsFirst;

    private readonly List<SettingsRow> _settingsRows = new();

    /// <summary>
    /// The Settings panel's rows in order: every <see cref="SettingsRow"/> except SECOND SCREEN while no second display
    /// is available and HAPTICS without haptics or a gamepad. Layout and taps index into this list.
    /// </summary>
    public IReadOnlyList<SettingsRow> SettingsRows
    {
        get
        {
            _settingsRows.Clear();
            foreach (var row in Enum.GetValues<SettingsRow>())
                if ((row != SettingsRow.SecondScreen || SecondScreenAvailable) && (row != SettingsRow.Haptics || HapticsAvailable))
                    _settingsRows.Add(row);
            return _settingsRows;
        }
    }

    // The selection's index in SettingsRows (a hidden row falls back to the one before it)
    private int SettingsIndex(IReadOnlyList<SettingsRow> rows)
    {
        var index = -1;
        for (var i = 0; i < rows.Count; i++)
            if (rows[i] <= SettingsSelection)
                index = i;
        return Math.Max(0, index);
    }

    /// <summary>The Settings panel's rows (scrolled to keep the selection in view at big text sizes).</summary>
    public RowListLayout SettingsLayout
    {
        get
        {
            var rows = SettingsRows;
            return ListLayout(rows.Count, SettingsIndex(rows), ref _settingsFirst);
        }
    }

    /// <summary>The controller buttons panel's rows.</summary>
    public RowListLayout ButtonsLayout => ListLayout(Enum.GetValues<ButtonsRow>().Length, (int)ButtonsSelection, ref _buttonsFirst);

    // After a touch scroll the selection may be off screen. Start navigation on the nearest visible
    // row instead of jumping back to the old selection or changing an unseen setting.
    private void FocusVisibleRow()
    {
        static int Visible(RowListLayout view, int index) => Math.Clamp(index, view.First, view.First + view.Visible - 1);
        if (Panel == HubPanel.Settings)
        {
            var view = SettingsLayout;
            var rows = SettingsRows;
            SettingsSelection = rows[Visible(view, SettingsIndex(rows))];
        }
        else if (Panel == HubPanel.Buttons)
            ButtonsSelection = (ButtonsRow)Visible(ButtonsLayout, (int)ButtonsSelection);
    }

    /// <summary>A Settings row's rectangle, or an empty rect if it's hidden or scrolled out (touch: tap the left half of a slider to lower it, the right to raise it).</summary>
    public UiRect SettingsRowRect(SettingsRow row)
    {
        var index = -1;
        var rows = SettingsRows;
        for (var i = 0; i < rows.Count; i++)
            if (rows[i] == row)
                index = i;
        return index < 0 ? default : SettingsLayout.Row(index);
    }

    private float _listDrag; // touch drag (canvas px) not yet worth a whole row

    // Touch: dragging the list scrolls it a row at a time (finger up = later rows); ListLayout clamps the result
    private void ScrollList(ref int first, float dragY)
    {
        var step = PixelFont.Height() + 11 + 3; // a row and its gap, as in ListLayout
        _listDrag -= dragY;
        while (_listDrag >= step)
        {
            first++;
            _listDrag -= step;
        }
        while (_listDrag <= -step)
        {
            first--;
            _listDrag += step;
        }
    }

    private RowListLayout ListLayout(int count, int selected, ref int first)
    {
        var px = PixelFont.Scaled(1);
        var (width, height, safe) = (UiWidth, UiHeight, UiSafe);
        var w = Math.Min(260 * px, width - 16);
        var rowH = PixelFont.Height() + 11; // 16 at normal size
        const int gap = 3;
        var headerH = PixelFont.Height(2) + 18; // title band above the rows (28 at normal size)
        var footerH = PixelFont.Height() + 7; // hint line below them
        var avail = height - safe.Top - safe.Bottom - 4 - headerH - footerH;
        var visible = Math.Clamp((avail + gap) / (rowH + gap), 1, count);
        first = TouchUi
            ? Math.Clamp(first, 0, Math.Max(0, count - visible)) // dragged freely; rows are tapped, not stepped through
            : Math.Clamp(first, Math.Max(0, selected - visible + 1), Math.Max(0, Math.Min(selected, count - visible)));
        var total = headerH + visible * (rowH + gap) - gap + footerH;
        var boxTop = safe.Top + Math.Max(2, (height - safe.Top - safe.Bottom - total) / 2);
        return new RowListLayout((width - w) / 2, w, rowH, gap, boxTop + headerH, first, visible, count, headerH, footerH);
    }

    // ---------------------------------------------------------------- panels

    private void OpenPanel(HubPanel panel)
    {
        Panel = panel;
        _listDrag = 0f;
        _panelArmed = false;
        _previousPanelPress = true;
        _previousBack = true;
        _navX.Reset();
        _navY.Reset();
        if (panel == HubPanel.Settings)
        {
            SettingsSelection = SettingsRow.Master;
            _settingsFirst = 0;
            _settingsDirty = false;
        }
        else if (panel == HubPanel.ResetProgress)
        {
            ResetFailed = false;
            ResetMenu.Open();
        }
        else if (panel == HubPanel.RoundSeed)
        {
            SeedDigits = NextRoundSeed?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
            SeedKey = 0;
        }
        else if (panel == HubPanel.Buttons)
        {
            ButtonsSelection = ButtonsRow.Thrust;
            _buttonsFirst = 0;
            _listening = null;
        }
    }

    private void ClosePanel()
    {
        _replacement = null;
        if (Panel is HubPanel.Buttons or HubPanel.ResetProgress)
        {
            var row = Panel == HubPanel.Buttons ? SettingsRow.Buttons : SettingsRow.ResetProgress;
            var scroll = _settingsFirst;
            _listening = null;
            var dirty = _settingsDirty;
            OpenPanel(HubPanel.Settings);
            SettingsSelection = row;
            _settingsFirst = scroll;
            _settingsDirty = dirty;
            Audio.Play(Sfx.MenuMove);
            return;
        }
        if (Panel == HubPanel.Settings && _settingsDirty)
            Save();
        if (Panel == HubPanel.RoundSeed && SeedWormhole.HasValue)
        {
            SeedWormhole = null;
            Resume(); // the shortcut was opened directly from flight
        }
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
        if (Panel == HubPanel.Buttons && StepListening(input, dt, pausePressed))
            return; // waiting for a button to bind: every button press is a candidate, not navigation
        if (TouchUi && input.Tap && Panel is HubPanel.Settings or HubPanel.Buttons
            && (Panel == HubPanel.Settings ? SettingsLayout : ButtonsLayout).Close.Contains(input.TapPosition))
        {
            ClosePanel();
            return;
        }
        // Interact (the Leave button) also closes, unless it's on the confirm button too (then that press confirms)
        if (Panel == HubPanel.RoundSeed && (backPressed || pausePressed || (interactPressed && !press)))
        {
            SeedBack();
            return;
        }
        if (pausePressed || backPressed || (interactPressed && !press))
        {
            ClosePanel();
            return;
        }
        if (Panel == HubPanel.Buttons)
        {
            StepButtonsPanel(input, dt, pressed && _panelArmed);
            return;
        }
        if (Panel == HubPanel.ResetProgress)
        {
            switch (UpdateMenu(ResetMenu, input, dt))
            {
                case 0: ClosePanel(); break;
                case 1: ResetProgress(); break;
            }
            return;
        }
        if (Panel == HubPanel.RoundSeed)
        {
            StepSeedPanel(input, dt, pressed && _panelArmed);
            return;
        }
        if (Panel == HubPanel.Stats)
        {
            if ((pressed && _panelArmed) || input.Tap)
                ClosePanel();
            return;
        }

        // Settings: up/down choose a row, left/right (or fire on a toggle) change it; touch taps a row's sides and drags
        if (input.DragY != 0f)
            ScrollList(ref _settingsFirst, input.DragY);
        var list = SettingsRows;
        var rows = list.Count;
        SettingsSelection = list[SettingsIndex(list)]; // a row that was hidden meanwhile (display unplugged)
        var dy = _navY.Step(input.Vertical, dt);
        if (dy != 0)
        {
            SettingsSelection = list[(SettingsIndex(list) + dy + rows) % rows];
            Audio.Play(Sfx.MenuMove);
        }
        var view = SettingsLayout;
        var dx = _navX.Step(input.Turn, dt);
        if (dx != 0 && SettingsSelection is not (SettingsRow.Back or SettingsRow.Buttons or SettingsRow.ResetProgress))
            AdjustSetting(SettingsSelection, dx);
        if (input.Tap)
        {
            for (var i = 0; i < rows; i++)
            {
                if (!view.IsVisible(i))
                    continue;
                var r = view.Row(i);
                if (!r.Contains(input.TapPosition))
                    continue;
                SettingsSelection = list[i];
                if (SettingsSelection == SettingsRow.Back)
                    ClosePanel();
                else if (SettingsSelection == SettingsRow.Buttons)
                    OpenPanel(HubPanel.Buttons);
                else if (SettingsSelection == SettingsRow.ResetProgress)
                    OpenPanel(HubPanel.ResetProgress);
                else
                    AdjustSetting(SettingsSelection, input.TapPosition.X < r.X + r.W / 2f ? -1 : 1);
                return;
            }
        }
        else if (pressed && _panelArmed)
        {
            if (SettingsSelection == SettingsRow.Back)
                ClosePanel();
            else if (SettingsSelection == SettingsRow.Buttons)
                OpenPanel(HubPanel.Buttons);
            else if (SettingsSelection == SettingsRow.ResetProgress)
                OpenPanel(HubPanel.ResetProgress);
            else if (SettingsSelection is SettingsRow.MusicMuted or SettingsRow.Crt or SettingsRow.SecondScreen or SettingsRow.ShowFps or SettingsRow.Parallax
                or SettingsRow.ScreenShake or SettingsRow.ReduceFlashes or SettingsRow.Haptics or SettingsRow.Controls or SettingsRow.AutoFire
                or SettingsRow.ControllerType)
                AdjustSetting(SettingsSelection, 1);
            else if (SettingsSelection == SettingsRow.TextSize)
                AdjustSetting(SettingsSelection, TextSize == TextSize.ExtraLarge ? -3 : 1); // fire cycles round
            else if (SettingsSelection == SettingsRow.StickSize)
                AdjustSetting(SettingsSelection, StickSize == StickSize.Large ? -2 : 1);
            else if (SettingsSelection == SettingsRow.PlayArea)
                AdjustSetting(SettingsSelection, PlayArea == PlayArea.Small ? -3 : 1);
            else if (SettingsSelection == SettingsRow.FrameRate)
                AdjustSetting(SettingsSelection, FrameRate == FrameRates.Choices[^1] ? 1 - FrameRates.Choices.Length : 1);
        }
    }

    // Only the home-base confirmation menu can reach this. Preserve settings and local playtest logs.
    private void ResetProgress()
    {
        if (Phase != GamePhase.Home || !Paused || Panel != HubPanel.ResetProgress)
            return;
        var first = Ships[0];
        if (Saves != null && !Saves.StartFresh(first.View, Settings))
        {
            ResetFailed = true;
            ResetMenu.Open();
            Audio.Play(Sfx.Denied);
            return;
        }
        DiscardRun();
        Upgrades.Clear();
        Bank.Clear();
        SelectSavedShip();
        LastResult = null;
        RoundSeed = NextRoundSeed = null;
        SeedSelected = false;
        SeedWormhole = null;
        _sectorId = null;
        _workshopLayout = null;
        _wsPage = WorkshopPage.Upgrades;
        _wsBranch = _wsRow = 0;
        _settingsDirty = false;
        _hubLayoutStale = true;
        Array.Clear(Cargo);
        Level = 1;
        Xp = AsteroidsBroken = CriticalHits = 0;
        XpToNext = Config.Xp.ToNext(1);
        ResetEncounters();
        EnterHome();
    }

    // ---------------------------------------------------------------- controller buttons panel

    private PadAction? _listening;
    private bool _listenArmed;
    private float _listenTimer;
    private uint _previousPadButtons;

    /// <summary>Seconds the panel waits for a button before giving up.</summary>
    public const float ListenSeconds = 5f;

    public ButtonsRow ButtonsSelection { get; private set; }

    /// <summary>The action waiting for a button press after confirming a row, else null.</summary>
    public PadAction? ListeningFor => _listening;

    /// <summary>Seconds left to press a button while listening.</summary>
    public float ListenRemaining => _listening != null ? _listenTimer : 0f;

    /// <summary>A rebind was refused (Shoot and Leave must keep a button); flashes the panel's note.</summary>
    public float RebindDenied { get; private set; }

    private static PadAction? ActionOf(ButtonsRow row) =>
        row switch
        {
            ButtonsRow.Thrust => PadAction.Thrust,
            ButtonsRow.Shoot => PadAction.Shoot,
            ButtonsRow.Leave => PadAction.Leave,
            _ => null,
        };

    private void BindingsChanged()
    {
        _settingsDirty = true;
        SettingsChanged?.Invoke();
    }

    private void Rebind(PadAction action, PadButton button)
    {
        if (Settings.Pad.Assign(action, button))
        {
            BindingsChanged();
            Audio.Play(Sfx.MenuConfirm);
        }
        else
        {
            RebindDenied = 1.2f;
            Audio.Play(Sfx.MenuMove);
        }
    }

    /// <summary>
    /// While listening: the first newly pressed bindable button (after everything is released) is bound; Start or
    /// the time running out cancels. Returns true while it's handling input.
    /// </summary>
    private bool StepListening(in InputState input, float dt, bool pausePressed)
    {
        RebindDenied = MathF.Max(0f, RebindDenied - dt);
        var buttons = input.PadButtons;
        var newly = buttons & ~_previousPadButtons;
        _previousPadButtons = buttons;
        if (_listening is not { } action)
            return false;
        _listenTimer -= dt;
        if (pausePressed || _listenTimer <= 0f || input.Tap)
        {
            _listening = null;
            Audio.Play(Sfx.MenuMove);
            return true;
        }
        if (!_listenArmed)
        {
            _listenArmed = buttons == 0; // the press that started listening must be let go first
            return true;
        }
        foreach (var b in PadBindings.Assignable)
            if ((newly & PadBindings.Bit(b)) != 0)
            {
                _listening = null;
                Rebind(action, b);
                // The binding press must not also confirm, close or go back once listening ends
                _previousPanelPress = true;
                _panelArmed = false;
                _previousBack = true;
                _previousInteract = true;
                return true;
            }
        return true;
    }

    private void StepButtonsPanel(in InputState input, float dt, bool pressed)
    {
        if (input.DragY != 0f)
            ScrollList(ref _buttonsFirst, input.DragY);
        var rows = Enum.GetValues<ButtonsRow>().Length;
        var dy = _navY.Step(input.Vertical, dt);
        if (dy != 0)
        {
            ButtonsSelection = (ButtonsRow)(((int)ButtonsSelection + dy + rows) % rows);
            Audio.Play(Sfx.MenuMove);
        }
        // Left / right cycle a binding through the free buttons (keyboard, touch or gamepad)
        var dx = _navX.Step(input.Turn, dt);
        if (dx != 0 && ActionOf(ButtonsSelection) is { } cycled)
        {
            Settings.Pad.Cycle(cycled, dx);
            BindingsChanged();
            Audio.Play(Sfx.MenuMove);
        }
        if (input.Tap)
        {
            var view = ButtonsLayout;
            for (var i = 0; i < rows; i++)
            {
                if (!view.IsVisible(i) || !view.Row(i).Contains(input.TapPosition))
                    continue;
                ButtonsSelection = (ButtonsRow)i;
                var r = view.Row(i);
                ActivateButtonsRow(input.TapPosition.X < r.X + r.W / 2f ? -1 : 1, listen: false);
                return;
            }
        }
        else if (pressed)
            ActivateButtonsRow(1, listen: ActiveDevice == InputDevice.Gamepad);
    }

    private void ActivateButtonsRow(int direction, bool listen)
    {
        switch (ButtonsSelection)
        {
            case ButtonsRow.Back:
                ClosePanel();
                return;
            case ButtonsRow.Reset:
                if (!Settings.Pad.IsDefault)
                {
                    Settings.Pad.Reset();
                    BindingsChanged();
                }
                Audio.Play(Sfx.MenuConfirm);
                return;
        }
        if (ActionOf(ButtonsSelection) is not { } action)
            return;
        if (listen)
        {
            // Gamepad: "press the button you want"
            _listening = action;
            _listenArmed = false;
            _listenTimer = ListenSeconds;
            Audio.Play(Sfx.MenuConfirm);
        }
        else
        {
            Settings.Pad.Cycle(action, direction);
            BindingsChanged();
            Audio.Play(Sfx.MenuMove);
        }
    }

    // ---------------------------------------------------------------- Workshop (GDD 10.2)

    // The Workshop's highlight: _wsRow -2 is the ship picker, -1 the page tabs, 0+ a node of the page's tree
    private const int ShipPickerRow = -2;
    private const int TabsRow = -1;
    private WorkshopPage _wsPage;

    public WorkshopLayout WorkshopLayout
    {
        get
        {
            var branches = WorkshopTree.Branches;
            var pages = WorkshopPages;
            // As many rows as the biggest page, so the details panel doesn't jump between pages
            var rows = Math.Max(1, pages.Max(p => TreeFor(p).Branches.Select(b => b.Nodes.Count).DefaultIfEmpty(1).Max()));
            var frame = (UiSafe, ScreenRenderer.HubStripHeight(this) + 1 + UiSafe.Top);
            if (_workshopLayout is not { } l || l.CanvasWidth != UiWidth || l.CanvasHeight != UiHeight || l.Frame != frame
                || l.ColumnWidth * Math.Max(1, branches.Count) != l.Width || l.DetailY != l.GridY + rows * l.RowHeight + 3
                || l.Tabs != pages.Count)
                _workshopLayout = WorkshopLayout.For(UiWidth, UiHeight, branches.Count, rows, frame.UiSafe, frame.Item2, pages.Count);
            return _workshopLayout;
        }
    }

    /// <summary>The ship picker (top right) is highlighted: left / right change ship.</summary>
    public bool WorkshopShipRow => _wsRow == ShipPickerRow;

    /// <summary>The page tabs are highlighted: left / right change page.</summary>
    public bool WorkshopTabsRow => _wsRow == TabsRow;

    /// <summary>The Workshop page shown.</summary>
    public WorkshopPage WorkshopPageShown => WorkshopPages.Contains(_wsPage) ? _wsPage : WorkshopPage.Upgrades;

    /// <summary>The pages the ship flown has (Mastery, Fleet and Paint only when their data has nodes).</summary>
    public List<WorkshopPage> WorkshopPages
    {
        get
        {
            var pages = new List<WorkshopPage> { WorkshopPage.Upgrades };
            if (Config.Upgrades.Mastery != null)
                pages.Add(WorkshopPage.Mastery);
            if (Config.Fleet.Upgrades.Count > 0)
                pages.Add(WorkshopPage.Fleet);
            if (CurrentShip.PaintTree.Upgrades.Count > 0)
                pages.Add(WorkshopPage.Paint);
            pages.Add(WorkshopPage.Hold);
            pages.Add(WorkshopPage.Modules);
            return pages;
        }
    }

    public UpgradesConfig TreeFor(WorkshopPage page) =>
        page switch
        {
            WorkshopPage.Mastery => Config.Upgrades.Mastery ?? Config.Upgrades,
            WorkshopPage.Fleet => Config.Fleet,
            WorkshopPage.Hold => Config.Hold,
            WorkshopPage.Paint => CurrentShip.PaintTree,
            _ => Config.Upgrades,
        };

    /// <summary>The tree of the page shown.</summary>
    public UpgradesConfig WorkshopTree => TreeFor(WorkshopPageShown);

    /// <summary>The tree a node belongs to (for its cost, prerequisites and hold time).</summary>
    public UpgradesConfig TreeOf(UpgradeDef def)
    {
        foreach (var page in WorkshopPages)
            if (TreeFor(page).Contains(def))
                return TreeFor(page);
        return Config.Upgrades;
    }

    public static string PageLabel(WorkshopPage page) =>
        page switch
        {
            WorkshopPage.Mastery => "MASTERY",
            WorkshopPage.Fleet => "FLEET",
            WorkshopPage.Hold => "HOLD",
            WorkshopPage.Paint => "PAINT",
            WorkshopPage.Modules => "MODULES",
            _ => "UPGRADES",
        };

    /// <summary>A paint node (the paint page's tree).</summary>
    public bool IsPaint(UpgradeDef def) => CurrentShip.PaintTree.Contains(def);

    /// <summary>The highlighted node, or null on the ship picker or tabs, or if the tree is empty.</summary>
    public UpgradeDef? WorkshopSelected
    {
        get
        {
            var branches = WorkshopTree.Branches;
            if (branches.Count == 0 || _wsRow < 0)
                return null;
            var branch = branches[Math.Clamp(_wsBranch, 0, branches.Count - 1)];
            return branch.Nodes[Math.Clamp(_wsRow, 0, branch.Nodes.Count - 1)];
        }
    }

    public PurchaseStatus WorkshopStatus(UpgradeDef def) => UpgradeRules.Status(TreeOf(def), def, Upgrades, Bank.Amounts);

    // Page, ship and replacement actions keep their own button. Touch upgrades use the tile only.
    public bool ShowWorkshopButton => _wsRow < 0 || (!TouchUi && ActiveDevice != InputDevice.Touch);

    /// <summary>0..1 of the hold-to-buy charge.</summary>
    public float BuyProgress => Math.Clamp(_buyHold / MathF.Max(0.01f, WorkshopTree.HoldSeconds), 0f, 1f);

    /// <summary>Shows a Workshop page (the highlight stays on the tabs, or moves into range on the tree).</summary>
    public void ShowWorkshopPage(WorkshopPage page)
    {
        if (!WorkshopPages.Contains(page))
            return;
        if (page == WorkshopPage.Modules)
        {
            if (WorkshopOpen)
                OpenDock(HubPanel.Modules);
            return;
        }
        _wsPage = page;
        _workshopLayout = null;
        _buyHold = 0f;
        if (_wsRow >= 0)
            SelectWorkshopNode(_wsBranch, _wsRow);
    }

    /// <summary>Steps through the pages (the tabs row): +1 next, -1 previous, wrapping.</summary>
    public void CyclePage(int direction)
    {
        var pages = WorkshopPages;
        var i = pages.IndexOf(WorkshopPageShown);
        ShowWorkshopPage(pages[((i + direction) % pages.Count + pages.Count) % pages.Count]);
        Audio.Play(Sfx.MenuMove);
    }

    // ---------------------------------------------------------------- paint

    /// <summary>The paint a ship wears in a slot (hull, flame, trail), if it owns it.</summary>
    public UpgradeDef? Worn(string slot)
    {
        if (!Bank.Wearing.TryGetValue(CurrentShip.Id, out var worn) || !worn.TryGetValue(slot, out var id))
            return null;
        var def = CurrentShip.PaintTree.Find(id);
        return def != null && Upgrades[def.Id] > 0 ? def : null;
    }

    public bool IsWorn(UpgradeDef def) => Worn(def.Branch) == def;

    /// <summary>The hull colour: the paint worn, else the ship's own.</summary>
    public uint HullColor => Worn("hull")?.ColorValue ?? Config.Ship.ColorValue;

    /// <summary>The engine flame colour: the paint worn, else the usual orange.</summary>
    public uint EngineFlameColor => Worn("flame")?.ColorValue ?? GameRenderer.FlameColor;

    /// <summary>The thrust trail colour (null = no trail).</summary>
    public uint? TrailColor => Worn("trail")?.ColorValue;

    /// <summary>Wears an owned paint in its slot, or takes it off if it's worn. False if it isn't owned.</summary>
    public bool Wear(UpgradeDef def)
    {
        if (!IsPaint(def) || Upgrades[Facilities.Livery] == 0 || Upgrades[def.Id] <= 0)
            return false;
        if (!Bank.Wearing.TryGetValue(CurrentShip.Id, out var worn))
            Bank.Wearing[CurrentShip.Id] = worn = new Dictionary<string, string>();
        if (IsWorn(def))
            worn.Remove(def.Branch);
        else
            worn[def.Branch] = def.Id;
        Audio.Play(Sfx.MenuConfirm);
        Save();
        return true;
    }

    /// <summary>Seconds left of the red "can't buy" flash / the purchase flash.</summary>
    public float DeniedFlash => _deniedFlash;
    public float BoughtFlash => _boughtFlash;

    /// <summary>The last node bought (console log, demo pilot).</summary>
    public UpgradeDef? LastBought { get; private set; }

    /// <summary>Highlights the ship picker.</summary>
    public void SelectWorkshopShipRow()
    {
        _wsRow = ShipPickerRow;
        _buyHold = 0f;
    }

    /// <summary>Highlights the page tabs.</summary>
    public void SelectWorkshopTabs()
    {
        _replacement = null;
        _wsRow = TabsRow;
        _buyHold = 0f;
    }

    /// <summary>Moves the Workshop highlight (also used by tests and the demo pilot).</summary>
    public void SelectWorkshopNode(int branch, int row)
    {
        _replacement = null;
        var branches = WorkshopTree.Branches;
        if (branches.Count == 0)
            return;
        _wsBranch = Math.Clamp(branch, 0, branches.Count - 1);
        _wsRow = Math.Clamp(row, 0, branches[_wsBranch].Nodes.Count - 1);
        _buyHold = 0f;
    }

    private void OpenWorkshop()
    {
        OpenPanel(HubPanel.Workshop);
        _pointerDown = false;
        _heldNode = null;
        _buyHold = 0f;
        _buyLatched = true;
        _deniedFlash = _boughtFlash = 0f;
        if (_wsRow >= 0)
            SelectWorkshopNode(_wsBranch, _wsRow);
        Audio.Play(Sfx.MenuConfirm);
    }

    /// <summary>Buys the next level of a node (the hold-to-buy completes here). Returns why if it can't.</summary>
    public PurchaseStatus Buy(UpgradeDef def)
    {
        var status = UpgradeRules.TryBuy(TreeOf(def), def, Upgrades, Bank);
        if (status != PurchaseStatus.Ok)
        {
            _deniedFlash = 0.35f;
            Audio.Play(Sfx.Denied);
            return status;
        }
        LastBought = def;
        _boughtFlash = 0.5f;
        if (IsPaint(def))
        {
            // New paint goes on at once
            if (!Bank.Wearing.TryGetValue(CurrentShip.Id, out var worn))
                Bank.Wearing[CurrentShip.Id] = worn = new Dictionary<string, string>();
            worn[def.Branch] = def.Id;
        }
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
        var pressed = input.Pointer && !_pointerDown;
        _pointerDown = input.Pointer;
        if (!input.Pointer)
        {
            _heldNode = null;
            _holdingButton = false;
        }
        var backPressed = input.Back && !_previousBack;
        _previousBack = input.Back;
        _deniedFlash = MathF.Max(0f, _deniedFlash - dt);
        _boughtFlash = MathF.Max(0f, _boughtFlash - dt);
        if (pausePressed || (interactPressed && !input.Confirm) || backPressed || (input.Tap && layout.Close.Contains(input.TapPosition)))
        {
            ClosePanel();
            return;
        }
        // Touch: the ship picker's arrows change ship; tapping its name highlights it
        if (input.Tap && layout.Ship.Contains(input.TapPosition))
        {
            if (layout.ShipPrev.Contains(input.TapPosition) || layout.ShipNext.Contains(input.TapPosition))
                CycleShip(layout.ShipPrev.Contains(input.TapPosition) ? -1 : 1);
            else
                Audio.Play(Sfx.MenuMove);
            SelectWorkshopShipRow();
            _buyLatched = true;
            return;
        }
        // Touch: a tab shows its page
        var pages = WorkshopPages;
        if (input.Tap)
            for (var i = 0; i < pages.Count; i++)
                if (layout.Tab(i).Contains(input.TapPosition))
                {
                    ShowWorkshopPage(pages[i]);
                    SelectWorkshopTabs();
                    Audio.Play(Sfx.MenuMove);
                    _buyLatched = true;
                    return;
                }
        var branches = WorkshopTree.Branches;
        if (branches.Count == 0)
            return;

        // Tap arrives on lift. Start a hold at first contact and never transfer its
        // charge to a different tile or the button when a finger slides.
        if (pressed)
        {
            _buyLatched = false;
            _buyHold = 0f;
            _holdingButton = ShowWorkshopButton && layout.Buy.Contains(input.PointerPosition);
        }
        if (pressed || input.Tap)
        {
            var point = pressed ? input.PointerPosition : input.TapPosition;
            for (var b = 0; b < branches.Count; b++)
                for (var r = 0; r < branches[b].Nodes.Count; r++)
                    if (layout.Node(b, r).Contains(point))
                    {
                        if (b != _wsBranch || r != _wsRow)
                        {
                            SelectWorkshopNode(b, r);
                            Audio.Play(Sfx.MenuMove);
                        }
                        if (pressed)
                            _heldNode = WorkshopSelected;
                        else if (!_buyLatched && WorkshopSelected is { } node &&
                            Facilities.Interactive(node.Id) && Upgrades[node.Id] > 0)
                        {
                            EnterFacility(node.Id);
                            return;
                        }
                    }
        }

        // Stick / D-pad / arrows: left-right between branches, up-down within one (hold to repeat). Up from the top
        // row reaches the page tabs (left-right change page), then the ship picker (left-right change ship).
        var dx = _navX.Step(input.Turn, dt);
        var dy = dx != 0 ? 0 : _navY.Step(input.Vertical, dt);
        if (_wsRow == ShipPickerRow)
        {
            if (dx != 0)
                CycleShip(dx);
            else if (dy > 0)
            {
                SelectWorkshopTabs();
                Audio.Play(Sfx.MenuMove);
            }
            else if (dy < 0)
            {
                var column = branches[Math.Clamp(_wsBranch, 0, branches.Count - 1)].Nodes.Count;
                SelectWorkshopNode(_wsBranch, column - 1);
                Audio.Play(Sfx.MenuMove);
            }
        }
        else if (_wsRow == TabsRow)
        {
            if (dx != 0)
                CyclePage(dx);
            else if (dy < 0)
            {
                SelectWorkshopShipRow();
                Audio.Play(Sfx.MenuMove);
            }
            else if (dy > 0)
            {
                SelectWorkshopNode(_wsBranch, 0);
                Audio.Play(Sfx.MenuMove);
            }
        }
        else if (dy < 0 && _wsRow == 0)
        {
            SelectWorkshopTabs();
            Audio.Play(Sfx.MenuMove);
        }
        else if (dx != 0 || dy != 0)
        {
            var branch = (_wsBranch + dx + branches.Count) % branches.Count;
            var count = branches[branch].Nodes.Count;
            var row = dy != 0 ? (_wsRow + dy + count) % count : Math.Min(_wsRow, count - 1);
            SelectWorkshopNode(branch, row);
            Audio.Play(Sfx.MenuMove);
        }

        if (_heldNode != null && (_heldNode != WorkshopSelected || !layout.Node(_wsBranch, _wsRow).Contains(input.PointerPosition)))
            _heldNode = null;
        _holdingButton &= ShowWorkshopButton && layout.Buy.Contains(input.PointerPosition);
        var holding = input.Pointer ? _heldNode != null || _holdingButton : input.Fire || input.Confirm;
        if (!holding)
        {
            _buyLatched = false;
            _buyHold = 0f;
            return;
        }
        if (WorkshopShipRow && _replacement is { } lost)
        {
            if (!_buyLatched && (_buyHold += dt) >= WorkshopTree.HoldSeconds - 1e-4f)
            {
                _buyLatched = true;
                _buyHold = 0;
                ReplaceHull(lost);
            }
            return;
        }
        if (_wsRow < 0)
        {
            // On the ship picker the button (fire, or the touch button) flies the next unlocked ship; on the tabs it
            // shows the next page
            if (!_buyLatched)
            {
                if (_wsRow == ShipPickerRow)
                    CycleShip(1);
                else
                    CyclePage(1);
            }
            _buyLatched = true;
            return;
        }
        if (_buyLatched || WorkshopSelected is not { } def)
            return;
        if (!input.Pointer && Facilities.Interactive(def.Id) && Upgrades[def.Id] > 0)
        {
            EnterFacility(def.Id);
            return;
        }
        if (input.Pointer && Facilities.Interactive(def.Id) && Upgrades[def.Id] > 0)
            return;
        // Preserve immediate button feedback for owned paint and denied purchases.
        // On a tile any short touch is inspection only.
        var wear = IsPaint(def) && Upgrades[def.Id] > 0;
        var needsHold = _heldNode != null || (!wear && WorkshopStatus(def) == PurchaseStatus.Ok);
        if (needsHold && (_buyHold += dt) < WorkshopTree.HoldSeconds - 1e-4f)
            return;
        _buyHold = 0f;
        _buyLatched = true;
        if (wear)
            Wear(def);
        else
            Buy(def);
    }

    // ---------------------------------------------------------------- round start effects

    /// <summary>Starting Cache (Workshop): a random weapon (L1), at level 2 (L2), or a choice of two at level 2 (L3).</summary>
    private void GrantStartingCache()
    {
        var level = Stats.StartingCache;
        if (level <= 0)
            return;
        var pool = Config.Weapons.Weapons.Where(w => !w.EvolutionOnly && w.Weight > 0f && !Loadout.OwnsWeapon(w)).ToList();
        if (pool.Count == 0 || Loadout.Weapons.Count >= Stats.DraftSlots(Config).Weapons)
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
            .Select(d => new Card(CardKind.NewWeapon, d.Id, d.Name, Math.Min(weaponLevel, d.MaxLevel), d.Desc, Loadout.NewWeaponDelta(), d.ColorValue, d.Icon))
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
        _balance?.Hand(this, null);
        RerollsLeft--;
        OpenCards();
        _fleeLatched = true; // the Interact press must not start charging a warp home
        Audio.Play(Sfx.MenuConfirm);
        CheckpointRound();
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
