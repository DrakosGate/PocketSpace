using System.Globalization;
using System.Text.Json.Serialization;

namespace PocketSpace.Game;

// weapons.json, passives.json and levelup.json (GDD 8). Everything a card offers is defined here.

public enum WeaponKind
{
    Blaster,
    Spread,
    Drones,
    Seeker,
    Beam,
    Mine,
    Chain,
    Nova,
}

/// <summary>
/// One level of a weapon as written in JSON. Missing values inherit from the previous level, so a
/// level only lists what changes. Which fields matter depends on the weapon kind (see weapons.json).
/// </summary>
public sealed class WeaponLevelDef
{
    public float? Cooldown { get; set; }
    public float? Damage { get; set; }
    public float? Count { get; set; }
    public float? Speed { get; set; }
    public float? Life { get; set; }
    public float? Spread { get; set; }
    public float? Radius { get; set; }
    public float? Pierce { get; set; }
    public float? TurnRate { get; set; }
    public float? Duration { get; set; }
    public float? Tick { get; set; }
    public float? Width { get; set; }
    public float? Length { get; set; }
    public float? Arm { get; set; }
    public float? Push { get; set; }
    public float? Burst { get; set; }
    public float? BurstGap { get; set; }
    public float? MaxActive { get; set; }

    /// <summary>Beam Sweep: the beam turns around the ship at this many rad/s while it's on.</summary>
    public float? Sweep { get; set; }

    /// <summary>Drone Hunters: chase speed in px/s (drones leave the orbit for rocks within `length` of the ship).</summary>
    public float? Hunt { get; set; }

    /// <summary>Chain Fork: extra rocks each jump splits to.</summary>
    public float? Fork { get; set; }

    /// <summary>Chain Overload: damage grows by this fraction per jump.</summary>
    public float? Ramp { get; set; }

    /// <summary>Nova Echo: rocks the pulse hits detonate after `delay` s in an `echo` px burst of `echoDamage`,
    /// priming the rocks that burst hits too, up to `echoDepth` generations.</summary>
    public float? Echo { get; set; }
    public float? EchoDamage { get; set; }
    public float? EchoDepth { get; set; }
    public float? Delay { get; set; }

    /// <summary>Projectile size in px (heavy slugs, charged shots, torpedoes): drawn bigger, hits from further.</summary>
    public float? Size { get; set; }

    /// <summary>Mining Beam: ore from rocks the beam breaks flies to the ship at this pull (px/s^2), from anywhere.</summary>
    public float? Collect { get; set; }

    /// <summary>Flak Cannon: a shell airbursts where it stops into a ring of this many shrapnel shards that fly
    /// `radius` px, each dealing `shardDamage`.</summary>
    public float? Shards { get; set; }
    public float? ShardDamage { get; set; }

    /// <summary>Optional card text for reaching this level (otherwise the stat delta is shown).</summary>
    public string? Desc { get; set; }
}

/// <summary>Resolved stats of one weapon level (all inheritance applied).</summary>
public sealed record WeaponStats
{
    public float Cooldown { get; init; } = 1f;
    public float Damage { get; init; } = 1f;
    public float Count { get; init; } = 1f;
    public float Speed { get; init; }
    public float Life { get; init; }
    public float Spread { get; init; }
    public float Radius { get; init; }
    public float Pierce { get; init; }
    public float TurnRate { get; init; }
    public float Duration { get; init; }
    public float Tick { get; init; }
    public float Width { get; init; }
    public float Length { get; init; }
    public float Arm { get; init; }
    public float Push { get; init; }
    public float Burst { get; init; } = 1f;
    public float BurstGap { get; init; } = 0.06f;
    public float MaxActive { get; init; }
    public float Sweep { get; init; }
    public float Hunt { get; init; }
    public float Fork { get; init; }
    public float Ramp { get; init; }
    public float Echo { get; init; }
    public float EchoDamage { get; init; }
    public float EchoDepth { get; init; }
    public float Delay { get; init; }
    public float Size { get; init; }
    public float Collect { get; init; }
    public float Shards { get; init; }
    public float ShardDamage { get; init; }
    public string Desc { get; init; } = "";

