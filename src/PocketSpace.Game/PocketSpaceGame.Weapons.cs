using System.Numerics;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

// Weapon framework (GDD 8.1). Firing rule: while fire is held, every owned weapon fires as soon as
// it is off cooldown and then goes back on cooldown; nothing fires while fire is released.
// Cooldowns keep ticking either way. Per-level numbers come from weapons.json; Overcharge/Heavy
// Rounds scale cooldowns/damage through the stat pipeline.
public sealed partial class PocketSpaceGame
{
    public static readonly uint ShieldColor = Canvas.ParseHex("#4fa3ff");

    private void UpdateWeapons(bool firing, float dt)
    {
        foreach (var w in Loadout.Weapons)
        {
            var s = w.Stats;
            w.Cooldown = MathF.Max(0f, w.Cooldown - dt);
            switch (w.Def.ParsedKind)
            {
                case WeaponKind.Blaster:
                    UpdateBlaster(w, s, firing, dt);
                    break;
                case WeaponKind.Drones:
                    UpdateDrones(w, s, firing, dt);
                    break;
                case WeaponKind.Beam:
                    UpdateBeam(w, s, firing, dt);
                    break;
                default:
                    if (firing && w.Cooldown <= 0f && Fire(w, s))
                        w.Cooldown = s.Cooldown * Stats.Cooldown;
                    break;
            }
        }
    }

    private float WeaponDamage(WeaponStats s) => s.Damage * Stats.Damage;

    private int ActiveProjectiles(WeaponInstance w)
    {
        var count = 0;
        foreach (var b in Bullets)
            if (b.Source == w)
                count++;
        return count;
    }

    /// <summary>Fires a one-shot weapon. Returns false if it had nothing to do (cooldown is not spent).</summary>
    private bool Fire(WeaponInstance w, WeaponStats s)
    {
        var ship = Ship;
        var forward = ship.Forward;
        var color = w.Def.ColorValue;
        switch (w.Def.ParsedKind)
        {
            case WeaponKind.Spread:
            {
                var n = Math.Max(1, (int)s.Count);
                var cone = s.Spread * MathF.PI / 180f;
                for (var i = 0; i < n; i++)
                {
                    var angle = n == 1 ? 0f : -cone / 2f + cone * i / (n - 1);
                    var dir = Rotate(forward, angle);
                    AddProjectile(ProjectileKind.Pellet, w, ship.Position + dir * 7f, ship.Velocity + dir * s.Speed, s);
                }
                break;
            }
            case WeaponKind.Seeker:
            {
                var n = Math.Max(1, (int)s.Count);
                for (var i = 0; i < n; i++)
                {
                    var dir = Rotate(forward, (i - (n - 1) / 2f) * 0.6f);
                    AddProjectile(ProjectileKind.Missile, w, ship.Position + dir * 6f, ship.Velocity * 0.5f + dir * s.Speed, s);
                }
                break;
            }
            case WeaponKind.Mine:
            {
                var room = (int)s.MaxActive - ActiveProjectiles(w);
                var n = Math.Min(Math.Max(1, (int)s.Count), room);
                if (n <= 0)
                    return false;
                var side = new Vector2(-forward.Y, forward.X);
                for (var i = 0; i < n; i++)
                {
                    var offset = (i - (n - 1) / 2f) * 8f;
                    AddProjectile(ProjectileKind.Mine, w, ship.Position - forward * 9f + side * offset, ship.Velocity * 0.2f, s);
                }
                break;
            }
            case WeaponKind.Chain:
            {
                // Build the whole chain first; damage may break rocks and reshuffle the list
                var chain = new List<Asteroid>();
                var from = ship.Position;
                var range = s.Radius;
                for (var jump = 0; jump <= (int)s.Count; jump++)
                {
                    var next = Nearest(from, range, chain);
                    if (next == null)
                        break;
                    chain.Add(next);
                    from = next.Position;
                    range = s.Length;
                }
                if (chain.Count == 0)
                    return false;
                var start = ship.Position;
                foreach (var a in chain)
                {
                    AddEffect(EffectKind.Arc, start, start + WrappedDelta(start, a.Position), 0f, 0.18f, color);
                    start = a.Position;
                }
                var damage = WeaponDamage(s);
                foreach (var a in chain)
                    DamageAsteroid(a, damage, Vector2.Zero, a.Position);
                break;
            }
            case WeaponKind.Nova:
            {
                var targets = new List<Asteroid>();
                foreach (var a in Asteroids)
                {
                    var delta = WrappedDelta(ship.Position, a.Position);
                    var reach = s.Radius + a.Radius;
                    if (delta.LengthSquared() > reach * reach)
                        continue;
                    targets.Add(a);
                    var distance = delta.Length();
                    if (s.Push > 0f && distance > 0.01f)
                        a.BaseVelocity += delta / distance * s.Push;
                }
                AddEffect(EffectKind.Ring, ship.Position, ship.Position, s.Radius, 0.35f, color);
                RaiseShockwave(ship.Position, ShockwaveSize.Medium, color, s.Radius);
                var damage = WeaponDamage(s);
                foreach (var a in targets)
                    DamageAsteroid(a, damage, Vector2.Zero, a.Position);
                break;
            }
            default:
                return false;
        }
        Event?.Invoke(GameEvent.Shot, ship.Position);
        var sound = w.Def.ParsedKind switch
        {
            WeaponKind.Spread => Sfx.Spread,
            WeaponKind.Seeker => Sfx.Seeker,
            WeaponKind.Mine => Sfx.Mine,
            WeaponKind.Chain => Sfx.Chain,
            _ => Sfx.Nova,
        };
        Audio.Play(sound, Pan(ship.Position), 0.04f);
        return true;
    }

