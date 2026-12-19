using System.Numerics;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

public sealed class CombatConfig
{
    public float[] EliteTimes { get; set; } = [60, 120, 180];
    public float EliteHull { get; set; } = 85;
    public float HullPerStage { get; set; } = 80;
    public float EliteSpeed { get; set; } = 32;
    public float EliteShield { get; set; } = 40;
    public float RechargeDelay { get; set; } = 3;
    public float RechargeRate { get; set; } = 6;
    public float EnergyMultiplier { get; set; } = 0.4f;
    public float EliteArmor { get; set; } = 40;
    public float FlatReduction { get; set; } = 1.5f;
    public float PierceMultiplier { get; set; } = 4;
    public float Windup { get; set; } = 0.85f;
    public float ShotSpeed { get; set; } = 105;
    public float ElitePeriod { get; set; } = 3.2f;
    public float BossPeriod { get; set; } = 2.5f;
    public float EliteDamage { get; set; } = 24;
    public float BossDamage { get; set; } = 32;
    public float RockDamage { get; set; } = 12;

    internal void Validate()
    {
        if (EliteTimes.Any(t => t <= 0) || !EliteTimes.SequenceEqual(EliteTimes.Order()) ||
            EliteHull <= 0 || HullPerStage < 0 || EliteSpeed <= 0 || EliteShield <= 0 ||
            RechargeDelay <= 0 || RechargeRate <= 0 || EnergyMultiplier is <= 0 or > 1 ||
            EliteArmor <= 0 || FlatReduction < 0 || PierceMultiplier < 1 || Windup <= 0 ||
            ShotSpeed <= 0 || ElitePeriod <= 0 || BossPeriod <= 0 || EliteDamage <= 0 || BossDamage <= 0 || RockDamage <= 0)
            throw new InvalidDataException("difficulty.json: invalid combat settings");
    }
}

public struct EnemyGun
{
    public float Cooldown, Windup;
    public Vector2 Direction;
}

public struct EnemyShot
{
    internal Vector2? Previous;
    public Vector2 Position, Velocity;
    public bool Boss;
}

public sealed class EliteState
{
    public float MaxHull, Armor, Shield, MaxShield, Delay;
    public bool Armed;
    public int BeaconStage = -1;
    public EnemyGun Gun;
    internal BalanceLog.Encounter? Log;
}

[Flags]
internal enum HitKind { Kinetic = 0, Piercing = 1, Elemental = 2 }

public sealed partial class PocketSpaceGame
{
    private static readonly AsteroidTypeDef Sentinel = new() { Id = "sentinel", ColorValue = Canvas.ParseHex("#ff8974") };
    private int _nextElite;
    private bool _beaconCleared;
    private EnemyGun _bossGun;
    public EnemyGun BossGun => _bossGun;
    public List<EnemyShot> EnemyShots { get; } = [];
    public float HullHp { get; private set; }
    public float ShieldHp { get; private set; }
    public float ArmorHp { get; private set; }
    public float MaxShieldHp => Stats.Shield * Config.Ship.ShieldHp;
    public float MaxArmorHp => Stats.Armor * Config.Ship.ArmorHp;
    public float DamageDisplay { get; private set; }
    private float _screenDelay, _gunGrace;
    private int _pendingEliteCards;
    public bool EliteHand { get; private set; }
    public int ElitesDefeated { get; private set; }

    private void RestoreHull()
    {
        HullHp = Stats.Hull;
        ArmorHp = MaxArmorHp;
        ShieldHp = 0;
        _primedCells = 0;
        _stealCredit = _repairDelay = _plateDelay = 0;
        DamageDisplay = 0;
        _screenDelay = _gunGrace = 0;
    }

    private void ResetEncounters()
    {
        _beaconCleared = false;
        _nextElite = Config.Difficulty.Combat.EliteTimes.Count(t => t < StageTime);
        _bossGun = default;
        EnemyShots.Clear();
        ElitesDefeated = _pendingEliteCards = 0;
        EliteHand = false;
    }

