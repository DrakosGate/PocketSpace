using System.Numerics;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

/// <summary>Screen flow (GDD 15 Phase 4): Title -> Home -> Countdown -> Playing -> RoundEnd -> Summary -> Home.</summary>
public enum GamePhase
{
    Title,
    Home,

    /// <summary>3-2-1 before the round: field seeded and frozen, ship at centre.</summary>
    Countdown,
    Playing,

    /// <summary>Warp-out (survived / returned early) or the death beat; cargo is already banked.</summary>
    RoundEnd,
    Summary,
}

/// <summary>
/// The whole simulation. Advance with <see cref="Step"/> at a fixed rate; draw with
/// <see cref="GameRenderer"/>. Units are canvas pixels and seconds; the playfield wraps.
/// All tuning comes from <see cref="GameConfig"/> (data/*.json).
/// </summary>
public sealed partial class PocketSpaceGame
{
    /// <summary>Reference playfield (GDD 14.4): spawn budgets and pool caps are tuned for this area.</summary>
    public const int BaseWidth = 480;
    public const int BaseHeight = 270;

    /// <summary>Playfield / wrap bounds in canvas pixels; equals the canvas size (see <see cref="Resolution"/>).</summary>
    public int Width { get; private set; } = BaseWidth;
    public int Height { get; private set; } = BaseHeight;
    private Vector2 Centre => new(Width / 2f, Height / 2f);

    /// <summary>Background stars of the hub and the rounds (see <see cref="Starfield"/>).</summary>
    public Starfield Stars { get; } = new();

    private int _sector;

    /// <summary>Playfield area relative to 480x270; scales the threat budget and pool caps so density stays the same.</summary>
    public float AreaScale => Math.Clamp(Width * Height / (float)(BaseWidth * BaseHeight), 0.5f, 4f);

    public int MaxAsteroids => Math.Max(1, (int)MathF.Round(Config.Difficulty.MaxAsteroids * AreaScale));
    public int MaxPickups => Math.Max(1, (int)MathF.Round(Config.Difficulty.MaxPickups * AreaScale));
    public int MaxParticles => Math.Max(1, (int)MathF.Round(Config.Difficulty.MaxParticles * AreaScale));

    /// <summary>
    /// Resizes the playfield to the canvas (startup and window resize). Entities keep their positions and are
    /// wrapped into the new bounds on their next update; menus are re-laid out.
    /// </summary>
    public void SetPlayfieldSize(int width, int height)
    {
        width = Math.Max(64, width);
        height = Math.Max(64, height);
        if (width == Width && height == Height)
            return;
        Width = width;
        Height = height;
        LayoutMenus();
        if (Phase == GamePhase.Home)
            ClampHubToField();
    }

    private readonly Random _roundSeeds; // independent of time spent in the hub and any chosen seed
    private RoundRandom _rng;
    private RoundRandom _cardRng; // separate stream so card draws don't shift the field RNG
    private bool _fireLatched; // fire must be released after starting a game
    private bool _previousFire;
    private float _spawnCooldown;
    private float _xpRemainder; // fractional XP from the xpGain multiplier
    private List<Card>? _cards;
    private float _cardGuard;
    private bool _cardArmed;
    private int _navDirection;
    private float _navRepeat;

    public PocketSpaceGame(GameConfig? config = null, int seed = 0)
    {
        _roundSeeds = seed == 0 ? new Random() : new Random(seed);
        _rng = new RoundRandom(seed == 0 ? Random.Shared.Next() : seed);
        _cardRng = new RoundRandom(CardSeed(_rng.Seed));
        Config = config ?? GameConfig.Default;
        Loadout.Reset(Config);
        Stats = Loadout.BuildStats(Config.Ship);
        Cargo = new int[Config.Resources.Resources.Count];
        Bank = new Inventory(Cargo.Length);
        XpToNext = Config.Xp.ToNext(1);
        LayoutMenus();
        _titleMenu.Open();
        RunDirector(seed: true);
    }

    /// <summary>The tuning as seen flying <see cref="CurrentShip"/> (its handling, pools, starting weapon and Workshop tree).</summary>
    public GameConfig Config { get; private set; }

    /// <summary>The ship being flown (picked in the Workshop; saved).</summary>
    public ShipDef CurrentShip => Config.CurrentShip;

    /// <summary>Every ship in unlock order (ships.json).</summary>
    public IReadOnlyList<ShipDef> Ships => Config.Ships.Ships;

    /// <summary>Sound output. Silent by default (tests); the platform attaches an <see cref="AudioEngine"/>.</summary>
    public IGameAudio Audio { get; set; } = NullGameAudio.Instance;
    public GamePhase Phase { get; private set; } = GamePhase.Title;
    public Ship Ship { get; } = new();
    public List<Asteroid> Asteroids { get; } = new();
    public List<Bullet> Bullets { get; } = new();
    public List<Effect> Effects { get; } = new();

    /// <summary>Space-warp ripples from impacts and explosions (drawn by the CRT shaders only).</summary>
    public ShockwaveBuffer Shockwaves { get; } = new();

    /// <summary>In-round weapons and passives.</summary>
    public Loadout Loadout { get; } = new();

    /// <summary>Ship stats after passives; rebuilt when the loadout or config changes.</summary>
    public ShipStats Stats { get; private set; }

    // Gunfire can deplete a primed cell without spending it. Only full cells block rocks.
    private int _primedCells;
    public int ShieldCharges => Config.Ship.ShieldHp > 0 ? Math.Min(_primedCells, (int)(ShieldHp / Config.Ship.ShieldHp)) : 0;

    /// <summary>Armour plates left this round (<see cref="ShipStats.Armor"/> when whole): each takes a hit instead of the hull.</summary>
    public int ArmorPlates { get; private set; }

    /// <summary>The level-up hand on screen (the sim is paused while non-null).</summary>
    public IReadOnlyList<Card>? Cards => _cards;
    public bool LevelUpOpen => _cards != null;
    public int CardSelection { get; private set; }

    /// <summary>Level-ups still to pick, including the hand on screen.</summary>
    public int PendingLevelUps { get; private set; }
    public Card? LastPicked { get; private set; }
    public List<Pickup> Pickups { get; } = new();
    public List<Particle> Particles { get; } = new();
    public bool HullCritical => Phase == GamePhase.Playing && Ship.Alive && HullHp <= Stats.Hull / 3f;
    private bool _hullWarned;
    public float Time { get; private set; }

    /// <summary>Seconds of play in the current round (drives escalation). Kept in double so 5:00 is exact.</summary>
    public float RoundTime => (float)_roundClock;
    private double _roundClock;

    public float RoundMinutes => MathF.Min(RoundTime, Config.Difficulty.RoundSeconds) / 60f;

    /// <summary>
    /// Asteroid speed multiplier: speedStartMul at 0:00 ramping linearly to speedEndMul at the round end, times the
    /// sector profile's speedMul.
    /// </summary>
    public float SpeedMultiplier
    {
        get
        {
            var d = Config.Difficulty;
            var progress = Math.Clamp(RoundTime / MathF.Max(1f, RoundDuration), 0f, 1f);
            return (d.SpeedStartMul + (d.SpeedEndMul - d.SpeedStartMul) * progress) * ActiveProfile.SpeedMul;
        }
    }

    private string? _sectorId;

    /// <summary>The wormhole profile of the current (or last) round: set when a wormhole is entered.</summary>
    public WormholeDef Sector => Config.Difficulty.FindWormhole(_sectorId);

