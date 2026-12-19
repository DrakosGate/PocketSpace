using System.Numerics;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

/// <summary>What the Interact button would do in the hub right now.</summary>
public enum HubTarget
{
    None,

    /// <summary>The mothership's hangar bay: opens The Hold map.</summary>
    Base,

    /// <summary>A wormhole (<see cref="PocketSpaceGame.NearbyWormhole"/>): warps to The Belt at the chosen Risk, then the countdown.</summary>
    Wormhole,
    Trader,
}

// The Hold (GDD 10.1): the ship flies a single wrapping screen with the mothership and three
// wormholes (one per difficulty profile) at seeded random positions, re-rolled after each round.
// Slow practice rocks are harmless, split when shot and drop a little ore that
// is banked straight into the inventory. No lives, XP or level-ups here.
public sealed partial class PocketSpaceGame
{
    internal const string HoldName = "The Hold";
    internal const string BeltName = "The Asteroid Belt";
    internal const string BeltShortName = "The Belt";

    /// <summary>Radius of the hangar bay's Interact zone (the Interact range is measured from its edge).</summary>
    public const float BaseRadius = HubLayout.HangarRadius;

    /// <summary>Seconds the ship coasts out of the hangar bay on launch (interruptible).</summary>
    public const float LaunchSeconds = 0.8f;

    /// <summary>Launch speed out of the hangar, px/s.</summary>
    public const float LaunchSpeed = 95f;

    private float _launchTimer;

    /// <summary>The ship is launching out of the mothership's hangar (hub entry or undocking).</summary>
    public bool Launching => Phase == GamePhase.Home && _launchTimer > 0f;

    /// <summary>0..1 through the hangar launch.</summary>
    public float LaunchProgress => Launching ? 1f - _launchTimer / LaunchSeconds : 1f;

    private const float DockSeconds = 0.55f;
    private float _dockTime, _approachAngle;
    private Vector2 _approachStart;
    public bool Docking => _dockTime is > 0 and < DockSeconds;
    internal float DockProgress => _dockTime / DockSeconds;
    internal bool InBay => WorkshopOpen || (_dockFromMap && Panel is HubPanel.Trader or HubPanel.Facility or HubPanel.Modules);
    internal float BayScale => InBay || Docking ? Math.Clamp((1 - _dockTime / DockSeconds) * 2.5f, 0, 1) :
        Launching ? Math.Min(1, 0.25f + LaunchProgress * 4) : 1;

    private void DockAtHold()
    {
        _waitForMapRelease = false;
        _launchTimer = _dockTime = 0;
        _approachStart = Ship.Position;
        _approachAngle = Ship.Angle;
        Ship.Spin = ShipThrust = 0;
        Ship.Thrusting = false;
        Ship.Velocity = Vector2.Zero;
        _port = HoldMapLayout.Index(HoldMapLayout.Ships);
        _mapGrowth = HoldScale;
        _mapZoom = TargetZoom;
        _holdDevice = ActiveDevice;
    }

    private void CancelDocking()
    {
        if (!Docking)
            return;
        _dockTime = 0;
        Ship.Position = _approachStart;
        Ship.Angle = _approachAngle;
    }

    private void StepDocking(float dt)
    {
        _dockTime = _dockTime + dt >= DockSeconds - 1e-6f ? DockSeconds : _dockTime + dt;
        var t = _dockTime / DockSeconds;
        var layout = Layout;
        var to = WrappedDelta(_approachStart, layout.Hangar);
        // Line up just outside the mouth, even on approaches from behind the bay.
        var control = to + new Vector2(0, layout.BayDir * 18);
        Ship.Position = Wrap(_approachStart + (2 * (1 - t) * control + t * to) * t);
        float angle = layout.BayDir > 0 ? 0 : MathF.PI;
        Ship.Angle = _approachAngle + MathF.IEEERemainder(angle - _approachAngle, MathF.Tau) * Math.Min(1, 2 * t);
        if (_dockTime == DockSeconds)
        {
            OpenHoldMap();
            Audio.Play(Sfx.MenuConfirm);
        }
    }