    private void SpawnElite(int slot)
    {
        var cfg = Config.Difficulty.Combat;
        var armor = slot % 2 == 0 || Stage > 0;
        var shield = slot % 2 == 1 || Stage >= 2 || (Stage == 1 && slot >= 2);
        var beacon = slot == cfg.EliteTimes.Length;
        var armed = beacon || slot > 0 || Stage > 0;
        var hp = cfg.EliteHull + Stage * cfg.HullPerStage;
        var elite = new EliteState
        {
            BeaconStage = beacon ? Stage : -1,
            MaxHull = hp, Armor = armor ? cfg.EliteArmor : 0, Armed = armed,
            Shield = shield ? cfg.EliteShield : 0, Gun = new EnemyGun { Cooldown = 1.25f }
        };
        elite.MaxShield = elite.Shield;
        // Enter opposite the pilot, even when they are right at a wrapped edge.
        var offset = new Vector2(Width * 0.42f, Height * (slot % 2 == 0 ? 0.34f : -0.34f));
        var at = Wrap(Ship.Position + offset);
        Asteroids.Add(new Asteroid
        {
            Type = Sentinel, Elite = elite, Hp = hp, Position = at, Radius = 10, Size = AsteroidSize.Medium
        });
        if (_balance != null)
        {
            elite.Log = new(RoundTime, shield ? armor ? "both" : "shield" : "armour", armed) { Beacon = beacon };
            _balance.Elites.Add(elite.Log);
        }
        AddEffect(EffectKind.Ring, at, at, 18, 0.45f, Sentinel.ColorValue);
    }

    private void UpdateEncounters(float dt)
    {
        var cfg = Config.Difficulty.Combat;
        _gunGrace = MathF.Max(0, _gunGrace - dt);
        DamageDisplay = MathF.Max(0, DamageDisplay - dt);
        // At most two hunters can share a small playfield.
        var regular = _nextElite < cfg.EliteTimes.Length;
        var beacon = _nextElite == cfg.EliteTimes.Length && StageTime >= 210f
            && ModulesUnlocked && Bank.Modules.Installed(CurrentShip.Id, Modules.Beacon) > 0;
        if (beacon || (regular && StageTime >= cfg.EliteTimes[_nextElite]))
        {
            var count = 0;
            foreach (var a in Asteroids)
                if (a.Elite != null)
                    count++;
            if (count < 2)
                SpawnElite(_nextElite);
            if (!beacon || count < 2)
                _nextElite++;
        }
        foreach (var a in Asteroids)
        {
            if (a.Elite is not { } e)
                continue;
            e.Delay = MathF.Max(0, e.Delay - dt);
            if (e.Delay == 0 && e.Shield < e.MaxShield)
            {
                if (e.Shield <= 0)
                {
                    if (e.Log != null)
                        e.Log.Regenerations++;
                    a.Burn = a.BurnTick = a.Chill = 0;
                    if (_mark == a)
                        _mark = null;
                }
                e.Shield = MathF.Min(e.MaxShield, e.Shield + dt * cfg.RechargeRate);
            }
            var delta = WrappedDelta(a.Position, Ship.Position);
            var distance = delta.Length();
            var heading = delta / MathF.Max(distance, 0.001f);
            a.Angle = MathF.Atan2(heading.X, -heading.Y);
            // Gunners try to maintain a firing lane. Unarmed hunters close for contact.
            var approach = e.Armed ? Math.Clamp((distance - 81) / 20, -1f, 1f) : 1f;
            var wanted = Ship.Alive ? heading * (cfg.EliteSpeed * approach) : Vector2.Zero;
            a.Velocity = Vector2.Lerp(a.Velocity, wanted, MathF.Min(1, 3 * dt));
            a.Position = Wrap(a.Position + a.Velocity * (a.Chill > 0 ? a.ChillMul : 1) * dt);
            if (e.Armed)
                UpdateGun(ref e.Gun, a.Position, false, dt);
        }
        if (Boss is { } boss && OnScreen(boss.Centre, 0))
            UpdateGun(ref _bossGun, boss.Centre, true, dt);
        StepShots(dt);
    }

