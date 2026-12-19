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

    // Fire is held (and has been released since the game started), or AUTO FIRE is on
    private bool Firing(InputState input) => AutoFire || (input.Fire && !_fireLatched);

    private void UpdateWeapons(bool firing, float dt)
    {
        UpdateSynergies(dt);
        UpdateEchoFuses(dt);
        foreach (var w in Loadout.Weapons)
        {
            var s = w.EffectiveStats(Stats);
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
                case WeaponKind.Nova:
                    UpdateNova(w, s, firing, dt);
                    break;
                default:
                    if (firing && w.Cooldown <= 0f && Fire(w, s))
                        w.Cooldown = s.Cooldown * ShotInterval;
                    break;
            }
        }
    }

    public float StandBonus => Phase == GamePhase.Playing && Ship.Alive && HullHp < Stats.Hull * 0.25f
        ? Stats[Stat.LastStand] : 0;
    private float ShotInterval => Stats.Cooldown / (1 + StandBonus);
    private float FlightSpeed => Stats.MaxSpeed * (1 + StandBonus);
    private float WeaponPower
    {
        get
        {
            float kinetic = Stats[Stat.Kinetic];
            float factor = kinetic == 0 ? 1 : 0.65f + (0.35f + kinetic) *
                Math.Clamp(Ship.Velocity.Length() / Math.Max(1, FlightSpeed), 0, 1);
            return Stats.Damage * factor * (1 + StandBonus);
        }
    }
    private float WeaponDamage(WeaponStats s) => s.Damage * WeaponPower;

    // Scratch lists reused by the weapons (no per-shot allocation)
    private readonly List<Asteroid> _targets = new();
    private readonly List<Asteroid> _chain = new();
    private readonly List<int> _chainDepth = new();
    private readonly List<int> _chainParent = new();
    private readonly List<Vector2> _chainPositions = new();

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
                for (var g = 0; g < (Config.Ship.GunMounts?.Length ?? 1); g++)
                {
                    var (origin, aim) = Gun(g);
                    for (var i = 0; i < n; i++)
                    {
                        var angle = n == 1 ? 0f : -cone / 2f + cone * i / (n - 1);
                        var dir = Rotate(aim, angle);
                        // From the gun's pivot, 7 px out along each pellet's own line (the Pocket's nose)
                        AddProjectile(ProjectileKind.Pellet, w, origin - aim * 7f + dir * 7f, ship.Velocity + dir * s.Speed, s);
                    }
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
                // Build the whole chain first (breadth first: Fork splits each jump to more rocks); damage may break
                // rocks and reshuffle the list
                _chain.Clear();
                _chainDepth.Clear();
                _chainParent.Clear();
                _chainPositions.Clear();
                if (Nearest(ship.Position, s.Radius, _chain) is not { } first)
                    return false;
                _chain.Add(first);
                _chainDepth.Add(0);
                _chainParent.Add(-1);
                var jumps = (int)s.Count;
                var fork = 1 + Math.Max(0, (int)s.Fork);
                for (var i = 0; i < _chain.Count && _chain.Count < 24; i++)
                {
                    if (_chainDepth[i] >= jumps)
                        continue;
                    for (var k = 0; k < fork && _chain.Count < 24; k++)
                    {
                        if (Nearest(_chain[i].Position, s.Length, _chain) is not { } next)
                            break;
                        _chain.Add(next);
                        _chainDepth.Add(_chainDepth[i] + 1);
                        _chainParent.Add(i);
                    }
                }
                if (w.BranchDef?.Id == "fork")
                    FeatFormation(1, _chain);
                foreach (var a in _chain)
                    _chainPositions.Add(a.Position);
                for (var i = 0; i < _chain.Count; i++)
                {
                    var start = _chainParent[i] < 0 ? ship.Position : _chainPositions[_chainParent[i]];
                    var arc = s.Ramp > 0f && _chainDepth[i] > 0
                        ? GameRenderer.Lerp(color, GameRenderer.FlashColor, MathF.Min(1f, s.Ramp * _chainDepth[i] * 0.5f))
                        : color; // Overload: hotter (whiter) each jump
                    AddEffect(EffectKind.Arc, start, start + WrappedDelta(start, _chainPositions[i]), 0f, 0.18f, arc);
                }
                var damage = WeaponDamage(s);
                for (var i = 0; i < _chain.Count; i++)
                    WeaponHit(_chain[i], damage * (1f + s.Ramp * _chainDepth[i]), Vector2.Zero, _chainPositions[i], w.LaunchKey, HitKind.Elemental);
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

    /// <summary>Where gun mount <paramref name="index"/> fires from and its aim (ship.json guns; default the nose).</summary>
    public (Vector2 Origin, Vector2 Aim) Gun(int index)
    {
        var ship = Ship;
        if (Config.Ship.GunMounts is not { } mounts)
            return (ship.Position + ship.Forward * 7f, ship.Forward);
        var (local, angle) = mounts[index];
        return (ShipPoint(local), Rotate(ship.Forward, angle));
    }

    // Blaster: `count` parallel shots per trigger, capped at maxActive live bullets; `burst` repeats.
    private void UpdateBlaster(WeaponInstance w, WeaponStats s, bool firing, float dt)
    {
        if (!firing)
        {
            w.Active = 0f;
            return;
        }
        var mounts = Config.Ship.GunMounts?.Length ?? 1;
        var perGun = Math.Max(1, (int)s.Count);
        int guns = mounts * (Stats[Stat.Broadside] > 0 ? 3 : 1);
        var n = perGun * guns;
        var cap = s.MaxActive * guns;
        if (w.Active <= 0f && w.Cooldown <= 0f)
        {
            if (s.MaxActive > 0f && ActiveProjectiles(w) + n > cap)
                return; // stays ready, like the classic bullet cap
            w.Active = MathF.Max(1f, s.Burst);
            w.Timer = 0f;
            w.Cooldown = s.Cooldown * ShotInterval;
        }
        if (w.Active <= 0f)
            return;
        w.Timer -= dt;
        if (w.Timer > 0f)
            return;
        w.Active--;
        w.Timer = s.BurstGap;
        if (s.MaxActive > 0f && ActiveProjectiles(w) + n > cap)
            return;
        var ship = Ship;
        for (var g = 0; g < mounts; g++)
        {
            var (origin, forward) = Gun(g);
            var side = new Vector2(-forward.Y, forward.X);
            for (var i = 0; i < perGun; i++)
            {
                var offset = (i - (perGun - 1) / 2f) * 5f;
                AddProjectile(ProjectileKind.Bullet, w, origin + side * offset, ship.Velocity + forward * s.Speed, s);
            }
        }
        Event?.Invoke(s.Size > 1f ? GameEvent.HeavyShot : GameEvent.Shot, ship.Position);
        Audio.Play(Sfx.Laser, Pan(ship.Position), 0.05f);
    }

    /// <summary>Drone positions this frame (renderer and collisions).</summary>
    public ReadOnlySpan<Vector2> DronePositions(WeaponInstance w) => w.Drones.AsSpan(0, w.DroneCount);

    // Drones orbit; while fire is held they damage what they touch once per cooldown (tick). Hunters (hunt > 0) leave
    // the orbit for the nearest rock within `length` of the ship and fly back when there's none.
    private void UpdateDrones(WeaponInstance w, WeaponStats s, bool firing, float dt)
    {
        w.Phase = (w.Phase + s.Speed * dt) % MathF.Tau;
        var n = Math.Clamp((int)s.Count + Stats.Drones, 1, WeaponInstance.MaxDrones); // Drone Bay adds to every drone weapon
        var reset = w.DroneCount != n || s.Hunt <= 0f;
        w.DroneCount = n;
        for (var i = 0; i < n; i++)
        {
            var angle = w.Phase + i * MathF.Tau / n;
            var orbit = Wrap(Ship.Position + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * s.Radius);
            if (reset)
            {
                w.Drones[i] = orbit;
                continue;
            }
            var goal = orbit;
            if (firing && HuntTarget(w.Drones[i], s.Length * Stats[Stat.DroneRange]) is { } prey)
                goal = prey.Position;
            var delta = WrappedDelta(w.Drones[i], goal);
            var length = delta.Length();
            var step = MathF.Max(s.Hunt, s.Speed * s.Radius * 1.5f) * dt;
            w.Drones[i] = length <= step ? goal : Wrap(w.Drones[i] + delta / length * step);
        }
        if (!firing || w.Cooldown > 0f)
            return;
        _targets.Clear();
        for (var i = 0; i < n; i++)
            foreach (var a in Asteroids)
            {
                var reach = a.Radius + 3f;
                if (!Hittable(a) || WrappedDistanceSq(w.Drones[i], a.Position) > reach * reach || _targets.Contains(a))
                    continue;
                _targets.Add(a);
            }
        if (_targets.Count == 0)
            return;
        var damage = WeaponDamage(s);
        _orePull = s.Collect; // collect: rocks these hits break send their ore to the ship
        for (var i = 0; i < _targets.Count; i++)
        {
            if (_balance != null && s.Hunt > 0f && _targets[i] == Designated)
                _balance.MarkedHits++;
            WeaponHit(_targets[i], damage, Vector2.Zero, _targets[i].Position, w.LaunchKey);
        }
        _orePull = 0f;
        Audio.Play(Sfx.DroneHit, Pan(Ship.Position), 0.1f);
        w.Cooldown = s.Cooldown * ShotInterval;
    }

    // Hunters: the rock nearest the drone among those within `range` of the ship
    private Asteroid? HuntTarget(Vector2 drone, float range)
    {
        Asteroid? best = null;
        var bestDistance = float.MaxValue;
        foreach (var a in Asteroids)
        {
            if (!Hittable(a))
                continue;
            var fromShip = MathF.Sqrt(WrappedDistanceSq(Ship.Position, a.Position)) - a.Radius;
            if (fromShip > range)
                continue;
            if (a == Designated)
                return a;
            var d = WrappedDistanceSq(drone, a.Position);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = a;
            }
        }
        return best;
    }

    /// <summary>Beam direction: the ship's heading, turned by the sweep so far (Sweep branch).</summary>
    public Vector2 BeamDirection(WeaponInstance w) => w.Stats.Sweep > 0f ? Rotate(Ship.Forward, w.Phase) : Ship.Forward;

    /// <summary>Beam segment from the ship's nose (valid while <see cref="WeaponInstance.Active"/> &gt; 0).</summary>
    public (Vector2 Start, Vector2 End) BeamSegment(WeaponInstance w, int lane = 0)
    {
        var dir = Barrel(BeamDirection(w), lane);
        var start = Ship.Position + dir * 7f;
        return (start, start + dir * w.EffectiveStats(Stats).Length);
    }

    // Beam: on for `duration`, then on cooldown. Releasing fire cuts it. Sweep turns it around the ship.
    // Each frame it hits every rock in the area it swept since the last frame (both end lines and the arc between them),
    // so a fast turn can't skip over a rock. A rock takes a full hit the moment the beam touches it, then one per `tick`
    // while the beam stays on it.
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
            w.Phase = 0f;
            w.BeamNextHit.Clear();
            w.Anchor = BeamDirection(w);
            w.Cooldown = s.Duration / (1 + StandBonus) + s.Cooldown * ShotInterval;
            Event?.Invoke(GameEvent.Shot, Ship.Position);
            Audio.Play(Sfx.Beam, Pan(Ship.Position));
        }
        if (w.Active <= 0f)
            return;
        dt *= 1 + StandBonus;
        w.Active -= dt;
        w.Phase += s.Sweep * dt;
        var clock = w.Timer;
        w.Timer += dt;
        var from = w.Anchor; // where the beam pointed last frame
        var to = BeamDirection(w);
        w.Anchor = to;
        TraceBeam(w, s, from, to, clock, 1);
        if (Stats[Stat.Broadside] > 0)
            for (int lane = 1; lane <= 2; lane++)
                TraceBeam(w, s, Barrel(from, lane), Barrel(to, lane), clock, Stats[Stat.Broadside]);
    }

    internal static Vector2 Barrel(Vector2 forward, int lane) => lane switch
    {
        1 => new(-forward.Y, forward.X), 2 => new(forward.Y, -forward.X), _ => forward
    };

    private void TraceBeam(WeaponInstance w, WeaponStats s, Vector2 from, Vector2 to, float clock, float power)
    {
        var start = Ship.Position + to * 7f;
        _targets.Clear();
        foreach (var a in Asteroids)
        {
            if (!Hittable(a) || !BeamSweepHits(WrappedDelta(start, a.Position), a.Radius, from, to, s.Length, s.Width / 2f))
                continue;
            var seen = w.BeamNextHit.TryGetValue(a, out var next);
            if (seen && clock < next)
                continue; // already hit this tick
            // Steady cadence while held on a rock; a fresh contact (or one after a gap) restarts it
            w.BeamNextHit[a] = seen && clock - next < s.Tick ? next + s.Tick : clock + s.Tick;
            _targets.Add(a);
        }
        var damage = WeaponDamage(s) * power;
        _orePull = s.Collect; // Mining Beam: rocks these hits break send their ore to the ship
        for (var i = 0; i < _targets.Count; i++)
        {
            var a = _targets[i];
            var rel = WrappedDelta(start, a.Position);
            var distance = rel.Length();
            var dir = distance > 0.01f ? rel / distance : to;
            var at = Wrap(start + dir * Math.Clamp(distance - a.Radius * 0.5f, 0f, s.Length));
            Burst(at, to * 60f, 3); // sparks where the beam bites
            if (s.Sweep == 0)
                AimedHit(a, damage, to * 40f, at, w.LaunchKey, HitKind.Elemental | HitKind.Piercing);
            else
                WeaponHit(a, damage, to * 40f, at, w.LaunchKey, HitKind.Elemental | HitKind.Piercing);
        }
        _orePull = 0f;
    }

    /// <summary>
    /// Swept beam test: does a rock at <paramref name="rel"/> from the beam's start (radius <paramref name="radius"/>)
    /// touch the area the beam covered turning from <paramref name="from"/> to <paramref name="to"/> (unit directions,
    /// the shorter way round)? Covers both end lines (<paramref name="length"/> long, <paramref name="halfWidth"/> either
    /// side) and the arc between them.
    /// </summary>
    public static bool BeamSweepHits(Vector2 rel, float radius, Vector2 from, Vector2 to, float length, float halfWidth)
    {
        if (OnBeamLine(rel, radius, to, length, halfWidth) || OnBeamLine(rel, radius, from, length, halfWidth))
            return true;
        var turn = SignedAngle(from, to);
        if (MathF.Abs(turn) < 1e-5f || rel.LengthSquared() > (length + radius) * (length + radius))
            return false;
        var at = SignedAngle(from, rel);
        return turn > 0f ? at >= 0f && at <= turn : at <= 0f && at >= turn;
    }

    private static bool OnBeamLine(Vector2 rel, float radius, Vector2 dir, float length, float halfWidth)
    {
        var along = Vector2.Dot(rel, dir);
        var across = MathF.Abs(rel.X * dir.Y - rel.Y * dir.X);
        return along >= -radius && along <= length + radius && across <= halfWidth + radius;
    }

    private static float SignedAngle(Vector2 a, Vector2 b) => MathF.Atan2(a.X * b.Y - a.Y * b.X, Vector2.Dot(a, b));

    /// <summary>Nova Echo: rocks primed by a pulse, each detonating a smaller burst when its fuse runs out.</summary>
    public List<EchoFuse> EchoFuses { get; } = new();

    private const int MaxEchoFuses = 48;
    private readonly List<Asteroid> _echoHits = new();

    // Nova: a ring around the ship that damages and pushes rocks outward (it never pulls anything toward the ship).
    private void UpdateNova(WeaponInstance w, WeaponStats s, bool firing, float dt)
    {
        if (!firing || w.Cooldown > 0f)
            return;
        NovaBlast(Ship.Position, s, w.Def.ColorValue, s.Push, w);
        w.Cooldown = s.Cooldown * ShotInterval;
        Event?.Invoke(GameEvent.Shot, Ship.Position);
    }

    private void NovaBlast(Vector2 centre, WeaponStats s, uint color, float push, WeaponInstance w)
    {
        _targets.Clear();
        foreach (var a in Asteroids)
        {
            if (!Hittable(a))
                continue;
            var delta = WrappedDelta(centre, a.Position);
            var reach = s.Radius + a.Radius;
            if (delta.LengthSquared() > reach * reach)
                continue;
            _targets.Add(a);
            var distance = delta.Length();
            if (push > 0f && distance > 0.01f)
                a.BaseVelocity += delta / distance * push;
        }
        AddEffect(EffectKind.Ring, centre, centre, s.Radius, 0.35f, color);
        if (push >= 100f)
            AddEffect(EffectKind.Ring, centre, centre, s.Radius * 1.25f, 0.5f, GameRenderer.Scale(color, 0.6f)); // Repulsor: a second, wider wave
        RaiseShockwave(centre, push >= 100f ? ShockwaveSize.Large : ShockwaveSize.Medium, color, s.Radius);
        Audio.Play(Sfx.Nova, Pan(centre), 0.04f);
        var damage = WeaponDamage(s);
        if (w.Def.Id == "nova")
            FeatFormation(2, _targets);
        var echo = new EchoFuse
        {
            LaunchKey = w.LaunchKey,
            Radius = s.Echo,
            Damage = s.EchoDamage * WeaponPower,
            Delay = s.Delay,
            Color = color,
            Depth = 1,
            MaxDepth = Math.Max(1, (int)s.EchoDepth),
        };
        for (var i = 0; i < _targets.Count; i++)
        {
            if (s.Echo > 0f)
                PrimeEcho(_targets[i], echo);
            WeaponHit(_targets[i], damage, Vector2.Zero, _targets[i].Position, w.LaunchKey, HitKind.Elemental);
        }
    }

    // Nova Echo: marks a rock unstable; it detonates `delay` s later where the rock is (or where it broke)
    private void PrimeEcho(Asteroid rock, EchoFuse echo)
    {
        if ((rock.Elite is { Shield: > 0 } && echo.Kind != EchoKind.Siege) || EchoFuses.Count >= MaxEchoFuses)
            return;
        foreach (var f in EchoFuses)
            if (f.Kind == EchoKind.Nova && echo.Kind == EchoKind.Nova && ReferenceEquals(f.Rock, rock))
                return; // already ticking
        echo.Rock = rock;
        if (echo.Kind != EchoKind.Siege)
            echo.Position = rock.Position;
        echo.Timer = MathF.Max(0.05f, echo.Delay);
        EchoFuses.Add(echo);
    }

    private void UpdateEchoFuses(float dt)
    {
        for (var i = EchoFuses.Count - 1; i >= 0; i--)
        {
            if (i >= EchoFuses.Count)
                continue;
            var f = EchoFuses[i];
            if (f.Kind != EchoKind.Siege && f.Rock.Hp > 0f)
                f.Position = f.Rock.Position; // follows the rock; a broken rock's fuse goes off where it broke
            f.Timer -= dt;
            if (f.Timer > 0f)
            {
                EchoFuses[i] = f;
                continue;
            }
            EchoFuses.RemoveAt(i);
            EchoBurst(f);
        }
    }

    private void EchoBurst(EchoFuse f)
    {
        var centre = f.Position;
        _echoHits.Clear();
        foreach (var a in Asteroids)
        {
            var reach = f.Radius + a.Radius;
            if (Hittable(a) && WrappedDistanceSq(centre, a.Position) <= reach * reach)
                _echoHits.Add(a);
        }
        AddEffect(EffectKind.Ring, centre, centre, f.Radius, 0.3f, f.Color);
        AddEffect(EffectKind.Ring, centre, centre, f.Radius * 0.5f, 0.18f, GameRenderer.FlashColor);
        RaiseShockwave(centre, ShockwaveSize.Small, f.Color, f.Radius);
        Burst(centre, Vector2.Zero, 5);
        Audio.Play(Sfx.Nova, Pan(centre), 0.12f);
        if (f.Kind != EchoKind.Nova)
        {
            var source = f.Kind == EchoKind.Siege ? "aftershock" : "damper";
            if (_balance != null)
                _balance.Source(source).Activations++;
            foreach (var a in _echoHits)
                if (f.Kind != EchoKind.Siege || a.BossPart == BossPart.None)
                    DealDamage(a, f.Damage, WrappedDelta(centre, a.Position), a.Position, source, sparks: false);
            return;
        }
        var next = f with { Depth = f.Depth + 1 };
        foreach (var a in _echoHits)
        {
            if (f.Depth < f.MaxDepth && !ReferenceEquals(a, f.Rock))
                PrimeEcho(a, next); // chain reaction
            WeaponHit(a, f.Damage, WrappedDelta(centre, a.Position), a.Position, f.LaunchKey, HitKind.Elemental);
        }
    }

    private void AddProjectile(ProjectileKind kind, WeaponInstance w, Vector2 position, Vector2 velocity, WeaponStats s)
    {
        if (kind == ProjectileKind.Mine)
        {
            LaunchProjectile(kind, w, position, velocity, s, 1);
            return;
        }
        var carry = Ship.Velocity * (kind == ProjectileKind.Missile ? 0.5f : 1);
        var relative = (velocity - carry) * Stats[Stat.ShotSpeed];
        var offset = WrappedDelta(Ship.Position, position);
        float power = 1 + Stats[Stat.Horizon];
        LaunchProjectile(kind, w, position, carry + relative, s, power);
        if (Stats[Stat.Broadside] > 0)
            for (int lane = 1; lane <= 2; lane++)
                LaunchProjectile(kind, w, Ship.Position + Barrel(offset, lane), carry + Barrel(relative, lane),
                    s, power * Stats[Stat.Broadside]);
    }

    private void LaunchProjectile(ProjectileKind kind, WeaponInstance w, Vector2 position, Vector2 velocity, WeaponStats s, float power)
    {
        var key = w.LaunchKey;
        if (_balance != null)
            _balance.Source(key).Projectiles++;
        Bullets.Add(
            new Bullet
            {
                Kind = kind,
                Source = w,
                LaunchKey = key,
                Position = Wrap(position),
                Velocity = velocity,
                Life = s.Life,
                Damage = WeaponDamage(s) * power,
                Pierce = (int)s.Pierce,
                Blast = kind is ProjectileKind.Missile or ProjectileKind.Mine ? s.Radius : 0f,
                TurnRate = s.TurnRate,
                Warhead = w.Warhead,
                Arm = kind == ProjectileKind.Mine ? s.Arm : 0f,
                Size = s.Size,
                Push = kind == ProjectileKind.Mine ? s.Push : 0f,
                SmallPierce = w.Warhead != Warhead.Standard && Loadout.PassiveLevel("heavy") > 0 ? WarheadPasses
                    : kind is ProjectileKind.Bullet or ProjectileKind.Pellet ? (int)(ModOf(ModKind.Piercing)?.Stats.Count ?? 0f) : 0,
                Bounces = kind is ProjectileKind.Bullet or ProjectileKind.Pellet ? (int)(ModOf(ModKind.Ricochet)?.Stats.Count ?? 0f) : 0,
                Shards = kind == ProjectileKind.Pellet ? Math.Max(0, (int)s.Shards) : 0,
                ShardDamage = kind == ProjectileKind.Pellet ? s.ShardDamage * WeaponPower * power : 0f,
                ShardReach = kind == ProjectileKind.Pellet && s.Shards >= 1f ? MathF.Max(8f, s.Radius) : 0f,
                BurstColor = kind == ProjectileKind.Pellet && s.Shards >= 1f ? w.Def.ColorValue : 0u,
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
                if (_balance != null && b.LaunchKey != null && b.LastHit == null && b.Kind != ProjectileKind.Shrapnel)
                    _balance.Source(b.LaunchKey).ExpiredUnhit++;
                Bullets.RemoveAt(i);
                if (IsFlakShell(b))
                    Airburst(b, b.LastHit); // end of range (clear of a rock it pierced or bounced off)
                continue;
            }
            switch (b.Kind)
            {
                case ProjectileKind.Missile when b.TurnRate > 0f:
                    if (MissileTarget(ref b) is { } target)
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
                    // Cluster Mines: once armed, drift onto the nearest rock within `length`
                    if (b.Arm <= 0f && b.Source?.EffectiveStats(Stats) is { Hunt: > 0f } ms
                        && Nearest(b.Position, ms.Length, (List<Asteroid>?)null) is { } prey)
                    {
                        var to = WrappedDelta(b.Position, prey.Position);
                        if (to.LengthSquared() > 0.01f)
                            b.Velocity = Vector2.Normalize(to) * ms.Hunt;
                    }
                    break;
            }
            if (Stats[Stat.Horizon] > 0 && b.Kind != ProjectileKind.Mine)
            {
                b.Velocity *= MathF.Exp(-1.5f * dt);
                b.Damage *= MathF.Exp(-3f * dt);
                b.ShardDamage *= MathF.Exp(-3f * dt);
            }
            b.Position = Wrap(b.Position + b.Velocity * dt);
            Bullets[i] = b;
        }
    }

    private void CollideProjectiles()
    {
        for (var bi = Bullets.Count - 1; bi >= 0; bi--)
        {
            if (bi >= Bullets.Count)
                continue;
            var b = Bullets[bi];
            if (b.Kind == ProjectileKind.Mine && b.Arm > 0f)
                continue;
            var hitRadius = b.Size + b.ExtraRadius(Stats) + b.Kind switch
            {
                ProjectileKind.Mine => 4f,
                ProjectileKind.Missile => 2f,
                _ => 0f,
            };
            for (var ai = Asteroids.Count - 1; ai >= 0; ai--)
            {
                var asteroid = Asteroids[ai];
                if (ReferenceEquals(asteroid, b.LastHit) || !Hittable(asteroid))
                    continue;
                var reach = asteroid.Radius + hitRadius;
                if (WrappedDistanceSq(b.Position, asteroid.Position) > reach * reach)
                    continue;
                if (_balance != null && b.LaunchKey != null && b.LastHit == null && b.Kind != ProjectileKind.Shrapnel)
                    _balance.Source(b.LaunchKey).Connected++;
                if (b.Kind == ProjectileKind.Shrapnel)
                {
                    Bullets.RemoveAt(bi);
                    // Shards never trigger mods; a flak airburst's are credited to its cannon
                    DamageAsteroid(asteroid, b.Damage, b.Velocity, b.Position, b.LaunchKey ?? "fragmenting");
                    break;
                }
                if (b.Blast > 0f)
                {
                    if (b.SmallPierce > 0 && b.Warhead != Warhead.Standard && asteroid.Size == AsteroidSize.Small
                        && asteroid.BossPart == BossPart.None && b.Target is { } target && target != asteroid)
                    {
                        b.SmallPierce--;
                        b.LastHit = asteroid;
                        Bullets[bi] = b;
                        DealDamage(asteroid, 2f, b.Velocity, b.Position, "breach", sparks: false);
                        break;
                    }
                    Bullets.RemoveAt(bi);
                    if (_balance != null && b.Kind == ProjectileKind.Missile && asteroid == Designated)
                        _balance.MarkedHits++;
                    if (b.Warhead != Warhead.Standard)
                        GravityBurst(b.Position, b.Blast);
                    Explode(b, asteroid);
                    break;
                }
                var direct = !b.Bounced && b.Kind is ProjectileKind.Bullet or ProjectileKind.Pellet;
                var airburst = false;
                var hitKind = b.Pierce > 0 || b.SmallPierce > 0 ? HitKind.Piercing : HitKind.Kinetic;
                var impact = b.Velocity;
                if (asteroid.Size == AsteroidSize.Small && b.SmallPierce > 0)
                {
                    // Piercing mod: straight through small rocks
                    b.SmallPierce--;
                    b.LastHit = asteroid;
                    Bullets[bi] = b;
                }
                else if (b.Pierce > 0)
                {
                    b.Pierce--;
                    b.LastHit = asteroid;
                    Bullets[bi] = b;
                }
                else if (b.Bounces > 0 && ModOf(ModKind.Ricochet) is { } ricochet
                    && Nearest(b.Position, ricochet.Stats.Range, asteroid) is { } next)
                {
                    // Ricochet mod: off this rock toward the nearest other one
                    var to = WrappedDelta(b.Position, next.Position);
                    var speed = MathF.Max(b.Velocity.Length(), 200f);
                    b.Velocity = to / MathF.Max(0.01f, to.Length()) * speed;
                    b.Bounces--;
                    b.Bounced = true;
                    b.LastHit = asteroid;
                    b.Life = MathF.Max(b.Life, to.Length() / speed + 0.15f);
                    Bullets[bi] = b;
                    AddEffect(EffectKind.Ring, b.Position, b.Position, 4f, 0.15f, ricochet.Def.ColorValue);
                }
                else
                {
                    Bullets.RemoveAt(bi);
                    airburst = IsFlakShell(b);
                }
                _orePull = b.Source?.Stats.Collect ?? 0f; // collect (Ore Crusher): its breaks send their ore to the ship
                if (direct)
                    AimedHit(asteroid, b.Damage, impact, b.Position, b.LaunchKey, hitKind);
                else
                    WeaponHit(asteroid, b.Damage, impact, b.Position, b.LaunchKey, hitKind);
                _orePull = 0f;
                if (airburst)
                    Airburst(b, asteroid); // round the rock that stopped the shell (its own hit already landed)
                break;
            }
        }
    }

    // Flak Cannon: a shell with shards (spread kind) airbursts wherever it stops. Piercing and Ricochet carry it on
    // to burst further out; the shell's own hit applies the mods, the shrapnel never does.
    // Everything about the burst was frozen on the shell at launch (an evolution mid-flight changes nothing).
    private static bool IsFlakShell(in Bullet b) => b.Kind == ProjectileKind.Pellet && b.Shards > 0;

    private void Airburst(in Bullet b, Asteroid? from)
    {
        var color = b.BurstColor;
        var at = b.Position;
        var reach = b.ShardReach;
        var carry = b.Velocity * 0.2f;
        SpawnShrapnel(from, at, b.Shards, b.ShardDamage, color, b.LaunchKey, reach, carry);
        AddEffect(EffectKind.Airburst, at, at, reach, 0.3f, color);
        RaiseShockwave(at, ShockwaveSize.Small, color, reach * 0.75f);
        Burst(at, carry, 3);
        Audio.Play(Sfx.Airburst, Pan(at), 0.1f);
    }

    private void Explode(in Bullet b, Asteroid contact)
    {
        var position = b.Position;
        var radius = b.Blast;
        var color = b.Source?.Def.ColorValue ?? GameRendererColors.Blast;
        var push = b.Push;
        _targets.Clear();
        foreach (var a in Asteroids)
        {
            var reach = radius + a.Radius;
            if (Hittable(a) && WrappedDistanceSq(position, a.Position) <= reach * reach)
                _targets.Add(a);
        }
        AddEffect(EffectKind.Ring, position, position, radius, push > 0f ? 0.45f : 0.3f, color);
        RaiseShockwave(position, push > 0f ? ShockwaveSize.Large : ShockwaveSize.Medium, color, radius);
        Burst(position, Vector2.Zero, push > 0f ? 14 : 6);
        if (push > 0f)
        {
            // Charge mine: the blast also shoves everything in reach outward
            AddEffect(EffectKind.Ring, position, position, radius * 1.3f, 0.6f, GameRenderer.Scale(color, 0.6f));
            AddShake(Config.Juice.Shake.MediumBreak);
            foreach (var a in _targets)
            {
                var d = WrappedDelta(position, a.Position);
                var l = d.Length();
                if (l > 0.01f)
                    a.BaseVelocity += d / l * push;
            }
        }
        if (b.Warhead == Warhead.Torpedo)
            FeatFormation(0, _targets);
        var excess = 0f;
        foreach (var a in _targets)
        {
            var key = b.Warhead != Warhead.Standard && _drawnIn.Contains(a) ? "magnet" : b.LaunchKey;
            excess += WeaponHit(a, b.Damage, WrappedDelta(position, a.Position), position, key);
        }
        if (b.Warhead == Warhead.Siege && excess > 0f)
            PrimeEcho(contact, new EchoFuse
            {
                Kind = EchoKind.Siege, Position = position, Delay = 0.25f, Radius = 42f,
                Damage = MathF.Min(4f, excess), Color = color,
            });
    }

    /// <summary>Damages a rock by reference (safe after the list has changed); breaks it at 0 hp and returns overkill.</summary>
    private float DamageAsteroid(Asteroid asteroid, float damage, Vector2 impactVelocity, Vector2 at, string? key) =>
        DealDamage(asteroid, damage, impactVelocity, at, key, sparks: true);

    private float DealDamage(Asteroid asteroid, float damage, Vector2 impactVelocity, Vector2 at, string? key, bool sparks, HitKind kind = HitKind.Kinetic)
    {
        if (asteroid.Hp <= 0f)
            return 0f; // already broken this tick
        if (BossBlocksDamage(asteroid, at))
            return 0f; // the Motherlode's core is armoured until enough segments are gone
        var hullBefore = asteroid.Hp;
        var shieldBefore = asteroid.Elite?.Shield ?? 0;
        var armorBefore = asteroid.Elite?.Armor ?? 0;
        if (asteroid.Elite is { } elite)
            damage = DefendElite(elite, damage, kind);
        var armor = asteroid.Type.Armor;
        if (armor > 0f)
            damage = MathF.Max(damage - armor, damage * asteroid.Type.ArmorMin); // Dense: weak hits only chip
        _balance?.Damage(RoundTime, key, asteroid, damage);
        asteroid.Hp -= damage;
        if (asteroid.Elite != null || asteroid.BossPart != BossPart.None)
            EnemyBreaks(asteroid, hullBefore, shieldBefore, armorBefore);
        if (asteroid.Hp <= 0f)
        {
            var excess = -asteroid.Hp;
            var index = Asteroids.IndexOf(asteroid);
            if (index >= 0)
                DestroyAsteroid(index, impactVelocity, sparks);
            return excess;
        }
        asteroid.Flash = Config.Asteroids.HitFlash;
        Event?.Invoke(GameEvent.AsteroidHit, at);
        RaiseShockwave(at, ShockwaveSize.Tiny, ShockwaveColors.Neutral);
        return 0f;
    }

    private Asteroid? Nearest(Vector2 from, float range, Asteroid? excludeOne) => Nearest(from, range, null, excludeOne);

    private Asteroid? Nearest(Vector2 from, float range, List<Asteroid>? exclude, Asteroid? excludeOne = null)
    {
        Asteroid? best = null;
        var bestDistance = float.MaxValue;
        foreach (var a in Asteroids)
        {
            if ((exclude != null && exclude.Contains(a)) || ReferenceEquals(a, excludeOne) || !Hittable(a))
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
    public static readonly uint Comet = Canvas.ParseHex("#4fe3e0");
    public static readonly uint Danger = Canvas.ParseHex("#e8463e");
}
