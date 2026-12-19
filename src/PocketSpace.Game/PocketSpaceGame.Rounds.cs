using System.Numerics;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

// Round flow (GDD 7.1, 9, 10.1, 15 Phase 4): title, The Hold, countdown, the staged round,
// hold-Interact flee (the only early exit), pause (Resume only), warp-out / death beat, round summary. Every round starts fresh.
public sealed partial class PocketSpaceGame
{
    /// <summary>Touch pause button (top-right), canvas pixels.</summary>
    public UiRect PauseButton => new(Width - 20 - Safe.Right, 2 + Safe.Top, 18, 16);
    public bool PauseButtonAvailable => FlightControls || (LevelUpOpen && !Paused);

    /// <summary>Safe-area insets in canvas pixels (set by the platform); HUD and touch buttons stay inside them.</summary>
    public SafeInsets Safe { get; set; }

    private readonly Menu _titleMenu = new(150, 160);
    private readonly Menu _pauseMenu = new(150, 150, "RESUME");
    private readonly Menu _hubPauseMenu = new(150, 150, "RESUME", "STATS", "SETTINGS", "QUIT TO TITLE");
    private readonly Menu _summaryMenu = new(0, 0);
    private readonly List<(Vector2 Position, float Radius, float Damage, uint Color)> _pendingBlasts = new();
    private readonly List<Asteroid> _blastTargets = new();
    private bool _previousPause;
    private float _endTimer;
    private float _fleeTimer;
    private bool _fleeLatched; // Interact must be released (after a death, the launch press, a pause) before charging

    public Menu TitleMenu => _titleMenu;

    /// <summary>
    /// The pause menu on screen: just Resume in a round (the only ways out are the Interact warp, losing every
    /// life, or surviving to the end), Resume / Quit to Title in the hub.
    /// </summary>
    public Menu PauseMenu => Phase != GamePhase.Home ? _pauseMenu : _hubPauseMenu;
    public Menu SummaryMenu => _summaryMenu;

    /// <summary>The game is paused (pause menu on screen). Only during Countdown / Playing / the hub.</summary>
    public bool Paused { get; private set; }

    /// <summary>Seconds since the current phase began (countdown, warp-out, summary count-up).</summary>
    public float PhaseTime { get; private set; }

    public float CountdownRemaining => MathF.Max(0f, Config.Difficulty.CountdownSeconds - PhaseTime);

    public float RoundDuration => Config.Difficulty.RoundSeconds * Sector.Stages;
    public int Stage => Math.Clamp((int)(RoundTime / Config.Difficulty.RoundSeconds), 0, Sector.Stages - 1);
    public float StageTime => RoundTime - Stage * Config.Difficulty.RoundSeconds;
    public float RoundRemaining => MathF.Max(0f, RoundDuration - RoundTime);

    /// <summary>0..1 of the hold-Interact flee charge (0 when not charging).</summary>
    public float FleeProgress => Math.Clamp(_fleeTimer / MathF.Max(0.01f, WarpSeconds), 0f, 1f);

    /// <summary>Seconds of holding left until the flee warp triggers.</summary>
    public float FleeRemaining => MathF.Max(0f, WarpSeconds - _fleeTimer);

    public bool EmergencyWarp { get; private set; }
    public float WarpSeconds => Math.Max(1f, Config.Difficulty.FleeHoldSeconds - Stats[Stat.WarpReduction])
        * (EmergencyWarp ? 1 - Stats[Stat.EmergencyWarp] : 1);
    public bool FleeCharging => _fleeTimer > 0f;

    /// <summary>0..1 fade of the field during the warp-out (0 otherwise).</summary>
    public float FieldFade =>
        Phase == GamePhase.RoundEnd && LastResult?.Outcome != RoundOutcome.Died
            ? Math.Clamp(PhaseTime / MathF.Max(0.01f, Config.Difficulty.WarpOutSeconds), 0f, 1f)
            : 0f;

