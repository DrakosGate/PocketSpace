using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

// All tuning lives in data/*.json (GDD 13.4). The defaults below only cover missing keys or files.
// Lengths/speeds are for the 480x270 playfield (GDD's 320x180 numbers x1.5).

/// <summary>ship.json: handling, pickup magnet, hull, shield base. Weapons are in weapons.json.</summary>
public sealed class ShipConfig
{
    public float TurnSpeed { get; set; } = 4.8f; // rad/s
    public float ThrustAccel { get; set; } = 230f; // px/s^2
    public float ThrustCurve { get; set; } = 1.5f; // analog thrust response: thrust^curve (1 = linear, higher = gentler at small tilts)
    public float Drag { get; set; } = 0.55f; // exponential, per second
    public float MaxSpeed { get; set; } = 260f;
    public float Radius { get; set; } = 5f;
    public float MagnetRadius { get; set; } = 36f;
    public float XpMagnetRadius { get; set; } = 54f;
    public float MagnetPull { get; set; } = 320f; // px/s^2 toward the ship
    public float PickupRadius { get; set; } = 4f; // added to ship radius
    public float CargoMultiplier { get; set; } = 1;
    public int ReplacementIron { get; set; } = 80;
    public float HullHp { get; set; } = 100;
    public float ShieldHp { get; set; } = 24;
    public float ArmorHp { get; set; } = 20;
    public float ShieldDelay { get; set; } = 6;
    public float ShieldRate { get; set; } = 4;
    public float Invulnerability { get; set; } = 2f;

    /// <summary>Phase Shield base recharge, seconds (the passive scales it).</summary>
    public float ShieldRecharge { get; set; } = 30f;

    /// <summary>Invulnerability after the shield absorbs a hit.</summary>
    public float ShieldInvulnerability { get; set; } = 0.75f;

    /// <summary>Phase Shield charges the ship has without the passive (it recharges like the passive's).</summary>
    public int Shield { get; set; }

    /// <summary>
    /// Armour: extra hits the ship can take. A hit with armour left costs one plate (a short invulnerability, like the
    /// shield) instead of the hull.
    /// </summary>
    public int Armor { get; set; }

    /// <summary>Hull colour (lines of the ship, its HUD icons and its wreck).</summary>
    public string Color { get; set; } = "#e8ecf4";

    /// <summary>Hull outline in local space (nose up, toward -y), as segments [x0, y0, x1, y1]. Empty = the Pocket's chevron.</summary>
    public float[][] Shape { get; set; } = [];

    /// <summary>Engine nozzles (local [x, y]) where the thrust flames show. Empty = one at the centre of the tail.</summary>
    public float[][] Flames { get; set; } = [];

    /// <summary>
    /// Turn inertia, rad/s^2: how fast the turn rate builds up and dies away (0 = instant, the Pocket's feel). Low
    /// values make a ship keep swinging after the stick is let go.
    /// </summary>
    public float TurnAccel { get; set; }

    /// <summary>Collision circles in local space [x, y, radius] for long hulls. Empty = one circle of <see cref="Radius"/>.</summary>
    public float[][] Hull { get; set; } = [];

    /// <summary>
    /// Gun mounts [x, y, angle in degrees, 0 = ahead, 180 = astern] the forward weapons (blasters and spreads) fire
    /// from, all at once. Empty = one on the nose.
    /// </summary>
    public float[][] Guns { get; set; } = [];

    /// <summary>In rounds the ship can't move: it sits where it spawns (the middle) and only turns. It flies in the hub.</summary>
    public bool Anchored { get; set; }

    /// <summary>In rounds the ship never slows below this speed (px/s): it keeps going along its heading. 0 = off.</summary>
    public float MinSpeed { get; set; }

    /// <summary>
    /// Ramming: a rock that touches the hull within this many degrees of the nose takes <see cref="RamDamage"/> (times
    /// the damage and ram stats) instead of killing the ship; only if it survives that is the ship hit. 0 = off.
    /// </summary>
    public float RamArc { get; set; }
    public float RamDamage { get; set; }

    /// <summary>Parsed <see cref="Hull"/> (null = one circle of <see cref="Radius"/> at the centre).</summary>
    [JsonIgnore]
    public (System.Numerics.Vector2 Centre, float Radius)[]? HullCircles { get; internal set; }

    /// <summary>Parsed <see cref="Guns"/> (null = the nose).</summary>
    [JsonIgnore]
    public (System.Numerics.Vector2 Position, float Angle)[]? GunMounts { get; internal set; }

    [JsonIgnore]
    public uint ColorValue { get; internal set; } = Canvas.ParseHex("#e8ecf4");

    [JsonIgnore]
    public (System.Numerics.Vector2 A, System.Numerics.Vector2 B)[] Segments { get; internal set; } = DefaultSegments;

    [JsonIgnore]
    public System.Numerics.Vector2[] Nozzles { get; internal set; } = [new(0f, 4f)];

    /// <summary>How far the outline reaches from the centre (fits the HUD icons).</summary>
    [JsonIgnore]
    public float Extent { get; internal set; } = 7f;

    internal static readonly (System.Numerics.Vector2 A, System.Numerics.Vector2 B)[] DefaultSegments =
    [
        (new(0, -7), new(5, 5)), // nose to right
        (new(0, -7), new(-5, 5)), // nose to left
        (new(-3, 3), new(3, 3)), // notch
    ];

    /// <summary>Parses the colour, outline and nozzles; throws on bad data.</summary>
    internal void Resolve(string file)
    {
        ColorValue = Canvas.ParseHex(Color);
        if (Shape.Length == 0)
            Segments = DefaultSegments;
        else
        {
            Segments = new (System.Numerics.Vector2, System.Numerics.Vector2)[Shape.Length];
            for (var i = 0; i < Shape.Length; i++)
            {
                var s = Shape[i];
                if (s.Length != 4)
                    throw new InvalidDataException($"{file}: each shape segment needs 4 numbers [x0, y0, x1, y1].");
                Segments[i] = (new(s[0], s[1]), new(s[2], s[3]));
            }
        }
        if (Flames.Length == 0)
            Nozzles = [new(0f, 4f)];
        else
        {
            Nozzles = new System.Numerics.Vector2[Flames.Length];
            for (var i = 0; i < Flames.Length; i++)
                Nozzles[i] = Flames[i].Length == 2
                    ? new(Flames[i][0], Flames[i][1])
                    : throw new InvalidDataException($"{file}: each flame needs 2 numbers [x, y].");
        }
        HullCircles = null;
        if (Hull.Length > 0)
        {
            HullCircles = new (System.Numerics.Vector2, float)[Hull.Length];
            for (var i = 0; i < Hull.Length; i++)
                HullCircles[i] = Hull[i].Length == 3 && Hull[i][2] > 0f
                    ? (new(Hull[i][0], Hull[i][1]), Hull[i][2])
                    : throw new InvalidDataException($"{file}: each hull circle needs 3 numbers [x, y, radius > 0].");
        }
        GunMounts = null;
        if (Guns.Length > 0)
        {
            GunMounts = new (System.Numerics.Vector2, float)[Guns.Length];
            for (var i = 0; i < Guns.Length; i++)
                GunMounts[i] = Guns[i].Length == 3
                    ? (new(Guns[i][0], Guns[i][1]), Guns[i][2] * MathF.PI / 180f)
                    : throw new InvalidDataException($"{file}: each gun needs 3 numbers [x, y, angle].");
        }
        if (TurnAccel < 0f || MinSpeed < 0f || RamArc < 0f || RamArc > 180f || RamDamage < 0f)
            throw new InvalidDataException($"{file}: turnAccel, minSpeed and ramDamage must be >= 0, ramArc 0..180.");
        if (MinSpeed > MaxSpeed)
            throw new InvalidDataException($"{file}: minSpeed is above maxSpeed.");
        Extent = 0f;
        foreach (var (a, b) in Segments)
            Extent = MathF.Max(Extent, MathF.Max(a.Length(), b.Length()));
        if (HullHp <= 0 || ShieldHp < 0 || ArmorHp < 0 || ShieldDelay < 0 || ShieldRate < 0 || Radius <= 0f || CargoMultiplier < 1 || ReplacementIron <= 0 || Armor < 0 || Shield < 0)
            throw new InvalidDataException($"{file}: radius must be > 0, positive hull and cargo, armor and shield >= 0.");
    }
}

