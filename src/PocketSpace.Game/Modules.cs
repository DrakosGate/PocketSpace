using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace PocketSpace.Game;

public enum ModuleRarity { Common, Uncommon, Rare, Epic, Legendary }

// Amounts are whole points, percentage points or hundredths of a second. Keep the old amount
// separately so pre-roll saves keep their exact effects, including the three fixed bonuses.
public sealed record ModuleDef(string Id, string Name, ModuleRarity Rarity, int Slots, bool ForHold,
    bool Unique, string Source, Stat Stat, int Minimum, int BandSize, int OriginalAmount, Stat? FixedStat = null)
{
    // Barter prices belong to the product, so a lucky find doesn't put it out of reach.
    public int Price => Rarity switch
    {
        ModuleRarity.Common => 36, ModuleRarity.Uncommon => 80, ModuleRarity.Rare => 180,
        ModuleRarity.Epic => 480, _ => 8000
    };

    public ModuleRoll Legacy => new(Id, Rarity, OriginalAmount);
    public ModuleRarity Lowest => Rarity == ModuleRarity.Legendary ? Rarity : ModuleRarity.Common;
    public ModuleRarity Highest => ModuleRarity.Legendary; // Above Epic requires fusion for ordinary types.

    public (int Min, int Max) Range(ModuleRarity tier)
    {
        if (tier < Lowest || tier > Highest)
            throw new ArgumentOutOfRangeException(nameof(tier));
        int min = Minimum + (tier - Lowest) * BandSize;
        if (tier == ModuleRarity.Legendary && Id is "trade" or "box")
            return (100, 100);
        if (tier == ModuleRarity.Legendary && Id == "glass")
            return (250, 250);
        return (min, min + BandSize - 1);
    }

    internal string Number(int value) => Stat switch
    {
        Stat.WarpReduction => $"0.{value:00}s",
        Stat.IronRange => $"{value}px",
        Stat.Hull or Stat.BaseCapacity or Stat.HoldCapacity => value.ToString(),
        _ => $"{value}%"
    };

    public string BenefitRange => Describe($"{Number(Minimum)}-{Number(Range(Highest).Max)}");

    internal string Describe(string amount)
    {
        string Bonus(string name) => amount.Length == 0 ? "" : $"  +{amount} {name}";
        return Id switch
        {
            "bulkhead" => $"+{amount} Hull",
            "vanes" => $"+{amount} Turn Speed",
            Modules.Beacon => $"+1 armed Elite  +{amount} Rare Rocks",
            "shell" => "+1 Armour Plate" + Bonus("Hull"),
            "jaw" => $"+{amount} Fire Rate",
            "focus" => $"+{amount} Damage with 1 Weapon",
            "rapid" => "2x Fire Rate  Half Range" + Bonus("Hull"),
            "bore" => $"+{amount} Projectile Size",
            "evasion" => $"{amount} Dodge vs Rocks and Shots",
            "plating" => $"-{amount} Collision Damage",
            "drones" => $"Iron Drones  {amount} Range",
            "trade" => $"{amount} chance of a better Trader",
            "supply" => $"+{amount} Trader Ore stock",
            "prospector" => $"{amount} Rare Rocks around The Hold",
            "escape" => $"Auto Warp at 25% Hull  -{amount} Time",
            "box" => $"Save 1 fitting  {amount} to save 2",
            "glass" => $"+{amount} Damage  -50% Hull",
            "broadside" => $"Side guns at {amount}  -30% Fire Rate",
            "kinetic" => $"-35% at rest to +{amount} at speed",
            "gravity" => $"Orbit small rocks  +{amount} impact",
            "stand" => $"+{amount} Damage, Rate and Speed",
            "salvage" => $"Repair Plates  -{amount} Iron cost",
            "horizon" => $"+{amount} initial shot damage",
            "diadem" => "+1 Weapon or Support" + Bonus("Damage"),
            "locker" => $"+{amount} storage per Ore",
            "freight" => $"+{amount} Stow per Ore",
            "foundry" or "vein" => $"+{amount} extra Ore chance",
            "relay" => $"-{amount} Warp Time",
            "court" => "+1 Reroll" + Bonus("XP"),
            _ => throw new InvalidOperationException(Id)
        };
    }

    internal ModuleRoll Roll(Random rng)
    {
        int n = rng.Next(100);
        var tier = Rarity switch
        {
            ModuleRarity.Common => Tier(70, 92, 99),
            ModuleRarity.Uncommon => Tier(15, 75, 95),
            ModuleRarity.Rare => Tier(5, 20, 80),
            ModuleRarity.Epic => Tier(1, 5, 30),
            _ => ModuleRarity.Legendary
        };
        var (min, max) = Range(tier);
        return new(Id, tier, rng.Next(min, max + 1));

        ModuleRarity Tier(int common, int uncommon, int rare) => n < common ? ModuleRarity.Common :
            n < uncommon ? ModuleRarity.Uncommon : n < rare ? ModuleRarity.Rare : ModuleRarity.Epic;
    }
}

