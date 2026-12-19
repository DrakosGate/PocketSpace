using System.Numerics;
using System.Text.Json.Serialization;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

/// <summary>data/boss.json: the Motherlode boss asteroid (GDD 7.6).</summary>
public sealed class BossConfig
{
    public string Name { get; set; } = "MOTHERLODE";
    public float SpawnTime { get; set; } = 240f;
    public float WarningSeconds { get; set; } = 10f;
    public float RadiusMul { get; set; } = 3f;
    public float MaxRadiusFraction { get; set; } = 0.22f;
    public float CoreFraction { get; set; } = 0.42f;
    public float Speed { get; set; } = 9f;
    public float Spin { get; set; } = 0.12f;
    public int Segments { get; set; } = 8;
    public float SegmentHp { get; set; } = 16f;
    public float CoreHp { get; set; } = 70f;
    public int CoreExposedAfter { get; set; } = 5;
    public List<string> SegmentTypes { get; set; } = ["iron", "copper", "dense", "silver"];
    public int SegmentChildren { get; set; } = 2;
    public string SegmentChildSize { get; set; } = "medium";
    public float BudgetCost { get; set; } = 10f;
    public Dictionary<string, int> Reward { get; set; } = new() { ["silver"] = 8, ["gold"] = 8, ["crystal"] = 6, ["plasma"] = 4 };
    public int RewardXp { get; set; } = 60;
    public int XpOrbs { get; set; } = 6;
    public int LargeRocks { get; set; } = 3;
    public List<string> LargeRockTypes { get; set; } = ["copper", "silver", "gold"];
    public float Shake { get; set; } = 1f;
    public float HitStop { get; set; } = 0.09f;
    public string CoreColor { get; set; } = "#b8aec4";
    public string ExposedColor { get; set; } = "#ff5a3a";

    [JsonIgnore]
    public AsteroidTypeDef[] SegmentTypeDefs { get; private set; } = [];

    [JsonIgnore]
    public AsteroidTypeDef[] LargeRockTypeDefs { get; private set; } = [];

    [JsonIgnore]
    public (int Resource, int Amount)[] RewardValues { get; private set; } = [];

    [JsonIgnore]
    public AsteroidSize ChildSize { get; private set; } = AsteroidSize.Medium;

    /// <summary>The core's own rock type (not in asteroids.json, so the director never picks it).</summary>
    [JsonIgnore]
    public AsteroidTypeDef CoreType { get; private set; } = new();

    [JsonIgnore]
    public uint ExposedColorValue { get; private set; }

    internal void Resolve(GameConfig config)
    {
        // Lenient, so trimmed configs (tests, mods) still load: unknown or unsuitable types (comets, volatile) are skipped,
        // falling back to the first plain type
        var types = config.Asteroids.Types;
        var fallback = types.Find(t => !t.Comet && t.Explosion == null) ?? types[0];
        AsteroidTypeDef[] Types(List<string> ids)
        {
            var found = ids.Select(id => types.Find(t => t.Id == id)).OfType<AsteroidTypeDef>()
                .Where(t => !t.Comet && t.Explosion == null).ToArray();
            return found.Length > 0 ? found : [fallback];
        }
        Segments = Math.Clamp(Segments, 3, 12);
        SegmentTypeDefs = Types(SegmentTypes);
        LargeRockTypeDefs = Types(LargeRockTypes);
        CoreExposedAfter = Math.Clamp(CoreExposedAfter, 0, Segments);
        ChildSize = Enum.TryParse<AsteroidSize>(SegmentChildSize, true, out var size) && size != AsteroidSize.Large ? size : AsteroidSize.Medium;
        var reward = new List<(int, int)>();
        foreach (var (id, amount) in Reward)
        {
            var index = config.Resources.Resources.FindIndex(r => r.Id == id);
            if (index >= 0)
                reward.Add((index, Math.Max(0, amount)));
        }
        RewardValues = reward.ToArray();
        ExposedColorValue = Canvas.ParseHex(ExposedColor);
        CoreType = new AsteroidTypeDef
        {
            Id = "motherlode-core",
            Resource = config.Resources.Resources[0].Id,
            Color = CoreColor,
            Hp = [(int)MathF.Ceiling(CoreHp), 1, 1],
            Xp = [0, 0, 0],
            Weight = 0f,
            Splits = 0,
            Style = "double",
            ColorValue = Canvas.ParseHex(CoreColor),
            ParsedStyle = AsteroidStyle.Double,
            ResourceIndex = 0,
        };
    }
}

/// <summary>Which part of the boss a rock is (None for every normal rock).</summary>
public enum BossPart
{
    None,
    Core,
    Segment,
}