/// <summary>
/// A ship the player can fly (ships.json). The first is the original Pocket, made of the main data files (ship.json,
/// weapons.json, passives.json, upgrades.json, levelup.json startingWeapon). Each later ship lives in its own file
/// (ships.json "file") and replaces some of those: handling (overrides of ship.json), its weapon and passive pools
/// (shared ones by id plus its own), evolutions, starting weapon and Workshop tree.
/// </summary>
public sealed class ShipDef
{
    public string Id { get; set; } = "";

    /// <summary>The ship's own data file (data/); empty for the original ship.</summary>
    public string File { get; set; } = "";
    public string Name { get; set; } = "POCKET";
    public string Desc { get; set; } = "";

    /// <summary>Overrides of ship.json (any of its keys); the rest comes from ship.json.</summary>
    public JsonObject? Ship { get; set; }

    /// <summary>Weapon that starts every round (and flies in the hub); empty = levelup.json startingWeapon.</summary>
    public string StartingWeapon { get; set; } = "";

    /// <summary>Weapons and passives from weapons.json / passives.json this ship also uses, by id.</summary>
    public SharedPools Shared { get; set; } = new();

    /// <summary>The ship's own weapons (and evolution results) and passives, defined like weapons.json / passives.json.</summary>
    public List<WeaponDef> Weapons { get; set; } = [];
    public List<PassiveDef> Passives { get; set; } = [];

    /// <summary>
    /// Evolutions by weapon id, replacing the weapon's own (null removes it). A shared weapon keeps its own evolution
    /// only when the ship has the passive it needs.
    /// </summary>
    public Dictionary<string, EvolutionDef?> Evolutions { get; set; } = new();

    /// <summary>The ship's Workshop tree (like upgrades.json); null = upgrades.json. Node ids are unique across every tree.</summary>
    public UpgradesConfig? Upgrades { get; set; }

    /// <summary>Position in ships.json: the unlock order.</summary>
    [JsonIgnore]
    public int Index { get; internal set; }

    /// <summary>ship.json with this ship's overrides.</summary>
    [JsonIgnore]
    public ShipConfig Handling { get; internal set; } = new();

    /// <summary>The game's tuning as seen flying this ship (its handling, pools, starting weapon and tree).</summary>
    [JsonIgnore]
    public GameConfig View { get; internal set; } = null!;

    /// <summary>The ship's own paint shop (paint.json, ids prefixed with the ship's).</summary>
    [JsonIgnore]
    public UpgradesConfig PaintTree { get; internal set; } = new();
}

public sealed class SharedPools
{
    public List<string> Weapons { get; set; } = [];
    public List<string> Passives { get; set; } = [];
}

/// <summary>ships.json: the roster in unlock order.</summary>
public sealed class ShipsConfig
{
    public List<ShipDef> Ships { get; set; } = [];
}

public sealed class SizeDef
{
    public float Radius { get; set; }
    public float SpeedMin { get; set; }
    public float SpeedMax { get; set; }
    public int Cost { get; set; } // threat budget cost
    public int Ore { get; set; } // ore units dropped (x type ore base)
}

public sealed class SizesConfig
{
    public SizeDef Large { get; set; } = new() { Radius = 21, SpeedMin = 22, SpeedMax = 45, Cost = 4, Ore = 1 };
    public SizeDef Medium { get; set; } = new() { Radius = 12, SpeedMin = 45, SpeedMax = 82, Cost = 2, Ore = 1 };
    public SizeDef Small { get; set; } = new() { Radius = 6, SpeedMin = 82, SpeedMax = 135, Cost = 1, Ore = 2 };

    public SizeDef Get(AsteroidSize size) =>
        size switch
        {
            AsteroidSize.Large => Large,
            AsteroidSize.Medium => Medium,
            _ => Small,
        };
}

public enum BehaviourKind
{
    Straight,
    Sine,
    Erratic,

    /// <summary>Slowly steers its heading toward the ship (Silver).</summary>
    Homing,
}

public sealed class BehaviourDef
{
    public string Kind { get; set; } = "straight";
    public float Amp { get; set; } // sine: lateral amplitude, px
    public float Freq { get; set; } // sine: Hz
    public float Interval { get; set; } = 2f; // erratic: seconds between heading changes
    public float TurnMax { get; set; } = 1.6f; // erratic: max heading change, rad
    public float TurnRate { get; set; } = 0.35f; // homing: max steer toward the ship, rad/s

    [JsonIgnore]
    public BehaviourKind ParsedKind { get; internal set; }
}

public sealed class ShapeDef
{
    public int VerticesMin { get; set; } = 9;
    public int VerticesMax { get; set; } = 12;
    public float JitterMin { get; set; } = 0.72f;
    public float JitterMax { get; set; } = 1.12f;
}

public sealed class AsteroidTypeDef
{
    public string Id { get; set; } = "";
    public string Resource { get; set; } = "";

    /// <summary>Hex colour; empty = the resource's colour.</summary>
    public string Color { get; set; } = "";
    public int[] Hp { get; set; } = [3, 2, 1]; // Large, Medium, Small
    public int[] Xp { get; set; } = [1, 2, 3]; // Large, Medium, Small
    public float Weight { get; set; } = 1f;
    public float MinTimeSec { get; set; }
    public float ThreatMul { get; set; } = 1f;
    public float SpeedMul { get; set; } = 1f;
    public int OreBase { get; set; } = 1;
    public int Splits { get; set; } = 2;
    public bool Glint { get; set; }

    /// <summary>Children of a break fly out evenly spaced at this speed multiple (Crystal burst); 1 = random.</summary>
    public float SplitBurst { get; set; } = 1f;

    /// <summary>Flat damage soaked per hit (Dense): damage becomes max(d - armor, d * armorMin).</summary>
    public float Armor { get; set; }
    public float ArmorMin { get; set; } = 0.25f;