    /// <summary>Asteroids broken this round.</summary>
    public int AsteroidsBroken { get; private set; }

    /// <summary>The most recent round's outcome and banked ore (null before the first round).</summary>
    public RoundResult? LastResult { get; private set; }

    /// <summary>Draw the touch controls and hints. The desktop capture option can force these on.</summary>
    public bool TouchUi { get; set; }

    /// <summary>Change prompts and input as one operation, before processing the new device's first action.</summary>
    public InputDevice ActiveDevice
    {
        get;
        set
        {
            if (field == value)
                return;
            if (field == InputDevice.Touch)
                FocusVisibleRow();
            if (field == InputDevice.Touch || value == InputDevice.Touch)
                ReleaseInput();
            field = value;
            TouchUi = value == InputDevice.Touch;
        }
    }

    // A handoff acts like releasing the old controls without adding an empty simulation tick. Leave open
    // panels, selections and time guards intact, but never transfer a charge, a drag or a second tap.
    private void ReleaseInput()
    {
        _previousPause = _previousInteract = _previousBack = _previousPanelPress = false;
        _previousPadButtons = 0;
        _panelArmed = true;
        _navX.Reset();
        _navY.Reset();
        _listDrag = 0;
        _titleMenu.ReleaseInput();
        _resumeMenu.ReleaseInput();
        _summaryMenu.ReleaseInput();
        PauseMenu.ReleaseInput();
        _resetMenu.ReleaseInput();

        _tappedHand = null;
        _navDirection = 0;
        _cardArmed = CardsReady && _cardGuard <= 0f;
        _hintArmed = _hintGuard <= 0f;
        _fireLatched = _fleeLatched = false;
        if (!EmergencyWarp)
            _fleeTimer = 0;
        _recoveryTime = 0;
        CancelLaunchHold();
        CancelDocking();

        _pointerDown = _holdingButton = _buyLatched = _waitForMapRelease = false;
        HoldPortTapped = false;
        _undockReady = true;
        _undockPointer = false;
        _undockTime = 0;
        _heldNode = null;
        _buyHold = 0;
        DragPosition = null;
        _dockContact = -1;
        _tradeLatched = _facilityPress = false;
        _tradeTime = _facilityHold = _repeatTime = _axisTime = 0;
        _axisDirection = 0;
    }

    /// <summary>The thrust (0..1) the ship applied on the last step (engine sound).</summary>
    public float ShipThrust { get; private set; }

    /// <summary>Debug overlay (spawn budget, speed/HP multipliers, type mix).</summary>
    public bool ShowDebug { get; set; }

    private void LayoutMenus()
    {
        foreach (var menu in new[] { _titleMenu, _pauseMenu, _hubPauseMenu, _summaryMenu, _resumeMenu })
        {
            menu.ScreenWidth = UiWidth;
            menu.CentreY = UiHeight / 2 + 15;
        }
    }

