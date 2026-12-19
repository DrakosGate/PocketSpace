using System.Numerics;

namespace PocketSpace.Game;

public sealed class Ship
{
    public Vector2 Position;
    public Vector2 Velocity;

    /// <summary>Radians; 0 points up, increasing clockwise.</summary>
    public float Angle;

    /// <summary>Turn rate, rad/s (ships with turn inertia, ship.json turnAccel).</summary>
    public float Spin;

    public bool Alive;
    public bool Thrusting;
    public float Invulnerable;

    public Vector2 Forward => new(MathF.Sin(Angle), -MathF.Cos(Angle));
}

public enum AsteroidSize
{
    Small,
    Medium,
    Large,
}

public sealed class Asteroid
{
    internal (Vector2 Position, float Angle)? Previous;
    public required AsteroidTypeDef Type;
    public AsteroidSize Size;
    public Vector2 Position;
    public Vector2 Velocity;

    /// <summary>Velocity before behaviour (sine wobble / erratic turns) is applied.</summary>
    public Vector2 BaseVelocity;
    public float Angle;
    public float Spin;
    public float Radius;
    public float Hp;
    public float Flash;
    public int Orbit; // 1..3 while held by a Graviton Core
    public float BehaviourPhase;
    public float BehaviourTimer;

    /// <summary>Cryo mod: seconds left slowed, and the speed multiplier while slowed.</summary>
    public float Chill;
    public float ChillMul = 1f;

    /// <summary>Incendiary mod: seconds left burning, damage per second, and the tick accumulator.</summary>
    public float Burn;
    public float BurnDps;
    public float BurnTick;

    /// <summary>Jagged outline in local space, unrotated.</summary>
    public Vector2[] Shape = [];

    /// <summary>Part of the Motherlode boss (placed by the boss each step, never moved on its own).</summary>
    public BossPart BossPart;
    public EliteState? Elite; // A pursuing ship shares the weapon hit list, never rock loot or splitting.
}

public enum ProjectileKind
{
    Bullet,
    Pellet,
    Missile,
    Mine,

    /// <summary>Fragmenting mod and Flak Cannon airburst shards: tiny, short-lived, never trigger mods.</summary>
    Shrapnel,
}

public enum Warhead { Standard, Torpedo, Siege }

/// <summary>Any weapon projectile: blaster bullet, spread pellet, seeker missile or mine.</summary>
public struct Bullet
{
    internal Vector2? Previous;
    public Vector2 Position;
    public Vector2 Velocity;
    public float Life;
    public ProjectileKind Kind;
    public WeaponInstance? Source;
    internal string? LaunchKey; // Feat and telemetry attribution frozen before a level-up or evolution
    public float Damage;
    public int Pierce; // further rocks it can pass through
    public float Blast; // AoE radius on impact (missiles, mines); 0 = single target
    public Warhead Warhead; // frozen at launch, even if the weapon evolves in flight
    public Asteroid? Target;
    public float TurnRate; // missiles: rad/s
    public float Arm; // mines: seconds until live
    public Asteroid? LastHit; // pierce: don't hit the same rock twice in a row
    public float Size; // px: drawn bigger and hits from further (heavy slugs, charged bolts, torpedoes)
    // Ordinary shots have point collisions. Give even those a one-pixel basis for Wide Bore.
    internal readonly float ExtraRadius(ShipStats stats)
    {
        float radius = Kind switch { ProjectileKind.Mine => 4, ProjectileKind.Missile => 2, _ => 1 };
        return (radius + Size) * (stats[Stat.ProjectileSize] - 1);
    }
    public float Push; // mines: shockwave push in px/s
    public int SmallPierce; // Piercing mod: small rocks it can still pass through
    public int Bounces; // Ricochet mod: bounces left
    public bool Bounced; // has ricocheted (drawn in the mod colour)
    public uint Tint; // overrides the source colour (shrapnel)