    private void LaunchFromBay()
    {
        var layout = Layout;
        Ship.Position = Wrap(layout.Hangar - new Vector2(0f, layout.BayDir * 3f));
        Ship.Angle = layout.BayDir > 0 ? MathF.PI : 0f;
        Ship.Velocity = new Vector2(0f, layout.BayDir * LaunchSpeed);
        _launchTimer = LaunchSeconds;
    }

    private float _departTimer = -1f;
    private float _hubRespawn;
    private int _hubRockTarget;
    private bool _previousInteract;
    private bool _hubLayoutStale = true; // re-roll on the first hub entry and after every round
    private int _departWormhole = -1;
    private (int Seed, int Width, int Height, SafeInsets Safe, DifficultyConfig Config, int Slots, HubLayout.Result Result)? _layoutCache;

    internal float HoldScale => 0.5f + 0.5f * (Bank.Modules.HoldSlots - 1) / (Modules.HoldSlots - 1);

    /// <summary>Seed of the current hub layout: kept while in the hub, re-rolled after each round.</summary>
    public int HubSeed { get; private set; }

    /// <summary>The current hub layout (recomputed only when the seed, canvas, safe area or tuning changes).</summary>
    public HubLayout.Result Layout
    {
        get
        {
            var difficulty = Config.Difficulty;
            if (_layoutCache is { } c && c.Seed == HubSeed && c.Width == Width && c.Height == Height && c.Safe == Safe
                && c.Slots == Bank.Modules.HoldSlots && ReferenceEquals(c.Config, difficulty) && c.Result.Wormholes.Length == difficulty.Wormholes.Count)
                return c.Result;
            var result = HubLayout.Generate(
                HubSeed, Width, Height, Safe, difficulty.Wormholes.Select(w => w.Size).ToArray(), difficulty.Hub.InteractRange);
            _berth = TraderBerth(result);
            // Reserve the mature footprint so construction never moves the gates or the trader.
            result = result with { Hull = new(MathF.Round(result.Hull.X * HoldScale), Math.Max(7, MathF.Round(result.Hull.Y * HoldScale))) };
            _layoutCache = (HubSeed, Width, Height, Safe, difficulty, Bank.Modules.HoldSlots, result);
            return result;
        }
    }

    /// <summary>The hangar bay mouth on the mothership (hub): the Workshop's Interact point.</summary>
    public Vector2 BasePosition => Layout.Hangar;

    /// <summary>The mothership's hull centre (hub).</summary>
    public Vector2 MothershipPosition => Layout.Base;

    /// <summary>Wormhole centres (hub), indexed like difficulty.json "wormholes".</summary>
    public IReadOnlyList<Vector2> WormholePositions => Layout.Wormholes;

    public IReadOnlyList<WormholeDef> Wormholes => Config.Difficulty.Wormholes;

    /// <summary>The wormhole in Interact range (nearest wins), or -1.</summary>
    public int NearbyWormhole => FindNearby().Wormhole;

    /// <summary>The wormhole the ship is being pulled into (-1 when not departing).</summary>
    public int DepartingWormhole => Departing ? _departWormhole : -1;

    /// <summary>The ship is being pulled into the wormhole (the short warp before a round).</summary>
    public bool Departing => Phase == GamePhase.Home && _departTimer >= 0f;

    /// <summary>0..1 through the wormhole warp transition.</summary>
    public float DepartProgress =>
        Departing ? Math.Clamp(_departTimer / MathF.Max(0.01f, Config.Difficulty.Hub.DepartSeconds), 0f, 1f) : 0f;

    /// <summary>The structure in Interact range of the ship (hub only); the nearest (edge distance) wins.</summary>
    public HubTarget NearbyTarget => FindNearby().Target;

