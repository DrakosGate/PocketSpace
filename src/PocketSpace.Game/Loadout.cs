using System.Globalization;

namespace PocketSpace.Game;

/// <summary>
/// Ship stats after the pipeline (GDD 13.4): base (ship.json) -> permanent upgrades -> in-round passives. Weapon levels
/// apply on top per weapon. Rebuilt only when the loadout or config changes.
/// </summary>
public sealed class ShipStats
{
    private static readonly int StatCount = Enum.GetValues<Stat>().Length;
    private readonly float[] _values = new float[StatCount];

    public float this[Stat stat] => _values[(int)stat];

    public float Thrust => this[Stat.Thrust];
    public float MaxSpeed => this[Stat.MaxSpeed];
    public float TurnSpeed => this[Stat.TurnSpeed];
    public float BrakeDrag => this[Stat.BrakeDrag];
    public float Cooldown => 1f / this[Stat.FireRate];
    internal bool RapidCycle => this[Stat.RapidCycle] > 1;
    public float Damage => this[Stat.Damage];
    public float Magnet => this[Stat.Magnet];
    public float MagnetPull => this[Stat.MagnetPull];
    public float ScoopRadius => this[Stat.ScoopRadius];
    public float OreRange(ShipConfig ship) => ship.MagnetRadius * Magnet;
    public float XpRange(ShipConfig ship) => ship.XpMagnetRadius * Magnet;
    public float OreScoopRadius(ShipConfig ship) => this[Stat.OreScoop] > 0f ? MathF.Max(ScoopRadius, OreRange(ship)) : ScoopRadius;
    public float XpGain => this[Stat.XpGain];
    public float OreYield => this[Stat.OreYield];
    public int Shield => (int)MathF.Round(this[Stat.Shield]);
    public float ShieldRecharge => this[Stat.ShieldRecharge];
    public float Hull => this[Stat.Hull];
    public int BaseCapacity => (int)this[Stat.BaseCapacity];
    public int HoldCapacity(ShipConfig ship) => (int)MathF.Round(this[Stat.HoldCapacity] * ship.CargoMultiplier, MidpointRounding.AwayFromZero);
    public float RefitDiscount => Math.Clamp(this[Stat.RefitDiscount], 0f, 0.30f);
    public float Invulnerability => this[Stat.Invulnerability];
    public int Rerolls => (int)MathF.Round(this[Stat.Rerolls]);
    public int WeaponSlots => (int)MathF.Round(this[Stat.WeaponSlots]);
    public float RareWeight => this[Stat.RareWeight];
    public int StartingCache => (int)MathF.Round(this[Stat.StartingCache]);
    public int Armor => (int)MathF.Round(this[Stat.Armor]);
    public int Drones => (int)MathF.Round(this[Stat.Drones]);
    public float Ram => this[Stat.Ram];

    // Evolutions replace a weapon. If the entire arsenal already fits, Diadem's extra slot holds a Support.
    public (int Weapons, int Passives, int Mods) DraftSlots(GameConfig config)
    {
        var rules = config.LevelUp;
        var arsenal = config.Weapons.Weapons.Count(w =>
            !w.EvolutionOnly && (w.Weight > 0 || w.Id == rules.StartingWeapon));
        var extra = Math.Min(WeaponSlots, Math.Max(0, arsenal - rules.MaxWeapons));
        return (rules.MaxWeapons + extra, rules.MaxPassives + (int)this[Stat.PassiveSlots] + WeaponSlots - extra,
            rules.MaxMods + (int)this[Stat.ModSlots]);
    }

