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
    public ModuleRarity Highest => Rarity == ModuleRarity.Legendary ? Rarity : ModuleRarity.Epic;

    public (int Min, int Max) Range(ModuleRarity tier)
    {
        if (tier < Lowest || tier > Highest)
            throw new ArgumentOutOfRangeException(nameof(tier));
        int min = Minimum + (tier - Lowest) * BandSize;
        return (min, min + BandSize - 1);
    }

    internal string Number(int value) => Stat switch
    {
        Stat.WarpReduction => $"0.{value:00}s",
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

public sealed record ModuleRoll(string Id, ModuleRarity Rarity, int Amount)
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
        if (Modules.Find(Id) is not { } def || Rarity < def.Lowest || Rarity > def.Highest)
            return false;
        var (min, max) = def.Range(Rarity);
        return Amount >= min && Amount <= max || this == def.Legacy;
    }

    [JsonIgnore]
    public string Benefit => Definition.Describe(Amount == 0 ? "" : Definition.Number(Amount));

    internal UpgradeDef Upgrade()
    {
        var def = Definition;
        var result = new UpgradeDef { Id = "module/" + Id, Name = def.Name, Desc = Benefit };
        if (def.FixedStat is { } fixedStat)
            result.Effects.Add(new EffectDef { ParsedStat = fixedStat, ParsedOp = StatOp.Add, Value = 1 });
        var percent = def.Stat is Stat.TurnSpeed or Stat.RareWeight or Stat.FireRate or Stat.Damage or Stat.XpGain;
        var scale = percent || def.Stat is Stat.OreYield or Stat.WarpReduction;
        result.Effects.Add(new EffectDef { ParsedStat = def.Stat, ParsedOp = percent ? StatOp.Pct : StatOp.Add,
            Value = scale ? Amount / 100f : Amount });
        return result;
    }
}

// Stable item IDs are saved. Each row has exactly one source. Boss salvage never enters Trader stock.
public static class Modules
{
    public const string Hold = "hold";
    public const int HoldSlots = 4;
    public const string Beacon = "distress";
    public static readonly IReadOnlyList<ModuleDef> All = Array.AsReadOnly<ModuleDef>(
    [
        new("bulkhead", "Hull Brace", ModuleRarity.Common, 1, false, false, "Rivet", Stat.Hull, 16, 7, 20),
        new("vanes", "Vector Vanes", ModuleRarity.Uncommon, 1, false, false, "Kite", Stat.TurnSpeed, 5, 4, 10),
        new(Beacon, "Distress Beacon", ModuleRarity.Rare, 2, false, true, "Vesper", Stat.RareWeight, 15, 10, 40),
        new("shell", "Mantle", ModuleRarity.Rare, 1, false, false, "Motherlode", Stat.Hull, 1, 3, 0, Stat.Armor),
        new("jaw", "Twin Feed", ModuleRarity.Epic, 2, false, true, "Splitjaw", Stat.FireRate, 6, 4, 18),
        new("diadem", "Diadem", ModuleRarity.Legendary, 2, false, true, "The Crown", Stat.Damage, 8, 8, 0, Stat.WeaponSlots),
        new("locker", "Ore Locker", ModuleRarity.Common, 1, true, false, "Rivet", Stat.BaseCapacity, 120, 61, 150),
        new("freight", "Freight Rig", ModuleRarity.Uncommon, 1, true, false, "Kite", Stat.HoldCapacity, 8, 5, 15),
        new("foundry", "Star Forge", ModuleRarity.Legendary, 3, true, true, "Vesper", Stat.OreYield, 16, 9, 20),
        new("vein", "Vein Scanner", ModuleRarity.Rare, 1, true, false, "Motherlode", Stat.OreYield, 1, 2, 5),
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
        return drop?.Roll(random);

        ModuleDef? Reward(int roll) => stage switch
        {
            0 when roll < 250 => Find("shell"),
            0 when roll < 400 => Find("vein"),
            1 when roll < 180 => Find("jaw"),
            1 when roll < 330 => Find("relay"),
            2 when roll < 5 => Find("diadem"),
            2 when roll < 305 => Find("court"),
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

    private TraderVisit(int seed, int type, int roll)
    {
        VisitSeed = seed;
        (Name, Color, Stock, Offer) = type switch
        {
            0 => ("Rivet", Canvas.ParseHex("#f9a55f"), new[] { 96, 25, 12, 6, 3, 1 }, roll < 650 ? "bulkhead" : "locker"),
            1 => ("Kite", Canvas.ParseHex("#58e3d1"), new[] { 64, 42, 24, 10, 5, 2 }, roll < 500 ? "vanes" : "freight"),
            _ => ("Vesper", Canvas.ParseHex("#cc9bff"), new[] { 36, 22, 14, 12, 10, 8 }, roll < 2 ? "foundry" : "distress")
        };
        _item = Modules.Find(Offer)!.Roll(new Random(seed ^ 0x639fa273));
    }

    public static TraderVisit? Roll(int seed)
    {
        var rng = new Random(seed);
        var type = rng.Next(5);
        return type < 3 ? new TraderVisit(seed, type, rng.Next(1000)) : null;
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
        foreach (int n in Stock) stock.Add(JsonValue.Create(n));
        foreach (int n in Paid) paid.Add(JsonValue.Create(n));
        return new JsonObject { ["seed"] = VisitSeed, ["stock"] = stock, ["paid"] = paid,
            ["opened"] = Opened, ["sold"] = Sold };
    }

    internal static TraderVisit? Read(JsonObject? obj)
    {
        if (obj?["seed"] is not JsonValue s || !s.TryGetValue<int>(out var seed) || Roll(seed) is not { } visit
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