    private (HubTarget Target, int Wormhole) FindNearby()
    {
        if (Phase != GamePhase.Home || Departing || !Ship.Alive)
            return (HubTarget.None, -1);
        var range = Config.Difficulty.Hub.InteractRange;
        var best = float.MaxValue;
        var target = HubTarget.None;
        var wormhole = -1;
        var baseGap = MathF.Sqrt(WrappedDistanceSq(Ship.Position, BasePosition)) - BaseRadius;
        if (baseGap <= range)
        {
            best = baseGap;
            target = HubTarget.Base;
        }
        var positions = WormholePositions;
        for (var i = 0; i < positions.Count; i++)
        {
            var gap = MathF.Sqrt(WrappedDistanceSq(Ship.Position, positions[i])) - Wormholes[i].Size;
            if (gap <= range && gap < best)
            {
                best = gap;
                target = HubTarget.Wormhole;
                wormhole = i;
            }
        }
        if (Bank.Visitor != null)
        {
            var gap = MathF.Sqrt(WrappedDistanceSq(Ship.Position, TraderPosition)) - 10;
            if (gap <= range && gap < best)
                return (HubTarget.Trader, -1);
        }
        return (target, wormhole);
    }

    // Keep Launch and the hangar action in their usual position at The Hold. In The Belt the
    // thumb rests on Brake. Escape sits above it, separated from both frequent actions.
    public UiRect InteractButton => Phase == GamePhase.Home
        ? new(Width - 30 - Safe.Right, Height - 30 - Safe.Bottom, 26, 26)
        : new(Width - 40 - Safe.Right, Height - 82 - Safe.Bottom, 24, 24);

    internal const string RecoverLabel = "HOLD WARP TO RECOVER";
    internal string DockLabel => NearbyTarget == HubTarget.Trader ? "BARTER" : "HOLD TO DOCK";

    // The visible prompt is a second Interact button. Keep the seed editor's own target separate.
    public UiRect WarpPrompt
    {
        get
        {
            if (Paused && !SplitScreen)
                return PauseWarpPrompt;
            if (!FlightButtonsAvailable)
                return default;
            if (Phase == GamePhase.Playing)
                return NearWreck ? WreckLabel : default;
            if (NearbyTarget == HubTarget.Wormhole)
            {
                int i = NearbyWormhole;
                var box = LaunchBox(i);
                return CanLaunch(i) ? box with { H = SeedButton(i).Y - box.Y } : default;
            }
            if (NearbyTarget is not (HubTarget.Base or HubTarget.Trader) || (Launching && NearbyTarget == HubTarget.Base))
                return default;
            int top = Safe.Top + (SplitScreen ? 2 : ScreenRenderer.HubStripHeight(this) + 2);
            int bottom = Height - Safe.Bottom - 24;
            // Keep the button off the hull and the ship's path into the bay.
            var at = TraderPosition - new Vector2(0, 31);
            if (NearbyTarget == HubTarget.Base)
            {
                float clearance = HubLayout.HullExtent(Layout.Hull).Y + 3;
                float above = MothershipPosition.Y - clearance - 21, below = MothershipPosition.Y + clearance;
                bool useTop = below > bottom || (above >= top && Layout.BayDir > 0);
                at = new(BasePosition.X, useTop ? above : below);
            }
            int w = PixelFont.MeasurePixels(DockLabel, 1) + 26;
            return new(Math.Clamp((int)at.X - w / 2, Safe.Left + 2, Width - Safe.Right - w - 2),
                Math.Clamp((int)at.Y, top, bottom), w, 21);
        }
    }

    internal UiRect WreckLabel
    {
        get
        {
            int width = PixelFont.MeasurePixels(NearWreck ? RecoverLabel : "WRECK", 1) + 8;
            return new(Math.Clamp((int)WreckPosition.X - width / 2, 0, Width - width),
                (int)WreckPosition.Y + (WreckPosition.Y > Height / 2 ? -39 : 17), width, 18);
        }
    }

    internal UiRect PauseWarpPrompt
    {
        get
        {
            if (!Paused || Phase != GamePhase.Playing || _cards != null || ControlsHintOpen)
                return default;
            var last = PauseMenu.ItemRect(PauseMenu.Items.Length - 1);
            return new(8, last.Y + last.H + 2, UiWidth - 16, 19);
        }
    }