/// <summary>The live Motherlode: a rigid group of rocks (core + segments) moved and spun as one.</summary>
public sealed class BossState
{
    public Vector2 Centre;
    public Vector2 Velocity;
    public float Angle;
    public float Spin;
    public float Radius;

    /// <summary>Still sliding in from its entry edge: not wrapped yet, and parts off screen can't hit or be hit.</summary>
    public bool Entering;

    public required Asteroid Core;

    /// <summary>Every segment in its original order (the HUD bar), attached or not.</summary>
    public List<Asteroid> AllSegments { get; } = new();

    /// <summary>Segments still attached (broken ones are removed).</summary>
    public List<Asteroid> Segments { get; } = new();

    /// <summary>Each segment's centre in the boss's frame at angle 0 (parallel to <see cref="Segments"/>).</summary>
    public List<Vector2> Offsets { get; } = new();
    public int SegmentsTotal;
    public int SegmentsDestroyed;
    public int ExposeAfter;
    public float CoreHpMax;
    public float SegmentHpMax;

    /// <summary>Enough segments are gone: the core takes damage.</summary>
    public bool CoreExposed => SegmentsDestroyed >= ExposeAfter;
}

// The Motherlode boss (GDD 7.6): in sectors with "boss": true, a warning at spawnTime - warningSeconds (banner, siren,
// edge marker), then a huge rock slides in from that edge and drifts straight (wrapping), slowly spinning. Its parts
// are ordinary entries in Asteroids, so every weapon, mod, blast and contact check applies to them unchanged; this
// file places them each step, gates the core's damage and handles their breaks.
public sealed partial class PocketSpaceGame
{
    private bool _bossWarned;
    private bool _bossSpawned;
    private Vector2 _bossEntry;
    private Vector2 _bossDirection;

    /// <summary>The live boss, or null.</summary>
    public string BossName => Stage switch { 0 => Config.Boss.Name, 1 => "SPLITJAW", _ => "THE CROWN" };

    // Both warning trails and live shots use these directions. Splitjaw leaves a safe central lane.
    public int BossVolley => Math.Min(Stage + 1, 3);
    public Vector2 BossShot(Vector2 aim, int shot) =>
        Rotate(aim, (shot - (BossVolley - 1) * 0.5f) * (Stage == 1 ? 0.38f : 0.29f));

    public BossState? Boss { get; private set; }

    /// <summary>Bosses destroyed this round (banked into the lifetime stat when the round ends).</summary>
    public int MotherlodesCrackedThisRound { get; private set; }

    /// <summary>This round's sector sends the boss.</summary>
    public bool BossEnabled => ActiveProfile.Boss && Phase is GamePhase.Countdown or GamePhase.Playing or GamePhase.RoundEnd;

    /// <summary>The warning is showing (banner, siren, edge marker), before the boss enters.</summary>
    public bool BossWarningActive => _bossWarned && !_bossSpawned && Phase == GamePhase.Playing;

    /// <summary>Where the boss will enter (on the edge) and its heading, once warned.</summary>
    public Vector2 BossEntry => _bossEntry;
    public Vector2 BossDirection => _bossDirection;

    /// <summary>Testing (--boss-test): rounds start at this many seconds in (the timer shows the rest).</summary>
    public float RoundStartTime { get; set; }

    /// <summary>The boss's outer radius on the current canvas.</summary>
    public float BossRadius
    {
        get
        {
            var cfg = Config.Boss;
            var large = Config.Asteroids.Sizes.Large.Radius * 0.92f;
            return MathF.Max(12f, MathF.Min(large * cfg.RadiusMul, Math.Min(Width, Height) * cfg.MaxRadiusFraction));
        }
    }

    /// <summary>A core that can't be damaged yet (segments still shielding it).</summary>
    public bool BossShielded(Asteroid a) => a.BossPart == BossPart.Core && Boss is { CoreExposed: false };

    private void ResetBoss()
    {
        Boss = null;
        _bossWarned = false;
        _bossSpawned = false;
        MotherlodesCrackedThisRound = 0;
    }

    private void NextStage()
    {
        // An unbroken boss withdraws without spawning children or awarding another crack.
        if (Boss != null)
        {
            foreach (var a in Asteroids)
                if (a.BossPart != BossPart.None)
                    a.Hp = 0;
            Asteroids.RemoveAll(a => a.BossPart != BossPart.None);
            Boss = null;
        }
        _bossWarned = _bossSpawned = false;
        _nextSwarm = _nextElite = 0;
        _beaconCleared = false;
        _swarmMarkers.Clear();
        _bossGun = default;
    }