    /// <summary>The profile scaling the field now: <see cref="Sector"/> in a round, neutral in the hub and title.</summary>
    public WormholeDef ActiveProfile =>
        Phase is GamePhase.Countdown or GamePhase.Playing or GamePhase.RoundEnd ? Sector : WormholeDef.Neutral;

    /// <summary>Ore carried this round, indexed like <see cref="ResourcesConfig.Resources"/>.</summary>
    public int[] Cargo { get; private set; }

    /// <summary>Resources banked across rounds (in memory; disk save is Phase 5).</summary>
    public Inventory Bank { get; }

    public int Level { get; private set; } = 1;
    public int Xp { get; private set; }
    public int XpToNext { get; private set; }

    public event Action<GameEvent, Vector2>? Event;

    /// <summary>Swaps tuning at runtime (desktop hot-reload). Affects new spawns and stats from now on.</summary>
    public void ApplyConfig(GameConfig config)
    {
        config = config.FindShip(CurrentShip.Id).View; // keep flying the same ship
        Config = config;
        if (Cargo.Length != config.Resources.Resources.Count)
        {
            var cargo = Cargo;
            Cargo = new int[config.Resources.Resources.Count];
            Array.Copy(cargo, Cargo, Math.Min(cargo.Length, Cargo.Length));
            Bank.Resize(Cargo.Length);
        }
        // Existing asteroids keep their old type objects; re-link them by id where possible
        foreach (var a in Asteroids)
            a.Type = a.Elite != null ? Sentinel : a.BossPart == BossPart.Core ? config.Boss.CoreType :
                config.Asteroids.Types.Find(t => t.Id == a.Type.Id) ?? config.Asteroids.Types[0];
        XpToNext = config.Xp.ToNext(Level);
        Loadout.Relink(config);
        ApplyPermanent();
        _workshopLayout = null;
        RebuildStats();
        if (_cards != null && !CacheHand)
            OpenCards(); // re-roll against the new definitions
    }

    private void SpawnShip()
    {
        Ship.Position = Centre;
        Ship.Velocity = Vector2.Zero;
        Ship.Angle = 0f;
        Ship.Spin = 0f;
        Ship.Alive = true;
        Ship.Thrusting = false;
        Ship.Invulnerable = Stats.Invulnerability;
        RestoreHull();
        ArmorPlates = Stats.Armor; // whole at launch
    }

    // ---------------------------------------------------------------- ship & weapons

    public bool Braking { get; private set; }

    private void UpdateShip(in InputState input, float dt)
    {
        var ship = Ship;
        var cfg = Config.Ship;
        if (!ship.Alive)
            return;

        ship.Invulnerable = MathF.Max(0f, ship.Invulnerable - dt);
        var stats = Stats;
        // Turn upgrades also make a ship with turn inertia quicker to start and stop turning
        var turnAccel = cfg.TurnAccel * stats.TurnSpeed / MathF.Max(0.01f, cfg.TurnSpeed);
        var (turn, thrust) = ShipSteering.SteerInertial(Controls, input, ship.Angle, ref ship.Spin, stats.TurnSpeed, turnAccel, dt);
        Braking = input.Brake;
        thrust = Braking ? 0 : ShipSteering.ThrustResponse(thrust, cfg.ThrustCurve);
        ship.Angle += turn;
        var inRound = Phase == GamePhase.Playing;
        if (cfg.Anchored && inRound)
        {
            // A turret: it only turns
            ShipThrust = 0f;
            ship.Thrusting = false;
            ship.Velocity = Vector2.Zero;
            return;
        }
        ShipThrust = thrust;
        ship.Thrusting = thrust > 0.05f;
        if (ship.Thrusting)
        {
            ship.Velocity += ship.Forward * (stats.Thrust * (1 + StandBonus) * thrust * dt);
            EmitTrail(dt);
        }
        var drag = ship.Thrusting ? cfg.Drag : cfg.Drag * stats.BrakeDrag;
        ship.Velocity *= MathF.Exp(-drag * dt);
        var speed = ship.Velocity.Length();
        if (speed > FlightSpeed)
            ship.Velocity *= FlightSpeed / speed;
        else if (inRound && speed < cfg.MinSpeed)
            ship.Velocity += ship.Forward * (cfg.MinSpeed - speed); // never stops: tops up along the heading
        ship.Position = Wrap(ship.Position + ship.Velocity * dt);
    }

    private float _trailTimer;

    // Paint: a worn trail leaves sparks behind each engine while thrusting (looks only; no randomness, so the sim and
    // its snapshots are unchanged)
    private void EmitTrail(float dt)
    {
        if (TrailColor is not { } color)
            return;
        _trailTimer -= dt;
        if (_trailTimer > 0f)
            return;
        _trailTimer = 1f / 30f;
        var ship = Ship;
        foreach (var nozzle in Config.Ship.Nozzles)
            AddParticle(
                new Particle
                {
                    Position = ShipPoint(nozzle + new Vector2(0f, 4f)),
                    Velocity = ship.Velocity * 0.3f - ship.Forward * 35f,
                    Life = 0.7f,
                    Color = color,
                }
            );
    }

    private void RebuildStats()
    {
        var oldArmor = Stats?.Armor ?? 0;
        Stats = Loadout.BuildStats(Config.Ship);
        // New shield capacity starts empty. Keep any existing charge.
        ShieldHp = Math.Min(ShieldHp, MaxShieldHp);
        _primedCells = Math.Min(_primedCells, Stats.Shield);
        if (Stats.Armor > oldArmor)
        {
            ArmorPlates += Stats.Armor - oldArmor;
            ArmorHp += (Stats.Armor - oldArmor) * Config.Ship.ArmorHp;
        }
        ArmorPlates = Math.Clamp(ArmorPlates, 0, Stats.Armor);
    }

    private void UpdateRecovery(float dt)
    {
        if (!Ship.Alive)
            return;
        var cfg = Config.Ship;
        _screenDelay = Math.Max(0, _screenDelay - dt);
        if (_screenDelay <= 0 && ShieldHp < MaxShieldHp)
        {
            // Gunfire drains stored HP. A new cell or one spent on an impact charges at the slower phase rate.
            var charged = _primedCells * cfg.ShieldHp;
            var recovering = ShieldHp < charged;
            var rate = recovering ? cfg.ShieldRate : cfg.ShieldHp / Math.Max(0.1f, Stats.ShieldRecharge);
            ShieldHp = Math.Min(recovering ? charged : MaxShieldHp, ShieldHp + dt * rate);
            if (_primedCells < Stats.Shield && ShieldHp >= (_primedCells + 1) * cfg.ShieldHp)
                _primedCells++;
        }
        _repairDelay = Math.Max(0, _repairDelay - dt);
        _plateDelay = Math.Max(0, _plateDelay - dt);
        if (_repairDelay == 0 && _plateDelay == 0 && Stats[Stat.SalvageArmour] > 0 && ArmorPlates < Stats.Armor)
        {
            int iron = IronIndex;
            int cost = Modules.PlateCost(Stats[Stat.SalvageArmour]);
            if (iron >= 0 && Cargo[iron] >= cost)
            {
                Cargo[iron] -= cost;
                ArmorHp = Math.Min(MaxArmorHp, ArmorHp + cfg.ArmorHp);
                ArmorPlates++;
                _plateDelay = 2;
                AddEffect(EffectKind.Ring, Ship.Position, Ship.Position, cfg.Extent + 6, 0.35f, HullColor);
            }
        }
        if (_repairDelay == 0 && Stats[Stat.HullRegen] > 0)
            Repair(Stats[Stat.HullRegen] * dt, stolen: false);
        // At most one second of credit, shared across projectiles, targets and weapons.
        var cap = Stats[Stat.LifeSteal] * 10;
        _stealCredit = Math.Min(cap, _stealCredit + cap * dt);
    }