    /// <summary>Blast when broken (Volatile): damages rocks and the ship inside the radius.</summary>
    public ExplosionDef? Explosion { get; set; }

    /// <summary>Render style: "plain", "facets" (Crystal), "pulse" (Volatile), "double" (Dense).</summary>
    public string Style { get; set; } = "plain";

    public BehaviourDef Behaviour { get; set; } = new();
    public ShapeDef Shape { get; set; } = new();

    /// <summary>Comet: spawned by the director (never at round start or in swarms), at most one at a time; crosses the
    /// screen once in a straight line without wrapping, with a glowing tail and an edge warning beforehand.</summary>
    public bool Comet { get; set; }

    /// <summary>Seconds of travel outside the screen before a comet enters (the edge warning shows meanwhile).</summary>
    public float WarnSeconds { get; set; } = 1f;

    /// <summary>Always this size ("small", "medium", "large"); empty = the director picks by budget.</summary>
    public string FixedSize { get; set; } = "";

    /// <summary>Ore dropped when broken, by resource id (replaces the size-based drop), e.g. a comet's rare bundle.</summary>
    public Dictionary<string, int> Bundle { get; set; } = new();

    [JsonIgnore]
    public AsteroidSize? ParsedFixedSize { get; internal set; }

    [JsonIgnore]
    public (int Resource, int Amount)[] BundleValues { get; internal set; } = [];

    [JsonIgnore]
    public int ResourceIndex { get; internal set; }

    [JsonIgnore]
    public uint ColorValue { get; internal set; }

    [JsonIgnore]
    public AsteroidStyle ParsedStyle { get; internal set; }

    public static int SizeIndex(AsteroidSize size) => 2 - (int)size; // arrays are ordered L, M, S
}

public enum AsteroidStyle
{
    Plain,
    Facets,
    Pulse,
    Double,
    Comet,
}

public sealed class ExplosionDef
{
    public float Radius { get; set; } = 36f;

    /// <summary>Damage to rocks in the radius (the ship is destroyed outright, GDD 9).</summary>
    public float Damage { get; set; } = 4f;

    /// <summary>Radius multiplier per size [Large, Medium, Small].</summary>
    public float[] SizeScale { get; set; } = [1f, 0.75f, 0.5f];
}

public sealed class DropsConfig
{
    public float OreLifetime { get; set; } = 12f;
    public float XpLifetime { get; set; } = 20f;
    public float BlinkTime { get; set; } = 3f;
    public float ScatterSpeed { get; set; } = 45f;
    public float Damping { get; set; } = 2.5f;
}

/// <summary>asteroids.json: size classes, types, drop rules.</summary>
public sealed class AsteroidsConfig
{
    public SizesConfig Sizes { get; set; } = new();
    public DropsConfig Drops { get; set; } = new();
    public float HitFlash { get; set; } = 0.08f;
    public List<AsteroidTypeDef> Types { get; set; } = [new() { Id = "iron", Resource = "iron", Weight = 100 }];
}

/// <summary>difficulty.json: in-round escalation (GDD 7.3), pool caps, death rules.</summary>
public sealed class DifficultyConfig
{
    public CombatConfig Combat { get; set; } = new();
    public float RoundSeconds { get; set; } = 300f;
    public float TraderRotationSeconds { get; set; } = 300f;
    public float BudgetBase { get; set; } = 8f;
    public float BudgetPerMinute { get; set; } = 3f;
    public int BudgetLevelCap { get; set; } = 20;
    public float BudgetPerLevel { get; set; } = 0.5f;
    /// <summary>Asteroid speed multiplier at 0:00; ramps linearly to <see cref="SpeedEndMul"/> at roundSeconds.</summary>
    public float SpeedStartMul { get; set; } = 0.5f;
    public float SpeedEndMul { get; set; } = 1f;
    public float HpPerMinute { get; set; } = 0.08f;
    public Dictionary<string, float> RarityShift { get; set; } = new();
    public float SpawnClearance { get; set; } = 24;
    public float SpawnInterval { get; set; } = 0.35f;
    public float SafeApproachSeconds { get; set; } = 2f;
    public int MaxAsteroids { get; set; } = 150;
    public int MaxPickups { get; set; } = 300;
    public int MaxParticles { get; set; } = 400;

    /// <summary>Surviving the full round banks cargo plus this fraction (rounded), GDD 7.1 / 9.1.</summary>
    public float SurviveBonus { get; set; } = 0.1f;

    /// <summary>"Survivor" chest: this much of the richest ore unlocked by the round end.</summary>
    public int SurvivorChest { get; set; } = 3;
    public float CountdownSeconds { get; set; } = 3f;
    public float WarpOutSeconds { get; set; } = 1.5f;
    public float DeathBeatSeconds { get; set; } = 2f;

    /// <summary>Seconds of on-screen warning before each swarm spawns.</summary>
    public float SwarmWarning { get; set; } = 1.5f;
    public List<SwarmDef> Swarms { get; set; } = [];

    /// <summary>Holding Interact this long in a round warps home (returned early, 100% cargo).</summary>
    public float FleeHoldSeconds { get; set; } = 5f;

    public HubConfig Hub { get; set; } = new();

    /// <summary>
    /// The hub's wormholes, one difficulty profile each (GDD 7.5). Each scales the normal in-round ramp; the
    /// first entry with all multipliers 1 is today's tuning. At least one is required.
    /// </summary>
    public List<WormholeDef> Wormholes { get; set; } =
    [
        new() { Id = "calm", Label = "LOW RISK", Color = "#4aa8ff", Size = 11, SpeedMul = 0.8f, BudgetMul = 0.7f, RareWeightMul = 0.4f, SwarmMul = 0.6f, Boss = true },
        new() { Id = "standard", Label = "MID RISK", Color = "#ffd24a", Size = 15, Boss = true, Stages = 2 },
        new() { Id = "hard", Label = "HIGH RISK", Color = "#ff4a4a", Size = 19, SpeedMul = 1.333f, BudgetMul = 1.3f, RareWeightMul = 1.6f, SwarmMul = 1.3f, Boss = true, Stages = 3 },
    ];

    /// <summary>The wormhole profile with this id, or the first one with every multiplier at 1 (else the first).</summary>
    public WormholeDef FindWormhole(string? id) =>
        Wormholes.Find(w => w.Id == id) ?? Wormholes.Find(w => w.IsNeutral) ?? Wormholes[0];
}

/// <summary>A hub wormhole and the sector difficulty profile it leads to (difficulty.json "wormholes").</summary>
public sealed class WormholeDef
{
    public string Id { get; set; } = "standard";

    /// <summary>Shown under the swirl, in the Interact prompt and on the round summary ("THE BELT   HIGH RISK").</summary>
    public string Label { get; set; } = "MID RISK";
    public string Color { get; set; } = "#ffd24a";

    /// <summary>Swirl radius in pixels (the tier: small / medium / large).</summary>
    public float Size { get; set; } = 15f;

    /// <summary>Asteroid speed multiplier on top of the round's speed ramp.</summary>
    public float SpeedMul { get; set; } = 1f;