    public void Step(in InputState input, float dt)
    {
        Time += dt;
        var pausePressed = input.Pause && !_previousPause;
        _previousPause = input.Pause;
        if (!Paused)
            UpdateJuice(dt);
        if (input.AutoFireToggle && InteractButtonVisible)
            ToggleAutoFire();
        switch (Phase)
        {
            case GamePhase.Title:
                StepAttract(dt);
                if (RunOffered)
                    StepRunOffer(input, dt); // RESUME RUN / ABANDON RUN first
                else if (UpdateMenu(_titleMenu, input, dt) >= 0)
                    EnterHome();
                break;
            case GamePhase.Home:
                StepHome(input, dt, pausePressed);
                break;
            case GamePhase.Summary:
                PhaseTime += dt;
                if (UpdateMenu(_summaryMenu, input, dt) >= 0)
                    EnterHome();
                break;
            default:
                StepRound(input, dt, pausePressed);
                if (RecordCheckpoint != null && _balance != null && RoundTime >= _nextCheckpoint)
                    CheckpointRound();
                break;
        }
        _previousInteract = input.Interact;

        // Star parallax: the layers drift against the ship's velocity while the world runs (not paused or on cards)
        if (Parallax && !Paused && SimTimeScale > 0f && HitStopRemaining <= 0f && Phase is GamePhase.Home or GamePhase.Playing or GamePhase.RoundEnd)
            Stars.Update(Config.Starfield, Ship.Velocity, dt * (Phase == GamePhase.Playing ? SimTimeScale : 1f), Width, Height);

        // Music follows the screen; the engine rumble follows the thrust input while flying
        var inRound = Phase is GamePhase.Countdown or GamePhase.Playing or GamePhase.RoundEnd;
        Audio.SetMusic(inRound ? MusicMode.Round : MusicMode.Calm, RoundTime / MathF.Max(1f, RoundDuration));
        var flying = !Paused && Ship.Alive && !ControlsHintOpen
            && ((Phase == GamePhase.Playing && SimTimeScale > 0f) || (Phase == GamePhase.Home && Panel == HubPanel.None && !Departing));
        Audio.SetThrust(flying ? ShipThrust : 0f);
        // The Motherlode's low drone while it's in the field (not over the pause menu or the warp-out)
        Audio.SetDrone(Boss != null && Phase == GamePhase.Playing && !Paused ? 1f : 0f);
    }

    /// <summary>Updates a menu and plays its move / confirm sounds.</summary>
    private int UpdateMenu(Menu menu, in InputState input, float dt)
    {
        var selection = menu.Selection;
        var chosen = menu.Update(input, dt);
        if (chosen >= 0)
            Audio.Play(Sfx.MenuConfirm);
        else if (menu.Selection != selection)
            Audio.Play(Sfx.MenuMove);
        return chosen;
    }

    /// <summary>
    /// Pauses the round or hub (pause menu). Safe to call any time, e.g. when the app is backgrounded on Android;
    /// does nothing on the title, summary or during a warp.
    /// </summary>
    public void Pause()
    {
        if (Paused || Phase is not (GamePhase.Countdown or GamePhase.Playing or GamePhase.Home) || Departing)
            return;
        CancelLaunchHold();
        CancelDocking();
        Paused = true;
        Panel = HubPanel.None;
        if (!EmergencyWarp)
            _fleeTimer = 0f;
        _fleeLatched = true;
        PauseMenu.Open();
        if (Phase == GamePhase.Home)
            Save(); // hub Iron (and Android backgrounding)
        Event?.Invoke(GameEvent.Paused, Ship.Position);
    }

    public void Resume()
    {
        if (!Paused)
            return;
        Paused = false;
        // The button that resumed must not also fire or pick a card
        _fireLatched = true;
        _cardArmed = false;
        _cardGuard = Config.LevelUp.InputGuard;
    }

    /// <summary>Return to The Hold banking 100% of the cargo, no completion bonus (GDD 9.1). Normally via the 5 s Interact hold.</summary>
    public void ReturnEarly()
    {
        if (Phase is GamePhase.Countdown or GamePhase.Playing)
            EndRound(RoundOutcome.ReturnedEarly);
    }

    // Keep the original test harness sequence, including integer wraparound for large seeds.
    private static int CardSeed(int seed) => unchecked(seed * 7919 + 1);

    /// <summary>One-shot override for the next wormhole. Never persisted in save.json.</summary>
    public int? NextRoundSeed { get; set; }
    public int? RoundSeed { get; private set; }

    // Keep rewards outside the flight and draft RNG streams. Repeating a known Seed
    // on a later trip doesn't guarantee the same loot.
    private int SalvageSeed => unchecked((RoundSeed ?? 0) ^ Bank.RoundsPlayed * 397);
    private readonly List<ModuleRoll> _salvage = [];
    private float _dropTime = -10;
    public IReadOnlyList<ModuleRoll> ModuleCargo => _salvage;
    internal ModuleRoll? RecentDrop => _salvage.Count > 0 && RoundTime - _dropTime < 2.5f ? _salvage[^1] : null;
    public bool SeedSelected { get; private set; }