    private float _repairDelay, _plateDelay, _stealCredit;

    private void Repair(float hp, bool stolen)
    {
        if (hp <= 0 || HullHp >= Stats.Hull || HullHp <= 0 || !Ship.Alive || Phase != GamePhase.Playing)
            return;
        var before = HullHp;
        HullHp = Math.Min(Stats.Hull, before + hp);
        if (_balance == null)
            return;
        if (stolen)
            _balance.LifeStolen += HullHp - before;
        else
            _balance.HullRegenerated += HullHp - before;
    }

    // ---------------------------------------------------------------- asteroids

    private void UpdateAsteroids(float dt)
    {
        foreach (var a in Asteroids)
        {
            a.Flash = MathF.Max(0f, a.Flash - dt);
            if (a.Orbit != 0)
                continue;
            if (a.Elite != null || a.BossPart != BossPart.None)
            {
                a.Chill = MathF.Max(0f, a.Chill - dt); // encounter movement handles these separately
                continue;
            }
            var behaviour = a.Type.Behaviour;
            switch (behaviour.ParsedKind)
            {
                case BehaviourKind.Sine:
                {
                    // Lateral offset amp*sin(phase); its derivative is added to the base drift
                    var omega = MathF.Tau * behaviour.Freq;
                    a.BehaviourPhase += omega * dt;
                    var speed = a.BaseVelocity.Length();
                    var perp = speed > 0f ? new Vector2(-a.BaseVelocity.Y, a.BaseVelocity.X) / speed : Vector2.Zero;
                    a.Velocity = a.BaseVelocity + perp * (behaviour.Amp * omega * MathF.Cos(a.BehaviourPhase));
                    break;
                }
                case BehaviourKind.Homing:
                    if (Phase == GamePhase.Playing && Ship.Alive && a.BaseVelocity.LengthSquared() > 0f)
                    {
                        var want = WrappedDelta(a.Position, Ship.Position);
                        var turn = MathF.IEEERemainder(
                            MathF.Atan2(want.Y, want.X) - MathF.Atan2(a.BaseVelocity.Y, a.BaseVelocity.X),
                            MathF.Tau
                        );
                        var max = behaviour.TurnRate * dt;
                        a.BaseVelocity = Rotate(a.BaseVelocity, Math.Clamp(turn, -max, max));
                    }
                    a.Velocity = a.BaseVelocity;
                    break;
                case BehaviourKind.Erratic:
                    a.BehaviourTimer -= dt;
                    if (a.BehaviourTimer <= 0f)
                    {
                        a.BehaviourTimer = behaviour.Interval;
                        a.BaseVelocity = Rotate(a.BaseVelocity, Rand(-behaviour.TurnMax, behaviour.TurnMax));
                    }
                    a.Velocity = a.BaseVelocity;
                    break;
                default:
                    a.Velocity = a.BaseVelocity;
                    break;
            }
            if (Phase == GamePhase.Playing && ActiveExperiment == Experiment.Velocity)
                a.Velocity *= 1.6f;
            // Cryo mod: slowed while chilled (the heading never changes)
            var move = a.Velocity * dt;
            if (a.Chill > 0f)
            {
                a.Chill -= dt;
                move *= a.ChillMul;
            }
            // Comets fly one straight pass and never wrap (UpdateComets removes them once they've left)
            a.Position = a.Type.Comet ? a.Position + move : Wrap(a.Position + move);
            a.Angle += a.Spin * dt;
        }
    }

    private Asteroid CreateAsteroid(AsteroidTypeDef type, AsteroidSize size, Vector2 position, Vector2 direction)
    {
        var sizeDef = Config.Asteroids.Sizes.Get(size);
        var diff = Config.Difficulty;
        var minutes = RoundMinutes;
        var speed =
            Rand(sizeDef.SpeedMin, sizeDef.SpeedMax) * type.SpeedMul * SpeedMultiplier
            * (Phase == GamePhase.Home ? Config.Difficulty.Hub.SpeedMul : 1f);
        var hp = MathF.Ceiling(type.Hp[AsteroidTypeDef.SizeIndex(size)] * (1f + diff.HpPerMinute * minutes));

        var shapeDef = type.Shape;
        var vertexCount = _rng.Next(shapeDef.VerticesMin, Math.Max(shapeDef.VerticesMin, shapeDef.VerticesMax) + 1);
        var shape = new Vector2[vertexCount];
        for (var i = 0; i < vertexCount; i++)
        {
            var angle = (i + Rand(-0.3f, 0.3f)) * MathF.Tau / vertexCount;
            var r = sizeDef.Radius * Rand(shapeDef.JitterMin, shapeDef.JitterMax);
            shape[i] = new Vector2(MathF.Cos(angle) * r, MathF.Sin(angle) * r);
        }
        var velocity = direction * speed;
        return new Asteroid
        {
            Type = type,
            Size = size,
            Position = position,
            BaseVelocity = velocity,
            Velocity = velocity,
            Angle = Rand(0f, MathF.Tau),
            Spin = Rand(-1.2f, 1.2f),
            Radius = sizeDef.Radius * 0.92f,
            Hp = Math.Max(1f, hp),
            BehaviourPhase = Rand(0f, MathF.Tau),
            BehaviourTimer = Rand(0f, type.Behaviour.Interval),
            Shape = shape,
        };
    }