    public UiRect SecondWarpPrompt => SplitScreen && Paused ? PauseWarpPrompt : SplitScreen && Phase == GamePhase.Home && FlightButtonsAvailable &&
        NearbyTarget != HubTarget.None && (NearbyTarget != HubTarget.Wormhole || CanLaunch(NearbyWormhole))
            ? new(6, UiSafe.Top + ScreenRenderer.HubStripHeight(this) + PixelFont.Height(2) + PixelFont.LineHeight() + 12,
                UiWidth - 12, PixelFont.Height() + 14) : default;

    public UiRect AutoFireButton => Phase == GamePhase.Home
        ? new(InteractButton.X - 26, InteractButton.Y + 4, 22, 22)
        : new(Width - (Config.Ship.Anchored ? 42 : 84) - Safe.Right, Height - 42 - Safe.Bottom, 28, 28);

    public UiRect BrakeButton => Phase == GamePhase.Home
        ? new(AutoFireButton.X - 30, InteractButton.Y, 26, 26)
        : new(Width - 48 - Safe.Right, Height - 48 - Safe.Bottom, 40, 40);

    public bool BrakeButtonAvailable => FlightButtonsAvailable && (Phase == GamePhase.Home || !Config.Ship.Anchored);
    public bool BrakeButtonVisible => TouchUi && BrakeButtonAvailable;

    /// <summary>Keep the hit areas known even before the first finger reveals the flight buttons.</summary>
    public bool FlightButtonsAvailable => FlightControls && Phase != GamePhase.Countdown;
    public bool InteractButtonVisible => TouchUi && FlightButtonsAvailable;

    /// <summary>
    /// The ship is under the player's control: the hub with no panel open, the countdown and the round, with no
    /// pause menu, level-up cards or controls hint over them. Only then are the touch stick and fire live
    /// (<see cref="TouchInput.Flight"/>); everywhere else touch is taps and drags on the UI.
    /// </summary>
    public bool FlightControls =>
        !Paused && !ControlsHintOpen && Panel == HubPanel.None
        && (Phase == GamePhase.Countdown || (Phase == GamePhase.Playing && _cards == null) || (Phase == GamePhase.Home && !Departing));

    /// <summary>Enters the hub (from the title or the summary) with the ship at the centre and a fresh rock field.</summary>
    private void EnterHome()
    {
        var fromSummary = Phase == GamePhase.Summary;
        if (Bank.LostHulls.Contains(CurrentShip.Id))
            SelectShip(Ships[0].Id);
        Phase = GamePhase.Home;
        _muteAutoFireAtHold = Settings.AutoFire == true;
        if (_hubLayoutStale)
        {
            HubSeed = _rng.Next();
            _hubLayoutStale = false;
        }
        Stars.Seed = 0;
        PhaseTime = 0f;
        Panel = HubPanel.None;
        Paused = false;
        _departTimer = -1f;
        _launchTimer = 0f;
        _fleeTimer = 0f;
        _roundClock = 0;
        _cards = null;
        CacheHand = false;
        PendingLevelUps = 0;
        _swarmMarkers.Clear();
        _approaches.Clear();
        _pendingBlasts.Clear();
        // The hub flies with the base ship (plus Workshop upgrades) and starting weapon; round loadouts don't carry over
        Loadout.Reset(Config);
        ApplyPermanent();
        Stats = Loadout.BuildStats(Config.Ship);
        _primedCells = 0;
        Asteroids.Clear();
        ResetBoss();
        Bullets.Clear();
        Pickups.Clear();
        Particles.Clear();
        Effects.Clear();
        EchoFuses.Clear();
        ResetSynergies();
        Shockwaves.Clear();
        ResetTransitions();
        SpawnShip();
        Ship.Invulnerable = 0f;
        if (fromSummary)
            BeginArrival(Ship.Position, ShockwaveColors.Neutral); // warped home: the white clears around the ship
        else
            LaunchFromBay();
        _fireLatched = true;
        var hub = Config.Difficulty.Hub;
        _hubRockTarget = _rng.Next(hub.RocksMin, Math.Max(hub.RocksMin, hub.RocksMax) + 1);
        for (var i = 0; i < _hubRockTarget; i++)
            SpawnHubRock(anywhere: true);
        _hubRespawn = hub.RespawnSeconds;
        Event?.Invoke(GameEvent.HomeEntered, Centre);
        Save(); // autosave: back at The Hold
    }