    // Blaster: `count` parallel shots per trigger, capped at maxActive live bullets; `burst` repeats.
    private void UpdateBlaster(WeaponInstance w, WeaponStats s, bool firing, float dt)
    {
        if (!firing)
        {
            w.Active = 0f;
            return;
        }
        var n = Math.Max(1, (int)s.Count);
        if (w.Active <= 0f && w.Cooldown <= 0f)
        {
            if (s.MaxActive > 0f && ActiveProjectiles(w) + n > s.MaxActive)
                return; // stays ready, like the classic bullet cap
            w.Active = MathF.Max(1f, s.Burst);
            w.Timer = 0f;
            w.Cooldown = s.Cooldown * Stats.Cooldown;
        }
        if (w.Active <= 0f)
            return;
        w.Timer -= dt;
        if (w.Timer > 0f)
            return;
        w.Active--;
        w.Timer = s.BurstGap;
        if (s.MaxActive > 0f && ActiveProjectiles(w) + n > s.MaxActive)
            return;
        var ship = Ship;
        var forward = ship.Forward;
        var side = new Vector2(-forward.Y, forward.X);
        for (var i = 0; i < n; i++)
        {
            var offset = (i - (n - 1) / 2f) * 5f;
            AddProjectile(ProjectileKind.Bullet, w, ship.Position + forward * 7f + side * offset, ship.Velocity + forward * s.Speed, s);
        }
        Event?.Invoke(GameEvent.Shot, ship.Position);
        Audio.Play(Sfx.Laser, Pan(ship.Position), 0.05f);
    }

    /// <summary>Drone positions this frame (renderer and collisions).</summary>
    public IEnumerable<Vector2> DronePositions(WeaponInstance w)
    {
        var s = w.Stats;
        var n = Math.Max(1, (int)s.Count);
        for (var i = 0; i < n; i++)
        {
            var angle = w.Phase + i * MathF.Tau / n;
            yield return Wrap(Ship.Position + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * s.Radius);
        }
    }

    // Drones always orbit; while fire is held they damage what they touch once per cooldown (tick).
    private void UpdateDrones(WeaponInstance w, WeaponStats s, bool firing, float dt)
    {
        w.Phase = (w.Phase + s.Speed * dt) % MathF.Tau;
        if (!firing || w.Cooldown > 0f)
            return;
        var targets = new List<Asteroid>();
        foreach (var drone in DronePositions(w))
            foreach (var a in Asteroids)
            {
                var reach = a.Radius + 3f;
                if (WrappedDistanceSq(drone, a.Position) <= reach * reach && !targets.Contains(a))
                    targets.Add(a);
            }
        if (targets.Count == 0)
            return;
        var damage = WeaponDamage(s);
        foreach (var a in targets)
            DamageAsteroid(a, damage, Vector2.Zero, a.Position);
        Audio.Play(Sfx.DroneHit, Pan(Ship.Position), 0.1f);
        w.Cooldown = s.Cooldown * Stats.Cooldown;
    }