    private void DestroyAsteroid(int index, Vector2 impactVelocity, bool sparks = true)
    {
        var asteroid = Asteroids[index];
        Asteroids.RemoveAt(index);
        asteroid.Hp = 0f;
        if (asteroid.Elite != null)
        {
            DefeatElite(asteroid);
            return;
        }
        if (Phase == GamePhase.Playing)
            AsteroidsBroken++;
        if (Phase == GamePhase.Playing && asteroid.Type.Id == "copper" && asteroid.BossPart == BossPart.None)
            CopperBroken++;
        Event?.Invoke(GameEvent.AsteroidDestroyed, asteroid.Position);
        if (asteroid.BossPart != BossPart.None)
        {
            BossPartDestroyed(asteroid, impactVelocity); // its own break: chunks, payout
            return;
        }
        if (asteroid.Size == AsteroidSize.Large)
        {
            AddShake(Config.Juice.Shake.LargeBreak);
            if (Phase == GamePhase.Playing)
                HitStop(Config.Juice.HitStop.LargeBreak); // big breaks land with a beat; small hits never stop
        }
        else if (asteroid.Size == AsteroidSize.Medium)
            AddShake(Config.Juice.Shake.MediumBreak);
        var boom = asteroid.Size switch
        {
            AsteroidSize.Large => Sfx.ExplodeLarge,
            AsteroidSize.Medium => Sfx.ExplodeMedium,
            _ => Sfx.ExplodeSmall,
        };
        Audio.Play(boom, Pan(asteroid.Position), 0.08f);
        if (asteroid.Type.Explosion == null || Phase != GamePhase.Playing) // Volatile: its blast raises the wave
            RaiseShockwave(
                asteroid.Position,
                asteroid.Size switch
                {
                    AsteroidSize.Large => ShockwaveSize.Large,
                    AsteroidSize.Medium => ShockwaveSize.Medium,
                    _ => ShockwaveSize.Small,
                },
                asteroid.Type.ColorValue
            );
        Burst(asteroid.Position, asteroid.Velocity, (int)asteroid.Radius + 4);

        // Every break drops ore proportional to size, plus one XP orb (GDD 6.2)
        var type = asteroid.Type;
        if (type.BundleValues.Length > 0 && Phase != GamePhase.Home)
        {
            // Bundle (comet): a fixed mixed payout instead of the size-based drop
            foreach (var (resource, amount) in type.BundleValues)
                for (var i = 0; i < amount; i++)
                    AddPickup(PickupKind.Ore, resource, 1, asteroid.Position);
            if (type.Comet)
            {
                for (var i = 0; i < 18; i++)
                    AddParticle(
                        new Particle
                        {
                            Position = asteroid.Position,
                            Velocity = asteroid.Velocity * 0.3f + RandomDirection() * Rand(30f, 110f),
                            Life = Rand(0.4f, 1f),
                            Color = i % 2 == 0 ? CometTail : CometCore,
                        }
                    );
                AddEffect(EffectKind.Ring, asteroid.Position, asteroid.Position, 30f, 0.4f, CometTail);
            }
        }
        var ore = type.BundleValues.Length > 0 && Phase != GamePhase.Home ? 0
            : Phase == GamePhase.Home
            ? Config.Difficulty.Hub.OrePerBreak // hub practice rocks: a little ore, banked on pickup
            : Config.Asteroids.Sizes.Get(asteroid.Size).Ore * type.OreBase;
        DropOre(type.ResourceIndex, ore, asteroid.Position, sparks);
        // Volatile: queue a blast (resolved after this tick's hits, so chains can't recurse)
        if (type.Explosion is { } blast && Phase == GamePhase.Playing)
            _pendingBlasts.Add((asteroid.Position, blast.Radius * blast.SizeScale[Math.Min(blast.SizeScale.Length - 1, AsteroidTypeDef.SizeIndex(asteroid.Size))], blast.Damage, type.ColorValue));

        var xp = type.Xp[AsteroidTypeDef.SizeIndex(asteroid.Size)];
        if (xp > 0 && Phase != GamePhase.Home) // no XP or level-ups in the hub
            AddPickup(PickupKind.Xp, -1, xp, asteroid.Position);

        if (asteroid.Size == AsteroidSize.Small)
            return;
        // Splitting: random directions, or an even burst at splitBurst x speed (Crystal)
        var burst = type.SplitBurst > 1f;
        var start = Rand(0f, MathF.Tau);
        for (var i = 0; i < type.Splits && Asteroids.Count < MaxAsteroids; i++)
        {
            var angle = start + i * MathF.Tau / type.Splits;
            var direction = burst ? new Vector2(MathF.Cos(angle), MathF.Sin(angle)) : RandomDirection();
            var child = CreateAsteroid(type, asteroid.Size - 1, asteroid.Position, direction);
            if (burst)
                child.BaseVelocity *= type.SplitBurst;
            child.BaseVelocity += asteroid.BaseVelocity * 0.5f + impactVelocity * 0.03f;
            child.Velocity = child.BaseVelocity;
            Asteroids.Add(child);
        }
    }

    // ---------------------------------------------------------------- spawn director (GDD 5.3 / 7.3)

    public float ThreatTarget =>
        (
            Config.Difficulty.BudgetBase
            + Config.Difficulty.BudgetPerMinute * MathF.Min(RoundTime, RoundDuration) / (60f * Sector.Stages)
            + (Phase == GamePhase.Playing ? Config.Difficulty.BudgetPerLevel * (Math.Min(Level, Config.Difficulty.BudgetLevelCap) - 1) : 0f)
        ) * AreaScale * ActiveProfile.BudgetMul * (Phase == GamePhase.Playing && ActiveExperiment == Experiment.Overrun ? 1.8f : 1);

    public float ThreatCurrent
    {
        get
        {
            // The Motherlode counts as budgetCost while alive, not part by part
            var sum = Boss != null ? Config.Boss.BudgetCost : 0f;
            foreach (var entry in _approaches)
                sum += Config.Asteroids.Sizes.Get(entry.Rock.Size).Cost * entry.Rock.Type.ThreatMul;
            foreach (var a in Asteroids)
                if (a.BossPart == BossPart.None)
                    sum += Config.Asteroids.Sizes.Get(a.Size).Cost * a.Type.ThreatMul;
            return sum;
        }
    }

    /// <param name="seed">Fill the whole budget at once (round start) instead of one rock per interval.</param>
    private void RunDirector(bool seed)
    {
        if (!seed && _spawnCooldown > 0f)
            return;
        var diff = Config.Difficulty;
        var sizes = Config.Asteroids.Sizes;
        var target = ThreatTarget;
        var current = ThreatCurrent;
        while (current < target && Asteroids.Count + _approaches.Count < MaxAsteroids)
        {
            // Comets only join a live round, one at a time
            var type = PickType(comets: !seed && Phase == GamePhase.Playing && !CometAlive());
            if (type.Comet)
            {
                var comet = SpawnComet(type);
                current += sizes.Get(comet.Size).Cost * type.ThreatMul;
                _spawnCooldown = diff.SpawnInterval;
                break;
            }
            var deficit = target - current;
            // Largest size whose cost fits the remaining budget; always at least Small
            var size = AsteroidSize.Small;
            if (sizes.Large.Cost * type.ThreatMul <= deficit)
                size = AsteroidSize.Large;
            else if (sizes.Medium.Cost * type.ThreatMul <= deficit)
                size = AsteroidSize.Medium;
            SpawnAtEdge(type, size, warn: !seed && Phase == GamePhase.Playing);
            current += sizes.Get(size).Cost * type.ThreatMul;
            _spawnCooldown = diff.SpawnInterval;
            if (!seed)
                break;
        }
    }

    /// <summary>Rarity weight of a type now: base * (1 + shift * t/RoundMinutes), gated by minTimeSec.</summary>
    public float TypeWeight(AsteroidTypeDef type)
    {
        if (RoundTime < type.MinTimeSec)
            return 0f;
        var shift = Config.Difficulty.RarityShift.GetValueOrDefault(type.Id);
        var progress = RoundMinutes / MathF.Max(0.01f, Config.Difficulty.RoundSeconds / 60f);
        // Cargo Scanner (Workshop) raises the weight of every type richer than Iron, in rounds only
        var rare = type.ResourceIndex > 0 && Phase is GamePhase.Countdown or GamePhase.Playing ? Stats.RareWeight : 1f;
        // The sector profile (wormhole) scales the same types
        if (type.ResourceIndex > 0)
            rare *= ActiveProfile.RareWeightMul;
        return MathF.Max(0f, type.Weight * (1f + shift * progress) * rare);
    }

    /// <param name="comets">Whether comet types may be picked (the director in a live round); swarms never get them.</param>
    private AsteroidTypeDef PickType(bool comets = false)
    {
        var types = Config.Asteroids.Types;
        var total = 0f;
        foreach (var t in types)
            if (comets || !t.Comet)
                total += TypeWeight(t);
        if (total <= 0f)
            return types[0];
        var roll = Rand(0f, total);
        AsteroidTypeDef? last = null;
        foreach (var t in types)
        {
            if (!comets && t.Comet)
                continue;
            last = t;
            roll -= TypeWeight(t);
            if (roll <= 0f)
                return t;
        }
        return last ?? types[0];
    }