    private void UpdateBoss(float dt)
    {
        if (!BossEnabled || Phase != GamePhase.Playing)
            return;
        var cfg = Config.Boss;
        if (!_bossWarned && StageTime >= cfg.SpawnTime - cfg.WarningSeconds)
        {
            _bossWarned = true;
            var angle = Rand(0f, MathF.Tau);
            _bossEntry = EdgePoint(angle);
            var aim = Centre + new Vector2(Rand(-0.12f, 0.12f) * Width, Rand(-0.12f, 0.12f) * Height);
            _bossDirection = Vector2.Normalize(aim - _bossEntry);
            Audio.Play(Sfx.BossSiren, Pan(_bossEntry));
            Event?.Invoke(GameEvent.BossWarning, _bossEntry);
        }
        if (_bossWarned && !_bossSpawned && StageTime >= cfg.SpawnTime)
            SpawnBoss();
        if (Boss is { } boss)
            MoveBoss(boss, dt);
    }

    private void SpawnBoss()
    {
        _bossSpawned = true;
        _balance?.Bosses.Add(BossName);
        var cfg = Config.Boss;
        var radius = BossRadius;
        var coreRadius = radius * cfg.CoreFraction;
        var count = Stage switch { 0 => cfg.Segments, 1 => 6, _ => 10 };
        var coreHp = cfg.CoreHp * (1 + 0.25f * Stage);
        var plateHp = cfg.SegmentHp * (Stage == 1 ? 1.4f : 1 + Stage * 0.1f);
        var core = new Asteroid
        {
            Type = cfg.CoreType,
            Size = AsteroidSize.Large,
            Radius = coreRadius,
            Hp = coreHp,
            BossPart = BossPart.Core,
            Shape = RingShape(coreRadius, 12, 0.04f),
        };
        var boss = new BossState
        {
            Core = core,
            Radius = radius,
            Centre = _bossEntry - _bossDirection * (radius + 2f),
            Velocity = _bossDirection * cfg.Speed,
            Spin = cfg.Spin * (_rng.Next(2) == 0 ? -1f : 1f),
            Angle = Rand(0f, MathF.Tau),
            Entering = true,
            SegmentsTotal = count,
            ExposeAfter = Stage switch { 0 => cfg.CoreExposedAfter, 1 => 4, _ => 6 },
            CoreHpMax = coreHp,
            SegmentHpMax = plateHp,
        };
        Asteroids.Add(core);
        // Segments: ring sectors between the core and the rim, each a separate jagged chunk
        var n = count;
        var inner = coreRadius + 1.5f;
        var span = MathF.Tau / (Stage == 1 ? 8 : n);
        for (var i = 0; i < n; i++)
        {
            // Two jaws of three segments each, or alternating tall and short crown points.
            var mid = (i + 0.5f + (Stage == 1 && i >= 3 ? 1 : 0)) * span;
            var outer = Stage == 2 && i % 2 == 1 ? radius * 0.74f : radius;
            var midRadius = (inner + outer) / 2f;
            var offset = new Vector2(MathF.Cos(mid), MathF.Sin(mid)) * midRadius;
            var shape = SectorShape(inner, outer, mid - span / 2f + 0.06f, mid + span / 2f - 0.06f, offset);
            var segment = new Asteroid
            {
                Type = cfg.SegmentTypeDefs[i % cfg.SegmentTypeDefs.Length],
                Size = AsteroidSize.Large,
                Radius = MathF.Max((outer - inner) * 0.5f, midRadius * MathF.Sin(span / 2f)) * 0.95f,
                Hp = plateHp,
                BossPart = BossPart.Segment,
                Shape = shape,
            };
            boss.Segments.Add(segment);
            boss.AllSegments.Add(segment);
            boss.Offsets.Add(offset);
            Asteroids.Add(segment);
        }
        Boss = boss;
        PlaceBossParts(boss);
        Audio.Play(Sfx.BossArrive, Pan(_bossEntry));
        AddShake(Config.Juice.Shake.Swarm);
        Event?.Invoke(GameEvent.BossSpawned, _bossEntry);
    }

    private void MoveBoss(BossState boss, float dt)
    {
        boss.Centre += boss.Velocity * dt;
        var age = StageTime - Config.Boss.SpawnTime;
        var spin = Stage switch
        {
            1 => 3f * MathF.Cos(age * 0.7f),
            2 => 1.8f + 0.25f * boss.SegmentsDestroyed,
            _ => 1f,
        };
        boss.Angle += boss.Spin * spin * dt;
        if (boss.Entering && OnScreen(boss.Centre, -boss.Radius))
            boss.Entering = false; // fully on screen: wraps like any rock from now on
        if (!boss.Entering)
            boss.Centre = Wrap(boss.Centre);
        PlaceBossParts(boss);
    }