    // A complete beam and its ticks fit into half the time, with the same sweep arc.
    internal WeaponStats Rapid() => this with
    {
        Life = Life / 2, Radius = Radius / 2, Length = Length / 2, Echo = Echo / 2,
        BurstGap = BurstGap / 2, Duration = Duration / 2, Tick = Tick / 2, Sweep = Sweep * 2,
        Arm = Arm / 2,
    };

    internal static WeaponStats Apply(WeaponStats p, WeaponLevelDef l) =>
        new()
        {
            Cooldown = l.Cooldown ?? p.Cooldown,
            Damage = l.Damage ?? p.Damage,
            Count = l.Count ?? p.Count,
            Speed = l.Speed ?? p.Speed,
            Life = l.Life ?? p.Life,
            Spread = l.Spread ?? p.Spread,
            Radius = l.Radius ?? p.Radius,
            Pierce = l.Pierce ?? p.Pierce,
            TurnRate = l.TurnRate ?? p.TurnRate,
            Duration = l.Duration ?? p.Duration,
            Tick = l.Tick ?? p.Tick,
            Width = l.Width ?? p.Width,
            Length = l.Length ?? p.Length,
            Arm = l.Arm ?? p.Arm,
            Push = l.Push ?? p.Push,
            Burst = l.Burst ?? p.Burst,
            BurstGap = l.BurstGap ?? p.BurstGap,
            MaxActive = l.MaxActive ?? p.MaxActive,
            Sweep = l.Sweep ?? p.Sweep,
            Hunt = l.Hunt ?? p.Hunt,
            Fork = l.Fork ?? p.Fork,
            Ramp = l.Ramp ?? p.Ramp,
            Echo = l.Echo ?? p.Echo,
            EchoDamage = l.EchoDamage ?? p.EchoDamage,
            EchoDepth = l.EchoDepth ?? p.EchoDepth,
            Delay = l.Delay ?? p.Delay,
            Size = l.Size ?? p.Size,
            Collect = l.Collect ?? p.Collect,
            Shards = l.Shards ?? p.Shards,
            ShardDamage = l.ShardDamage ?? p.ShardDamage,
            Desc = l.Desc ?? "",
        };

    private static readonly (string Label, Func<WeaponStats, float> Get)[] Fields =
    [
        ("DAMAGE", s => s.Damage),
        ("COUNT", s => s.Count),
        ("COOLDOWN", s => s.Cooldown),
        ("PIERCE", s => s.Pierce),
        ("RADIUS", s => s.Radius),
        ("RANGE", s => s.Life),
        ("LENGTH", s => s.Length),
        ("DURATION", s => s.Duration),
        ("WIDTH", s => s.Width),
        ("SPEED", s => s.Speed),
        ("SPREAD", s => s.Spread),
        ("TURN", s => s.TurnRate),
        ("PUSH", s => s.Push),
        ("BURST", s => s.Burst),
        ("MAX", s => s.MaxActive),
        ("SWEEP", s => s.Sweep),
        ("HUNT", s => s.Hunt),
        ("FORK", s => s.Fork),
        ("RAMP", s => s.Ramp),
        ("ECHO", s => s.Echo),
        ("ECHO DMG", s => s.EchoDamage),
        ("CHAIN", s => s.EchoDepth),
        ("SIZE", s => s.Size),
        ("SHARDS", s => s.Shards),
        ("SHARD DMG", s => s.ShardDamage),
    ];