    public static float Base(ShipConfig ship, Stat stat) =>
        stat switch
        {
            Stat.Thrust => ship.ThrustAccel,
            Stat.MaxSpeed => ship.MaxSpeed,
            Stat.TurnSpeed => ship.TurnSpeed,
            Stat.ScoopRadius => ship.Radius + ship.PickupRadius,
            Stat.OreScoop => 0f,
            Stat.ShieldRecharge => ship.ShieldRecharge,
            Stat.ShieldDelay => ship.ShieldDelay,
            Stat.ImpactGrace => ship.ShieldInvulnerability,
            Stat.RamArc => ship.RamArc,
            Stat.RamGrace => 0.12f,
            Stat.Invulnerability => ship.Invulnerability,
            Stat.Shield => ship.Shield,
            Stat.Armor => ship.Armor,
            Stat.Drones or Stat.RamShards or Stat.PassiveSlots or Stat.ModSlots or Stat.ShotReduction => 0f,
            Stat.Hull => ship.HullHp,
            Stat.BaseCapacity => 999,
            Stat.HoldCapacity => 99,
            Stat.OreYield or Stat.HullRegen or Stat.LifeSteal or Stat.RefitDiscount or Stat.WarpReduction or Stat.Rerolls
                or Stat.WeaponSlots or Stat.StartingCache or Stat.Dodge or Stat.CollisionReduction
                or Stat.IronRange or Stat.IronDrones or Stat.TraderChance or Stat.TraderStock
                or Stat.HubRareChance or Stat.EmergencyWarp or Stat.BlackBox or Stat.Broadside or Stat.Kinetic
                or Stat.Gravity or Stat.LastStand or Stat.SalvageArmour or Stat.Horizon => 0f,
            _ => 1f, // multipliers
        };

    public static ShipStats Build(ShipConfig ship, IEnumerable<(PassiveDef Def, int Level)> passives) =>
        Build(ship, passives.Select(p => ((IEffectSource)p.Def, p.Level)));

    /// <summary>Order doesn't matter: (base + sum(add)) * (1 + sum(pct)) * product(mul) over every source.</summary>
    public static ShipStats Build(ShipConfig ship, IEnumerable<(IEffectSource Def, int Level)> sources, int weaponCount = 1)
    {
        var add = new float[StatCount];
        var pct = new float[StatCount];
        var mul = new float[StatCount];
        Array.Fill(mul, 1f);
        void Apply(EffectDef e)
        {
            var i = (int)e.ParsedStat;
            switch (e.ParsedOp)
            {
                case StatOp.Add:
                    add[i] += e.Value;
                    break;
                case StatOp.Pct:
                    pct[i] += e.ValueFor(weaponCount);
                    break;
                default:
                    mul[i] *= e.Value;
                    break;
            }
        }
        foreach (var (def, level) in sources)
        {
            if (level <= 0)
                continue;
            foreach (var e in def.FirstLevel)
                Apply(e);
            for (var l = 0; l < level; l++)
                foreach (var e in def.Effects)
                    Apply(e);
        }
        var stats = new ShipStats();
        for (var i = 0; i < StatCount; i++)
            stats._values[i] = (Base(ship, (Stat)i) + add[i]) * MathF.Max(0f, 1f + pct[i]) * mul[i];
        stats._values[(int)Stat.FireRate] *= stats[Stat.RapidCycle];
        if (stats[Stat.Broadside] > 0)
            stats._values[(int)Stat.FireRate] *= 0.7f;
        return stats;
    }

    /// <summary>Stats shown as percentages on cards.</summary>
    public static bool IsPercent(Stat stat) =>
        stat is Stat.BrakeDrag or Stat.FireRate or Stat.Damage or Stat.Ram or Stat.Magnet or Stat.MagnetPull or Stat.XpGain
            or Stat.OreYield or Stat.LifeSteal or Stat.RefitDiscount or Stat.RareWeight or Stat.DroneRange;

    public static string Format(Stat stat, float value) =>
        IsPercent(stat)
            ? $"{MathF.Round(value * 100f).ToString(CultureInfo.InvariantCulture)}%"
            : WeaponStats.Format(value);

    public string Display(Stat stat, ShipConfig ship) => stat switch
    {
        Stat.HoldCapacity => HoldCapacity(ship).ToString(CultureInfo.InvariantCulture),
        Stat.OreScoop => WeaponStats.Format(OreScoopRadius(ship)) + "PX",
        Stat.ScoopRadius => WeaponStats.Format(ScoopRadius) + "PX",
        Stat.WarpReduction or Stat.Invulnerability or Stat.ShieldRecharge or Stat.ShieldDelay
            or Stat.RamGrace or Stat.ImpactGrace => Format(stat, this[stat]) + "S",
        _ => Format(stat, this[stat]),
    };
}