    private void SpawnAtEdge(AsteroidTypeDef type, AsteroidSize size, bool warn = false)
    {
        // On an edge of the wrapped field, heading inward with a random offset
        var position = _rng.Next(4) switch
        {
            0 => new Vector2(Rand(0, Width), 0),
            1 => new Vector2(Rand(0, Width), Height - 0.01f),
            2 => new Vector2(0, Rand(0, Height)),
            _ => new Vector2(Width - 0.01f, Rand(0, Height)),
        };
        // The far edge wraps too. Turning a large rock cannot help when it spawns on the hull.
        if (Phase == GamePhase.Playing && Ship.Alive)
        {
            var clearance = Config.Asteroids.Sizes.Get(size).Radius + Config.Ship.Extent + Config.Difficulty.SpawnClearance;
            if (WrappedDistanceSq(Ship.Position, position) < clearance * clearance)
            {
                var vertical = position.X == 0 || position.X >= Width - 0.02f;
                position = Wrap(position + (vertical ? new Vector2(0, Height / 2f) : new Vector2(Width / 2f, 0)));
            }
        }
        var heading = MathF.Atan2(Centre.Y - position.Y, Centre.X - position.X) + Rand(-0.7f, 0.7f);
        var asteroid = CreateAsteroid(type, size, position, new Vector2(MathF.Cos(heading), MathF.Sin(heading)));

        // Never aimed straight at the ship within the safe approach window
        if (Phase == GamePhase.Playing && Ship.Alive)
        {
            var toShip = WrappedDelta(position, Ship.Position);
            var distance = toShip.Length();
            var speed = asteroid.BaseVelocity.Length();
            if (distance > 0f && speed > 0f && distance / speed < Config.Difficulty.SafeApproachSeconds)
            {
                var cos = Vector2.Dot(toShip / distance, asteroid.BaseVelocity / speed);
                if (cos > MathF.Cos(0.35f))
                    asteroid.BaseVelocity = Rotate(asteroid.BaseVelocity, _rng.Next(2) == 0 ? 0.8f : -0.8f);
            }
        }
        asteroid.Velocity = asteroid.BaseVelocity;
        if (warn)
            _approaches.Add(new(asteroid, ApproachSeconds));
        else
            Asteroids.Add(asteroid);
    }

    // ---------------------------------------------------------------- pickups, XP, cargo

    private void DropOre(int resource, int amount, Vector2 position, bool sparks = false)
    {
        var yieldBonus = Phase == GamePhase.Playing ? Stats.OreYield : 0f;
        for (var i = 0; i < amount; i++)
        {
            AddPickup(PickupKind.Ore, resource, 1, position, sparks && i == 0 && Phase == GamePhase.Playing);
            if (yieldBonus <= 0f)
                continue;
            // 120% gives one extra unit and a 20% chance of a second. Keep one roll and one bonus pickup.
            var extra = (int)yieldBonus;
            if (_rng.NextDouble() < yieldBonus - extra)
                extra++;
            if (extra > 0)
                AddPickup(PickupKind.Ore, resource, extra, position);
        }
    }

    private void AddPickup(PickupKind kind, int resource, int value, Vector2 position, bool spark = false)
    {
        var drops = Config.Asteroids.Drops;
        if (Pickups.Count >= MaxPickups)
            Pickups.RemoveAt(0); // cull the oldest
        Pickups.Add(
            new Pickup
            {
                Kind = kind,
                Spark = spark,
                Resource = resource,
                Value = value,
                Position = position,
                Velocity = RandomDirection() * Rand(0.3f, 1f) * drops.ScatterSpeed,
                Life = kind == PickupKind.Xp ? drops.XpLifetime : drops.OreLifetime,
                Pull = kind == PickupKind.Ore ? _orePull : 0f,
            }
        );
    }

    /// <summary>Mining Beam: set while its hits land, so ore from the rocks they break flies to the ship.</summary>
    private float _orePull;

    private void UpdatePickups(float dt)
    {
        var cfg = Config.Ship;
        var damping = MathF.Exp(-Config.Asteroids.Drops.Damping * dt);
        var collecting = (Phase == GamePhase.Playing || (Phase == GamePhase.Home && !Departing)) && Ship.Alive;
        var oreScoop = Stats.OreScoopRadius(cfg);
        var oreRange = Stats.OreRange(cfg);
        var xpRange = Stats.XpRange(cfg);
        if (collecting && Stats[Stat.IronDrones] > 0)
            DispatchIronDrones(oreScoop);
        for (var i = Pickups.Count - 1; i >= 0; i--)
        {
            var p = Pickups[i];
            p.Life -= dt;
            if (p.Life <= 0f)
            {
                Pickups.RemoveAt(i);
                continue;
            }
            p.Velocity *= damping;
            if (collecting)
            {
                var delta = WrappedDelta(p.Position, Ship.Position);
                var distance = delta.Length();
                var ore = p.Kind == PickupKind.Ore;
                if (distance <= (ore ? oreScoop : Stats.ScoopRadius))
                {
                    // Only Cargo Hooks can collect beyond the normal scoop. The streak follows the pickup.
                    if (ore && distance > Stats.ScoopRadius)
                        AddEffect(EffectKind.CargoHook, Ship.Position - delta, Ship.Position, 0f, 0.15f,
                            Config.Resources.Resources[p.Resource].ColorValue);
                    Pickups.RemoveAt(i);
                    Collect(p);
                    continue;
                }
                if (p.Drone is { } drone)
                {
                    var toOre = WrappedDelta(drone, p.Position);
                    var step = 320 * dt;
                    if (p.Carried || toOre.LengthSquared() <= step * step)
                    {
                        p.Carried = true;
                        p.Velocity = Vector2.Zero;
                        p.Drone = p.Position = Wrap(p.Position + delta * Math.Min(1, step / distance));
                        Pickups[i] = p;
                        continue;
                    }
                    p.Drone = Wrap(drone + Vector2.Normalize(toOre) * step);
                }
                // The local magnet helps an evolved weapon retrieve its own ore after the initial scatter.
                var local = distance < (ore ? oreRange : xpRange) ? cfg.MagnetPull : 0f;
                var remote = ore && Phase == GamePhase.Playing && p.Life < Config.Asteroids.Drops.OreLifetime - OrePullDelay
                    ? p.Pull : 0f;
                if (local + remote > 0f)
                    p.Velocity += delta / distance * ((local + remote) * Stats.MagnetPull * dt);
                if (remote > 0f)
                {
                    var speed = p.Velocity.Length();
                    if (speed > OrePullMaxSpeed)
                        p.Velocity *= OrePullMaxSpeed / speed;
                }
            }
            p.Position = Wrap(p.Position + p.Velocity * dt);
            Pickups[i] = p;
        }
    }