    /// <summary>Card delta lines such as "DAMAGE 1>2" for the stats that differ.</summary>
    public static List<string> Delta(WeaponStats from, WeaponStats to, WeaponKind kind)
    {
        var lines = new List<string>();
        foreach (var (label, get) in Fields)
        {
            if (MathF.Abs(get(from) - get(to)) > 0.0001f)
            {
                var stat = (kind, label) switch
                {
                    (WeaponKind.Chain, "COUNT") => "CHAINS",
                    (WeaponKind.Chain, "LENGTH") => "CHAIN RANGE",
                    (_, "ECHO") => "ECHO RADIUS",
                    (WeaponKind.Spread, "RADIUS") => "BURST RADIUS",
                    _ => label
                };
                if (label == "RAMP")
                    lines.Add($"PER CHAIN +{Format(get(from) * 100)}%>+{Format(get(to) * 100)}%");
                else if (label == "FORK")
                    lines.Add($"FORK {Format(1 + get(from))}>{Format(1 + get(to))}");
                else
                    lines.Add($"{stat} {Format(get(from))}>{Format(get(to))}");
            }
        }
        return lines;
    }

    public static string Format(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}

public sealed class EvolutionDef
{
    public string RequiresPassive { get; set; } = "";
    public string Result { get; set; } = "";

    /// <summary>Branch ids (level-4 paths) that may evolve; empty = either.</summary>
    public List<string> Branches { get; set; } = [];
}

/// <summary>
/// A level-4 path of a weapon (weapons.json "branches"): reaching the first branch level offers each branch as its own
/// card; the pick is kept for the run and later levels improve that branch. Levels continue from the weapon's last base
/// level and inherit from it.
/// </summary>
public sealed class WeaponBranchDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Desc { get; set; } = "";

    /// <summary>Optional icon; the weapon's icon otherwise.</summary>
    public float[][] Icon { get; set; } = [];
    public List<WeaponLevelDef> Levels { get; set; } = [];

    /// <summary>Resolved stats for every level 1..max along this branch (the base levels included).</summary>
    [JsonIgnore]
    public WeaponStats[] Stats { get; internal set; } = [];
}

public sealed class WeaponDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "blaster";
    public string Color { get; set; } = "#ffffff";
    public string Desc { get; set; } = "";
    public float Weight { get; set; } = 1f;

    /// <summary>Only obtainable through an evolution card (never offered as a new weapon).</summary>
    public bool EvolutionOnly { get; set; }
    public EvolutionDef? Evolution { get; set; }
    public EvolutionDef? AlternateEvolution { get; set; }

    public EvolutionDef? EvolutionFor(int branch)
    {
        bool Accepts(EvolutionDef e) => e.Branches.Count == 0 ||
            ((uint)branch < (uint)Branches.Count && e.Branches.Contains(Branches[branch].Id));
        if (Evolution is { } main && Accepts(main))
            return main;
        return AlternateEvolution is { } other && Accepts(other) ? other : null;
    }

    // Pre-v5 evolution cards stored no branch. Honour the original result on a suspended hand.
    public EvolutionDef OfferedEvolution(int branch) => (branch < 0 ? Evolution : EvolutionFor(branch))
        ?? throw new InvalidDataException($"No evolution for {Id} path {branch}.");

    /// <summary>16x16 line icon: segments as [x0, y0, x1, y1].</summary>
    public float[][] Icon { get; set; } = [];
    public List<WeaponLevelDef> Levels { get; set; } = [];

    /// <summary>Level-4 paths (exactly two, or none). See <see cref="WeaponBranchDef"/>.</summary>
    public List<WeaponBranchDef> Branches { get; set; } = [];

    [JsonIgnore]
    public WeaponKind ParsedKind { get; internal set; }

    /// <summary>Resolved stats of the base levels (before any branch).</summary>
    [JsonIgnore]
    public WeaponStats[] Stats { get; internal set; } = [];

    [JsonIgnore]
    public uint ColorValue { get; internal set; }

    public bool HasBranches => Branches.Count > 0;

    /// <summary>The level whose card is the branch choice (the first level past the base levels); 0 without branches.</summary>
    public int BranchLevel => HasBranches ? Stats.Length + 1 : 0;

    public int MaxLevel => HasBranches ? Branches[0].Stats.Length : Stats.Length;

    /// <summary>Stats at a level along a branch (-1 or out of range = the first branch once past the base levels).</summary>
    public WeaponStats StatsAt(int branch, int level)
    {
        level = Math.Clamp(level, 1, MaxLevel);
        if (!HasBranches || level <= Stats.Length)
            return Stats[level - 1];
        return Branches[(uint)branch < (uint)Branches.Count ? branch : 0].Stats[level - 1];
    }

    public int FindBranch(string id) => Branches.FindIndex(b => b.Id == id);

    public Warhead WarheadFor(int branch) => Id == "siege" ? Warhead.Siege
        : (uint)branch < (uint)Branches.Count && Branches[branch].Id == "torpedo" ? Warhead.Torpedo : Warhead.Standard;

    /// <summary>A copy with another evolution (a ship's own); everything else is shared.</summary>
    public WeaponDef WithEvolution(EvolutionDef? evolution, EvolutionDef? alternate)
    {
        var copy = (WeaponDef)MemberwiseClone();
        copy.Evolution = evolution;
        copy.AlternateEvolution = alternate;
        return copy;
    }
}