public sealed record ModuleRoll(string Id, ModuleRarity Rarity, int Amount, bool Corrupted = false)
{
    public override string ToString() => $"{Rarity} {Id} ({Amount})";

    [JsonIgnore]
    public ModuleDef Definition => Modules.Find(Id)!;
    [JsonIgnore]
    public string Source => Definition.Source;
    [JsonIgnore]
    public int Price => Definition.Price;

    internal bool Valid()
    {
        if (Modules.Find(Id) is not { } def || Rarity < def.Lowest || Rarity > def.Highest ||
            Corrupted && !CanCorrupt)
            return false;
        var (min, max) = def.Range(Rarity);
        return Amount >= min && Amount <= max || this == def.Legacy;
    }

    [JsonIgnore]
    public string Benefit => Definition.Describe(Power == 0 ? "" : Definition.Number(Power))
        + (Corrupted ? Id == "bore" ? "  -40% shot speed" : "  -30% Hull" : "");

    internal bool CanCorrupt => Id is "bore" or "jaw" or "focus" or "kinetic";
    internal int Power => !Corrupted ? Amount : Id == "bore" ? Amount + 100 : Amount * 2;

    internal int FocusPenalty => Id == "focus" ? 60 - 5 * (int)Rarity : 0;
    internal int IronDrones => Id == "drones" ? 2 + (int)Rarity : 0;

    internal UpgradeDef Upgrade()
    {
        var def = Definition;
        var result = new UpgradeDef { Id = "module/" + Id, Name = def.Name, Desc = Benefit };
        if (def.FixedStat is { } fixedStat)
            result.Effects.Add(new EffectDef { ParsedStat = fixedStat, ParsedOp = StatOp.Add, Value = 1 });
        if (Id == "rapid")
            result.Effects.Add(new EffectDef { ParsedStat = Stat.RapidCycle, ParsedOp = StatOp.Mul, Value = 2 });
        if (Id == "glass")
            result.Effects.Add(new EffectDef { ParsedStat = Stat.Hull, ParsedOp = StatOp.Mul, Value = 0.5f });
        if (Corrupted)
            result.Effects.Add(new EffectDef { ParsedStat = Id == "bore" ? Stat.ShotSpeed : Stat.Hull,
                ParsedOp = StatOp.Mul, Value = Id == "bore" ? 0.6f : 0.7f });
        if (IronDrones > 0)
            result.Effects.Add(new EffectDef { ParsedStat = Stat.IronDrones, ParsedOp = StatOp.Add, Value = IronDrones });
        var percent = def.Stat is Stat.TurnSpeed or Stat.RareWeight or Stat.FireRate or Stat.Damage or Stat.XpGain
            or Stat.ProjectileSize;
        var scale = percent || def.Stat is Stat.OreYield or Stat.WarpReduction or Stat.Dodge or Stat.CollisionReduction
            or Stat.HubRareChance or Stat.EmergencyWarp or Stat.BlackBox or Stat.Broadside or Stat.Kinetic
            or Stat.Gravity or Stat.LastStand or Stat.SalvageArmour or Stat.Horizon;
        result.Effects.Add(new EffectDef { ParsedStat = def.Stat, ParsedOp = percent ? StatOp.Pct : StatOp.Add,
            Value = scale ? Power / 100f : Power, LossPerExtraWeapon = FocusPenalty });
        return result;
    }
}

