using System.Numerics;

namespace PocketSpace.Game;

public sealed class Ship
{
    public Vector2 Position;
    public Vector2 Velocity;

    /// <summary>Radians; 0 points up, increasing clockwise.</summary>
    public float Angle;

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
    public float BehaviourPhase;
    public float BehaviourTimer;

    /// <summary>Jagged outline in local space, unrotated.</summary>
    public Vector2[] Shape = [];
}

public enum ProjectileKind
{
    Bullet,
    Pellet,
    Missile,
    Mine,
}

/// <summary>Any weapon projectile: blaster bullet, spread pellet, seeker missile or mine.</summary>
public struct Bullet
{
    public Vector2 Position;
    public Vector2 Velocity;
    public float Life;
    public ProjectileKind Kind;
    public WeaponInstance? Source;
    public float Damage;
    public int Pierce; // further rocks it can pass through
    public float Blast; // AoE radius on impact (missiles, mines); 0 = single target
    public float TurnRate; // missiles: rad/s
    public float Arm; // mines: seconds until live
    public Asteroid? LastHit; // pierce: don't hit the same rock twice in a row
}

public enum EffectKind
{
    Beam,
    Arc,
    Ring,
}

/// <summary>Short-lived weapon visuals (beam, lightning arcs, blast and nova rings).</summary>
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
    public PickupKind Kind;
    public int Resource; // ore only
    public int Value;
    public Vector2 Position;
    public Vector2 Velocity;
    public float Life;
}

/// <summary>Explosion dust (Length 0) or spinning ship-wreck line segments.</summary>
public struct Particle
{
    public Vector2 Position;
    public Vector2 Velocity;
    public float Angle;
    public float Spin;
    public float Length;
    public float Life;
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
    ShipDestroyed,
    Explosion,
    Paused,
    RoundStarted,
    RoundEnded,
    HomeEntered,
    UpgradeBought,
}