/// <summary>Weapon mod effect (weapons.json "mods": "effect"). Mods apply to every weapon's hits.</summary>
public enum ModKind
{
    Piercing,
    Ricochet,
    Fragmenting,
    Cryo,
    Incendiary,
    CoreDrill,
    Critical,
}

/// <summary>One mod level as written in JSON (missing values inherit from the previous level).</summary>
public sealed class ModLevelDef
{
    public float? Chance { get; set; }
    public float? Value { get; set; }
    public float? Duration { get; set; }
    public float? Count { get; set; }
    public float? Range { get; set; }
    public string? Desc { get; set; }
}

/// <summary>Resolved mod level. Meaning per effect: see weapons.json.</summary>
public sealed record ModStats
{
    public float Chance { get; init; } = 1f;
    public float Value { get; init; }
    public float Duration { get; init; }
    public float Count { get; init; }
    public float Range { get; init; }
    public string Desc { get; init; } = "";

    internal static ModStats Apply(ModStats p, ModLevelDef l) =>
        new()
        {
            Chance = l.Chance ?? p.Chance,
            Value = l.Value ?? p.Value,
            Duration = l.Duration ?? p.Duration,
            Count = l.Count ?? p.Count,
            Range = l.Range ?? p.Range,
            Desc = l.Desc ?? "",
        };

    private static readonly (string Label, Func<ModStats, float> Get, bool Percent)[] Fields =
    [
        ("CHANCE", s => s.Chance, true),
        ("POWER", s => s.Value, false),
        ("TIME", s => s.Duration, false),
        ("COUNT", s => s.Count, false),
        ("RANGE", s => s.Range, false),
    ];

    public static List<string> Delta(ModStats? from, ModStats to, ModKind kind)
    {
        var lines = new List<string>();
        foreach (var (label, get, percent) in Fields)
        {
            var a = from == null ? 0f : get(from);
            var b = get(to);
            if (from != null && MathF.Abs(a - b) <= 0.0001f)
                continue;
            if (from == null && (b == 0f || (percent && b >= 1f)))
                continue;
            var stat = (kind, label) switch
            {
                (ModKind.Piercing, "COUNT") => "PIERCE",
                (ModKind.Ricochet, "COUNT") => "BOUNCES",
                (ModKind.Fragmenting, "COUNT") => "SHARDS",
                (ModKind.Fragmenting, "POWER") => "SHARD DMG",
                (ModKind.Cryo, "POWER") => "SLOW",
                (ModKind.Incendiary, "POWER") => "BURN DPS",
                (ModKind.CoreDrill, "POWER") => "BONUS",
                (ModKind.Critical, "POWER") => "DAMAGE",
                _ => label,
            };
            string F(float v) => stat switch
            {
                "SLOW" => $"{WeaponStats.Format((1 - v) * 100)}%",
                "BONUS" => $"{MathF.Round(v * 100f)}%",
                "DAMAGE" => $"{WeaponStats.Format(v)}X",
                _ => percent ? $"{MathF.Round(v * 100f).ToString(CultureInfo.InvariantCulture)}%" : WeaponStats.Format(v)
            };
            lines.Add(from == null ? $"{stat} {F(b)}" : $"{stat} {F(a)}>{F(b)}");
        }
        return lines;
    }
}