// Stable item IDs are saved. Each row has exactly one source. Boss salvage never enters Trader stock.
public static class Modules
{
    public const string Hold = "hold";
    public static int PlateCost(float discount) => Math.Max(1, (int)MathF.Round(20 * (1 - discount)));
    public static int HoldSlots => 1 + Facilities.All.Length;
    public const string Beacon = "distress";
    public static readonly IReadOnlyList<ModuleDef> All = Array.AsReadOnly<ModuleDef>(
    [
        new("bulkhead", "Hull Brace", ModuleRarity.Common, 1, false, false, "Rivet", Stat.Hull, 16, 7, 20),
        new("vanes", "Vector Vanes", ModuleRarity.Uncommon, 1, false, false, "Kite", Stat.TurnSpeed, 5, 4, 10),
        new(Beacon, "Distress Beacon", ModuleRarity.Rare, 2, false, true, "Vesper", Stat.RareWeight, 15, 10, 40),
        new("shell", "Mantle", ModuleRarity.Rare, 1, false, false, "Motherlode", Stat.Hull, 1, 3, 0, Stat.Armor),
        new("jaw", "Twin Feed", ModuleRarity.Epic, 2, false, true, "Splitjaw", Stat.FireRate, 6, 4, 18),
        new("focus", "Focused Fire", ModuleRarity.Rare, 2, false, true, "Motherlode", Stat.Damage, 60, 30, 135),
        new("rapid", "Rapid Cycle", ModuleRarity.Epic, 2, false, true, "Splitjaw", Stat.Hull, 10, 10, 45),
        new("bore", "Wide Bore", ModuleRarity.Rare, 1, false, true, "Splitjaw", Stat.ProjectileSize, 50, 50, 175),
        new("evasion", "Evasion", ModuleRarity.Epic, 1, false, true, "The Crown", Stat.Dodge, 8, 8, 36),
        new("plating", "Impact Plating", ModuleRarity.Rare, 1, false, true, "Motherlode", Stat.CollisionReduction, 20, 15, 60),
        new("escape", "Emergency Warp", ModuleRarity.Rare, 1, false, true, "Splitjaw", Stat.EmergencyWarp, 20, 15, 60),
        new("box", "Black Box", ModuleRarity.Rare, 1, false, true, "Motherlode", Stat.BlackBox, 20, 20, 70),
        new("glass", "Glass Reactor", ModuleRarity.Epic, 2, false, true, "The Crown", Stat.Damage, 100, 37, 235),
        new("broadside", "Broadside", ModuleRarity.Rare, 1, false, true, "Splitjaw", Stat.Broadside, 40, 15, 80),
        new("kinetic", "Kinetic Battery", ModuleRarity.Rare, 1, false, true, "Motherlode", Stat.Kinetic, 60, 35, 150),
        new("gravity", "Graviton Core", ModuleRarity.Epic, 1, false, true, "The Crown", Stat.Gravity, 60, 60, 270),
        new("stand", "Last Stand", ModuleRarity.Rare, 1, false, true, "Splitjaw", Stat.LastStand, 40, 25, 105),
        new("salvage", "Salvage Armour", ModuleRarity.Rare, 1, false, true, "Motherlode", Stat.SalvageArmour, 10, 16, 50, Stat.Armor),
        new("horizon", "Event Horizon", ModuleRarity.Rare, 1, false, true, "Splitjaw", Stat.Horizon, 75, 40, 175),
        new("diadem", "Diadem", ModuleRarity.Legendary, 2, false, true, "The Crown", Stat.Damage, 8, 8, 0, Stat.WeaponSlots),
        new("locker", "Ore Locker", ModuleRarity.Common, 1, true, false, "Rivet", Stat.BaseCapacity, 120, 61, 150),
        new("freight", "Freight Rig", ModuleRarity.Uncommon, 1, true, false, "Kite", Stat.HoldCapacity, 8, 5, 15),
        new("foundry", "Star Forge", ModuleRarity.Legendary, 3, true, true, "Vesper", Stat.OreYield, 16, 9, 20),
        new("vein", "Vein Scanner", ModuleRarity.Rare, 1, true, false, "Motherlode", Stat.OreYield, 1, 2, 5),
        new("drones", "Iron Drones", ModuleRarity.Rare, 1, true, true, "Motherlode", Stat.IronRange, 72, 30, 150),
        new("trade", "Trade Beacon", ModuleRarity.Epic, 1, true, true, "The Crown", Stat.TraderChance, 20, 20, 90),
        new("supply", "Supply Contracts", ModuleRarity.Rare, 1, true, true, "Splitjaw", Stat.TraderStock, 40, 40, 140),
        new("prospector", "Prospector Array", ModuleRarity.Rare, 1, true, true, "The Crown", Stat.HubRareChance, 10, 15, 50),
        new("relay", "Split Relay", ModuleRarity.Epic, 2, true, true, "Splitjaw", Stat.WarpReduction, 15, 10, 50),
        new("court", "Royal Charter", ModuleRarity.Epic, 2, true, true, "The Crown", Stat.XpGain, 2, 3, 0, Stat.Rerolls)
    ]);