    private void UpdateGun(ref EnemyGun gun, Vector2 at, bool boss, float dt)
    {
        var cfg = Config.Difficulty.Combat;
        if (!Ship.Alive)
        {
            gun.Windup = 0;
            return;
        }
        if (gun.Windup > 0)
        {
            gun.Windup = MathF.Max(0, gun.Windup - dt);
            if (gun.Windup > 0)
                return;
            int count = boss ? BossVolley : 1;
            if (EnemyShots.Count + count <= 4 && Vector2.DistanceSquared(at, Ship.Position) > 32 * 32)
                for (int i = 0; i < count; i++)
                {
                    var dir = boss ? BossShot(gun.Direction, i) : gun.Direction;
                    EnemyShots.Add(new EnemyShot { Boss = boss, Position = at, Velocity = dir * cfg.ShotSpeed });
                    if (_balance != null)
                        _balance.EnemyShots++;
                }
            gun.Cooldown = boss ? cfg.BossPeriod : cfg.ElitePeriod;
            return;
        }
        gun.Cooldown -= dt;
        var aim = Ship.Position - at;
        if (gun.Cooldown <= 0 && aim.LengthSquared() > 45 * 45)
        {
            gun.Direction = Vector2.Normalize(aim); // aim locks before the tell, no steering after launch
            gun.Windup = cfg.Windup + (boss ? 0.15f * Stage : 0);
        }
    }

    private void StepShots(float dt)
    {
        var cfg = Config.Difficulty.Combat;
        for (int i = EnemyShots.Count - 1; i >= 0; i--)
        {
            var shot = EnemyShots[i];
            shot.Position += shot.Velocity * dt;
            if (!OnScreen(shot.Position, 0))
            {
                EnemyShots.RemoveAt(i); // never wrap a shot into the back of the pilot
                continue;
            }
            var stopped = false;
            // Even a stationary Turret can shoot a bolt down.
            for (int j = Bullets.Count - 1; j >= 0; j--)
            {
                var b = Bullets[j];
                if (b.Kind is not (ProjectileKind.Bullet or ProjectileKind.Pellet))
                    continue;
                var reach = 3 + b.Size + b.ExtraRadius(Stats);
                if (Vector2.DistanceSquared(b.Position, shot.Position) > reach * reach)
                    continue;
                Bullets.RemoveAt(j);
                stopped = true;
                break;
            }
            for (int j = Asteroids.Count - 1; !stopped && j >= 0; j--)
            {
                var rock = Asteroids[j];
                if (rock.Elite != null || rock.BossPart != BossPart.None || !Hittable(rock) ||
                    Vector2.DistanceSquared(rock.Position, shot.Position) > (rock.Radius + 1) * (rock.Radius + 1))
                    continue;
                stopped = true;
                rock.Hp -= cfg.RockDamage;
                rock.Flash = Config.Asteroids.HitFlash;
                if (rock.Hp <= 0)
                {
                    // Bypass the player break pipeline, including children, volatile blasts and XP.
                    Asteroids.RemoveAt(j);
                    if (_balance != null)
                        _balance.EnemyRockKills++;
                }
            }
            if (!stopped && Ship.Alive && Vector2.DistanceSquared(Ship.Position, shot.Position) <=
                (Config.Ship.Extent + 2) * (Config.Ship.Extent + 2) && ShipTouches(shot.Position, 1.5f))
            {
                stopped = true;
                var damage = (shot.Boss ? cfg.BossDamage : cfg.EliteDamage) - Stats[Stat.ShotReduction];
                if (damage > 0)
                    IncomingDamage(shot.Boss ? "boss-gun" : "elite-gun", damage);
                if (Phase != GamePhase.Playing)
                    return;
            }
            if (stopped)
            {
                EnemyShots.RemoveAt(i);
                AddEffect(EffectKind.Ring, shot.Position, shot.Position, 4f, 0.15f, Sentinel.ColorValue);
            }
            else
                EnemyShots[i] = shot;
        }
    }

