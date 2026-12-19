using System.Numerics;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

// Weapon mods (weapons.json "mods"): every weapon hit goes through WeaponHit, which applies the owned mods' on-hit
// effects (Core Drill, Critical, Cryo, Incendiary, Fragmenting). Piercing and Ricochet live on bolts / pellets
// (CollideProjectiles).
public sealed partial class PocketSpaceGame
{
    /// <summary>Seconds between Incendiary damage ticks.</summary>
    public const float BurnTickSeconds = 0.5f;

    /// <summary>The owned mod with this effect, or null (at most a handful are owned; no allocation).</summary>
    public ModInstance? ModOf(ModKind kind)
    {
        foreach (var m in Loadout.Mods)
            if (m.Def.ParsedEffect == kind)
                return m;
        return null;
    }

    /// <summary>Critical hits landed this round (tests, debug).</summary>
    public int CriticalHits { get; private set; }

    /// <summary>A weapon hit on a rock: owned mods apply, then the damage.</summary>
    private float WeaponHit(Asteroid asteroid, float damage, Vector2 impactVelocity, Vector2 at, string? key, HitKind kind = HitKind.Kinetic)
    {
        if (asteroid.Hp <= 0f)
            return 0f;
        if (Loadout.Mods.Count > 0 && Phase == GamePhase.Playing)
        {
            // The Motherlode's segments and core are Large rocks too.
            if (asteroid.Size == AsteroidSize.Large && ModOf(ModKind.CoreDrill) is { } drill)
                damage *= 1f + drill.Stats.Value;
            if (ModOf(ModKind.Critical) is { } crit && _rng.NextDouble() < crit.Stats.Chance)
            {
                damage *= MathF.Max(1f, crit.Stats.Value);
                CriticalHits++;
                AddEffect(EffectKind.Crit, at, at, 7f, 0.22f, crit.Def.ColorValue);
                Audio.Play(Sfx.Crit, Pan(at), 0.06f);
            }
            if (asteroid.Elite is not { Shield: > 0 } && ModOf(ModKind.Cryo) is { } cryo)
            {
                asteroid.Chill = MathF.Max(asteroid.Chill, cryo.Stats.Duration);
                asteroid.ChillMul = Math.Clamp(cryo.Stats.Value, 0.05f, 1f);
            }
            if (asteroid.Elite is not { Shield: > 0 } && ModOf(ModKind.Incendiary) is { } fire)
            {
                asteroid.Burn = MathF.Max(asteroid.Burn, fire.Stats.Duration);
                asteroid.BurnDps = MathF.Max(asteroid.BurnDps, fire.Stats.Value * Stats.Damage);
            }
            if (ModOf(ModKind.Fragmenting) is { } frag && _rng.NextDouble() < frag.Stats.Chance)
                SpawnShrapnel(asteroid, at, (int)frag.Stats.Count, frag.Stats.Value * Stats.Damage, frag.Def.ColorValue);
        }
        var before = asteroid.Hp;
        var excess = DealDamage(asteroid, damage, impactVelocity, at, key, sparks: true, kind);
        if (asteroid.Hp <= 0 && Phase == GamePhase.Playing)
            FeatBreak(asteroid, key);
        if (_stealCredit > 0 && HullHp < Stats.Hull)
        {
            var dealt = Math.Clamp(before - asteroid.Hp, 0, before);
            var stolen = Math.Min(_stealCredit, dealt * Stats[Stat.LifeSteal]);
            _stealCredit -= stolen;
            Repair(stolen, stolen: true);
        }
        return excess;
    }

    /// <summary>
    /// Shrapnel shards out of <paramref name="at"/>: the Fragmenting mod throws them at random; a Flak Cannon airburst
    /// (<paramref name="reach"/> &gt; 0) fans them evenly round a ring that flies that far, carrying some of the shell's
    /// momentum. Shards never trigger mods. <paramref name="key"/> credits the damage (fragmenting by default).
    /// </summary>
    private void SpawnShrapnel(Asteroid? from, Vector2 at, int count, float damage, uint color, string? key = null,
        float reach = 0f, Vector2 carry = default)
    {
        const float ringLife = 0.2f;
        var phase = reach > 0f ? Rand(0f, MathF.Tau) : 0f;
        for (var i = 0; i < count && Bullets.Count < 256; i++)
        {
            Vector2 dir;
            if (reach > 0f)
            {
                var (sin, cos) = MathF.SinCos(phase + i * MathF.Tau / count);
                dir = new Vector2(cos, sin);
            }
            else
                dir = RandomDirection();
            Bullets.Add(
                new Bullet
                {
                    Kind = ProjectileKind.Shrapnel,
                    LaunchKey = key,
                    Position = Wrap(at),
                    Velocity = (reach > 0f ? carry + dir * (reach / ringLife) : dir * Rand(150f, 210f)) * Stats[Stat.ShotSpeed],
                    Life = reach > 0f ? ringLife : Rand(0.2f, 0.32f),
                    Damage = reach > 0 ? damage : damage * (1 + Stats[Stat.Horizon]),
                    LastHit = from, // flies out of the rock it came from
                    Tint = color,
                }
            );
        }
    }