    /// <summary>Threat budget multiplier (spawn director).</summary>
    public float BudgetMul { get; set; } = 1f;

    /// <summary>Weight multiplier for every type richer than Iron.</summary>
    public float RareWeightMul { get; set; } = 1f;

    /// <summary>Swarm rock count multiplier (rounded, at least 1).</summary>
    public float SwarmMul { get; set; } = 1f;

    /// <summary>Rounds in this sector send the Motherlode boss (boss.json).</summary>
    public bool Boss { get; set; }
    public int Stages { get; set; } = 1;
    public float? CompletionBonus { get; set; }
    public float Bonus(DifficultyConfig difficulty) => CompletionBonus ?? difficulty.SurviveBonus;

    [JsonIgnore]
    public uint ColorValue { get; internal set; } = 0xffffffff;

    [JsonIgnore]
    public bool IsNeutral => SpeedMul == 1f && BudgetMul == 1f && RareWeightMul == 1f && SwarmMul == 1f;

    /// <summary>Profile outside rounds (title attract, hub): no scaling.</summary>
    public static readonly WormholeDef Neutral = new() { Id = "", Label = "" };
}

/// <summary>The Hold (GDD 10.1): harmless practice rocks and interaction tuning.</summary>
public sealed class HubConfig
{
    /// <summary>Asteroid type of the drifting rocks (low tier).</summary>
    public string RockType { get; set; } = "iron";
    public int RocksMin { get; set; } = 4;
    public int RocksMax { get; set; } = 6;

    /// <summary>Seconds between respawns while fewer than rocksMin (or randomly up to rocksMax) are present.</summary>
    public float RespawnSeconds { get; set; } = 5f;
    public float SpeedMul { get; set; } = 0.3f;

    /// <summary>Ore units dropped per break; picked up straight into the bank.</summary>
    public int OrePerBreak { get; set; } = 1;

    /// <summary>Ship-to-structure distance (px) within which the Interact prompt shows.</summary>
    public float InteractRange { get; set; } = 30f;

    /// <summary>Length of the wormhole warp transition before the round countdown.</summary>
    public float DepartSeconds { get; set; } = 1.2f;
}

/// <summary>A swarm event (GDD 7.3): a ring of rocks converging from the edges at a set round time.</summary>
public sealed class SwarmDef
{
    public float Time { get; set; }
    public int CountMin { get; set; } = 8;
    public int CountMax { get; set; } = 12;

    /// <summary>Chance each rock is Medium rather than Small.</summary>
    public float MediumChance { get; set; } = 0.35f;

    /// <summary>Guaranteed rare rock: the first of these type ids that exists (empty = none).</summary>
    public List<string> Rare { get; set; } = [];
}

public sealed class ResourceDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#ffffff";

    [JsonIgnore]
    public uint ColorValue { get; internal set; }
}

/// <summary>resources.json: ids, names, colours.</summary>
public sealed class ResourcesConfig
{
    public List<ResourceDef> Resources { get; set; } = [new() { Id = "iron", Name = "IRON", Color = "#9a8f86" }];
}

/// <summary>xp.json: XPToNext(level) = round(Base + Linear*L + Quadratic*L^2).</summary>
public sealed class XpConfig
{
    public float Base { get; set; } = 5f;
    public float Linear { get; set; } = 4f;
    public float Quadratic { get; set; } = 0.6f;
    public string OrbColor { get; set; } = "#6cf06a";

    [JsonIgnore]
    public uint OrbColorValue { get; internal set; }

    public int ToNext(int level) =>
        Math.Max(1, (int)Math.Round(Base + Linear * level + Quadratic * level * level, MidpointRounding.AwayFromZero));
}

/// <summary>crt.json: CRT/bloom post-process parameters (the platform renderer reads these).</summary>
public sealed class CrtSettings
{
    public bool Enabled { get; set; } = true;
    public float BloomThreshold { get; set; } = 0.2f; // luminance where bloom starts
    public float BloomKnee { get; set; } = 0.3f; // soft ramp above the threshold
    public float BloomStrength { get; set; } = 1.1f;
    public float BloomRadius { get; set; } = 1.0f; // blur tap spacing in bloom texels (bloom is half canvas res)
    public int BloomPasses { get; set; } = 2; // blur iterations (H+V each); wider, softer glow
    public float ScanlineIntensity { get; set; } = 0.35f; // 0 = none, 1 = black gaps
    public float MaskIntensity { get; set; } = 0.12f; // aperture grille strength
    public float MaskScale { get; set; } = 1f; // output pixels per grille stripe
    public float Curvature { get; set; } = 0.02f; // barrel distortion
    public float Vignette { get; set; } = 0.35f;
    public float CornerRadius { get; set; } = 0.06f; // fraction of the half-screen
    public float ChromaticAberration { get; set; } = 0.35f; // canvas pixels at the edges
    public float Brightness { get; set; } = 1.3f; // compensates scanline/mask darkening
    public ShockwaveSettings Shockwave { get; set; } = new();
}

/// <summary>
/// crt.json "shockwave": lens-like radial ripples from impacts and explosions, applied by the CRT shaders at full
/// output resolution. The sim always raises the events (see <see cref="ShockwaveBuffer"/>); these values scale them.
/// </summary>
public sealed class ShockwaveSettings
{
    public bool Enabled { get; set; } = true;
    public float Amplitude { get; set; } = 1f; // global multiplier on every preset's strength
    public float Thickness { get; set; } = 0.35f; // ring width as a fraction of the wave's max radius
    public float SpeedMul { get; set; } = 1f; // >1 expands faster (shorter lifetime, same max radius)
    public float DurationMul { get; set; } = 1f; // >1 lingers longer
    public float Chromatic { get; set; } = 0.1f; // red/blue split on the ring edge, fraction of the displacement
    public bool WarpScanlines { get; set; } = true; // scanlines and aperture grille bend with the warp
    public float ScanlineBend { get; set; } = 1.6f; // how far they bend, relative to the image displacement
    public float RingBlackLift { get; set; } = 0.07f; // faint base luminance inside the ring only (outside stays 0)
    public float RimIntensity { get; set; } = 0.35f; // tinted glow at the wavefront; near bloomThreshold = gentle glow
    public float RimWidth { get; set; } = 2f; // rim half-width in canvas px (capped at the ring half-width)
    public ShockwavePreset Tiny { get; set; } = new() { Strength = 0.7f, Radius = 8f, Duration = 0.25f };
    public ShockwavePreset Small { get; set; } = new() { Strength = 1.4f, Radius = 18f, Duration = 0.4f };
    public ShockwavePreset Medium { get; set; } = new() { Strength = 2.1f, Radius = 32f, Duration = 0.55f };
    public ShockwavePreset Large { get; set; } = new() { Strength = 3f, Radius = 60f, Duration = 0.8f };

    public ShockwavePreset Get(ShockwaveSize size) =>
        size switch
        {
            ShockwaveSize.Tiny => Tiny,
            ShockwaveSize.Small => Small,
            ShockwaveSize.Medium => Medium,
            _ => Large,
        };
}