    private static readonly Dictionary<string, ModuleDef> ById = All.ToDictionary(m => m.Id);
    public static ModuleDef? Find(string id) => ById.GetValueOrDefault(id);
    public static int ShipSlots(string id) => id switch
    {
        "hauler" or "carrier" => 4,
        "destroyer" or "turret" or "swordfish" => 3,
        _ => 2
    };

    public static string Specialty(string ship) => ship switch
    {
        "hauler" => "Industry", "destroyer" => "Weapons", "carrier" => "Drones",
        "interceptor" => "Flight", "swordfish" => "Impact", "turret" => "Gunnery", _ => "Utility"
    };

    public static bool SpecialtyFits(string ship, string id) => ship switch
    {
        "hauler" => id is "salvage" or "bulkhead" or "plating",
        "destroyer" => id is "broadside" or "bore" or "glass" or "jaw" or "rapid" or "focus",
        "carrier" => id is "drones" or "salvage" or "gravity",
        "interceptor" => id is "vanes" or "kinetic" or "evasion",
        "swordfish" => id is "plating" or "shell" or "kinetic" or "stand",
        "turret" => id is "jaw" or "focus" or "bore" or "horizon" or "broadside",
        _ => id is "escape" or "box" or Beacon
    };

    public static ModuleRoll? Drop(int seed, int stage, bool beaconCleared = false)
    {
        var random = new Random(unchecked(seed ^ (stage + 1) * 0x1f123bb5));
        var drop = Reward(random.Next(1000));
        if (drop == null && beaconCleared)
        {
            // Only reroll a miss. One chance at Diadem, with or without the Beacon.
            var extra = Reward(random.Next(1000));
            if (extra?.Rarity != ModuleRarity.Legendary)
                drop = extra;
        }
        var item = drop?.Roll(random);
        return item is { CanCorrupt: true } && random.Next(6) == 0 ? item with { Corrupted = true } : item;

        ModuleDef? Reward(int roll) => stage switch
        {
            0 when roll < 250 => Find("shell"),
            0 when roll < 400 => Find("vein"),
            0 when roll < 500 => Find("focus"),
            0 when roll < 600 => Find("plating"),
            0 when roll < 700 => Find("drones"),
            0 when roll < 770 => Find("box"),
            0 when roll < 840 => Find("kinetic"),
            0 when roll < 910 => Find("salvage"),
            1 when roll < 180 => Find("jaw"),
            1 when roll < 330 => Find("relay"),
            1 when roll < 430 => Find("rapid"),
            1 when roll < 530 => Find("bore"),
            1 when roll < 630 => Find("supply"),
            1 when roll < 730 => Find("escape"),
            1 when roll < 790 => Find("broadside"),
            1 when roll < 850 => Find("stand"),
            1 when roll < 910 => Find("horizon"),
            2 when roll < 5 => Find("diadem"),
            2 when roll < 305 => Find("court"),
            2 when roll < 455 => Find("evasion"),
            2 when roll < 605 => Find("trade"),
            2 when roll < 705 => Find("prospector"),
            2 when roll < 805 => Find("glass"),
            2 when roll < 905 => Find("gravity"),
            _ => null
        };
    }
}