    // Attach each drone to a real pickup. Expiry, a full hold and an earlier scoop cannot duplicate it.
    private void DispatchIronDrones(float scoop)
    {
        int iron = IronIndex;
        if ((uint)iron >= (uint)Cargo.Length ||
            (Phase == GamePhase.Home ? Bank.Amounts[iron] >= Stats.BaseCapacity : Cargo[iron] >= HoldCapacity))
            return;
        int available = (int)Stats[Stat.IronDrones];
        foreach (var pickup in Pickups)
            if (pickup.Drone != null)
                available--;
        float range = Stats[Stat.IronRange];
        while (available-- > 0)
        {
            int nearest = -1;
            float best = range * range;
            for (int i = 0; i < Pickups.Count; i++)
            {
                var p = Pickups[i];
                if (p.Kind != PickupKind.Ore || p.Resource != iron || p.Drone != null)
                    continue;
                float sq = WrappedDistanceSq(Ship.Position, p.Position);
                if (sq <= scoop * scoop || sq > best)
                    continue;
                best = sq;
                nearest = i;
            }
            if (nearest < 0)
                break;
            var ore = Pickups[nearest];
            ore.Drone = Ship.Position;
            Pickups[nearest] = ore;
        }
    }

    /// <summary>Scatter time and top speed for weapons that retrieve their drops.</summary>
    private const float OrePullDelay = 0.3f;
    private const float OrePullMaxSpeed = 240f;

    public int HoldCapacity => Stats.HoldCapacity(Config.Ship);

    private void StoreOre(int resource, int amount)
    {
        var accepted = Math.Min(amount, Math.Max(0, HoldCapacity - Cargo[resource]));
        Cargo[resource] += accepted;
        if (_balance != null)
        {
            _balance.Minute(RoundTime).Ore += accepted;
            _balance.HoldOverflow += amount - accepted;
        }
    }

    private void Collect(in Pickup p)
    {
        if (p.Kind == PickupKind.Ore)
        {
            if (Phase == GamePhase.Home)
                Bank.Deposit(p.Resource, p.Value, Stats.BaseCapacity); // hub: straight into the inventory
            else if ((uint)p.Resource < (uint)Cargo.Length)
                StoreOre(p.Resource, p.Value);
            if (p.Spark)
                CollectSpark();
            Event?.Invoke(GameEvent.OrePickup, p.Position);
            Audio.Play(Sfx.OrePickup, Pan(p.Position));
        }
        else
        {
            Event?.Invoke(GameEvent.XpPickup, p.Position);
            Audio.Play(Sfx.XpPickup, Pan(p.Position));
            _xpRemainder += p.Value * Stats.XpGain;
            var whole = (int)MathF.Floor(_xpRemainder + 0.0001f);
            _xpRemainder -= whole;
            if (_balance != null)
                _balance.Minute(RoundTime).Xp += whole;
            AddXp(whole);
        }
    }

    /// <summary>Adds XP and levels up as many times as the curve allows; each level queues a card pick.</summary>
    public void AddXp(int amount)
    {
        Xp += amount;
        var gained = false;
        while (Xp >= XpToNext)
        {
            Xp -= XpToNext;
            Level++;
            XpToNext = Config.Xp.ToNext(Level);
            Event?.Invoke(GameEvent.LevelUp, Ship.Position);
            if (Phase == GamePhase.Playing)
            {
                PendingLevelUps++;
                gained = true;
            }
        }
        if (gained)
            ShowQueuedCards();
    }

    private void ShowQueuedCards()
    {
        if (PendingLevelUps > 0 && _cards == null)
            OpenCards();
        // The hand is rolled at once (hidden); the sim eases to a stop before it slides in (juice.json levelUp)
        if (_cards != null && LevelUpStage is LevelUpStage.None or LevelUpStage.Outro)
            BeginLevelUpIntro();
    }

    // ---------------------------------------------------------------- level-up cards (GDD 8)

    private void OpenCards()
    {
        CacheHand = false;
        if (_cards == null)
            EliteHand = _pendingEliteCards > 0;
        _cards = CardRoller.Roll(Loadout, Config, _cardRng, HullHp < Stats.Hull, RoundTime);
        if (_cards.Count == 0)
        {
            _cards = null;
            PendingLevelUps = 0;
            return;
        }
        CardSelection = (_cards.Count - 1) / 2;
        _cardGuard = Config.LevelUp.InputGuard;
        _cardArmed = false;
        _navDirection = 0;
    }

    // Stick/arrows left-right move the highlight (with hold-to-repeat); fire picks. Fire must be
    // released after the cards are fully in, so a held fire button can't pick by accident.
    private void UpdateCards(in InputState input, float dt)
    {
        var count = _cards!.Count;
        _cardGuard -= dt;
        var direction = input.Turn > 0.5f ? 1 : input.Turn < -0.5f ? -1 : 0;
        if (!CardsReady)
        {
            // Still easing down or sliding in: no navigation or picks yet (a direction held from flying counts
            // as held, so it only repeats after the initial delay once the cards are in)
            _cardArmed = false;
            _navDirection = direction;
            _navRepeat = 0.4f;
            return;
        }
        if (direction != 0)
        {
            _navRepeat -= dt;
            if (direction != _navDirection || _navRepeat <= 0f)
            {
                CardSelection = (CardSelection + direction + count) % count;
                Audio.Play(Sfx.CardMove, 0f, 0.03f);
                _navRepeat = direction != _navDirection ? 0.4f : 0.18f;
            }
        }
        _navDirection = direction;
        if (_cardGuard <= 0f && TapCard(input))
            return;
        // Fire picks, and so does the menu confirm button (gamepad south / Enter) when Shoot is rebound
        if (!input.Fire && !input.Confirm)
        {
            if (_cardGuard <= 0f)
                _cardArmed = true;
        }
        else if (_cardArmed)
            ChooseCard(CardSelection);
    }

    /// <summary>Picks a card from the open hand (also used by tests and bots).</summary>
    public void ChooseCard(int index)
    {
        if (_cards == null || (uint)index >= (uint)_cards.Count)
            return;
        _balance?.Hand(this, index);
        var card = _cards[index];
        var repair = CardRoller.Apply(card, Loadout, Config);
        if (repair > 0)
            HullHp = Math.Min(Stats.Hull, HullHp + repair);
        if (card.Kind == CardKind.Fallback && Config.LevelUp.Fallbacks.Find(f => f.Id == card.Id) is { } fallback)
            foreach (var (id, amount) in fallback.Ore)
            {
                var resource = Config.Resources.Resources.FindIndex(r => r.Id == id);
                if ((uint)resource < (uint)Cargo.Length)
                    StoreOre(resource, amount);
            }
        RebuildStats();
        LastPicked = card;
        Event?.Invoke(GameEvent.CardPicked, Ship.Position);
        Audio.Play(Sfx.CardSelect);
        _cards = null;
        CacheHand = false;
        if (EliteHand)
            _pendingEliteCards--;
        EliteHand = false;
        PendingLevelUps = Math.Max(0, PendingLevelUps - 1);
        if (PendingLevelUps > 0)
            OpenCards();
        if (_cards != null)
        {
            // Queued level-ups: the next hand slides straight in (no second intro), with the short arpeggio
            BeginReveal(chain: true);
            Audio.Play(Sfx.LevelUp);
        }
        else if (Phase == GamePhase.Playing)
            BeginOutro(); // ease the sim back up
        else
            ResetTransitions();
        CheckpointRound();
    }

    // ---------------------------------------------------------------- collisions, death