    /// <summary>Flak Cannon shell: shards it airbursts into where it stops (0 = an ordinary pellet), each shard's
    /// damage, their reach in px and the burst colour. Frozen at launch, so a pellet in flight when its weapon evolves
    /// stays a pellet.</summary>
    public int Shards;
    public float ShardDamage;
    public float ShardReach;
    public uint BurstColor;
}

public enum EffectKind
{
    Beam,
    Arc,
    Ring,

    /// <summary>Critical hit: a four-point star flash.</summary>
    Crit,

    /// <summary>Flak Cannon airburst: a ring snapping out to the shrapnel's reach around a brief bright core.</summary>
    Airburst,

    /// <summary>A broken layer. A and B are the ends of the bar, Radius its signed bend.</summary>
    Shatter,

    /// <summary>Ore caught by Cargo Hooks. A is the ore and B is the ship at pickup, on the same side of the wrap.</summary>
    CargoHook,
}

public enum EchoKind { Nova, Damper, Siege }

/// <summary>A rock primed by a hit; when <see cref="Timer"/> runs out it detonates a smaller burst.</summary>
public struct EchoFuse
{
    public EchoKind Kind;
    public Asteroid Rock;
    internal string? LaunchKey;
    public Vector2 Position; // follows the rock; stays where it broke
    public float Timer;
    public float Delay;
    public float Radius;
    public float Damage;
    public uint Color;
    public int Depth; // 1 = primed by the nova itself, 2+ = by another echo
    public int MaxDepth;
}

/// <summary>Short-lived visuals for weapons, damage and pickups.</summary>
public struct Effect
{
    public EffectKind Kind;
    public Vector2 A;
    public Vector2 B;
    public float Radius;
    public float Life;
    public float Duration;
    public uint Color;
}

public enum PickupKind
{
    Ore,
    Xp,
}

public struct Pickup
{
    internal Vector2? Previous, PreviousDrone;
    public PickupKind Kind;
    public bool Spark; // at most one regular ore drop per rock can charge a Magnet Coil
    public int Resource; // ore only
    public int Value;
    public Vector2 Position;
    public Vector2 Velocity;
    public float Life;
    public float Pull; // Mining Beam ore: flies to the ship from anywhere at this px/s^2 (0 = normal magnet only)
    internal Vector2? Drone;
    internal bool Carried;
}

/// <summary>Explosion dust (Length 0) or spinning ship-wreck line segments.</summary>
public struct Particle
{
    internal (Vector2 Position, float Angle)? Previous;
    public Vector2 Position;
    public Vector2 Velocity;
    public float Angle;
    public float Spin;
    public float Length;
    public float Life;

    /// <summary>Dust colour (comet tails, embers, frost); 0 = the default dim dust.</summary>
    public uint Color;
}

/// <summary>Gameplay events for audio/feedback hooks (no audio yet).</summary>
public enum GameEvent
{
    Shot,
    AsteroidHit,
    AsteroidDestroyed,
    OrePickup,
    XpPickup,
    LevelUp,
    CardPicked,
    SwarmWarning,
    SwarmSpawned,
    ShieldHit,

    /// <summary>Another ship was picked in the Workshop.</summary>
    ShipChanged,
    ShipDestroyed,
    Explosion,
    Paused,
    RoundStarted,
    RoundEnded,
    HomeEntered,
    UpgradeBought,

    /// <summary>A comet is about to enter (position: its entry point on the edge).</summary>
    CometWarning,

    /// <summary>The Motherlode warning starts (position: its entry point on the edge).</summary>
    BossWarning,
    BossSpawned,

    /// <summary>Enough segments are gone: the boss's core can be damaged.</summary>
    BossCoreExposed,
    BossDefeated,

    /// <summary>A big blaster bolt was fired (size above 1: the Charged branch), in place of <see cref="Shot"/>.</summary>
    HeavyShot,
}