/// <summary>Rim tints for sources without their own colour (crt.json "shockwave"): bullet hits and big blasts.</summary>
public static class ShockwaveColors
{
    public static readonly uint Neutral = Canvas.ParseHex("#c8d8ff"); // bullet / beam / drone / arc hits
    public static readonly uint Blast = Canvas.ParseHex("#ffb4a0"); // Volatile explosions and ship death (red-white)
}

/// <summary>One shockwave size: peak displacement (canvas px), max ring radius (canvas px) and lifetime (s).</summary>
public sealed class ShockwavePreset
{
    public float Strength { get; set; }
    public float Radius { get; set; }
    public float Duration { get; set; }
}

public sealed class GameConfig
{
    public ShipConfig Ship { get; set; } = new();
    public AsteroidsConfig Asteroids { get; set; } = new();
    public DifficultyConfig Difficulty { get; set; } = new();
    public ResourcesConfig Resources { get; set; } = new();
    public XpConfig Xp { get; set; } = new();
    public CrtSettings Crt { get; set; } = new();
    public WeaponsConfig Weapons { get; set; } = new();
    public PassivesConfig Passives { get; set; } = new();
    public LevelUpConfig LevelUp { get; set; } = new();
    public AudioSettings Audio { get; set; } = new();
    public MusicData Music { get; set; } = new();
    public UpgradesConfig Upgrades { get; set; } = new();

    /// <summary>fleet.json: the Mothership tree (GDD 10.3). Its upgrades help every ship.</summary>
    public UpgradesConfig Fleet { get; set; } = new();
    public UpgradesConfig Hold { get; set; } = new();

    /// <summary>paint.json: cosmetics (branches hull, flame, trail); each ship buys its own (<see cref="ShipDef.PaintTree"/>).</summary>
    public UpgradesConfig Paint { get; set; } = new();
    public StarfieldConfig Starfield { get; set; } = new();
    public JuiceConfig Juice { get; set; } = new();
    public BossConfig Boss { get; set; } = new();

    /// <summary>ships.json: every ship in unlock order (the first is the original); each has its <see cref="ShipDef.View"/>.</summary>
    public ShipsConfig Ships { get; set; } = new();

    /// <summary>The ship this config is the view of (the first ship for the loaded config itself).</summary>
    [JsonIgnore]
    public ShipDef CurrentShip { get; private set; } = null!;

    /// <summary>The ship with this id, or the first.</summary>
    public ShipDef FindShip(string? id) => Ships.Ships.Find(s => s.Id == id) ?? Ships.Ships[0];

    public static GameConfig Default => new GameConfig().Resolve();

    /// <summary>Loads from a file reader (file name -> text, or null if missing), so Android can read assets.</summary>
    public static GameConfig Load(Func<string, string?> readFile)
    {
        // Source-generated (no reflection), so it also works trimmed/AOT on Android
        T Read<T>(string name, JsonTypeInfo<T> info)
            where T : new() =>
            readFile(name) is { } text ? JsonSerializer.Deserialize(text, info) ?? new T() : new T();

        var json = ConfigJsonContext.Default;
        return new GameConfig
        {
            Ship = Read("ship.json", json.ShipConfig),
            Asteroids = Read("asteroids.json", json.AsteroidsConfig),
            Difficulty = Read("difficulty.json", json.DifficultyConfig),
            Resources = Read("resources.json", json.ResourcesConfig),
            Xp = Read("xp.json", json.XpConfig),
            Crt = Read("crt.json", json.CrtSettings),
            Weapons = Read("weapons.json", json.WeaponsConfig),
            Passives = Read("passives.json", json.PassivesConfig),
            LevelUp = Read("levelup.json", json.LevelUpConfig),
            Audio = Read("audio.json", json.AudioSettings),
            Music = Read("music.json", json.MusicData),
            Upgrades = Read("upgrades.json", json.UpgradesConfig),
            Fleet = Read("fleet.json", json.UpgradesConfig),
            Hold = Read("hold.json", json.UpgradesConfig),
            Paint = Read("paint.json", json.UpgradesConfig),
            Starfield = Read("starfield.json", json.StarfieldConfig),
            Juice = Read("juice.json", json.JuiceConfig),
            Boss = Read("boss.json", json.BossConfig),
            Ships = ReadShips(readFile),
        }.Resolve();
    }

    // ships.json, with each later ship's own file read into its entry (id and file from the roster)
    private static ShipsConfig ReadShips(Func<string, string?> readFile)
    {
        var json = ConfigJsonContext.Default;
        if (readFile("ships.json") is not { } text)
            return new ShipsConfig();
        var roster = JsonSerializer.Deserialize(text, json.ShipsConfig) ?? new ShipsConfig();
        for (var i = 0; i < roster.Ships.Count; i++)
        {
            var entry = roster.Ships[i];
            if (entry.File.Length == 0)
                continue;
            var shipText = readFile(entry.File) ?? throw new InvalidDataException($"ships.json: ship '{entry.Id}' file '{entry.File}' is missing.");
            var ship = JsonSerializer.Deserialize(shipText, json.ShipDef) ?? new ShipDef();
            ship.Id = entry.Id;
            ship.File = entry.File;
            roster.Ships[i] = ship;
        }
        return roster;
    }

    public static GameConfig LoadDirectory(string directory) =>
        Load(name =>
        {
            var path = Path.Combine(directory, name);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        });