    /// <summary>Beam segment from the ship's nose (valid while <see cref="WeaponInstance.Active"/> &gt; 0).</summary>
    public (Vector2 Start, Vector2 End) BeamSegment(WeaponInstance w)
    {
        var start = Ship.Position + Ship.Forward * 7f;
        return (start, start + Ship.Forward * w.Stats.Length);
    }

    // Beam: on for `duration` (ticking damage), then on cooldown. Releasing fire cuts it.
    private void UpdateBeam(WeaponInstance w, WeaponStats s, bool firing, float dt)
    {
        if (!firing)
        {
            w.Active = 0f;
            return;
        }
        if (w.Active <= 0f && w.Cooldown <= 0f)
        {
            w.Active = s.Duration;
            w.Timer = 0f;
            w.Cooldown = s.Duration + s.Cooldown * Stats.Cooldown;
            Event?.Invoke(GameEvent.Shot, Ship.Position);
            Audio.Play(Sfx.Beam, Pan(Ship.Position));
        }
        if (w.Active <= 0f)
            return;
        w.Active -= dt;
        w.Timer -= dt;
        if (w.Timer > 0f)
            return;
        w.Timer = s.Tick;
        var (start, _) = BeamSegment(w);
        var forward = Ship.Forward;
        var targets = new List<Asteroid>();
        foreach (var a in Asteroids)
        {
            var d = WrappedDelta(start, a.Position);
            var along = Vector2.Dot(d, forward);
            var across = MathF.Abs(d.X * forward.Y - d.Y * forward.X);
            if (along >= -a.Radius && along <= s.Length + a.Radius && across <= s.Width / 2f + a.Radius)
                targets.Add(a);
        }
        var damage = WeaponDamage(s);
        foreach (var a in targets)
            DamageAsteroid(a, damage, forward * 40f, a.Position);
    }

    private void AddProjectile(ProjectileKind kind, WeaponInstance w, Vector2 position, Vector2 velocity, WeaponStats s)
    {
        Bullets.Add(
            new Bullet
            {
                Kind = kind,
                Source = w,
                Position = Wrap(position),
                Velocity = velocity,
                Life = s.Life,
                Damage = WeaponDamage(s),
                Pierce = (int)s.Pierce,
                Blast = kind is ProjectileKind.Missile or ProjectileKind.Mine ? s.Radius : 0f,
                TurnRate = s.TurnRate,
                Arm = kind == ProjectileKind.Mine ? s.Arm : 0f,
            }
        );
    }

    private void UpdateBullets(float dt)
    {
        for (var i = Bullets.Count - 1; i >= 0; i--)
        {
            var b = Bullets[i];
            b.Life -= dt;
            if (b.Life <= 0f)
            {
                Bullets.RemoveAt(i);
                continue;
            }
            switch (b.Kind)
            {
                case ProjectileKind.Missile when b.TurnRate > 0f:
                    // Home on the nearest rock, turning at most turnRate rad/s
                    if (Nearest(b.Position, float.MaxValue, null) is { } target)
                    {
                        var want = WrappedDelta(b.Position, target.Position);
                        var turn = MathF.IEEERemainder(
                            MathF.Atan2(want.Y, want.X) - MathF.Atan2(b.Velocity.Y, b.Velocity.X),
                            MathF.Tau
                        );
                        b.Velocity = Rotate(b.Velocity, Math.Clamp(turn, -b.TurnRate * dt, b.TurnRate * dt));
                    }
                    break;
                case ProjectileKind.Mine:
                    b.Arm = MathF.Max(0f, b.Arm - dt);
                    b.Velocity *= MathF.Exp(-3f * dt);
                    break;
            }
            b.Position = Wrap(b.Position + b.Velocity * dt);
            Bullets[i] = b;
        }
    }

    private void CollideProjectiles()
    {
        for (var bi = Bullets.Count - 1; bi >= 0; bi--)
        {
            var b = Bullets[bi];
            if (b.Kind == ProjectileKind.Mine && b.Arm > 0f)
                continue;
            var hitRadius = b.Kind switch
            {
                ProjectileKind.Mine => 4f,
                ProjectileKind.Missile => 2f,
                _ => 0f,
            };
            for (var ai = Asteroids.Count - 1; ai >= 0; ai--)
            {
                var asteroid = Asteroids[ai];
                if (ReferenceEquals(asteroid, b.LastHit))
                    continue;
                var reach = asteroid.Radius + hitRadius;
                if (WrappedDistanceSq(b.Position, asteroid.Position) > reach * reach)
                    continue;
                if (b.Blast > 0f)
                {
                    Bullets.RemoveAt(bi);
                    Explode(b.Position, b.Blast, b.Damage, b.Source?.Def.ColorValue ?? GameRendererColors.Blast);
                    break;
                }
                if (b.Pierce > 0)
                {
                    b.Pierce--;
                    b.LastHit = asteroid;
                    Bullets[bi] = b;
                }
                else
                    Bullets.RemoveAt(bi);
                DamageAsteroid(asteroid, b.Damage, b.Velocity, b.Position);
                break;
            }
        }
    }