    /// <summary>
    /// Starts a round from a completely fresh in-round state (GDD 7.4: no cross-round difficulty).
    /// <paramref name="seed"/> overrides the queued seed for the field and cards; <paramref name="countdown"/> false skips the 3-2-1.
    /// <paramref name="sector"/> picks the wormhole difficulty profile by id (default: the one last entered).
    /// </summary>
    public void StartRound(int? seed = null, bool countdown = true, string? sector = null)
    {
        if (NeedsReplacement(CurrentShip))
            return;
        if (sector != null)
            _sectorId = sector;
        CancelLaunchHold();
        CancelDocking();
        SeedWormhole = null;
        seed ??= NextRoundSeed;
        NextRoundSeed = null;
        SeedSelected = seed.HasValue;
        var startSeed = seed ?? _roundSeeds.Next();
        RoundSeed = startSeed;
        BeginExpedition(startSeed);
        _salvage.Clear();
        _dropTime = -10;
        _rng = new RoundRandom(startSeed);
        _cardRng = new RoundRandom(CardSeed(startSeed));
        Phase = countdown && Config.Difficulty.CountdownSeconds > 0f ? GamePhase.Countdown : GamePhase.Playing;
        // Each wormhole sector has its own sky (the hub keeps seed 0); a counter, so the sim's RNG is untouched
        _sector++;
        Stars.Seed = Config.Starfield.SectorSeeds ? _sector : 0;
        PhaseTime = 0f;
        Paused = false;
        Panel = HubPanel.None;
        ControlsHintOpen = false;
        _departTimer = -1f;
        _fleeTimer = 0f;
        EmergencyWarp = false;
        _fleeLatched = true;
        _roundClock = RoundStartTime; // 0 except in --boss-test
        Level = 1;
        Xp = 0;
        XpToNext = Config.Xp.ToNext(1);
        _xpRemainder = 0f;
        PendingLevelUps = 0;
        _cards = null;
        CacheHand = false;
        _cardArmed = false;
        _cardGuard = 0f;
        CardSelection = 0;
        LastPicked = null;
        // Permanent Workshop upgrades go through the same stat pipeline (GDD 13.4); in-round state starts fresh
        Loadout.Reset(Config);
        ApplyPermanent();
        Stats = Loadout.BuildStats(Config.Ship);
        RerollsLeft = Stats.Rerolls;
        _primedCells = 0;
        ArmorPlates = Stats.Armor;
        _hullWarned = false;
        _spawnCooldown = 0f;
        _endTimer = 0f;
        _nextSwarm = Config.Difficulty.Swarms.Count(sw => sw.Time - Config.Difficulty.SwarmWarning < StageTime);
        _swarmMarkers.Clear();
        _approaches.Clear();
        SwarmsSpawned = 0;
        LastSwarmTypes.Clear();
        _pendingBlasts.Clear();
        AsteroidsBroken = 0;
        CriticalHits = 0;
        Array.Clear(Cargo);
        Effects.Clear();
        EchoFuses.Clear();
        ResetSynergies();
        Shockwaves.Clear();
        ResetTransitions();
        Bullets.Clear();
        Particles.Clear();
        Pickups.Clear();
        Asteroids.Clear();
        ResetBoss();
        ResetEncounters();
        ResetFeat();
        _balance = RecordBalance == null ? null : new BalanceLog(this);
        _fireLatched = true;
        SpawnShip();
        RunDirector(seed: true);
        BeginArrival(Ship.Position, Sector.ColorValue); // out of the wormhole: the white clears, a ripple leaves the ship
        if (Phase == GamePhase.Playing)
        {
            Event?.Invoke(GameEvent.RoundStarted, Ship.Position);
            GrantStartingCache();
        }
        CheckpointRound();
    }

