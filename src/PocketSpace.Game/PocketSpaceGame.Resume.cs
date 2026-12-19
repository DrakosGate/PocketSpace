using System.Numerics;
using System.Text.Json;

namespace PocketSpace.Game;

// Keeping a run alive when the OS closes the backgrounded app (iOS often does; a phone call or another app can be
// enough). Backgrounding mid-round writes run.snapshot beside save.json (RunSnapshot). The next launch offers it once
// on the title, RESUME RUN or ABANDON RUN, and deletes it whichever is picked, so it can't be used to rewind; resuming
// lands on the pause menu. Abandoning is quitting mid-round: nothing is banked. Coming back to the foreground, the
// round ending or a new round starting deletes it too, since it only matters if the process is killed.
//
// Everything the simulation reads is saved: the field, the ship, the loadout, the level-up hand and queue, the timers,
// cargo, XP, the boss and the swarms. Presentation is dropped (particles, shockwaves, shake, the level-up pulse and
// arrival flash, the controls hint). A snapshot stores the field and card streams without drawing from either.
public sealed partial class PocketSpaceGame
{
    private readonly Menu _resumeMenu = new(150, 160, "RESUME RUN", "ABANDON RUN");
    private const string PlaytestFile = "run.playtest";
    private readonly record struct SavedRun(byte[] Payload, int Version, int Seconds, bool LegacyFlak, BalanceLog? History = null);
    private SavedRun? _offeredRun;

    /// <summary>A run interrupted by the OS is waiting: the title shows <see cref="ResumeMenu"/> instead of its prompt.</summary>
    public bool RunOffered => _offeredRun != null;

    /// <summary>The title's RESUME RUN / ABANDON RUN menu while <see cref="RunOffered"/>.</summary>
    public Menu ResumeMenu => _resumeMenu;