    private void Explode(Vector2 position, float radius, float damage, uint color)
    {
        var targets = new List<Asteroid>();
        foreach (var a in Asteroids)
        {
            var reach = radius + a.Radius;
            if (WrappedDistanceSq(position, a.Position) <= reach * reach)
                targets.Add(a);
        }
        AddEffect(EffectKind.Ring, position, position, radius, 0.3f, color);
        RaiseShockwave(position, ShockwaveSize.Medium, color, radius);
        Burst(position, Vector2.Zero, 6);
        foreach (var a in targets)
            DamageAsteroid(a, damage, WrappedDelta(position, a.Position), position);
    }

    /// <summary>Damages a rock by reference (safe after the list has changed); breaks it at 0 hp.</summary>
    private void DamageAsteroid(Asteroid asteroid, float damage, Vector2 impactVelocity, Vector2 at)
    {
        if (asteroid.Hp <= 0f)
            return; // already broken this tick
        var armor = asteroid.Type.Armor;
        if (armor > 0f)
            damage = MathF.Max(damage - armor, damage * asteroid.Type.ArmorMin); // Dense: weak hits only chip
        asteroid.Hp -= damage;
        if (asteroid.Hp <= 0f)
        {
            var index = Asteroids.IndexOf(asteroid);
            if (index >= 0)
                DestroyAsteroid(index, impactVelocity);
        }
        else
        {
            asteroid.Flash = Config.Asteroids.HitFlash;
            Event?.Invoke(GameEvent.AsteroidHit, at);
            RaiseShockwave(at, ShockwaveSize.Tiny, ShockwaveColors.Neutral);
        }
    }

    private Asteroid? Nearest(Vector2 from, float range, List<Asteroid>? exclude)
    {
        Asteroid? best = null;
        var bestDistance = float.MaxValue;
        foreach (var a in Asteroids)
        {
            if (exclude != null && exclude.Contains(a))
                continue;
            var d = MathF.Sqrt(WrappedDistanceSq(from, a.Position)) - a.Radius;
            if (d <= range && d < bestDistance)
            {
                bestDistance = d;
                best = a;
            }
        }
        return best;
    }

    private void AddEffect(EffectKind kind, Vector2 a, Vector2 b, float radius, float duration, uint color)
    {
        if (Effects.Count < 64)
            Effects.Add(new Effect { Kind = kind, A = a, B = b, Radius = radius, Life = duration, Duration = duration, Color = color });
    }

    /// <summary>
    /// Queues a space-warp ripple from the crt.json preset for <paramref name="size"/>, its rim tinted <paramref name="color"/>. <paramref name="minRadius"/>
    /// lets area weapons (missiles, mines, nova) ripple at least as far as their blast reaches.
    /// </summary>
    private void RaiseShockwave(Vector2 position, ShockwaveSize size, uint color, float minRadius = 0f)
    {
        var s = Config.Crt.Shockwave;
        var p = s.Get(size);
        var duration = p.Duration * MathF.Max(0.05f, s.DurationMul) / MathF.Max(0.05f, s.SpeedMul);
        Shockwaves.Add(Wrap(position), p.Strength, MathF.Max(p.Radius, minRadius), duration, color);
    }

    // Shockwaves age in real time in UpdateJuice (they keep rippling through hit-stop and the level-up freeze)
    private void UpdateEffects(float dt)
    {
        for (var i = Effects.Count - 1; i >= 0; i--)
        {
            var e = Effects[i];
            e.Life -= dt;
            if (e.Life <= 0f)
                Effects.RemoveAt(i);
            else
                Effects[i] = e;
        }
    }
}

internal static class GameRendererColors
{
    public static readonly uint Blast = Canvas.ParseHex("#ffd24a");
    public static readonly uint Danger = Canvas.ParseHex("#e8463e");
}