    private void StepAttract(float dt)
    {
        UpdateAsteroids(dt);
        UpdateParticles(dt);
        _spawnCooldown -= dt;
        RunDirector(seed: false);
    }

    private void StepRound(in InputState input, float dt, bool pausePressed)
    {
        if (Paused)
        {
            if (input.Interact && !_previousInteract && PauseWarpPrompt.W > 0)
            {
                Resume();
                _fleeLatched = false;
                return;
            }
            if (UpdateMenu(_pauseMenu, input, dt) == 0 || pausePressed)
                Resume();
            return;
        }
        // The touch pause button: pressed while flying, tapped over the level-up cards (no flight controls there)
        if (Phase is GamePhase.Countdown or GamePhase.Playing
            && (pausePressed || (input.FieldTap && PauseButton.Contains(input.FieldTapPosition))
                || (input.Tap && !SplitScreen && _cards != null && PauseButton.Contains(input.TapPosition))))
        {
            Pause();
            return;
        }
        if (ControlsHintOpen && Phase is GamePhase.Countdown or GamePhase.Playing)
        {
            StepControlsHint(input, dt); // the round (countdown included) waits until it's dismissed
            return;
        }

        PhaseTime += dt;
        if (!input.Interact)
        {
            _fleeLatched = false;
            if (!EmergencyWarp)
                _fleeTimer = 0f; // releasing cancels a manual charge
        }
        switch (Phase)
        {
            case GamePhase.Countdown:
                // Field frozen; the ship may turn to line up
                Ship.Angle += ShipSteering.Steer(Controls, input, Ship.Angle, Stats.TurnSpeed, dt).Turn;
                UpdateParticles(dt);
                UpdateEffects(dt);
                if (!input.Fire)
                    _fireLatched = false;
                if (PhaseTime >= Config.Difficulty.CountdownSeconds)
                {
                    Phase = GamePhase.Playing;
                    PhaseTime = 0f;
                    Ship.Invulnerable = Stats.Invulnerability;
                    Event?.Invoke(GameEvent.RoundStarted, Ship.Position);
                    GrantStartingCache();
                }
                return;
            case GamePhase.RoundEnd:
                if (_hitStop > 0f)
                {
                    _hitStop -= dt; // the death beat starts with the hit-stop
                    return;
                }
                UpdateEffects(dt);
                UpdateAsteroids(dt);
                UpdatePickups(dt);
                UpdateParticles(dt);
                _endTimer -= dt;
                if (_endTimer <= 0f)
                    EnterSummary();
                return;
        }

        // Hit-stop: the whole round holds for a beat (big breaks, ship death); the level-up transition waits too
        if (_hitStop > 0f)
        {
            _hitStop = MathF.Max(0f, _hitStop - dt);
            _previousFire = input.Fire;
            return;
        }

        UpdateLevelUpTransition(dt);
        if (_cards != null)
        {
            // Level-up cards: input only once they're fully in; the sim is stopped (a held flee charge is frozen,
            // not lost) except while it eases down (intro)
            _previousFire = input.Fire;
            // (not when Leave shares the confirm button: then that press picks)
            if (input.Interact && !_previousInteract && !input.Confirm && CanReroll && CardsReady)
                Reroll();
            else if (input.Tap && RerollButton.W > 0 && RerollButton.Contains(input.TapPosition) && CanReroll && CardsReady)
                Reroll();
            else
                UpdateCards(input, dt);
            if (SimTimeScale <= 0f)
                return;
        }
        _previousFire = input.Fire;
        if (!input.Fire)
            _fireLatched = false;

        // Slow motion while the level-up eases the sim down or back up; full speed otherwise
        dt *= SimTimeScale;
        if (dt <= 0f)
            return;
        var stage = Stage;
        _roundClock += dt;
        if (stage != Stage)
            NextStage();
        UpdateShip(input, dt);
        UpdateWeapons(Firing(input) && Ship.Alive, dt);
        UpdateRecovery(dt);
        UpdateSwarms();
        AdvanceApproaches(dt);

        UpdateBullets(dt);
        UpdateEffects(dt);
        UpdateAsteroids(dt);
        UpdateOrbits();
        UpdateBoss(dt);
        UpdateEncounters(dt);
        if (Phase != GamePhase.Playing)
            return;
        UpdateComets();
        UpdateBurns(dt);
        UpdatePickups(dt);
        UpdateParticles(dt);

        Collide();
        if (Phase != GamePhase.Playing)
            return; // hull destroyed
        ResolveBlasts();
        if (Phase != GamePhase.Playing)
            return;
        UpdateHullWarning();

        // End of the last stage: auto-return with the completion bonus
        if (_roundClock >= RoundDuration - 1e-6)
        {
            _roundClock = RoundDuration;
            EndRound(RoundOutcome.Survived);
            return;
        }

        // Hold Interact to flee: the ship flies and fights normally while the charge builds; dying cancels it
        if (Stats[Stat.EmergencyWarp] > 0 && HullHp <= Stats.Hull * 0.25f)
            EmergencyWarp = true;
        bool recovering = RecoverWreck(input.Interact, dt);
        if (!recovering && Ship.Alive && (EmergencyWarp || input.Interact && !_fleeLatched))
        {
            _fleeTimer += dt;
            if (_fleeTimer >= WarpSeconds - 1e-4f)
            {
                EndRound(RoundOutcome.ReturnedEarly);
                return;
            }
        }
        else
            _fleeTimer = 0f;

        _spawnCooldown -= dt;
        RunDirector(seed: false);
    }