    private void Collide()
    {
        CollideProjectiles();

        var ship = Ship;
        if (!ship.Alive || ship.Invulnerable > 0f)
            return;
        for (var ai = Asteroids.Count - 1; ai >= 0; ai--)
        {
            var asteroid = Asteroids[ai];
            if (!Hittable(asteroid))
                continue; // an incoming comet is still off screen
            if (!ShipTouches(asteroid.Position, asteroid.Radius))
                continue;
            if (asteroid.Elite != null)
            {
                IncomingDamage("elite-contact", Config.Difficulty.Combat.EliteDamage, contact: true);
                asteroid.Velocity = Vector2.Normalize(asteroid.Position == ship.Position ? ship.Forward :
                    WrappedDelta(ship.Position, asteroid.Position)) * 140;
                break;
            }
            var offset = RockOffset(asteroid);
            bool large = asteroid.Size == AsteroidSize.Large;
            if (asteroid.BossPart != BossPart.None)
            {
                _balance?.Hit(this, "boss", "life", asteroid.Size);
                KillShip();
                break;
            }
            if (!large && Rams(asteroid))
            {
                // Sliced head on: the rock takes the ram; the ship is only hit if it survives
                var damage = Config.Ship.RamDamage * Stats.Damage * Stats.Ram;
                DamageAsteroid(asteroid, damage, ship.Velocity, asteroid.Position, "ram");
                if (asteroid.Hp <= 0f)
                {
                    ship.Invulnerable = Stats[Stat.RamGrace]; // past the pieces it split into
                    if (Stats[Stat.RamShards] > 0)
                        SpawnShrapnel(asteroid, asteroid.Position, (int)Stats[Stat.RamShards], 2f * Stats.Damage, HullColor, "serrated");
                    AddShake(Config.Juice.Shake.LargeBreak * 0.5f);
                    break;
                }
            }
            if (Dodge())
            {
                SeparateRock(asteroid);
                ship.Invulnerable = Stats[Stat.ImpactGrace];
                break;
            }
            if (!large)
                DestroyAsteroid(ai, ship.Velocity);
            if (offset > 0.5f)
                Graze(asteroid, offset);
            else if (large && Stats[Stat.CollisionReduction] == 0)
            {
                _balance?.Hit(this, asteroid.Type.Id, "life", asteroid.Size);
                KillShip();
            }
            else if (Stats[Stat.CollisionReduction] > 0)
            {
                // Plating converts even a normally lethal large hit into finite damage.
                float impact = asteroid.Size switch { AsteroidSize.Small => 110, AsteroidSize.Medium => 220, _ => 440 };
                if (large)
                    SeparateRock(asteroid);
                RockDamage(asteroid, impact);
            }
            else
                AbsorbImpact(asteroid.Type.Id, asteroid.Size);
            break;
        }
    }

    // Closest pass as a fraction of the two radii. Measure across the relative path so a
    // head-on hit at the first pixel of overlap is just as dangerous as a deep overlap.
    private float RockOffset(Asteroid rock)
    {
        var velocity = rock.Velocity * (rock.Chill > 0 ? rock.ChillMul : 1) - Ship.Velocity;
        float offset = 1;
        if (Config.Ship.HullCircles is { } circles)
        {
            foreach (var (centre, radius) in circles)
                Test(Rotate(centre, Ship.Angle), radius);
        }
        else
            Test(Vector2.Zero, Config.Ship.Radius);
        return offset;

        void Test(Vector2 arm, float radius)
        {
            var delta = WrappedDelta(Ship.Position + arm, rock.Position);
            float reach = radius + rock.Radius;
            if (delta.LengthSquared() > reach * reach)
                return;
            var relative = velocity - new Vector2(-arm.Y, arm.X) * Ship.Spin;
            // If grace just expired while the rock was leaving, only the remaining overlap counts.
            float approach = Vector2.Dot(delta, relative);
            if (approach < 0 && relative.LengthSquared() > 0.0001f)
                delta -= relative * (approach / relative.LengthSquared());
            offset = MathF.Min(offset, delta.Length() / reach);
        }
    }

    private bool Dodge()
    {
        float chance = Stats[Stat.Dodge];
        if (chance <= 0 || _rng.NextDouble() >= chance)
            return false;
        AddEffect(EffectKind.Ring, Ship.Position, Ship.Position, Config.Ship.Extent + 10, 0.25f, Canvas.Rgb(88, 227, 209));
        return true;
    }

    private void SeparateRock(Asteroid rock)
    {
        var delta = WrappedDelta(Ship.Position, rock.Position);
        var normal = delta.LengthSquared() > 0.0001f ? Vector2.Normalize(delta) : Ship.Forward;
        float separating = Vector2.Dot(rock.Velocity - Ship.Velocity, normal);
        var kick = Math.Clamp(20 - separating, 0, 40) * normal;
        rock.BaseVelocity += kick;
        rock.Velocity += kick;
    }

    private void Graze(Asteroid rock, float offset)
    {
        // A scrape chips protection without costing more than a direct hit on the same layer.
        float depth = 2 * (1 - offset);
        float max = rock.Size switch { AsteroidSize.Small => 45, AsteroidSize.Medium => 65, _ => 85 };
        float damage = MathF.Ceiling(5 + (max - 5) * depth * depth);
        if (rock.Size == AsteroidSize.Large)
            SeparateRock(rock);
        RockDamage(rock, damage);
    }

    private void RockDamage(Asteroid rock, float damage)
    {
        if (ShieldCharges > 0)
            damage = Math.Min(damage, Config.Ship.ShieldHp);
        else if (ArmorPlates > 0)
            damage = Math.Min(damage, ShieldHp + Math.Min(ArmorHp, Config.Ship.ArmorHp));

        DrainHealth(rock.Type.Id, damage * (1 - Stats[Stat.CollisionReduction]), rock.Size);
        if (Ship.Alive)
            Ship.Invulnerable = Stats[Stat.ImpactGrace];
    }

    /// <summary>Whether a circle touches the ship's hull (its hull circles, or one circle of its radius).</summary>
    public bool ShipTouches(Vector2 position, float radius)
    {
        if (Config.Ship.HullCircles is not { } circles)
        {
            var reach = radius + Config.Ship.Radius;
            return WrappedDistanceSq(Ship.Position, position) <= reach * reach;
        }
        foreach (var (centre, r) in circles)
        {
            var reach = radius + r;
            if (WrappedDistanceSq(ShipPoint(centre), position) <= reach * reach)
                return true;
        }
        return false;
    }

    /// <summary>Whether a rock touching the ship is in its ram arc (ahead of the nose).</summary>
    private bool Rams(Asteroid asteroid)
    {
        var cfg = Config.Ship;
        var arc = Stats[Stat.RamArc];
        if (arc <= 0f || cfg.RamDamage <= 0f)
            return false;
        var to = WrappedDelta(Ship.Position, asteroid.Position);
        if (to.LengthSquared() < 1e-4f)
            return true;
        var cos = Vector2.Dot(Vector2.Normalize(to), Ship.Forward);
        return cos >= MathF.Cos(arc * MathF.PI / 180f);
    }

    /// <summary>A point of the ship's local space (nose toward -y) in the world.</summary>
    public Vector2 ShipPoint(Vector2 local) => Ship.Position + Rotate(local, Ship.Angle);

    /// <summary>A blast uses the same protection and damage as a direct Medium rock hit.</summary>
    private void HitShip(string cause) => AbsorbImpact(cause, null);