/// <summary>A weapon mod card (weapons.json "mods"): applies to all compatible weapons, takes a mod slot.</summary>
public sealed class ModDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Effect { get; set; } = "";
    public string Desc { get; set; } = "";
    public string Color { get; set; } = "#e8ecf4";
    public float Weight { get; set; } = 1f;
    public float[][] Icon { get; set; } = [];
    public List<ModLevelDef> Levels { get; set; } = [];

    [JsonIgnore]
    public ModKind ParsedEffect { get; internal set; }

    public bool AppliesTo(WeaponDef weapon) =>
        ParsedEffect is not (ModKind.Piercing or ModKind.Ricochet) ||
        weapon.ParsedKind is WeaponKind.Blaster or WeaponKind.Spread;

    [JsonIgnore]
    public ModStats[] Stats { get; internal set; } = [];

    [JsonIgnore]
    public uint ColorValue { get; internal set; }

    public int MaxLevel => Stats.Length;
}

public sealed class WeaponsConfig
{
    public List<WeaponDef> Weapons { get; set; } = [];

    /// <summary>Weapon mods (all weapons).</summary>
    public List<ModDef> Mods { get; set; } = [];
}

/// <summary>Ship stats that passives modify (GDD 13.4 stat pipeline). Names are used in JSON.</summary>
public enum Stat
{
    Thrust,
    MaxSpeed,
    TurnSpeed,
    BrakeDrag,
    FireRate,
    Damage,
    Magnet,
    MagnetPull,
    ScoopRadius,
    OreScoop,
    XpGain,
    OreYield,
    Shield,
    ShieldRecharge,
    HullRegen,
    LifeSteal,

    // Permanent (Workshop) stats, GDD 10.2. Applied at round start through the same pipeline.

    Hull,
    HoldCapacity,
    BaseCapacity,
    RefitDiscount,

    /// <summary>Launch protection in seconds.</summary>
    Invulnerability,

    /// <summary>Seconds removed from the time needed to warp home.</summary>
    WarpReduction,

    /// <summary>Level-up rerolls per round.</summary>
    Rerolls,

    /// <summary>Weapon slots added to levelup.json maxWeapons (Armoury Slot).</summary>
    WeaponSlots,

    /// <summary>Weight multiplier for asteroid types richer than Iron (Cargo Scanner).</summary>
    RareWeight,

    /// <summary>Starting Cache level: 1 = random weapon, 2 = at level 2, 3 = choose one of two.</summary>
    StartingCache,

    /// <summary>Collision plates at launch.</summary>
    Armor,

    /// <summary>Drones added to every drone weapon (Drone Bay).</summary>
    Drones,

    /// <summary>Ram damage multiplier (ships that slice rocks head on, ship.json ramDamage).</summary>
    Ram,
    RamArc,
    RamGrace,
    RamShards,
    DroneRange,
    ShieldDelay,
    ImpactGrace,
    ShotReduction,
    PassiveSlots,
    ModSlots,
    RapidCycle,
    ProjectileSize,
    Dodge,
    CollisionReduction,
    IronRange,
    IronDrones,
    TraderChance,
    TraderStock,
    HubRareChance,
    EmergencyWarp,
    BlackBox,
    Broadside,
    Kinetic,
    Gravity,
    LastStand,
    SalvageArmour,
    Horizon,
    ShotSpeed,
}

/// <summary>Something that feeds {stat, op, value} effects into the stat pipeline (passives and Workshop upgrades).</summary>
public interface IEffectSource
{
    /// <summary>Applied once per level owned.</summary>
    List<EffectDef> Effects { get; }