    /// <summary>Links ids to indices and parses colours; throws on bad data so mistakes show at load.</summary>
    public GameConfig Resolve()
    {
        Xp.OrbColorValue = Canvas.ParseHex(Xp.OrbColor);
        if (Starfield.Layers.Count > PocketSpace.Game.Starfield.MaxLayers)
            throw new InvalidDataException($"starfield.json: at most {PocketSpace.Game.Starfield.MaxLayers} layers.");
        foreach (var layer in Starfield.Layers)
            layer.Resolve();
        foreach (var r in Resources.Resources)
            r.ColorValue = Canvas.ParseHex(r.Color);
        if (Asteroids.Types.Count == 0)
            throw new InvalidDataException("asteroids.json: at least one asteroid type is required.");
        foreach (var t in Asteroids.Types)
        {
            t.ResourceIndex = Resources.Resources.FindIndex(r => r.Id == t.Resource);
            if (t.ResourceIndex < 0)
                throw new InvalidDataException($"asteroids.json: type '{t.Id}' uses unknown resource '{t.Resource}'.");
            if (t.Hp.Length != 3 || t.Xp.Length != 3)
                throw new InvalidDataException($"asteroids.json: type '{t.Id}' needs 3 hp and xp values (L, M, S).");
            t.ColorValue = string.IsNullOrEmpty(t.Color)
                ? Resources.Resources[t.ResourceIndex].ColorValue
                : Canvas.ParseHex(t.Color);
            t.Behaviour.ParsedKind = Enum.TryParse<BehaviourKind>(t.Behaviour.Kind, true, out var kind)
                ? kind
                : throw new InvalidDataException($"asteroids.json: type '{t.Id}' has unknown behaviour '{t.Behaviour.Kind}'.");
            t.ParsedStyle = Enum.TryParse<AsteroidStyle>(t.Style, true, out var style)
                ? style
                : throw new InvalidDataException($"asteroids.json: type '{t.Id}' has unknown style '{t.Style}'.");
            t.ParsedFixedSize = string.IsNullOrEmpty(t.FixedSize)
                ? null
                : Enum.TryParse<AsteroidSize>(t.FixedSize, true, out var fixedSize)
                    ? fixedSize
                    : throw new InvalidDataException($"asteroids.json: type '{t.Id}' has unknown fixedSize '{t.FixedSize}'.");
            var bundle = new List<(int, int)>();
            foreach (var (id, amount) in t.Bundle)
            {
                var index = Resources.Resources.FindIndex(r => r.Id == id);
                if (index < 0)
                    throw new InvalidDataException($"asteroids.json: type '{t.Id}' bundle uses unknown resource '{id}'.");
                bundle.Add((index, amount));
            }
            t.BundleValues = bundle.ToArray();
            if (t.Splits < 0 || t.Splits > 6)
                throw new InvalidDataException($"asteroids.json: type '{t.Id}' splits must be 0..6.");
        }
        Difficulty.Combat.Validate();
        if (Difficulty.BudgetLevelCap < 1 || Difficulty.SpawnClearance < 0 || Difficulty.RoundSeconds <= 0 || LevelUp.EvolutionTime < 0)
            throw new InvalidDataException("Invalid sector duration, spawn settings or evolution time.");
        if (Difficulty.Wormholes.Count == 0)
            throw new InvalidDataException("difficulty.json: at least one wormhole is required.");
        foreach (var w in Difficulty.Wormholes)
        {
            w.ColorValue = Canvas.ParseHex(w.Color);
            w.Size = Math.Clamp(w.Size, 4f, 32f);
            if (w.Stages < 1 || w.SpeedMul <= 0f || w.BudgetMul < 0f || w.RareWeightMul < 0f || w.SwarmMul < 0f)
                throw new InvalidDataException($"difficulty.json: wormhole '{w.Id}' has a negative or zero multiplier.");
        }
        Ship.Resolve("ship.json");
        ResolveLoadout();
        ResolveUpgrades(Upgrades, "upgrades.json");
        ResolveMastery(Upgrades, "upgrades.json");
        ResolveUpgrades(Fleet, "fleet.json");
        ResolveUpgrades(Hold, "hold.json");
        Fleet.Facility = Hold.Find(Facilities.Hangar);
        ResolvePaint();
        Boss.Resolve(this);
        ResolveShips();
        return this;
    }

    private static void ParseEffects(string file, string id, IEnumerable<EffectDef> effects)
    {
        foreach (var e in effects)
        {
            e.ParsedStat = Enum.TryParse<Stat>(e.Stat, true, out var stat)
                ? stat
                : throw new InvalidDataException($"{file}: '{id}' uses unknown stat '{e.Stat}'.");
            e.ParsedOp = Enum.TryParse<StatOp>(e.Op, true, out var op)
                ? op
                : throw new InvalidDataException($"{file}: '{id}' uses unknown op '{e.Op}'.");
        }
    }

    // The tree's masteries as a tree of their own, with its branches, opening when the tree is complete
    private void ResolveMastery(UpgradesConfig tree, string file)
    {
        tree.Mastery = null;
        if (tree.Masteries.Count == 0)
            return;
        foreach (var m in tree.Masteries)
            if (!tree.Branches.Exists(b => b.Id == m.Branch))
                throw new InvalidDataException($"{file}: mastery '{m.Id}' names unknown branch '{m.Branch}'.");
        if (tree.MasteryGrowth < 1f)
            throw new InvalidDataException($"{file}: masteryGrowth must be >= 1.");
        var mastery = new UpgradesConfig
        {
            CostGrowth = tree.MasteryGrowth,
            CostScale = 1, // mastery has a shared price curve so even rank 15 fits the expanded base
            HoldSeconds = tree.HoldSeconds,
            Branches = tree.Branches.Select(b => new BranchDef { Id = b.Id, Name = b.Name, Color = b.Color }).ToList(),
            Upgrades = tree.Masteries,
            RequiresMaxed = tree,
            Facility = Hold.Find(Facilities.Academy),
        };
        ResolveUpgrades(mastery, file);
        tree.Mastery = mastery;
    }

    /// <summary>Paint slots (paint.json branch ids).</summary>
    public static readonly string[] PaintSlots = ["hull", "flame", "trail"];

    private void ResolvePaint()
    {
        ResolveUpgrades(Paint, "paint.json");
        foreach (var p in Paint.Upgrades)
        {
            if (!PaintSlots.Contains(p.Branch))
                throw new InvalidDataException($"paint.json: '{p.Id}' is in branch '{p.Branch}'; use hull, flame or trail.");
            if (p.Color.Length == 0 || p.MaxLevel != 1 || p.Effects.Count > 0 || p.FirstLevel.Count > 0 || p.Prereq.Length > 0)
                throw new InvalidDataException($"paint.json: '{p.Id}' needs a color, maxLevel 1, and no effects or prereq.");
            p.ColorValue = Canvas.ParseHex(p.Color);
        }
    }

    // A ship's own paint shop: paint.json with its ids prefixed by the ship's ("hauler.pnGold")
    private UpgradesConfig PaintFor(ShipDef ship)
    {
        var tree = new UpgradesConfig
        {
            CostGrowth = Paint.CostGrowth,
            CostScale = Paint.CostScale,
            HoldSeconds = Paint.HoldSeconds,
            Facility = Hold.Find(Facilities.Livery),
        };
        foreach (var b in Paint.Branches)
        {
            var branch = new BranchDef { Id = b.Id, Name = b.Name, Color = b.Color, ColorValue = b.ColorValue };
            foreach (var node in b.Nodes)
            {
                var copy = node.CopyAs($"{ship.Id}.{node.Id}");
                branch.Nodes.Add(copy);
                tree.Upgrades.Add(copy);
            }
            tree.Branches.Add(branch);
        }
        return tree;
    }