    /// <summary>
    /// The app is going to the background: a round in progress (countdown or playing; at the round end the cargo is
    /// already banked) is written to run.snapshot. Returns whether one was written.
    /// </summary>
    public bool SaveRun()
    {
        if (Saves == null || Phase is not (GamePhase.Countdown or GamePhase.Playing))
            return false;
        try
        {
            var snapshot = CaptureRun();
            Saves.Storage.WriteAtomic(RunSnapshot.FileName, snapshot);
            // Keep optional instrumentation out of the gameplay snapshot. Its header includes a checksum
            // of the exact simulation state, so a failed second write can't attach another run's choices.
            if (_balance?.RunId != null)
            {
                try
                {
                    var history = JsonSerializer.Serialize(_balance, BalanceRecordJson.Default.BalanceLog);
                    Saves.Storage.WriteAtomic(PlaytestFile, snapshot[..(snapshot.IndexOf('\n') + 1)] + history);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
                {
                    Saves.Warnings.Add($"playtest history save failed: {e.Message}");
                }
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Saves.Warnings.Add($"run snapshot failed: {e.Message}");
            return false;
        }
    }

    /// <summary>Deletes run.snapshot (back in the foreground, round over, resumed or abandoned) and withdraws the offer.</summary>
    public void DiscardRun()
    {
        _offeredRun = null;
        if (Saves == null)
            return;
        try
        {
            Saves.Storage.Delete(RunSnapshot.FileName);
            Saves.Storage.Delete(PlaytestFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Saves.Warnings.Add($"can't delete {RunSnapshot.FileName}: {e.Message}");
        }
    }

    /// <summary>
    /// At launch (after <see cref="LoadSave"/>): offers a run left by a killed app. A snapshot that won't restore
    /// (damaged, another version, data it no longer matches) is deleted with a warning instead.
    /// </summary>
    public void OfferSavedRun()
    {
        _offeredRun = null;
        if (Saves == null)
            return;
        string? text;
        try
        {
            text = Saves.Storage.Read(RunSnapshot.FileName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Saves.Warnings.Add($"can't read {RunSnapshot.FileName}: {e.Message}");
            return;
        }
        if (text == null)
            return;
        if (Validate(text, out var error) is not { } payload)
        {
            Saves.Warnings.Add($"{RunSnapshot.FileName} ignored ({error})");
            DiscardRun();
            return;
        }
        if (RecordCheckpoint != null && RecordBalance != null)
        {
            try
            {
                var header = text[..(text.IndexOf('\n') + 1)];
                if (Saves.Storage.Read(PlaytestFile) is { } saved && saved.StartsWith(header, StringComparison.Ordinal))
                {
                    var log = JsonSerializer.Deserialize(saved.AsSpan(header.Length), BalanceRecordJson.Default.BalanceLog);
                    if (log != null && Guid.TryParseExact(log.RunId, "N", out _))
                        payload = payload with { History = log };
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                Saves.Warnings.Add($"playtest history ignored: {e.Message}");
            }
        }
        _offeredRun = payload;
        _resumeMenu.Items[0] = $"RESUME RUN  {payload.Seconds / 60}:{payload.Seconds % 60:00}";
        _resumeMenu.Open();
    }

    /// <summary>RESUME RUN: back into the round, on the pause menu. The snapshot is deleted.</summary>
    public void ResumeRun()
    {
        var payload = _offeredRun;
        DiscardRun();
        if (payload is { } run && Phase == GamePhase.Title)
            Restore(run);
    }

    /// <summary>ABANDON RUN: like quitting mid-round, nothing is banked. The snapshot is deleted.</summary>
    public void AbandonRun() => DiscardRun();

    private void StepRunOffer(in InputState input, float dt)
    {
        switch (UpdateMenu(_resumeMenu, input, dt))
        {
            case 0:
                ResumeRun();
                break;
            case 1:
                AbandonRun();
                _titleMenu.Open(); // the start prompt needs its own fresh press
                break;
        }
    }

    /// <summary>The round in progress as snapshot text.</summary>
    public string CaptureRun()
    {
        if (Phase is not (GamePhase.Countdown or GamePhase.Playing))
            throw new InvalidOperationException("no round in progress");
        return SnapshotStream.Write(s => SyncRun(s, RunSnapshot.Version));
    }

    /// <summary>
    /// Replaces the game with the round in <paramref name="text"/>, paused. False (and nothing changed) if the text
    /// isn't a usable snapshot.
    /// </summary>
    public bool RestoreRun(string text)
    {
        if (Validate(text, out _) is not { } payload)
            return false;
        Restore(payload);
        return true;
    }

    /// <summary>The payload if it decodes and restores cleanly into a scratch game (so a bad one can't half-restore this one).</summary>
    private SavedRun? Validate(string text, out string error)
    {
        if (RunSnapshot.Decode(text, out error, out var version) is not { } payload)
            return null;
        // Two builds wrote v7. Flight added approaches, while the Flak release used v6 plus shell
        // fields. Only accept a layout that reads the entire payload into a fresh scratch game.
        var run = ValidatePayload(payload, version, false, out error);
        return run == null && version == 7 ? ValidatePayload(payload, 6, true, out error) : run;
    }

    private SavedRun? ValidatePayload(byte[] payload, int version, bool legacyFlak, out string error)
    {
        error = "";
        try
        {
            var trial = new PocketSpaceGame(Ships[0].View, 1) { Width = Width, Height = Height };
            SnapshotStream.Read(payload, s => trial.SyncRun(s, version, legacyFlak));
            return new SavedRun(payload, version, (int)trial.RoundTime, legacyFlak);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or FormatException or OverflowException)
        {
            error = e.Message;
            return null;
        }
    }

    private void Restore(SavedRun run)
    {
        SnapshotStream.Read(run.Payload, s => SyncRun(s, run.Version, run.LegacyFlak));
        RefreshSavedHand();
        // Older builds could be closed between death and respawn. Finish that pending spawn once.
        if (!Ship.Alive)
            SpawnShip();
        _balance = null;
        if (RecordBalance != null && RecordCheckpoint != null)
        {
            // Old saves have no reliable record of offers, even at 0:00 (Starting Cache).
            // Keep every subsequent decision but exclude this fragment from win rates.
            _balance = run.History ?? new BalanceLog(this) { MissingOpening = true };
            using var active = _balance.Elites.Where(e => e.Defeated == null).GetEnumerator();
            foreach (var rock in Asteroids)
                if (rock.Elite != null && active.MoveNext())
                    rock.Elite.Log = active.Current;
            CheckpointRound();
        }
        // What isn't saved starts clean
        Particles.Clear();
        Shockwaves.Clear();
        _pendingBlasts.Clear();
        _trauma = 0f;
        _shakePhase = 0f;
        _pulseTime = -1f;
        _arriveTime = -1f;
        Panel = HubPanel.None;
        ControlsHintOpen = false;
        _departTimer = -1f;
        _launchTimer = 0f;
        _hubLayoutStale = true;
        _tappedHand = null;
        LastSwarmTypes.Clear();
        ShipThrust = 0f;
        Paused = false;
        Pause();
    }

    // A snapshot stores the old card text. Keep the hand and RNG position when the choices still
    // exist, but redeal a hand containing a retired rank or an incompatible mod.
    private void RefreshSavedHand()
    {
        if (_cards == null || CacheHand)
            return;
        var pool = CardRoller.Pool(Loadout, Config);
        for (var i = 0; i < _cards.Count; i++)
        {
            var old = _cards[i];
            if (old.Kind == CardKind.Fallback)
                continue;
            var card = pool.Find(p => p.Card.Kind == old.Kind && p.Card.Id == old.Id &&
                p.Card.Level == old.Level && p.Card.Branch == old.Branch).Card;
            if (card == null)
            {
                OpenCards();
                return;
            }
            _cards[i] = card;
        }
    }

    // ---------------------------------------------------------------- the snapshot layout (one routine, both ways)

    private void SyncRun(SnapshotStream s, int version, bool legacyFlak = false)
    {
        // The ship flown: its view names the weapons, passives and tree the rest refers to
        var shipId = s.String(CurrentShip.Id);
        if (s.Reading)
        {
            Config = Ships.FirstOrDefault(sh => sh.Id == shipId)?.View ?? throw new InvalidDataException($"unknown ship {shipId}");
            Bank.SelectedShip = shipId;
            _workshopLayout = null;
        }

        // Where and when
        var sector = s.String(Sector.Id);
        if (s.Reading)
            _sectorId = Config.Difficulty.Wormholes.Exists(w => w.Id == sector) ? sector : throw new InvalidDataException($"unknown sector {sector}");
        Phase = s.Enum(Phase);
        if (Phase is not (GamePhase.Countdown or GamePhase.Playing))
            throw new InvalidDataException($"not a round ({Phase})");
        PhaseTime = s.Float(PhaseTime);
        Time = s.Float(Time);
        _roundClock = s.Double(_roundClock);
        _sector = s.Int(_sector);
        Stars.Seed = s.Int(Stars.Seed);

        _rng = RoundRandom.Sync(s, _rng, version == 3);
        _cardRng = RoundRandom.Sync(s, _cardRng, version == 3);
        SeedSelected = version >= 4 && s.Bool(SeedSelected);
        if (s.Reading)
            RoundSeed = _cardRng.Seed == CardSeed(_rng.Seed) ? _rng.Seed : null; // old snapshots lack the original seed

        // Progress
        Level = s.Int(Level);
        Xp = s.Int(Xp);
        XpToNext = s.Int(XpToNext);
        _xpRemainder = s.Float(_xpRemainder);
        s.Int(1); // reserved for the life count in v3-v6 saves
        _hullWarned = s.Bool(_hullWarned); // the heartbeat already played: don't replay it on resume
        _primedCells = s.Int(_primedCells);
        ArmorPlates = s.Int(ArmorPlates);
        s.Float(0); // legacy discrete shield timer
        s.Float(0); // former respawn timer
        _spawnCooldown = s.Float(_spawnCooldown);
        RerollsLeft = s.Int(RerollsLeft);
        AsteroidsBroken = s.Int(AsteroidsBroken);
        CriticalHits = s.Int(CriticalHits);
        MotherlodesCrackedThisRound = s.Int(MotherlodesCrackedThisRound);
        if (version >= 13)
        {
            ActiveContract = s.Enum(ActiveContract);
            ActiveExperiment = s.Enum(ActiveExperiment);
            CopperBroken = s.Count(CopperBroken);
            HullDamaged = s.Bool(HullDamaged);
            _bossMask = s.Count(_bossMask, 7);
            _wreckLocated = s.Bool(_wreckLocated);
            _wreckPoint = s.Vector(_wreckPoint);
            _recoveryTime = s.Float(_recoveryTime);
            WreckRecovered = s.Bool(WreckRecovered);
        }
        else if (s.Reading)
            BeginExpedition(RoundSeed ?? 0);
        if (s.Reading)
        {
            _salvage.Clear();
            _dropTime = -10;
        }
        if (version >= 9)
        {
            var drops = s.Count(_salvage.Count, version >= 13 ? 8 : 3);
            for (int i = 0; i < drops; i++)
            {
                var item = s.Reading ? null : _salvage[i];
                var id = s.String(item?.Id ?? "");
                if (version >= 11)
                {
                    var tier = (ModuleRarity)s.Int((int)(item?.Rarity ?? ModuleRarity.Common));
                    var amount = s.Int(item?.Amount ?? 0);
                    bool corrupted = version >= 13 && s.Bool(item?.Corrupted ?? false);
                    if (s.Reading)
                    {
                        var roll = new ModuleRoll(id, tier, amount, corrupted);
                        if (!roll.Valid())
                            throw new InvalidDataException($"Invalid Module roll for {id}");
                        _salvage.Add(roll);
                    }
                }
                else if (s.Reading && Modules.Find(id) is { } def)
                    _salvage.Add(def.Legacy);
            }
        }
        SwarmsSpawned = s.Int(SwarmsSpawned);
        _nextSwarm = s.Int(_nextSwarm);
        if (s.Count(Cargo.Length) != Cargo.Length)
            throw new InvalidDataException("resource count changed");
        for (var i = 0; i < Cargo.Length; i++)
            Cargo[i] = s.Int(Cargo[i]);

        // Input latches and the flee charge
        _fireLatched = s.Bool(_fireLatched);
        _previousFire = s.Bool(_previousFire);
        _previousPause = s.Bool(_previousPause);
        _previousInteract = s.Bool(_previousInteract);
        _fleeTimer = s.Float(_fleeTimer);
        EmergencyWarp = version >= 12 && s.Bool(EmergencyWarp);
        _fleeLatched = s.Bool(_fleeLatched);

        // The juice that times the sim (hit-stop, the level-up ease)
        _hitStop = s.Float(_hitStop);
        LevelUpStage = s.Enum(LevelUpStage);
        SimTimeScale = s.Float(SimTimeScale);
        _stageTime = s.Float(_stageTime);
        _stageFrom = s.Float(_stageFrom);
        _chainReveal = s.Bool(_chainReveal);

        var ship = Ship;
        ship.Position = s.Vector(ship.Position);
        ship.Velocity = s.Vector(ship.Velocity);
        ship.Angle = s.Float(ship.Angle);
        ship.Spin = s.Float(ship.Spin);
        ship.Alive = s.Bool(ship.Alive);
        ship.Thrusting = s.Bool(ship.Thrusting);
        ship.Invulnerable = s.Float(ship.Invulnerable);

        SyncLoadout(s);
        var rocks = SyncRocks(s);
        if (version >= 13)
            foreach (var rock in Asteroids)
                rock.Orbit = s.Count(rock.Orbit, 3);
        SyncWeaponState(s, rocks);
        SyncProjectiles(s, rocks, version, legacyFlak || version >= 10);
        if (version >= 5)
        {
            CoilCharge = s.Count(CoilCharge, CoilCapacity);
            _coilLock = s.Float(_coilLock);
            _echoCooldown = s.Float(_echoCooldown);
            _markTime = s.Float(_markTime);
            _mark = rocks.Ref(s, _mark);
        }
        else
            ResetSynergies();
        SyncBoss(s, rocks);
        SyncCards(s);
        if (version >= 6)
            SyncEncounters(s, rocks, version);
        else
        {
            ResetEncounters();
            RestoreHull();
            // A hand saved under the old evolution requirement may no longer be legal.
            if (_cards?.Any(c => c.Kind == CardKind.Evolution && (RoundTime < Config.LevelUp.EvolutionTime || !CardRoller.CanEvolve(c, Loadout, Config))) == true)
                OpenCards();
        }

        if (s.Reading)
        {
            // Older rounds could start with free defences. Only restore earned layers.
            _primedCells = Math.Min(_primedCells, Stats.Shield);
            ArmorPlates = Math.Min(ArmorPlates, Stats.Armor);
            ShieldHp = Math.Clamp(ShieldHp, 0, MaxShieldHp);
            ArmorHp = Math.Min(ArmorHp, ArmorPlates * Config.Ship.ArmorHp);
            DamageDisplay = 0;
        }

        if (s.Reading)
        {
            _stealCredit = _repairDelay = _plateDelay = 0;
            _approaches.Clear();
            _swarmSizes.Clear();
        }
        if (version >= 7)
        {
            _repairDelay = s.Float(_repairDelay);
            if (version >= 13)
                _plateDelay = s.Float(_plateDelay);
            _stealCredit = s.Float(_stealCredit);
            var count = s.Count(_approaches.Count, MaxAsteroids);
            for (int i = 0; i < count; i++)
            {
                var rock = SyncAsteroid(s, s.Reading ? null : _approaches[i].Rock);
                var remaining = s.Float(s.Reading ? 0 : _approaches[i].Remaining);
                if (s.Reading)
                    _approaches.Add(new(rock, remaining));
            }
        }
        if (s.Reading)
            ResetFeat();
        if (version >= 8)
        {
            var target = s.String(_featHull ?? "");
            if (s.Reading)
                _featHull = target == "hauler" || Feats.ContainsKey(target) ? target : null;
            for (int i = 0; i < _featCounts.Length; i++)
                _featCounts[i] = s.Double(_featCounts[i]);
        }
        var markers = s.Count(_swarmMarkers.Count);
        if (s.Reading)
            _swarmMarkers.Clear();
        for (var i = 0; i < markers; i++)
        {
            var p = s.Vector(s.Reading ? default : _swarmMarkers[i]);
            var size = version >= 7 ? s.Enum(s.Reading ? AsteroidSize.Small : _swarmSizes[i]) : AsteroidSize.Small;
            if (s.Reading)
            {
                _swarmMarkers.Add(p);
                _swarmSizes.Add(size);
            }
        }
    }

    private void SyncLoadout(SnapshotStream s)
    {
        var weapons = s.Count(Loadout.Weapons.Count);
        if (s.Reading)
            Loadout.Weapons.Clear();
        for (var i = 0; i < weapons; i++)
        {
            var id = s.String(s.Reading ? "" : Loadout.Weapons[i].Def.Id);
            var def = Config.FindWeapon(id) ?? throw new InvalidDataException($"unknown weapon {id}");
            if (s.Reading)
                Loadout.Weapons.Add(new WeaponInstance(def));
            var w = Loadout.Weapons[i];
            w.Level = s.Int(w.Level);
            w.Branch = s.Int(w.Branch);
            if (w.Level < 1 || w.Level > def.MaxLevel || w.Branch < -1 || w.Branch >= def.Branches.Count)
                throw new InvalidDataException($"bad {id} level {w.Level} / branch {w.Branch}");
            w.DroneCount = s.Count(w.DroneCount, WeaponInstance.MaxDrones);
            for (var d = 0; d < WeaponInstance.MaxDrones; d++)
                w.Drones[d] = s.Vector(w.Drones[d]);
            w.Anchor = s.Vector(w.Anchor);
            w.Cooldown = s.Float(w.Cooldown);
            w.Active = s.Float(w.Active);
            w.Timer = s.Float(w.Timer);
            w.Phase = s.Float(w.Phase);
        }

        var passives = s.Count(Loadout.Passives.Count);
        if (s.Reading)
            Loadout.Passives.Clear();
        for (var i = 0; i < passives; i++)
        {
            var id = s.String(s.Reading ? "" : Loadout.Passives[i].Def.Id);
            var def = Config.FindPassive(id) ?? throw new InvalidDataException($"unknown passive {id}");
            var level = s.Int(s.Reading ? 0 : Loadout.Passives[i].Level);
            if (s.Reading)
                Loadout.Passives.Add(new PassiveInstance(def, Math.Clamp(level, 1, def.MaxLevel)));
        }

        var mods = s.Count(Loadout.Mods.Count);
        if (s.Reading)
            Loadout.Mods.Clear();
        for (var i = 0; i < mods; i++)
        {
            var id = s.String(s.Reading ? "" : Loadout.Mods[i].Def.Id);
            if (s.Reading && id == "magnetised")
                id = "coreDrill"; // Preserve an in-flight Mod slot and its earned rank.
            var def = Config.FindMod(id) ?? throw new InvalidDataException($"unknown mod {id}");
            var level = s.Int(s.Reading ? 0 : Loadout.Mods[i].Level);
            if (s.Reading)
                Loadout.Mods.Add(new ModInstance(def, Math.Clamp(level, 1, def.MaxLevel)));
        }

        if (s.Reading)
        {
            // Workshop levels come from save.json (purchases autosave, and none can happen mid-round)
            ApplyPermanent();
            Stats = Loadout.BuildStats(Config.Ship);
        }
    }

    /// <summary>
    /// Every rock the snapshot refers to: the field first, then rocks already broken but still referenced (the boss's
    /// HUD segments, an echo fuse going off where its rock broke, a bolt's last hit). References are indices into it.
    /// </summary>
    private sealed class RockTable
    {
        public readonly List<Asteroid> All = new();
        public readonly Dictionary<Asteroid, int> Index = new(ReferenceEqualityComparer.Instance);

        public void Add(Asteroid? a)
        {
            if (a != null && Index.TryAdd(a, All.Count))
                All.Add(a);
        }

        public Asteroid? Ref(SnapshotStream s, Asteroid? a)
        {
            var i = s.Index(s.Reading || a == null ? -1 : Index[a], All.Count);
            return s.Reading ? i < 0 ? null : All[i] : a;
        }
    }

    private RockTable SyncRocks(SnapshotStream s)
    {
        var table = new RockTable();
        if (!s.Reading)
        {
            foreach (var a in Asteroids)
                table.Add(a);
            if (Boss is { } boss)
            {
                table.Add(boss.Core);
                foreach (var a in boss.AllSegments)
                    table.Add(a);
            }
            foreach (var f in EchoFuses)
                table.Add(f.Rock);
            table.Add(_mark);
            foreach (var b in Bullets)
            {
                table.Add(b.LastHit);
                table.Add(b.Target);
            }
            foreach (var w in Loadout.Weapons)
                foreach (var a in w.BeamNextHit.Keys)
                    table.Add(a);
        }
        var count = s.Count(table.All.Count);
        var live = s.Count(Asteroids.Count, count);
        for (var i = 0; i < count; i++)
        {
            var a = SyncAsteroid(s, s.Reading ? null : table.All[i]);
            if (s.Reading)
                table.Add(a);
        }
        if (s.Reading)
        {
            Asteroids.Clear();
            Asteroids.AddRange(table.All.Take(live));
        }
        return table;
    }

    private Asteroid SyncAsteroid(SnapshotStream s, Asteroid? a)
    {
        var core = s.Bool(a != null && ReferenceEquals(a.Type, Config.Boss.CoreType));
        var id = s.String(a?.Type.Id ?? "");
        a ??= new Asteroid
        {
            Type = core ? Config.Boss.CoreType : id == Sentinel.Id ? Sentinel : Config.Asteroids.Types.Find(t => t.Id == id) ?? throw new InvalidDataException($"unknown rock {id}"),
        };
        a.Size = s.Enum(a.Size);
        a.Position = s.Vector(a.Position);
        a.Velocity = s.Vector(a.Velocity);
        a.BaseVelocity = s.Vector(a.BaseVelocity);
        a.Angle = s.Float(a.Angle);
        a.Spin = s.Float(a.Spin);
        a.Radius = s.Float(a.Radius);
        a.Hp = s.Float(a.Hp);
        a.Flash = s.Float(a.Flash);
        a.BehaviourPhase = s.Float(a.BehaviourPhase);
        a.BehaviourTimer = s.Float(a.BehaviourTimer);
        a.Chill = s.Float(a.Chill);
        a.ChillMul = s.Float(a.ChillMul);
        a.Burn = s.Float(a.Burn);
        a.BurnDps = s.Float(a.BurnDps);
        a.BurnTick = s.Float(a.BurnTick);
        a.BossPart = s.Enum(a.BossPart);
        var vertices = s.Count(a.Shape.Length, 1024);
        if (s.Reading)
            a.Shape = new Vector2[vertices];
        for (var i = 0; i < vertices; i++)
            a.Shape[i] = s.Vector(a.Shape[i]);
        return a;
    }

    // Beams remember when each rock can be hit again
    private void SyncWeaponState(SnapshotStream s, RockTable rocks)
    {
        foreach (var w in Loadout.Weapons)
        {
            var hits = s.Count(w.BeamNextHit.Count);
            var pairs = s.Reading ? null : w.BeamNextHit.ToList();
            if (s.Reading)
                w.BeamNextHit.Clear();
            for (var i = 0; i < hits; i++)
            {
                var rock = rocks.Ref(s, pairs?[i].Key);
                var at = s.Float(pairs?[i].Value ?? 0f);
                if (s.Reading)
                    w.BeamNextHit[rock ?? throw new InvalidDataException("beam hit without a rock")] = at;
            }
        }
    }

    private void SyncProjectiles(SnapshotStream s, RockTable rocks, int version, bool hasFlak)
    {
        Sync(s, Bullets, (ref Bullet b) =>
        {
            b.Position = s.Vector(b.Position);
            b.Velocity = s.Vector(b.Velocity);
            b.Life = s.Float(b.Life);
            b.Kind = s.Enum(b.Kind);
            var source = s.Index(b.Source == null ? -1 : Loadout.Weapons.IndexOf(b.Source), Loadout.Weapons.Count);
            b.Source = source < 0 ? null : Loadout.Weapons[source];
            b.Damage = s.Float(b.Damage);
            b.Pierce = s.Int(b.Pierce);
            b.Blast = s.Float(b.Blast);
            b.TurnRate = s.Float(b.TurnRate);
            b.Arm = s.Float(b.Arm);
            b.LastHit = rocks.Ref(s, b.LastHit);
            b.Size = s.Float(b.Size);
            b.Push = s.Float(b.Push);
            b.SmallPierce = s.Int(b.SmallPierce);
            b.Bounces = s.Int(b.Bounces);
            b.Bounced = s.Bool(b.Bounced);
            b.Tint = s.UInt(b.Tint);
            if (version >= 5)
            {
                b.Warhead = s.Enum(b.Warhead);
                b.Target = rocks.Ref(s, b.Target);
            }
            if (hasFlak)
            {
                b.Shards = s.Int(b.Shards);
                b.ShardDamage = s.Float(b.ShardDamage);
                b.ShardReach = s.Float(b.ShardReach);
                b.BurstColor = s.UInt(b.BurstColor);
            }
            if (version >= 8)
            {
                var key = s.String(b.LaunchKey ?? "");
                b.LaunchKey = key == "" ? null : key;
            }
        });
        Sync(s, EchoFuses, (ref EchoFuse f) =>
        {
            f.Rock = rocks.Ref(s, f.Rock) ?? throw new InvalidDataException("echo fuse without a rock");
            f.Position = s.Vector(f.Position);
            f.Timer = s.Float(f.Timer);
            f.Delay = s.Float(f.Delay);
            f.Radius = s.Float(f.Radius);
            f.Damage = s.Float(f.Damage);
            f.Color = s.UInt(f.Color);
            f.Depth = s.Int(f.Depth);
            f.MaxDepth = s.Int(f.MaxDepth);
            if (version >= 5)
                f.Kind = s.Enum(f.Kind);
            if (version >= 8)
            {
                var key = s.String(f.LaunchKey ?? "");
                f.LaunchKey = key == "" ? null : key;
            }
        });
        Sync(s, Pickups, (ref Pickup p) =>
        {
            p.Kind = s.Enum(p.Kind);
            p.Resource = s.Int(p.Resource);
            p.Value = s.Int(p.Value);
            p.Position = s.Vector(p.Position);
            p.Velocity = s.Vector(p.Velocity);
            p.Life = s.Float(p.Life);
            p.Pull = s.Float(p.Pull);
            p.Spark = version >= 5 && s.Bool(p.Spark);
            if (version >= 12 && s.Bool(p.Drone.HasValue))
            {
                p.Drone = s.Vector(p.Drone.GetValueOrDefault());
                p.Carried = s.Bool(p.Carried);
            }
        });
        Sync(s, Effects, (ref Effect e) =>
        {
            e.Kind = s.Enum(e.Kind);
            // The pre-Flak flight builds assigned this enum value to broken defence layers.
            if (version is 8 or 9 && e.Kind == EffectKind.Airburst)
                e.Kind = EffectKind.Shatter;
            e.A = s.Vector(e.A);
            e.B = s.Vector(e.B);
            e.Radius = s.Float(e.Radius);
            e.Life = s.Float(e.Life);
            e.Duration = s.Float(e.Duration);
            e.Color = s.UInt(e.Color);
        });
    }

    private delegate void SyncItem<T>(ref T item);

    /// <summary>A list of structs: the count, then each item (reading replaces the list).</summary>
    private static void Sync<T>(SnapshotStream s, List<T> list, SyncItem<T> item)
        where T : struct
    {
        var count = s.Count(list.Count);
        if (s.Reading)
        {
            list.Clear();
            for (var i = 0; i < count; i++)
                list.Add(default);
        }
        for (var i = 0; i < count; i++)
        {
            var value = list[i];
            item(ref value);
            list[i] = value;
        }
    }

    private void SyncEncounters(SnapshotStream s, RockTable rocks, int version)
    {
        HullHp = s.Float(HullHp);
        ShieldHp = s.Float(ShieldHp);
        ArmorHp = s.Float(ArmorHp);
        _screenDelay = s.Float(_screenDelay);
        _gunGrace = s.Float(_gunGrace);
        _nextElite = s.Count(_nextElite, Config.Difficulty.Combat.EliteTimes.Length + 1);
        ElitesDefeated = s.Count(ElitesDefeated);
        _pendingEliteCards = s.Count(_pendingEliteCards, PendingLevelUps);
        EliteHand = s.Bool(EliteHand);
        _beaconCleared = version >= 9 && s.Bool(_beaconCleared);
        void Gun(ref EnemyGun gun)
        {
            gun.Direction = s.Vector(gun.Direction);
            gun.Cooldown = s.Float(gun.Cooldown);
            gun.Windup = s.Float(gun.Windup);
        }
        Gun(ref _bossGun);
        foreach (var a in rocks.All)
        {
            if (a.Type != Sentinel)
                continue;
            var e = a.Elite ??= new EliteState();
            e.MaxHull = s.Float(e.MaxHull);
            e.Armor = s.Float(e.Armor);
            e.MaxShield = s.Float(e.MaxShield);
            e.Shield = s.Float(e.Shield);
            e.Delay = s.Float(e.Delay);
            e.Armed = s.Bool(e.Armed);
            e.BeaconStage = version >= 9 ? s.Int(e.BeaconStage) : -1;
            Gun(ref e.Gun);
        }
        Sync(s, EnemyShots, (ref EnemyShot shot) =>
        {
            shot.Position = s.Vector(shot.Position);
            shot.Velocity = s.Vector(shot.Velocity);
            shot.Boss = s.Bool(shot.Boss);
        });
    }

    private void SyncBoss(SnapshotStream s, RockTable rocks)
    {
        _bossWarned = s.Bool(_bossWarned);
        _bossSpawned = s.Bool(_bossSpawned);
        _bossEntry = s.Vector(_bossEntry);
        _bossDirection = s.Vector(_bossDirection);
        if (!s.Bool(Boss != null))
        {
            Boss = null;
            return;
        }
        var core = rocks.Ref(s, s.Reading ? null : Boss!.Core) ?? throw new InvalidDataException("boss without a core");
        var boss = s.Reading ? new BossState { Core = core } : Boss!;
        boss.Centre = s.Vector(boss.Centre);
        boss.Velocity = s.Vector(boss.Velocity);
        boss.Angle = s.Float(boss.Angle);
        boss.Spin = s.Float(boss.Spin);
        boss.Radius = s.Float(boss.Radius);
        boss.Entering = s.Bool(boss.Entering);
        boss.SegmentsTotal = s.Int(boss.SegmentsTotal);
        boss.SegmentsDestroyed = s.Int(boss.SegmentsDestroyed);
        boss.ExposeAfter = s.Int(boss.ExposeAfter);
        boss.CoreHpMax = s.Float(boss.CoreHpMax);
        boss.SegmentHpMax = s.Float(boss.SegmentHpMax);
        var all = s.Count(boss.AllSegments.Count);
        for (var i = 0; i < all; i++)
        {
            var segment = rocks.Ref(s, s.Reading ? null : boss.AllSegments[i]);
            if (s.Reading)
                boss.AllSegments.Add(segment ?? throw new InvalidDataException("missing boss segment"));
        }
        var attached = s.Count(boss.Segments.Count);
        for (var i = 0; i < attached; i++)
        {
            var segment = rocks.Ref(s, s.Reading ? null : boss.Segments[i]);
            var offset = s.Vector(s.Reading ? default : boss.Offsets[i]);
            if (s.Reading)
            {
                boss.Segments.Add(segment ?? throw new InvalidDataException("missing boss segment"));
                boss.Offsets.Add(offset);
            }
        }
        Boss = boss;
    }

    private void SyncCards(SnapshotStream s)
    {
        PendingLevelUps = s.Int(PendingLevelUps);
        CacheHand = s.Bool(CacheHand);
        CardSelection = s.Int(CardSelection);
        _cardGuard = s.Float(_cardGuard);
        _cardArmed = s.Bool(_cardArmed);
        _navDirection = s.Int(_navDirection);
        _navRepeat = s.Float(_navRepeat);
        if (s.Bool(_cards != null))
        {
            var count = s.Count(_cards?.Count ?? 0, 16);
            var hand = new List<Card>(count);
            for (var i = 0; i < count; i++)
                hand.Add(SyncCard(s, _cards?[i]));
            if (s.Reading)
                _cards = count > 0 && CardSelection >= 0 && CardSelection < count ? hand : throw new InvalidDataException("bad level-up hand");
        }
        else
            _cards = null;
        LastPicked = s.Bool(LastPicked != null) ? SyncCard(s, LastPicked) : null;
    }

    private static Card SyncCard(SnapshotStream s, Card? card)
    {
        var kind = s.Enum(card?.Kind ?? default);
        var id = s.String(card?.Id ?? "");
        var name = s.String(card?.Name ?? "");
        var level = s.Int(card?.Level ?? 0);
        var effect = s.String(card?.Effect ?? "");
        var delta = new string[s.Count(card?.Delta.Count ?? 0, 64)];
        for (var i = 0; i < delta.Length; i++)
            delta[i] = s.String(card?.Delta[i] ?? "");
        var color = s.UInt(card?.Color ?? 0u);
        var icon = new float[s.Count(card?.Icon.Length ?? 0, 256)][];
        for (var i = 0; i < icon.Length; i++)
        {
            icon[i] = new float[s.Count(card?.Icon[i].Length ?? 0, 256)];
            for (var j = 0; j < icon[i].Length; j++)
                icon[i][j] = s.Float(card?.Icon[i][j] ?? 0f);
        }
        var branch = s.Int(card?.Branch ?? -1);
        return s.Reading ? new Card(kind, id, name, level, effect, delta, color, icon, branch) : card!;
    }
}