    /// <summary>Applied once when owned at all.</summary>
    List<EffectDef> FirstLevel { get; }
}

public enum StatOp
{
    Add,
    Pct,
    Mul,
}

/// <summary>
/// {stat, op, value}. Pipeline: (base + sum(add)) * (1 + sum(pct)) * product(mul).
/// </summary>
public sealed class EffectDef
{
    public string Stat { get; set; } = "";
    public string Op { get; set; } = "add";
    public float Value { get; set; }

    [JsonIgnore]
    public Stat ParsedStat { get; internal set; }

    [JsonIgnore]
    public StatOp ParsedOp { get; internal set; }

    internal int LossPerExtraWeapon { get; init; }
    internal float ValueFor(int weapons) => LossPerExtraWeapon == 0 ? Value :
        Math.Max(0, MathF.Round(Value * 100) - Math.Max(0, weapons - 1) * LossPerExtraWeapon) / 100;
}

public sealed class PassiveDef : IEffectSource
{
    // An anchored ship gets the aimed-hit Echo once. Keep the shared id for existing runs.
    internal PassiveDef ForShip(ShipConfig ship)
    {
        if (!ship.Anchored || Id != "damper")
            return this;
        var echo = (PassiveDef)MemberwiseClone();
        echo.MaxLevel = 1;
        echo.Effects = [];
        echo.Desc = "";
        return echo;
    }

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Desc { get; set; } = "";
    public string Color { get; set; } = "#8a93b8";
    public int MaxLevel { get; set; } = 5;
    public float Weight { get; set; } = 1f;

    /// <summary>False for one-off pickups (Spare Part) that don't take a passive slot or show in the HUD.</summary>
    public bool UsesSlot { get; set; } = true;

    /// <summary>Applied once per level owned.</summary>
    public List<EffectDef> Effects { get; set; } = [];

    /// <summary>Applied once when the passive is owned at all (e.g. the shield charge).</summary>
    public List<EffectDef> FirstLevel { get; set; } = [];
    public float[][] Icon { get; set; } = [];

    [JsonIgnore]
    public uint ColorValue { get; internal set; }
}

public sealed class PassivesConfig
{
    public List<PassiveDef> Passives { get; set; } = [];
}

/// <summary>Filler card when the pool runs dry (GDD 8).</summary>
public sealed class FallbackDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Desc { get; set; } = "";
    public string Color { get; set; } = "#e8ecf4";
    public int Repair { get; set; }
    public Dictionary<string, int> Ore { get; set; } = new();
    public float[][] Icon { get; set; } = [];

    [JsonIgnore]
    public uint ColorValue { get; internal set; }
}

/// <summary>levelup.json: hand size, slot limits, weights, fallbacks, input guard.</summary>
public sealed class LevelUpConfig
{
    public int HandSize { get; set; } = 3;
    public int MaxWeapons { get; set; } = 4;
    public int MaxPassives { get; set; } = 4;

    /// <summary>Weapon mod slots.</summary>
    public int MaxMods { get; set; } = 4;
    public string StartingWeapon { get; set; } = "blaster";

    /// <summary>New-weapon weight multiplier while fewer than <see cref="NewWeaponBoostUntil"/> weapons are owned.</summary>
    public float NewWeaponBoost { get; set; } = 2f;
    public int NewWeaponBoostUntil { get; set; } = 2;
    public float EvolutionTime { get; set; } = 60;
    public float EvolutionWeight { get; set; } = 4f;

    /// <summary>Seconds after the cards appear before fire can pick (stops accidental picks while firing).</summary>
    public float InputGuard { get; set; } = 0.35f;
    public List<FallbackDef> Fallbacks { get; set; } = [];

    /// <summary>A copy that starts rounds with another weapon (a ship's own).</summary>
    public LevelUpConfig WithStartingWeapon(string id)
    {
        var copy = (LevelUpConfig)MemberwiseClone();
        copy.StartingWeapon = id;
        return copy;
    }
}