    private void AbsorbImpact(string cause, AsteroidSize? size)
    {
        var ship = Ship;
        if (!ship.Alive || ship.Invulnerable > 0f)
            return;
        DamageDisplay = 2.5f;
        // A small rock destroys an unmodified Pocket. A full Hauler survives on hull alone.
        var impact = size == AsteroidSize.Small ? 110f : 220f;
        _repairDelay = 6f;
        var before = (HullHp, ShieldHp, ArmorHp);
        var shielded = ShieldCharges > 0;
        _balance?.Hit(this, cause, shielded ? "shield" : ArmorPlates > 0 ? "armour" : HullHp > impact ? "hull" : "life", size);
        if (shielded)
        {
            _primedCells--;
            ShieldHp = MathF.Max(0, ShieldHp - Config.Ship.ShieldHp);
            AddEffect(EffectKind.Ring, ship.Position, ship.Position, 14f, 0.4f, ShieldColor);
            Event?.Invoke(GameEvent.ShieldHit, ship.Position);
            Audio.Play(Sfx.ShieldHit, Pan(ship.Position));
        }
        else if (ArmorPlates > 0)
        {
            // Armour: a plate breaks off instead of the hull
            ArmorPlates--;
            ArmorHp = MathF.Max(0, ArmorHp - Config.Ship.ArmorHp);
            AddEffect(EffectKind.Ring, ship.Position, ship.Position, Config.Ship.Extent + 5f, 0.35f, HullColor);
            for (var i = 0; i < 8; i++)
                AddParticle(
                    new Particle
                    {
                        Position = ship.Position,
                        Velocity = ship.Velocity * 0.4f + RandomDirection() * Rand(25f, 60f),
                        Angle = Rand(0f, MathF.Tau),
                        Spin = Rand(-6f, 6f),
                        Length = Rand(1.5f, 3f),
                        Life = Rand(0.5f, 0.9f),
                    }
                );
            AddShake(Config.Juice.Shake.MediumBreak);
            RaiseShockwave(ship.Position, ShockwaveSize.Small, HullColor);
            Event?.Invoke(GameEvent.ShieldHit, ship.Position);
            Audio.Play(Sfx.ShieldHit, Pan(ship.Position));
        }
        else if (HullHp > impact)
        {
            HullDamaged = true;
            HullHp -= impact;
            AddShake(Config.Juice.Shake.MediumBreak);
            Audio.Play(Sfx.ShieldHit, Pan(ship.Position));
        }
        else
        {
            KillShip();
            return;
        }
        ship.Invulnerable = Stats[Stat.ImpactGrace];
        ShipBreaks(before.HullHp, before.ShieldHp, before.ArmorHp);
    }

    private void KillShip()
    {
        var ship = Ship;
        ship.Alive = false;
        var before = (HullHp, ShieldHp, ArmorHp);
        HullHp = ShieldHp = ArmorHp = 0;
        ShipBreaks(before.HullHp, before.ShieldHp, before.ArmorHp);
        ship.Thrusting = false;
        _fleeTimer = 0f; // destruction ends the warp attempt
        _fleeLatched = true;
        Event?.Invoke(GameEvent.ShipDestroyed, ship.Position);
        AddShake(Config.Juice.Shake.ShipDeath);
        HitStop(Config.Juice.HitStop.ShipDeath);
        Audio.Play(Sfx.ShipExplode, Pan(ship.Position));
        Audio.Play(Sfx.LifeLost);
        RaiseShockwave(ship.Position, ShockwaveSize.Large, ShockwaveColors.Blast);

        // Wreck: the hull's line segments tumble apart
        foreach (var (a, b) in ShipSegments)
        {
            var mid = (a + b) * 0.5f;
            var dir = mid.LengthSquared() > 0 ? Vector2.Normalize(mid) : RandomDirection();
            AddParticle(
                new Particle
                {
                    Position = ship.Position + Rotate(mid, ship.Angle),
                    Velocity = ship.Velocity * 0.4f + Rotate(dir, ship.Angle) * Rand(15f, 40f),
                    Angle = ship.Angle + MathF.Atan2(b.Y - a.Y, b.X - a.X),
                    Spin = Rand(-4f, 4f),
                    Length = Vector2.Distance(a, b),
                    Life = Rand(1.2f, 2f),
                }
            );
        }
        Burst(ship.Position, ship.Velocity, 14);

        EndRound(RoundOutcome.Died);
    }

    private void UpdateHullWarning()
    {
        if (HullCritical && !_hullWarned)
            Audio.Play(Sfx.LastLife);
        _hullWarned = HullCritical;
    }

    // ---------------------------------------------------------------- particles

    private void UpdateParticles(float dt)
    {
        for (var i = Particles.Count - 1; i >= 0; i--)
        {
            var p = Particles[i];
            p.Life -= dt;
            if (p.Life <= 0f)
            {
                Particles.RemoveAt(i);
                continue;
            }
            if (p.Color != 0u)
            {
                // Coloured dust (comet tails, embers) never wraps: it fades out past the edge instead
                p.Position += p.Velocity * dt;
                if (p.Position.X < 0f || p.Position.Y < 0f || p.Position.X >= Width || p.Position.Y >= Height)
                {
                    Particles.RemoveAt(i);
                    continue;
                }
            }
            else
                p.Position = Wrap(p.Position + p.Velocity * dt);
            p.Velocity *= MathF.Exp(-0.8f * dt);
            p.Angle += p.Spin * dt;
            Particles[i] = p;
        }
    }

    private void AddParticle(in Particle particle)
    {
        if (Particles.Count < MaxParticles)
            Particles.Add(particle);
    }

    private void Burst(Vector2 position, Vector2 velocity, int count)
    {
        for (var i = 0; i < count; i++)
            AddParticle(
                new Particle
                {
                    Position = position,
                    Velocity = velocity * 0.5f + RandomDirection() * Rand(20f, 90f),
                    Life = Rand(0.3f, 0.9f),
                }
            );
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>The flown ship's outline in local space (pointing up), as line segments.</summary>
    public ReadOnlySpan<(Vector2 A, Vector2 B)> ShipSegments => Config.Ship.Segments;

    public static Vector2 Rotate(Vector2 v, float angle)
    {
        var (s, c) = MathF.SinCos(angle);
        return new Vector2(v.X * c - v.Y * s, v.X * s + v.Y * c);
    }

    public Vector2 Wrap(Vector2 p)
    {
        p.X %= Width;
        if (p.X < 0)
            p.X += Width;
        p.Y %= Height;
        if (p.Y < 0)
            p.Y += Height;
        return p;
    }

    /// <summary>Shortest vector from a to b on the torus.</summary>
    public Vector2 WrappedDelta(Vector2 a, Vector2 b)
    {
        var d = b - a;
        if (d.X > Width / 2f)
            d.X -= Width;
        else if (d.X < -Width / 2f)
            d.X += Width;
        if (d.Y > Height / 2f)
            d.Y -= Height;
        else if (d.Y < -Height / 2f)
            d.Y += Height;
        return d;
    }

    public float WrappedDistanceSq(Vector2 a, Vector2 b) => WrappedDelta(a, b).LengthSquared();

    private float Rand(float min, float max) => min + (float)_rng.NextDouble() * (max - min);

    /// <summary>Stereo pan for a playfield position (-1 left .. 1 right).</summary>
    private float Pan(Vector2 position) => Math.Clamp(position.X / Width * 2f - 1f, -1f, 1f);

    private Vector2 RandomDirection()
    {
        var a = Rand(0f, MathF.Tau);
        return new Vector2(MathF.Cos(a), MathF.Sin(a));
    }
}