    private void PlaceBossParts(BossState boss)
    {
        void Place(Asteroid a, Vector2 offset)
        {
            var p = boss.Centre + Rotate(offset, boss.Angle);
            a.Position = boss.Entering ? p : Wrap(p);
            a.Angle = boss.Angle;
            a.Velocity = a.BaseVelocity = boss.Velocity;
            a.Spin = 0f;
        }
        Place(boss.Core, Vector2.Zero);
        for (var i = 0; i < boss.Segments.Count; i++)
            Place(boss.Segments[i], boss.Offsets[i]);
    }

    // A near-circle (the core)
    private Vector2[] RingShape(float radius, int count, float jitter)
    {
        var shape = new Vector2[count];
        for (var i = 0; i < count; i++)
        {
            var a = i * MathF.Tau / count;
            shape[i] = new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius * (1f + Rand(-jitter, jitter));
        }
        return shape;
    }

    // A ring sector between two radii, jagged on the rim, relative to its own centre
    private Vector2[] SectorShape(float inner, float outer, float from, float to, Vector2 centre)
    {
        var points = new List<Vector2>();
        const int rim = 5;
        for (var k = 0; k <= rim; k++)
        {
            var a = from + (to - from) * k / rim + (k is 0 or rim ? 0f : Rand(-0.04f, 0.04f));
            var r = outer * (k is 0 or rim ? Rand(0.9f, 0.96f) : Rand(0.84f, 1.03f));
            points.Add(new Vector2(MathF.Cos(a), MathF.Sin(a)) * r - centre);
        }
        for (var k = 2; k >= 0; k--)
        {
            var a = from + (to - from) * k / 2;
            points.Add(new Vector2(MathF.Cos(a), MathF.Sin(a)) * inner - centre);
        }
        return points.ToArray();
    }

    /// <summary>Damage a boss part takes: the core shrugs everything off until it's exposed (a dull spark shows it).</summary>
    private bool BossBlocksDamage(Asteroid asteroid, Vector2 at)
    {
        if (!BossShielded(asteroid))
            return false;
        AddEffect(EffectKind.Ring, at, at, 3f, 0.12f, DimShieldSpark);
        return true;
    }

    private static readonly uint DimShieldSpark = Canvas.ParseHex("#8a93b8");

    /// <summary>A boss part broke (DestroyAsteroid already removed it from the list).</summary>
    private void BossPartDestroyed(Asteroid part, Vector2 impactVelocity)
    {
        if (Boss is not { } boss)
            return;
        if (part.BossPart == BossPart.Segment)
            BreakSegment(boss, part, impactVelocity);
        else
            BreakCore(boss);
    }

    private void BreakSegment(BossState boss, Asteroid segment, Vector2 impactVelocity)
    {
        var index = boss.Segments.IndexOf(segment);
        if (index >= 0)
        {
            boss.Segments.RemoveAt(index);
            boss.Offsets.RemoveAt(index);
        }
        var wasExposed = boss.CoreExposed;
        boss.SegmentsDestroyed++;
        var type = segment.Type;
        AddShake(Config.Juice.Shake.LargeBreak);
        Audio.Play(Sfx.ExplodeLarge, Pan(segment.Position), 0.08f);
        RaiseShockwave(segment.Position, ShockwaveSize.Large, type.ColorValue);
        Burst(segment.Position, boss.Velocity, (int)segment.Radius + 8);

        // A large rock's ore and XP, then children of the segment's type flying outward
        var ore = Config.Asteroids.Sizes.Large.Ore * type.OreBase;
        for (var i = 0; i < ore; i++)
        {
            AddPickup(PickupKind.Ore, type.ResourceIndex, 1, segment.Position);
            if (Stats.OreYield > 0f && _rng.NextDouble() < Stats.OreYield)
                AddPickup(PickupKind.Ore, type.ResourceIndex, 1, segment.Position);
        }
        var xp = type.Xp[AsteroidTypeDef.SizeIndex(AsteroidSize.Large)];
        if (xp > 0)
            AddPickup(PickupKind.Xp, -1, xp, segment.Position);
        var outward = WrappedDelta(boss.Centre, segment.Position);
        outward = outward.LengthSquared() > 0.01f ? Vector2.Normalize(outward) : RandomDirection();
        for (var i = 0; i < Config.Boss.SegmentChildren && Asteroids.Count < MaxAsteroids; i++)
        {
            var direction = Rotate(outward, Rand(-0.6f, 0.6f));
            var child = CreateAsteroid(type, Config.Boss.ChildSize, segment.Position + direction * 2f, direction);
            child.BaseVelocity += boss.Velocity + impactVelocity * 0.02f;
            child.Velocity = child.BaseVelocity;
            Asteroids.Add(child);
        }
        if (!wasExposed && boss.CoreExposed)
        {
            // The armour cracks open: a ring off the core and a hiss
            AddEffect(EffectKind.Ring, boss.Core.Position, boss.Core.Position, boss.Core.Radius * 1.6f, 0.5f, Config.Boss.ExposedColorValue);
            Audio.Play(Sfx.BossExposed, Pan(boss.Core.Position));
            Event?.Invoke(GameEvent.BossCoreExposed, boss.Core.Position);
        }
    }