    // Incendiary: burning rocks take damage every tick and shed embers; Cryo wears off (speed is in UpdateAsteroids)
    private void UpdateBurns(float dt)
    {
        var ember = ModOf(ModKind.Incendiary)?.Def.ColorValue ?? GameRendererColors.Danger;
        for (var i = Asteroids.Count - 1; i >= 0; i--)
        {
            if (i >= Asteroids.Count)
                continue;
            var a = Asteroids[i];
            if (a.Burn <= 0f)
                continue;
            a.Burn -= dt;
            a.BurnTick += dt;
            if (_rng.NextDouble() < dt * 14f)
                AddParticle(
                    new Particle
                    {
                        Position = a.Position + RandomDirection() * a.Radius * 0.7f,
                        Velocity = a.Velocity * 0.5f + new Vector2(Rand(-10f, 10f), Rand(-25f, -8f)),
                        Life = Rand(0.25f, 0.5f),
                        Color = ember,
                    }
                );
            if (a.BurnTick >= BurnTickSeconds)
            {
                a.BurnTick -= BurnTickSeconds;
                DamageAsteroid(a, a.BurnDps * BurnTickSeconds, Vector2.Zero, a.Position, "incendiary");
            }
            if (a.Burn <= 0f)
            {
                a.BurnDps = 0f;
                a.BurnTick = 0f;
            }
        }
    }

    // ---------------------------------------------------------------- comets

    /// <summary>A rock that can be hit / targeted: everything except a comet (or part of the entering Motherlode)
    /// still outside the screen.</summary>
    public bool Hittable(Asteroid a) =>
        a.Orbit == 0 && ((!a.Type.Comet && (a.BossPart == BossPart.None || Boss is not { Entering: true })) || OnScreen(a.Position, 0f));

    private bool OnScreen(Vector2 p, float margin) =>
        p.X >= -margin && p.Y >= -margin && p.X <= Width + margin && p.Y <= Height + margin;

    /// <summary>Comets not yet on screen (the renderer draws an edge warning for each).</summary>
    public bool CometIncoming(Asteroid a) =>
        a.Type.Comet && !OnScreen(a.Position, 0f) && Vector2.Dot(a.Velocity, Centre - a.Position) > 0f;

    private bool CometAlive()
    {
        foreach (var a in Asteroids)
            if (a.Type.Comet)
                return true;
        return false;
    }

    /// <summary>
    /// A comet: enters from an edge on a straight line through the middle of the field, starting warnSeconds of travel
    /// outside the screen (the edge warning shows meanwhile), crosses once and leaves (no wrap).
    /// </summary>
    private Asteroid SpawnComet(AsteroidTypeDef type)
    {
        var size = type.ParsedFixedSize ?? AsteroidSize.Medium;
        var entry = _rng.Next(4) switch
        {
            0 => new Vector2(Rand(0.1f, 0.9f) * Width, 0f),
            1 => new Vector2(Rand(0.1f, 0.9f) * Width, Height),
            2 => new Vector2(0f, Rand(0.1f, 0.9f) * Height),
            _ => new Vector2(Width, Rand(0.1f, 0.9f) * Height),
        };
        var aim = new Vector2(Rand(0.3f, 0.7f) * Width, Rand(0.3f, 0.7f) * Height);
        var direction = Vector2.Normalize(aim - entry);
        var comet = CreateAsteroid(type, size, entry, direction);
        var speed = comet.BaseVelocity.Length();
        comet.Position = entry - direction * (comet.Radius + 2f + speed * type.WarnSeconds);
        comet.Spin *= 0.3f;
        Asteroids.Add(comet);
        Audio.Play(Sfx.CometWarning, Pan(entry));
        Event?.Invoke(GameEvent.CometWarning, entry);
        return comet;
    }

    // Comets: a glowing tail while on screen; gone once they've crossed and left
    private void UpdateComets()
    {
        for (var i = Asteroids.Count - 1; i >= 0; i--)
        {
            var a = Asteroids[i];
            if (!a.Type.Comet)
                continue;
            if (OnScreen(a.Position, 0f))
            {
                var back = -Vector2.Normalize(a.Velocity + new Vector2(0.001f, 0f));
                for (var k = 0; k < 3; k++)
                    AddParticle(
                        new Particle
                        {
                            Position = a.Position + back * Rand(a.Radius * 0.5f, a.Radius * 1.5f) + new Vector2(Rand(-3f, 3f), Rand(-3f, 3f)),
                            Velocity = back * Rand(15f, 45f) + new Vector2(Rand(-9f, 9f), Rand(-9f, 9f)),
                            Life = Rand(0.4f, 1.1f),
                            Color = k == 2 ? CometCore : CometTail,
                        }
                    );
            }
            else if (!OnScreen(a.Position, a.Radius + 4f + a.Velocity.Length() * a.Type.WarnSeconds)
                || (!OnScreen(a.Position, a.Radius + 2f) && Vector2.Dot(a.Velocity, Centre - a.Position) <= 0f))
                Asteroids.RemoveAt(i); // left after its pass (or flung away): no reward, no wrap
        }
    }

    public static readonly uint CometTail = Canvas.ParseHex("#4fe3e0");
    public static readonly uint CometCore = Canvas.ParseHex("#e8ecf4");
}