    private void StepHome(in InputState input, float dt, bool pausePressed)
    {
        var interactPressed = input.Interact && !_previousInteract;
        if (Paused)
        {
            if (Panel != HubPanel.None)
            {
                StepPausePanel(input, dt, pausePressed, interactPressed);
                return;
            }
            var choice = UpdateMenu(PauseMenu, input, dt);
            if (pausePressed || choice == 0 || (input.Back && !_previousBack))
                Resume();
            else if (choice == 1)
                OpenPanel(HubPanel.Stats);
            else if (choice == 2)
                OpenPanel(HubPanel.Settings);
            else if (choice == PauseMenu.Items.Length - 1)
                EnterTitle();
            _previousBack = input.Back;
            return;
        }
        if (_waitForMapRelease)
        {
            if (input.Pointer)
                return;
            _waitForMapRelease = false;
        }
        if (Panel is HubPanel.Trader or HubPanel.Modules or HubPanel.Facility)
        {
            StepDock(input, dt, pausePressed, interactPressed);
            return;
        }
        if (WorkshopOpen)
        {
            StepWorkshop(input, dt, pausePressed, interactPressed);
            return;
        }

        PhaseTime += dt;
        if (Departing)
        {
            // Pulled into the wormhole: spiral in and shrink, then start the round
            _departTimer += dt;
            var t = DepartProgress;
            var to = WrappedDelta(Ship.Position, WormholePositions[Math.Clamp(_departWormhole, 0, WormholePositions.Count - 1)]);
            Ship.Position = Wrap(Ship.Position + to * MathF.Min(1f, dt * (3f + 10f * t)));
            Ship.Angle += dt * (4f + 20f * t);
            Ship.Velocity = Vector2.Zero;
            Ship.Thrusting = false;
            UpdateAsteroids(dt);
            UpdatePickups(dt);
            UpdateParticles(dt);
            UpdateEffects(dt);
            if (_departTimer >= Config.Difficulty.Hub.DepartSeconds)
            {
                StartRound();
                OfferControlsHint(); // first thing in each zone until hidden for good
            }
            return;
        }

        if (pausePressed || (input.FieldTap && PauseButton.Contains(input.FieldTapPosition)))
        {
            Pause();
            return;
        }

        // Stay in flight input mode until the approach finishes so the same finger can keep holding.
        if (Docking || (interactPressed && NearbyTarget == HubTarget.Base))
        {
            if (!Docking)
                DockAtHold();
            if (!input.Interact || input.InteractCanceled || input.Back || ActiveDevice != _holdDevice)
                CancelDocking();
            else
                StepDocking(dt);
            return;
        }

        // Keep the ship at the selected wormhole during the launch hold.
        if (StepLaunchButton(input, interactPressed, dt))
            return;

        if (!input.Fire)
            _fireLatched = false;
        // Coasting out of the hangar; any steering, thrust or fire takes over at once
        if (_launchTimer > 0f && (input.Brake || input.Turn != 0f || input.Thrust > 0f || input.Move != Vector2.Zero || (input.Fire && !_fireLatched)))
            _launchTimer = 0f;
        var launching = _launchTimer > 0f;
        if (launching)
            _launchTimer = MathF.Max(0f, _launchTimer - dt);
        UpdateShip(launching ? default : input, dt);
        UpdateWeapons(Firing(input) && Ship.Alive && !launching, dt);
        UpdateBullets(dt);
        UpdateEffects(dt);
        UpdateAsteroids(dt);
        UpdatePickups(dt);
        UpdateParticles(dt);
        CollideProjectiles(); // rocks never touch the ship here: no ship collision, no death
        _pendingBlasts.Clear();
        UpdateHubRocks(dt);

        if (interactPressed && NearbyTarget == HubTarget.Trader)
            Interact(NearbyTarget, -1);
    }