public sealed class TraderVisit
{
    // Iron, Copper, Silver, Gold, Crystal, Plasma. Value is internal to an offer, never banked.
    public static readonly IReadOnlyList<int> Values = Array.AsReadOnly<int>([1, 2, 3, 4, 6, 8]);
    public string Name { get; }
    public uint Color { get; }
    public int[] Stock { get; }
    public int[] Paid { get; } = new int[6];
    public string Offer { get; }
    public bool Sold { get; private set; }
    public bool Opened { get; internal set; }
    private readonly ModuleRoll _item;
    public ModuleRoll? ForSale => Sold ? null : _item;
    public int VisitSeed { get; }
    private readonly int _chance, _stockBonus;
    private int? _invited;
    internal IReadOnlyList<int> InitialStock { get; }

    private TraderVisit(int seed, int type, int roll, int chance, int stockBonus)
    {
        VisitSeed = seed;
        _chance = chance;
        _stockBonus = stockBonus;
        (Name, Color, Stock, Offer) = type switch
        {
            0 => ("Rivet", Canvas.ParseHex("#f9a55f"), new[] { 96, 25, 12, 6, 3, 1 }, roll < 650 ? "bulkhead" : "locker"),
            1 => ("Kite", Canvas.ParseHex("#58e3d1"), new[] { 64, 42, 24, 10, 5, 2 }, roll < 500 ? "vanes" : "freight"),
            3 => ("Nomad", Canvas.ParseHex("#ffc65e"), new[] { 28, 20, 32, 28, 18, 16 }, roll < 500 ? "vanes" : "distress"),
            _ => ("Vesper", Canvas.ParseHex("#cc9bff"), new[] { 36, 22, 14, 12, 10, 8 }, roll < 2 ? "foundry" : "distress")
        };
        _item = Modules.Find(Offer)!.Roll(new Random(seed ^ 0x639fa273));
        for (int i = 0; i < Stock.Length; i++)
            Stock[i] += (Stock[i] * stockBonus + 99) / 100;
        InitialStock = (int[])Stock.Clone();
    }

    internal static TraderVisit Invited(int seed, int type, int stockBonus) =>
        new(seed, type, new Random(seed).Next(1000), 0, stockBonus) { _invited = type };

    internal static TraderVisit Nomad(int seed, int stockBonus) => new(seed, 3, new Random(seed).Next(1000), 0, stockBonus);

    public static TraderVisit? Roll(int seed, int chance = 0, int stockBonus = 0)
    {
        var rng = new Random(seed);
        var type = rng.Next(5);
        // Preserve the original offer roll, including Vesper's chance of carrying Star Forge.
        if (chance > 0 && new Random(seed ^ 0x41f3297d).Next(100) < chance)
            type = type >= 3 ? 0 : Math.Min(type + 1, 2);
        return type < 3 ? new TraderVisit(seed, type, rng.Next(1000), chance, stockBonus) : null;
    }