    private void BreakCore(BossState boss)
    {
        var cfg = Config.Boss;
        var at = boss.Core.Position;
        Boss = null;
        MotherlodesCrackedThisRound++;
        if (Modules.Drop(SalvageSeed, Stage, _beaconCleared) is { } drop)
        {
            _salvage.Add(drop.Id);
            _dropTime = RoundTime;
        }
        if (_balance != null)
        {
            _balance.BossCrackedAt ??= RoundTime;
            _balance.BossCracks.Add(RoundTime);
        }

        // The big one: layered shockwaves, rings, a shower of sparks, shake and a hit-stop
        AddShake(cfg.Shake);
        HitStop(cfg.HitStop);
        RaiseShockwave(at, ShockwaveSize.Large, cfg.ExposedColorValue, boss.Radius * 2.5f);
        Audio.Play(Sfx.BossDefeated, Pan(at));
        Audio.Play(Sfx.ExplodeLarge, Pan(at));
        AddEffect(EffectKind.Ring, at, at, boss.Radius * 1.4f, 0.6f, cfg.ExposedColorValue);
        AddEffect(EffectKind.Ring, at, at, boss.Radius * 0.9f, 0.45f, GameRendererColors.Danger);
        AddEffect(EffectKind.Ring, at, at, boss.Radius * 2.0f, 0.8f, cfg.CoreType.ColorValue);
        Burst(at, Vector2.Zero, 40);
        for (var i = 0; i < 30; i++)
            AddParticle(
                new Particle
                {
                    Position = at + RandomDirection() * Rand(0f, boss.Radius * 0.4f),
                    Velocity = RandomDirection() * Rand(40f, 160f),
                    Life = Rand(0.5f, 1.3f),
                    Color = i % 3 == 0 ? cfg.ExposedColorValue : i % 3 == 1 ? CometCore : cfg.CoreType.ColorValue,
                }
            );
        Event?.Invoke(GameEvent.Explosion, at);
        Event?.Invoke(GameEvent.BossDefeated, at);

        // Payout: the rare ore bundle and XP
        foreach (var (resource, amount) in cfg.RewardValues)
            for (var i = 0; i < amount; i++)
                AddPickup(PickupKind.Ore, resource, 1, at);
        var orbs = Math.Max(1, cfg.XpOrbs);
        for (var i = 0; i < orbs; i++)
        {
            var value = cfg.RewardXp / orbs + (i < cfg.RewardXp % orbs ? 1 : 0);
            if (value > 0)
                AddPickup(PickupKind.Xp, -1, value, at);
        }

        // Segments still attached break off as ordinary large rocks; topped up to largeRocks with fresh ones
        var flung = 0;
        foreach (var segment in boss.Segments)
        {
            segment.BossPart = BossPart.None;
            var outward = WrappedDelta(at, segment.Position);
            outward = outward.LengthSquared() > 0.01f ? Vector2.Normalize(outward) : RandomDirection();
            var fresh = CreateAsteroid(segment.Type, AsteroidSize.Large, segment.Position, outward);
            segment.BaseVelocity = segment.Velocity = fresh.BaseVelocity;
            segment.Hp = fresh.Hp;
            segment.Spin = fresh.Spin;
            if (boss.Entering)
                segment.Position = Wrap(segment.Position);
            flung++;
        }
        var types = cfg.LargeRockTypeDefs;
        for (var i = flung; i < cfg.LargeRocks && Asteroids.Count < MaxAsteroids; i++)
        {
            var direction = RandomDirection();
            Asteroids.Add(CreateAsteroid(types[i % types.Length], AsteroidSize.Large, Wrap(at + direction * boss.Radius * 0.4f), direction));
        }
    }
}
