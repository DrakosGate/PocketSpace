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
    public string Desc { get; init; } = "";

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
    ];

    /// <summary>Card delta lines such as "DAMAGE 1>2" for the stats that differ.</summary>
    public static List<string> Delta(WeaponStats from, WeaponStats to)
    {
        var lines = new List<string>();
        foreach (var (label, get) in Fields)
            if (MathF.Abs(get(from) - get(to)) > 0.0001f)
                lines.Add($"{label} {Format(get(from))}>{Format(get(to))}");
        return lines;
    }

    public static string Format(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}

public sealed class EvolutionDef
{
    public string RequiresPassive { get; set; } = "";
    public string Result { get; set; } = "";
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

    /// <summary>16x16 line icon: segments as [x0, y0, x1, y1].</summary>
    public float[][] Icon { get; set; } = [];
    public List<WeaponLevelDef> Levels { get; set; } = [];

    [JsonIgnore]
    public WeaponKind ParsedKind { get; internal set; }

    [JsonIgnore]
    public WeaponStats[] Stats { get; internal set; } = [];

    [JsonIgnore]
    public uint ColorValue { get; internal set; }

    public int MaxLevel => Stats.Length;
}

public sealed class WeaponsConfig
{
    public List<WeaponDef> Weapons { get; set; } = [];
}

/// <summary>Ship stats that passives modify (GDD 13.4 stat pipeline). Names are used in JSON.</summary>
public enum Stat
{
    Thrust,
    MaxSpeed,
    TurnSpeed,
    BrakeDrag,
    Cooldown,
    Damage,
    Magnet,
    OreMagnet,
    XpGain,
    OreYield,
    Shield,
    ShieldRecharge,

    /// <summary>Instant: granted when the card is picked, not part of the pipeline.</summary>
    Lives,

    // Permanent (Workshop) stats, GDD 10.2. Applied at round start through the same pipeline.

    /// <summary>Lives added to ship.json lives at round start (Spare Parts).</summary>
    ExtraLives,

    /// <summary>Respawn invulnerability in seconds (base ship.json invulnerability).</summary>
    Invulnerability,

    /// <summary>Added to difficulty.json deathCargoKeep, capped by upgrades.json maxDeathKeep (Emergency Beacon).</summary>
    DeathKeep,

    /// <summary>Level-up rerolls per round.</summary>
    Rerolls,

    /// <summary>Weapon slots added to levelup.json maxWeapons (Armoury Slot).</summary>
    WeaponSlots,

    /// <summary>Weight multiplier for asteroid types richer than Iron (Cargo Scanner).</summary>
    RareWeight,

    /// <summary>Starting Cache level: 1 = random weapon, 2 = at level 2, 3 = choose one of two.</summary>
    StartingCache,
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
}

public sealed class PassiveDef : IEffectSource
{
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
    public int Lives { get; set; }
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
    public string StartingWeapon { get; set; } = "blaster";

    /// <summary>New-weapon weight multiplier while fewer than <see cref="NewWeaponBoostUntil"/> weapons are owned.</summary>
    public float NewWeaponBoost { get; set; } = 2f;
    public int NewWeaponBoostUntil { get; set; } = 2;
    public float EvolutionWeight { get; set; } = 4f;
    public int MaxLives { get; set; } = 9;

    /// <summary>Seconds after the cards appear before fire can pick (stops accidental picks while firing).</summary>
    public float InputGuard { get; set; } = 0.35f;
    public List<FallbackDef> Fallbacks { get; set; } = [];
}