    /// <summary>Volatile blasts queued this tick: ring, chip rocks in range (may chain), lethal to the ship.</summary>
    private void ResolveBlasts()
    {
        var hit = false;
        for (var guard = 0; _pendingBlasts.Count > 0 && guard < 128; guard++)
        {
            var (position, radius, damage, color) = _pendingBlasts[^1];
            _pendingBlasts.RemoveAt(_pendingBlasts.Count - 1);
            AddEffect(EffectKind.Ring, position, position, radius, 0.35f, GameRendererColors.Danger);
            AddEffect(EffectKind.Ring, position, position, radius * 0.6f, 0.25f, color);
            Burst(position, Vector2.Zero, 10);
            RaiseShockwave(position, ShockwaveSize.Large, ShockwaveColors.Blast, radius);
            AddShake(Config.Juice.Shake.Volatile);
            Event?.Invoke(GameEvent.Explosion, position);

            _blastTargets.Clear();
            foreach (var a in Asteroids)
            {
                var reach = radius + a.Radius;
                if (WrappedDistanceSq(position, a.Position) <= reach * reach)
                    _blastTargets.Add(a);
            }
            foreach (var a in _blastTargets)
                DamageAsteroid(a, damage, WrappedDelta(position, a.Position), a.Position, "volatile");

            hit |= Ship.Alive && ShipTouches(position, radius);
        }
        _pendingBlasts.Clear();
        // Finish the chain before a fatal hit commits the round and clears pending blasts.
        if (hit)
            HitShip("blast");
    }