    private void IncomingDamage(string cause, float damage, bool contact = false)
    {
        if (!Ship.Alive || Ship.Invulnerable > 0 || _gunGrace > 0)
            return;
        if (!contact && Dodge())
            return;
        if (contact)
            damage *= 1 - Stats[Stat.CollisionReduction];
        _gunGrace = 0.45f; // a bolt can never grant immunity to an asteroid
        DrainHealth(cause, damage);
    }

    private void DrainHealth(string cause, float damage, AsteroidSize? size = null)
    {
        DamageDisplay = 2.5f;
        _screenDelay = Stats[Stat.ShieldDelay];
        _repairDelay = 6f;
        var before = (HullHp, ShieldHp, ArmorHp);
        var shield = MathF.Min(ShieldHp, damage);
        ShieldHp -= shield;
        damage -= shield;
        var plate = MathF.Min(ArmorHp, damage);
        ArmorHp -= plate;
        if (plate > 0)
            ArmorPlates = (int)MathF.Ceiling(ArmorHp / Config.Ship.ArmorHp);
        damage -= plate;
        if (damage > 0)
            HullDamaged = true;
        HullHp = MathF.Max(0, HullHp - damage);
        ShipBreaks(before.HullHp, before.ShieldHp, before.ArmorHp);
        _balance?.Hit(this, cause, HullHp <= 0 ? "life" : damage > 0 ? "hull" : plate > 0 ? "armour" : "shield", size);
        if (HullHp <= 0)
            KillShip();
        else
        {
            AddEffect(EffectKind.Ring, Ship.Position, Ship.Position, Config.Ship.Extent + 4, 0.2f, damage > 0 ? Sentinel.ColorValue : ShieldColor);
            Audio.Play(Sfx.ShieldHit, Pan(Ship.Position));
            Event?.Invoke(GameEvent.ShieldHit, Ship.Position);
        }
    }

    private float DefendElite(EliteState e, float damage, HitKind kind)
    {
        var cfg = Config.Difficulty.Combat;
        e.Delay = cfg.RechargeDelay;
        if (e.Shield > 0)
        {
            if ((kind & HitKind.Elemental) != 0)
                damage *= cfg.EnergyMultiplier;
            var absorbed = MathF.Min(e.Shield, damage);
            e.Shield -= absorbed;
            damage -= absorbed;
        }
        if (e.Armor > 0 && damage > 0)
        {
            var piercing = (kind & HitKind.Piercing) != 0;
            var reduced = MathF.Max(0, damage - cfg.FlatReduction);
            // Even a weak round abrades the plate. The breaking hit still pays the reduction.
            e.Armor = MathF.Max(0, e.Armor - (piercing ? damage * cfg.PierceMultiplier : MathF.Max(damage * 0.2f, reduced)));
            damage = reduced;
        }
        return damage;
    }

    private void DefeatElite(Asteroid a)
    {
        if (a.Elite?.Log is { } log)
            log.Defeated = RoundTime;
        if (a.Elite?.BeaconStage == Stage)
            _beaconCleared = true;
        ElitesDefeated++;
        Burst(a.Position, a.Velocity, 14);
        Audio.Play(Sfx.ExplodeMedium, Pan(a.Position));
        _pendingEliteCards++;
        PendingLevelUps++;
        Event?.Invoke(GameEvent.LevelUp, a.Position);
        ShowQueuedCards();
    }
}