public sealed class WeaponInstance(WeaponDef def, int level = 1, int branch = -1)
{
    public const int MaxDrones = 8;

    public WeaponDef Def { get; internal set; } = def;
    public int Level { get; internal set; } = level;

    /// <summary>The level-4 path picked this run (index into <see cref="WeaponDef.Branches"/>), or -1.</summary>
    public int Branch { get; internal set; } = branch;

    /// <summary>The branch in effect: the picked one, or the first once past the base levels without a pick.</summary>
    public int EffectiveBranch => Def.HasBranches && Level >= Def.BranchLevel ? Math.Max(0, Branch) : -1;

    public WeaponBranchDef? BranchDef => EffectiveBranch >= 0 ? Def.Branches[EffectiveBranch] : null;

    public WeaponStats Stats => Def.StatsAt(Branch, Level);

    private WeaponStats? _base, _rapid;
    internal WeaponStats EffectiveStats(ShipStats ship)
    {
        var stats = Stats;
        if (!ship.RapidCycle)
            return stats;
        if (!ReferenceEquals(stats, _base))
        {
            _base = stats;
            _rapid = stats.Rapid();
        }
        return _rapid!;
    }

    public Warhead Warhead => Def.WarheadFor(EffectiveBranch);

    // Shared by Feats and optional telemetry. Allocate once per weapon rank/path.
    private (string, string?, int) _key;
    private string? _launchKey;
    internal string LaunchKey
    {
        get
        {
            var key = (Def.Id, BranchDef?.Id, Level);
            if (_launchKey == null || key != _key)
            {
                _key = key;
                _launchKey = $"{key.Item1}/{key.Item2}/{key.Item3}";
            }
            return _launchKey;
        }
    }

    /// <summary>Drones: positions (orbiting or hunting), kept between ticks for Hunters.</summary>
    public readonly System.Numerics.Vector2[] Drones = new System.Numerics.Vector2[MaxDrones];
    public int DroneCount;
    internal readonly System.Numerics.Vector2[] PreviousDrones = new System.Numerics.Vector2[MaxDrones];
    internal int PreviousDroneCount;
    internal float PreviousPhase;

    /// <summary>Beam: the direction it pointed last frame (the swept hit test covers the arc since).</summary>
    public System.Numerics.Vector2 Anchor;

    public float Cooldown;

    /// <summary>Beam: seconds the beam stays on. Blaster: shots left in the current burst.</summary>
    public float Active;

    /// <summary>Beam: seconds since it switched on.</summary>
    public float Timer;

    /// <summary>Beam: per rock, the beam clock (<see cref="Timer"/>) at which it can be hit again.</summary>
    internal readonly Dictionary<Asteroid, float> BeamNextHit = new();

    /// <summary>Drones: orbit angle.</summary>
    public float Phase;
}

public sealed class ModInstance(ModDef def, int level = 1)
{
    public ModDef Def { get; internal set; } = def;
    public int Level { get; internal set; } = level;
    public ModStats Stats => Def.Stats[Math.Clamp(Level, 1, Def.MaxLevel) - 1];
}

public sealed class PassiveInstance(PassiveDef def, int level = 1)
{
    public PassiveDef Def { get; internal set; } = def;
    public int Level { get; internal set; } = level;
}

/// <summary>In-round build: owned weapons and passives (discarded at round end).</summary>
public sealed class Loadout
{
    public List<WeaponInstance> Weapons { get; } = new();
    public bool EvolutionsUnlocked => Permanent.Exists(u => u.Def.Id == Facilities.Lab && u.Level > 0);
    public List<PassiveInstance> Passives { get; } = new();

    /// <summary>Weapon mods (all weapons).</summary>
    public List<ModInstance> Mods { get; } = new();

    public ModInstance? Mod(string id) => Mods.Find(m => m.Def.Id == id);

    public int ModLevel(string id) => Mod(id)?.Level ?? 0;