    /// <summary>Banks the cargo for the outcome (GDD 9.1) at once, then plays the warp-out or death beat.</summary>
    private void EndRound(RoundOutcome outcome)
    {
        if (Phase is not (GamePhase.Countdown or GamePhase.Playing))
            return;
        var diff = Config.Difficulty;
        var collected = (int[])Cargo.Clone();
        var banked = CargoRules.Bank(collected, outcome, diff, Sector);
        if (ActiveExperiment != Experiment.Off && outcome != RoundOutcome.Died)
            for (int i = 0; i < banked.Length; i++)
                banked[i] += collected[i];
        var chest = -1;
        var chestAmount = 0;
        if (outcome == RoundOutcome.Survived && diff.SurvivorChest > 0)
        {
            chest = CargoRules.RichestUnlocked(Config);
            if ((uint)chest < (uint)banked.Length)
            {
                chestAmount = diff.SurvivorChest;
                banked[chest] += chestAmount;
            }
            else
                chest = -1;
        }
        var overflow = 0;
        for (var i = 0; i < banked.Length; i++)
        {
            var accepted = Math.Min(banked[i], Math.Max(0, Stats.BaseCapacity - Bank.Amounts[i]));
            overflow += banked[i] - accepted;
            if (i == chest)
                chestAmount = Math.Max(0, chestAmount - (banked[i] - accepted));
            banked[i] = accepted;
        }
        LastResult = new RoundResult
        {
            Outcome = outcome,
            Seconds = RoundTime,
            AsteroidsBroken = AsteroidsBroken,
            Level = Level,
            Sector = Sector.Id,
            SectorLabel = Sector.Label,
            Collected = collected,
            Banked = banked,
            ChestResource = chest,
            ChestAmount = chestAmount,
            Overflow = overflow,
            Salvage = [.. _salvage],
            CompletionBonus = outcome == RoundOutcome.Survived ? Sector.Bonus(diff) : 0,
            MotherlodesCracked = MotherlodesCrackedThisRound,
            Boss = Sector.Boss,
            Ship = CurrentShip.Id,
        };
        if (outcome != RoundOutcome.Died)
            foreach (var item in _salvage)
                Bank.Modules.Collect(item);
        _salvage.Clear();
        int visitSeed = SalvageSeed ^ 0x17be5a91;
        Bank.Add(LastResult);
        LastResult.UnlockedShip = UnlockAfter(LastResult);
        FinishExpedition(LastResult);
        Bank.Visitor = Upgrades[Facilities.Exchange] > 0
            ? Bank.Hold.Traders.Return(_roundClock - RoundStartTime, Config.Difficulty.TraderRotationSeconds,
                visitSeed, (int)Stats[Stat.TraderChance], (int)Stats[Stat.TraderStock])
            : null;
        if (outcome == RoundOutcome.Died)
            LoseHull();
        _hubLayoutStale = true; // the hub's structures move after every round
        Save(); // autosave the banked cargo before the warp-out (round end, never mid-round)
        DiscardRun(); // no run snapshot outlives its round

        Phase = GamePhase.RoundEnd;
        PhaseTime = 0f;
        Paused = false;
        _fleeTimer = 0f;
        EmergencyWarp = false;
        var hitStop = _hitStop; // a fatal hit still lands with its beat
        ResetTransitions();
        _hitStop = hitStop;
        _cards = null;
        CacheHand = false;
        PendingLevelUps = 0;
        _swarmMarkers.Clear();
        _approaches.Clear();
        _pendingBlasts.Clear();
        Bullets.Clear();
        EnemyShots.Clear();
        _endTimer = outcome == RoundOutcome.Died ? diff.DeathBeatSeconds : diff.WarpOutSeconds;
        if (outcome != RoundOutcome.Died)
            Audio.Play(Sfx.WarpOut);
        if (_balance is { } log)
        {
            _balance = null;
            log.Finish(this, LastResult);
            if (log.MissingOpening)
                RecordCheckpoint?.Invoke(log);
            else
                RecordBalance?.Invoke(log);
        }
        Event?.Invoke(GameEvent.RoundEnded, Ship.Position);
    }

    private void EnterSummary()
    {
        Phase = GamePhase.Summary;
        PhaseTime = 0f;
        Ship.Alive = false;
        Asteroids.Clear();
        ResetBoss();
        ResetEncounters();
        ResetFeat();
        Bullets.Clear();
        Pickups.Clear();
        Particles.Clear();
        Effects.Clear();
        EchoFuses.Clear();
        ResetSynergies();
        Shockwaves.Clear();
        _summaryMenu.Open();
        if (LastResult?.Outcome != RoundOutcome.Died)
            _arriveTime = 0f; // out of the warp: the white-out clears over the summary
    }
}