    private void Interact(HubTarget target, int wormhole)
    {
        switch (target)
        {
            case HubTarget.Trader:
                OpenDock(HubPanel.Trader);
                break;
            case HubTarget.Wormhole when CanLaunch(wormhole):
                Save(); // hub Iron picked up since the last save
                _departWormhole = wormhole;
                _sectorId = Wormholes[wormhole].Id; // the round uses this wormhole's difficulty profile
                _departTimer = 0f;
                Bullets.Clear();
                Audio.Play(Sfx.WarpOut);
                var at = WormholePositions[wormhole];
                AddEffect(EffectKind.Ring, at, at, 40f + Wormholes[wormhole].Size, 0.6f, Wormholes[wormhole].ColorValue);
                break;
        }
    }

    // Keeps ~rocksMin..rocksMax rocks drifting: one more every respawnSeconds while below the target
    private void UpdateHubRocks(float dt)
    {
        var hub = Config.Difficulty.Hub;
        if (Asteroids.Count >= _hubRockTarget)
        {
            _hubRespawn = hub.RespawnSeconds;
            return;
        }
        _hubRespawn -= dt * (Asteroids.Count < hub.RocksMin ? 1.5f : 1f);
        if (_hubRespawn > 0f)
            return;
        _hubRespawn = hub.RespawnSeconds;
        _hubRockTarget = _rng.Next(hub.RocksMin, Math.Max(hub.RocksMin, hub.RocksMax) + 1);
        SpawnHubRock(anywhere: false);
    }

    private void SpawnHubRock(bool anywhere)
    {
        var type = Config.Asteroids.Types.Find(t => t.Id == Config.Difficulty.Hub.RockType) ?? Config.Asteroids.Types[0];
        if (Stats[Stat.HubRareChance] > 0 && _rng.NextDouble() < Stats[Stat.HubRareChance])
        {
            // Keep the natural ore weights, without combat timers, comets or explosions.
            var iron = IronIndex;
            float total = 0;
            foreach (var t in Config.Asteroids.Types)
                if (!t.Comet && t.ResourceIndex != iron)
                    total += t.Weight;
            float pick = Rand(0, total);
            foreach (var t in Config.Asteroids.Types)
                if (!t.Comet && t.ResourceIndex != iron && (pick -= t.Weight) < 0)
                {
                    type = t;
                    break;
                }
        }
        var size = _rng.NextDouble() < 0.4 ? AsteroidSize.Large : AsteroidSize.Medium;
        if (!anywhere)
        {
            SpawnAtEdge(type, size);
            return;
        }
        // Initial field: random spots clear of the ship and the structures
        var position = Centre;
        var positions = WormholePositions;
        for (var attempt = 0; attempt < 20; attempt++)
        {
            position = new Vector2(Rand(0, Width), Rand(0, Height));
            var clear = WrappedDistanceSq(position, Ship.Position) > 60f * 60f
                && Layout.HullDistance(position) > 24f;
            for (var i = 0; clear && i < positions.Count; i++)
                clear = WrappedDistanceSq(position, positions[i]) > MathF.Pow(HubLayout.WormholeExtent(Wormholes[i].Size) + 12f, 2);
            if (clear)
                break;
        }
        Asteroids.Add(CreateAsteroid(type, size, position, RandomDirection()));
    }

    private void EnterTitle()
    {
        Save();
        NextRoundSeed = null;
        Phase = GamePhase.Title;
        Paused = false;
        Panel = HubPanel.None;
        _departTimer = -1f;
        Ship.Alive = false;
        _roundClock = 0;
        Asteroids.Clear();
        ResetBoss();
        Bullets.Clear();
        Pickups.Clear();
        Particles.Clear();
        Effects.Clear();
        EchoFuses.Clear();
        ResetSynergies();
        Shockwaves.Clear();
        ResetTransitions();
        _trauma = 0f;
        _arriveTime = -1f;
        _titleMenu.Open();
        RunDirector(seed: true);
    }

    private void ClampHubToField()
    {
        Ship.Position = Wrap(Ship.Position);
        foreach (var a in Asteroids)
            a.Position = Wrap(a.Position);
    }
}