    public WeaponInstance? Weapon(string id) => Weapons.Find(w => w.Def.Id == id);

    /// <summary>
    /// The weapon is in the loadout as itself or as what it evolved into (an evolution swaps the instance's def,
    /// so Seeker Missiles become the Swarm Rack): either way it is owned and never offered as a new weapon.
    /// </summary>
    public bool OwnsWeapon(WeaponDef def) =>
        Weapon(def.Id) != null || def.Evolution is { } evo && Weapon(evo.Result) != null
        || def.AlternateEvolution is { } other && Weapon(other.Result) != null;

    public PassiveInstance? Passive(string id) => Passives.Find(p => p.Def.Id == id);

    public int PassiveLevel(string id)
    {
        foreach (var p in Passives)
            if (p.Def.Id == id)
                return p.Level;
        return 0;
    }

    public int PassiveSlotsUsed => Passives.Count(p => p.Def.UsesSlot);

    /// <summary>Workshop upgrades owned (GDD 10.2); kept across <see cref="Reset"/>, set by the game at round start.</summary>
    public List<(UpgradeDef Def, int Level)> Permanent { get; } = new();

    public ShipStats BuildStats(ShipConfig ship) => BuildStats(ship, Passives.Select(p => (p.Def, p.Level)));

    /// <summary>Stats for these passives on top of the permanent upgrades (card previews swap one passive's level).</summary>
    public ShipStats BuildStats(ShipConfig ship, IEnumerable<(PassiveDef Def, int Level)> passives) =>
        ShipStats.Build(
            ship,
            Permanent.Select(u => ((IEffectSource)u.Def, u.Level)).Concat(passives.Select(p => ((IEffectSource)p.Def, p.Level))),
            Weapons.Count
        );

    internal IReadOnlyList<string> NewWeaponDelta()
    {
        foreach (var (def, _) in Permanent)
        foreach (var effect in def.Effects)
            if (effect.LossPerExtraWeapon > 0 && effect.ValueFor(Weapons.Count) > 0)
                return [$"FOCUSED FIRE +{effect.ValueFor(Weapons.Count) * 100:0}%>+{effect.ValueFor(Weapons.Count + 1) * 100:0}%"];
        return [];
    }

    public void Reset(GameConfig config)
    {
        Weapons.Clear();
        Passives.Clear();
        Mods.Clear();
        Weapons.Add(new WeaponInstance(config.FindWeapon(config.LevelUp.StartingWeapon)!));
    }

    /// <summary>Re-links definitions after a config hot-reload; drops items that no longer exist.</summary>
    public void Relink(GameConfig config)
    {
        for (var i = Weapons.Count - 1; i >= 0; i--)
        {
            if (config.FindWeapon(Weapons[i].Def.Id) is { } def)
            {
                var branchId = Weapons[i].Branch >= 0 && Weapons[i].Branch < Weapons[i].Def.Branches.Count
                    ? Weapons[i].Def.Branches[Weapons[i].Branch].Id
                    : null;
                Weapons[i].Def = def;
                Weapons[i].Level = Math.Min(Weapons[i].Level, def.MaxLevel);
                Weapons[i].Branch = branchId != null ? def.FindBranch(branchId) : -1;
            }
            else
                Weapons.RemoveAt(i);
        }
        if (Weapons.Count == 0)
            Weapons.Add(new WeaponInstance(config.FindWeapon(config.LevelUp.StartingWeapon)!));
        for (var i = Passives.Count - 1; i >= 0; i--)
        {
            if (config.FindPassive(Passives[i].Def.Id) is { } def)
            {
                Passives[i].Def = def;
                Passives[i].Level = Math.Min(Passives[i].Level, def.MaxLevel);
            }
            else
                Passives.RemoveAt(i);
        }
        for (var i = Mods.Count - 1; i >= 0; i--)
        {
            if (config.FindMod(Mods[i].Def.Id) is { } def)
            {
                Mods[i].Def = def;
                Mods[i].Level = Math.Min(Mods[i].Level, def.MaxLevel);
            }
            else
                Mods.RemoveAt(i);
        }
    }
}