    private void ResolveUpgrades(UpgradesConfig tree, string file)
    {
        foreach (var u in tree.Upgrades)
            if (!tree.Branches.Exists(b => b.Id == u.Branch))
                tree.Branches.Add(new BranchDef { Id = u.Branch, Name = u.Branch.ToUpperInvariant() });
        for (var b = 0; b < tree.Branches.Count; b++)
        {
            var branch = tree.Branches[b];
            branch.ColorValue = Canvas.ParseHex(branch.Color);
            branch.Nodes.Clear();
            foreach (var u in tree.Upgrades)
                if (u.Branch == branch.Id)
                {
                    u.BranchIndex = b;
                    u.Row = branch.Nodes.Count;
                    branch.Nodes.Add(u);
                }
        }
        tree.Branches.RemoveAll(b => b.Nodes.Count == 0);
        for (var b = 0; b < tree.Branches.Count; b++)
            foreach (var u in tree.Branches[b].Nodes)
                u.BranchIndex = b;
        foreach (var u in tree.Upgrades)
        {
            if (u.MaxLevel < 1)
                throw new InvalidDataException($"{file}: '{u.Id}' needs maxLevel >= 1.");
            if (tree.Upgrades.Count(o => o.Id == u.Id) > 1)
                throw new InvalidDataException($"{file}: duplicate id '{u.Id}'.");
            if (u.Prereq.Length > 0 && (tree.Find(u.Prereq) == null || u.Prereq == u.Id))
                throw new InvalidDataException($"{file}: '{u.Id}' has unknown prereq '{u.Prereq}'.");
            ParseEffects(file, u.Id, u.Effects.Concat(u.FirstLevel));
            u.BaseCost = new int[Resources.Resources.Count];
            foreach (var (id, amount) in u.Cost)
            {
                var index = Resources.Resources.FindIndex(r => r.Id == id);
                if (index < 0)
                    throw new InvalidDataException($"{file}: '{u.Id}' costs unknown resource '{id}'.");
                u.BaseCost[index] = amount;
            }
        }
    }

    public WeaponDef? FindWeapon(string id) => Weapons.Weapons.Find(w => w.Id == id);

    public PassiveDef? FindPassive(string id) => Passives.Passives.Find(p => p.Id == id);

    public ModDef? FindMod(string id) => Weapons.Mods.Find(m => m.Id == id);

    private void ResolveLoadout()
    {
        if (Weapons.Weapons.Count == 0)
            Weapons.Weapons.Add(DefaultBlaster());
        foreach (var w in Weapons.Weapons)
            ResolveWeapon("weapons.json", w);
        foreach (var m in Weapons.Mods)
        {
            m.ColorValue = Canvas.ParseHex(m.Color);
            m.ParsedEffect = Enum.TryParse<ModKind>(m.Effect, true, out var effect)
                ? effect
                : throw new InvalidDataException($"weapons.json: mod '{m.Id}' has unknown effect '{m.Effect}'.");
            if (m.Levels.Count == 0)
                throw new InvalidDataException($"weapons.json: mod '{m.Id}' needs at least one level.");
            var ms = new ModStats[m.Levels.Count];
            var prev = new ModStats();
            for (var i = 0; i < ms.Length; i++)
                prev = ms[i] = ModStats.Apply(prev, m.Levels[i]);
            m.Stats = ms;
        }
        foreach (var w in Weapons.Weapons)
        {
            if (w.Evolution is { } evo)
                CheckEvolution("weapons.json", w, evo, FindWeapon, FindPassive);
            if (w.AlternateEvolution is { } alternate)
            {
                CheckEvolution("weapons.json", w, alternate, FindWeapon, FindPassive);
                if (w.Evolution is not { Branches.Count: > 0 } first || alternate.Branches.Count == 0 ||
                    first.Branches.Intersect(alternate.Branches).Any())
                    throw new InvalidDataException($"weapons.json: '{w.Id}' evolutions need distinct paths.");
            }
        }
        foreach (var p in Passives.Passives)
            ResolvePassive("passives.json", p);
        foreach (var f in LevelUp.Fallbacks)
        {
            f.ColorValue = Canvas.ParseHex(f.Color);
            foreach (var id in f.Ore.Keys)
                if (!Resources.Resources.Exists(r => r.Id == id))
                    throw new InvalidDataException($"levelup.json: fallback '{f.Id}' uses unknown resource '{id}'.");
        }
        if (FindWeapon(LevelUp.StartingWeapon) == null)
            throw new InvalidDataException($"levelup.json: unknown startingWeapon '{LevelUp.StartingWeapon}'.");
    }

    private static void ResolveWeapon(string file, WeaponDef w)
    {
        w.ColorValue = Canvas.ParseHex(w.Color);
        w.ParsedKind = Enum.TryParse<WeaponKind>(w.Kind, true, out var kind)
            ? kind
            : throw new InvalidDataException($"{file}: '{w.Id}' has unknown kind '{w.Kind}'.");
        if (w.Levels.Count == 0)
            throw new InvalidDataException($"{file}: '{w.Id}' needs at least one level.");
        var stats = new WeaponStats[w.Levels.Count];
        var previous = new WeaponStats();
        for (var i = 0; i < stats.Length; i++)
            previous = stats[i] = WeaponStats.Apply(previous, w.Levels[i]);
        w.Stats = stats;
        if (w.Branches.Count is not (0 or 2))
            throw new InvalidDataException($"{file}: '{w.Id}' needs exactly two branches (or none).");
        foreach (var b in w.Branches)
        {
            if (b.Levels.Count == 0 || b.Levels.Count != w.Branches[0].Levels.Count)
                throw new InvalidDataException($"{file}: '{w.Id}' branches need the same number of levels (>= 1).");
            var all = new WeaponStats[stats.Length + b.Levels.Count];
            Array.Copy(stats, all, stats.Length);
            var prev = stats[^1];
            for (var i = 0; i < b.Levels.Count; i++)
                prev = all[stats.Length + i] = WeaponStats.Apply(prev, b.Levels[i]);
            b.Stats = all;
        }
    }

    private static void CheckEvolution(string file, WeaponDef w, EvolutionDef evo, Func<string, WeaponDef?> findWeapon, Func<string, PassiveDef?> findPassive)
    {
        if (findWeapon(evo.Result) is not { EvolutionOnly: true })
            throw new InvalidDataException(
                $"{file}: '{w.Id}' evolves into '{evo.Result}', which must exist with evolutionOnly: true.");
        if (findPassive(evo.RequiresPassive) == null)
            throw new InvalidDataException($"{file}: '{w.Id}' evolution needs unknown passive '{evo.RequiresPassive}'.");
        foreach (var b in evo.Branches)
            if (w.FindBranch(b) < 0)
                throw new InvalidDataException($"{file}: '{w.Id}' evolution accepts unknown branch '{b}'.");
    }

    private static void ResolvePassive(string file, PassiveDef p)
    {
        p.ColorValue = Canvas.ParseHex(p.Color);
        if (p.MaxLevel < 1)
            throw new InvalidDataException($"{file}: '{p.Id}' needs maxLevel >= 1.");
        ParseEffects(file, p.Id, p.Effects.Concat(p.FirstLevel));
    }

    /// <summary>A shallow copy; the caller swaps what flying a ship changes.</summary>
    private GameConfig ShallowCopy() => (GameConfig)MemberwiseClone();