    public static long Value(IReadOnlyList<int> amounts)
    {
        long total = 0;
        for (var i = 0; i < Values.Count; i++)
            total += (long)amounts[i] * Values[i];
        return total;
    }

    public long Price(IReadOnlyList<int> take, bool module) =>
        ((Value(take) + (module ? ForSale?.Price ?? 0 : 0)) * 5 + 3) / 4;

    internal bool Trade(Inventory bank, int capacity, int[] give, int[] take, bool module)
    {
        if (bank.Amounts.Length != 6 || give.Length != 6 || take.Length != 6 || module && ForSale == null)
            return false;
        for (int i = 0; i < 6; i++)
            if (give[i] < 0 || give[i] > bank.Amounts[i] || take[i] < 0 || take[i] > Stock[i]
                || (take[i] > 0 && (give[i] > 0 || take[i] > capacity - bank.Amounts[i])))
                return false;
        var price = Price(take, module);
        if (price <= 0 || Value(give) < price)
            return false;
        for (int i = 0; i < 6; i++)
        {
            Paid[i] += give[i];
            Stock[i] -= take[i];
            bank.Amounts[i] += take[i] - give[i];
        }
        if (module)
        {
            bank.Modules.Collect(ForSale!);
            Sold = true;
        }
        return true;
    }

    internal JsonObject Write()
    {
        var stock = new JsonArray();
        var paid = new JsonArray();
        foreach (int n in Stock) stock.Add((JsonNode)JsonValue.Create(n)!);
        foreach (int n in Paid) paid.Add((JsonNode)JsonValue.Create(n)!);
        return new JsonObject { ["seed"] = VisitSeed, ["stock"] = stock, ["paid"] = paid,
            ["chance"] = _chance, ["stockBonus"] = _stockBonus,
            ["nomad"] = Name == "Nomad", ["invited"] = _invited,
            ["opened"] = Opened, ["sold"] = Sold };
    }

    internal static TraderVisit? Read(JsonObject? obj)
    {
        int chance = 0, stockBonus = 0;
        if (obj?["seed"] is not JsonValue s || !s.TryGetValue<int>(out var seed)
            || obj["chance"] is JsonValue c && (!c.TryGetValue(out chance) || chance is < 0 or > 100)
            || obj["stockBonus"] is JsonValue b && (!b.TryGetValue(out stockBonus) || stockBonus < 0 ||
                stockBonus > Modules.Find("supply")!.Range(ModuleRarity.Legendary).Max)
            || (obj["nomad"] is JsonValue flag && flag.TryGetValue<bool>(out bool special) && special
                ? Nomad(seed, stockBonus) : obj["invited"] is JsonValue invited && invited.TryGetValue<int>(out int type) && type is >= 0 and < 3
                    ? Invited(seed, type, stockBonus) : Roll(seed, chance, stockBonus)) is not { } visit
            || obj["stock"] is not JsonArray { Count: 6 } stock || obj["paid"] is not JsonArray { Count: 6 } paid
            || obj["sold"] is not JsonValue sold || !sold.TryGetValue<bool>(out var bought))
            return null;
        for (int i = 0; i < 6; i++)
        {
            if (stock[i] is not JsonValue v || !v.TryGetValue<int>(out var n) || n < 0 || n > visit.Stock[i]
                || paid[i] is not JsonValue p || !p.TryGetValue<int>(out var m) || m < 0)
                return null;
            visit.Stock[i] = n;
            visit.Paid[i] = m;
        }
        visit.Opened = bought || (obj["opened"] is JsonValue opened && opened.TryGetValue<bool>(out var seen) && seen);
        visit.Sold = bought;
        return visit;
    }
}