    // Resolves every ship's handling, pools and tree into its view; the first ship's view is this config itself
    private void ResolveShips()
    {
        if (Ships.Ships.Count == 0)
            Ships.Ships.Add(new ShipDef { Id = "pocket", Name = "POCKET" });
        var weaponIds = new HashSet<string>(Weapons.Weapons.Select(w => w.Id));
        var passiveIds = new HashSet<string>(Passives.Passives.Select(p => p.Id));
        var nodeIds = new HashSet<string>();
        void AddNodes(string file, UpgradesConfig? tree)
        {
            if (tree == null)
                return;
            foreach (var u in tree.Upgrades)
                if (!nodeIds.Add(u.Id))
                    throw new InvalidDataException($"{file}: upgrade id '{u.Id}' is already used by another tree.");
        }
        AddNodes("upgrades.json", Upgrades);
        AddNodes("upgrades.json", Upgrades.Mastery);
        AddNodes("fleet.json", Fleet);
        AddNodes("hold.json", Hold);
        var baseShip = JsonSerializer.SerializeToNode(Ship, ConfigJsonContext.Default.ShipConfig) as JsonObject ?? new JsonObject();
        for (var i = 0; i < Ships.Ships.Count; i++)
        {
            var ship = Ships.Ships[i];
            ship.Index = i;
            if (Ships.Ships.FindIndex(s => s.Id == ship.Id) != i || ship.Id.Length == 0)
                throw new InvalidDataException($"ships.json: ship ids must be unique and not empty ('{ship.Id}').");
            ship.PaintTree = PaintFor(ship);
            if (i == 0)
            {
                // The original: the main data files as they are
                ship.Handling = Ship;
                ship.View = this;
                CurrentShip = ship;
                continue;
            }
            var file = ship.File.Length > 0 ? ship.File : "ships.json";

            // Handling: ship.json with the overrides on top
            var merged = (JsonObject)baseShip.DeepClone();
            if (ship.Ship != null)
                foreach (var (key, value) in ship.Ship)
                {
                    var existing = merged.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
                    if (existing != null)
                        merged.Remove(existing);
                    merged[key] = value?.DeepClone();
                }
            ship.Handling = merged.Deserialize(ConfigJsonContext.Default.ShipConfig) ?? new ShipConfig();
            ship.Handling.Resolve(file);

            // Its own weapons and passives (ids unique across every ship, so snapshots and saves can name them)
            foreach (var w in ship.Weapons)
            {
                if (!weaponIds.Add(w.Id))
                    throw new InvalidDataException($"{file}: weapon id '{w.Id}' is already used.");
                ResolveWeapon(file, w);
            }
            foreach (var p in ship.Passives)
            {
                if (!passiveIds.Add(p.Id))
                    throw new InvalidDataException($"{file}: passive id '{p.Id}' is already used.");
                ResolvePassive(file, p);
            }

            // Pools: shared ones by id, then its own
            var passives = new List<PassiveDef>();
            foreach (var id in ship.Shared.Passives)
                passives.Add(FindPassive(id)?.ForShip(ship.Handling) ?? throw new InvalidDataException($"{file}: unknown shared passive '{id}'."));
            passives.AddRange(ship.Passives);
            PassiveDef? FindIn(string id) => passives.Find(p => p.Id == id);
            WeaponDef? FindAny(string id) => ship.Weapons.Find(w => w.Id == id) ?? FindWeapon(id);

            var weapons = new List<WeaponDef>();
            foreach (var id in ship.Shared.Weapons)
                weapons.Add(FindWeapon(id) is { EvolutionOnly: false } shared
                    ? shared
                    : throw new InvalidDataException($"{file}: unknown shared weapon '{id}' (evolution results come with their weapon)."));
            weapons.AddRange(ship.Weapons.Where(w => !w.EvolutionOnly));
            foreach (var id in ship.Evolutions.Keys)
                if (!weapons.Exists(w => w.Id == id))
                    throw new InvalidDataException($"{file}: evolution for '{id}', which the ship doesn't have.");
            for (var w = 0; w < weapons.Count; w++)
            {
                var def = weapons[w];
                var overridden = ship.Evolutions.TryGetValue(def.Id, out var evo);
                if (!overridden)
                    evo = def.Evolution is { } shared && FindIn(shared.RequiresPassive) != null ? shared : null; // needs a passive it lacks
                // A hull override replaces all shared recipes. Otherwise filter each by the hull's pool.
                var alternate = !overridden && def.AlternateEvolution is { } alt && FindIn(alt.RequiresPassive) != null ? alt : null;
                void AddResult(EvolutionDef? recipe)
                {
                    if (recipe == null)
                        return;
                    CheckEvolution(file, def, recipe, FindAny, FindIn);
                    var result = FindAny(recipe.Result)!;
                    if (!weapons.Contains(result))
                        weapons.Add(result);
                }
                AddResult(evo);
                AddResult(alternate);
                if (!ReferenceEquals(evo, def.Evolution) || !ReferenceEquals(alternate, def.AlternateEvolution))
                    weapons[w] = def.WithEvolution(evo, alternate);
            }
            foreach (var w in ship.Weapons)
                if (w.EvolutionOnly && !weapons.Contains(w))
                    throw new InvalidDataException($"{file}: '{w.Id}' is evolutionOnly but no weapon evolves into it.");

            var starting = ship.StartingWeapon.Length > 0 ? ship.StartingWeapon : LevelUp.StartingWeapon;
            if (weapons.Find(w => w.Id == starting) is not { EvolutionOnly: false })
                throw new InvalidDataException($"{file}: startingWeapon '{starting}' isn't one of the ship's weapons.");

            // Workshop tree (node ids unique across every tree: save.json keeps one list of levels)
            var tree = Upgrades;
            if (ship.Upgrades is { } own)
            {
                ResolveUpgrades(own, file);
                ResolveMastery(own, file);
                AddNodes(file, own);
                AddNodes(file, own.Mastery);
                tree = own;
            }

            var view = ShallowCopy();
            view.Ship = ship.Handling;
            view.Weapons = new WeaponsConfig { Weapons = weapons, Mods = Weapons.Mods };
            view.Passives = new PassivesConfig { Passives = passives };
            view.Upgrades = tree;
            view.LevelUp = LevelUp.WithStartingWeapon(starting);
            view.CurrentShip = ship;
            ship.View = view;
        }
    }

    private static WeaponDef DefaultBlaster() =>
        new()
        {
            Id = "blaster",
            Name = "PULSE BLASTER",
            Kind = "blaster",
            Levels =
            [
                new()
                {
                    Cooldown = 0.16f,
                    Damage = 1,
                    Count = 1,
                    Speed = 330,
                    Life = 0.85f,
                    MaxActive = 5,
                },
            ],
        };
}

[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true
)]
[JsonSerializable(typeof(ShipConfig))]
[JsonSerializable(typeof(AsteroidsConfig))]
[JsonSerializable(typeof(DifficultyConfig))]
[JsonSerializable(typeof(ResourcesConfig))]
[JsonSerializable(typeof(XpConfig))]
[JsonSerializable(typeof(CrtSettings))]
[JsonSerializable(typeof(WeaponsConfig))]
[JsonSerializable(typeof(PassivesConfig))]
[JsonSerializable(typeof(LevelUpConfig))]
[JsonSerializable(typeof(AudioSettings))]
[JsonSerializable(typeof(MusicData))]
[JsonSerializable(typeof(UpgradesConfig))]
[JsonSerializable(typeof(StarfieldConfig))]
[JsonSerializable(typeof(JuiceConfig))]
[JsonSerializable(typeof(BossConfig))]
[JsonSerializable(typeof(ShipsConfig))]
[JsonSerializable(typeof(ShipDef))]
internal sealed partial class ConfigJsonContext : JsonSerializerContext;
