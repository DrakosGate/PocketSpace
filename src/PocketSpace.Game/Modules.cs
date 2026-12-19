using System.Text.Json.Nodes;

namespace PocketSpace.Game;

public enum ModuleRarity { Common, Uncommon, Rare, Epic, Legendary }

public sealed record ModuleDef(string Id, string Name, string Benefit, ModuleRarity Rarity, int Slots,
    bool ForHold, bool Unique, string Source, Stat Stat, StatOp Op, float Value)
{
    public int Price => Rarity switch
    {
        ModuleRarity.Common => 36, ModuleRarity.Uncommon => 80, ModuleRarity.Rare => 180,
        ModuleRarity.Epic => 480, _ => 8000
    };

    internal UpgradeDef Upgrade { get; } = new()
    {
        Id = "module/" + Id, Name = Name, Desc = Benefit,
        Effects = [new EffectDef { ParsedStat = Stat, ParsedOp = Op, Value = Value }]
    };
}

// Stable item IDs are saved. Each row has exactly one source. Boss salvage never enters Trader stock.
public static class Modules
{
    public const string Hold = "hold";
    public const int HoldSlots = 4;
    public const string Beacon = "distress";
    public static readonly IReadOnlyList<ModuleDef> All = Array.AsReadOnly<ModuleDef>(
    [
        new("bulkhead", "Hull Brace", "+20 Hull", ModuleRarity.Common, 1, false, false, "Rivet", Stat.Hull, StatOp.Add, 20),
        new("vanes", "Vector Vanes", "+10% Turn Speed", ModuleRarity.Uncommon, 1, false, false, "Kite", Stat.TurnSpeed, StatOp.Pct, 0.1f),
        new(Beacon, "Distress Beacon", "+1 armed Elite. +40% Rare Rocks", ModuleRarity.Rare, 2, false, true, "Vesper", Stat.RareWeight, StatOp.Pct, 0.4f),
        new("shell", "Mantle", "+1 Armour Plate", ModuleRarity.Rare, 1, false, false, "Motherlode", Stat.Armor, StatOp.Add, 1),
        new("jaw", "Twin Feed", "+18% Fire Rate", ModuleRarity.Epic, 2, false, true, "Splitjaw", Stat.FireRate, StatOp.Pct, 0.18f),
        new("diadem", "Diadem", "+1 Weapon slot or +1 Support if all Weapons fit", ModuleRarity.Legendary, 2, false, true, "The Crown", Stat.WeaponSlots, StatOp.Add, 1),
        new("locker", "Ore Locker", "+150 storage per Ore", ModuleRarity.Common, 1, true, false, "Rivet", Stat.BaseCapacity, StatOp.Add, 150),
        new("freight", "Freight Rig", "+15 Stow per Ore", ModuleRarity.Uncommon, 1, true, false, "Kite", Stat.HoldCapacity, StatOp.Add, 15),
        new("foundry", "Star Forge", "+20% extra Ore chance", ModuleRarity.Legendary, 3, true, true, "Vesper", Stat.OreYield, StatOp.Add, 0.2f),
        new("vein", "Vein Scanner", "+5% extra Ore chance", ModuleRarity.Rare, 1, true, false, "Motherlode", Stat.OreYield, StatOp.Add, 0.05f),
        new("relay", "Split Relay", "-0.5s Warp Time", ModuleRarity.Epic, 2, true, true, "Splitjaw", Stat.WarpReduction, StatOp.Add, 0.5f),
        new("court", "Royal Charter", "+1 Reroll per run", ModuleRarity.Epic, 2, true, true, "The Crown", Stat.Rerolls, StatOp.Add, 1)
    ]);

    public static ModuleDef? Find(string id) => All.FirstOrDefault(m => m.Id == id);
    public static int ShipSlots(string id) => id switch
    {
        "hauler" or "carrier" => 4,
        "destroyer" or "turret" or "swordfish" => 3,
        _ => 2
    };

    public static ModuleDef? Drop(int seed, int stage, bool beaconCleared = false)
    {
        var random = new Random(unchecked(seed ^ (stage + 1) * 0x1f123bb5));
        var drop = Reward(random.Next(1000));
        if (drop != null || !beaconCleared)
            return drop;
        // Only reroll a miss. One chance at the Diadem, with or without the Beacon.
        var extra = Reward(random.Next(1000));
        return extra?.Rarity == ModuleRarity.Legendary ? null : extra;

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

public sealed class ModuleInventory
{
    private readonly Dictionary<string, int> _spares = new();
    private readonly Dictionary<string, List<string>> _loadouts = new();

    public int Spare(string id) => _spares.GetValueOrDefault(id);
    public int Installed(string target, string id) => _loadouts.TryGetValue(target, out var fitted)
        ? Count(fitted, id) : 0;

    private static int Count(List<string> fitted, string id)
    {
        int n = 0;
        foreach (var part in fitted)
            if (part == id)
                n++;
        return n;
    }

    public int Used(string target) => _loadouts.TryGetValue(target, out var fitted)
        ? fitted.Sum(id => Modules.Find(id)!.Slots) : 0;
    internal void Collect(ModuleDef m) => _spares[m.Id] = Spare(m.Id) + 1;
    internal void Lose(string ship) => _loadouts.Remove(ship);

    internal bool CanFit(string target, ModuleDef m) => Spare(m.Id) > 0 && Fits(target, m);

    private bool Fits(string target, ModuleDef m) =>
        m.ForHold == (target == Modules.Hold) &&
        (!m.Unique || Installed(target, m.Id) == 0) &&
        Used(target) + m.Slots <= (m.ForHold ? Modules.HoldSlots : Modules.ShipSlots(target));

    internal bool Change(string target, ModuleDef m, bool remove)
    {
        if (remove)
        {
            if (!_loadouts.TryGetValue(target, out var parts) || !parts.Remove(m.Id))
                return false;
            Collect(m);
            return true;
        }
        if (Spare(m.Id) <= 0 || !RestoreFitted(target, m.Id))
            return false;
        _spares[m.Id]--;
        return true;
    }

    /// <summary>Restore a single installed copy from a save or recorded starting loadout.</summary>
    public bool RestoreFitted(string target, string id)
    {
        if (Modules.Find(id) is not { } m || !Fits(target, m))
            return false;
        if (!_loadouts.TryGetValue(target, out var list))
            _loadouts[target] = list = [];
        list.Add(m.Id);
        return true;
    }

    internal JsonObject Write()
    {
        var spares = new JsonObject();
        foreach (var (id, n) in _spares)
            if (n > 0)
                spares[id] = n;
        var racks = new JsonObject();
        foreach (var (target, fitted) in _loadouts)
        {
            var row = new JsonArray();
            foreach (var id in fitted)
                row.Add(JsonValue.Create(id));
            racks[target] = row;
        }
        return new JsonObject { ["spares"] = spares, ["racks"] = racks };
    }

    internal static ModuleInventory Read(JsonObject? source, GameConfig config)
    {
        var inventory = new ModuleInventory();
        if (source?["spares"] is JsonObject spares)
            foreach (var (id, value) in spares)
                if (Modules.Find(id) != null && value is JsonValue v && v.TryGetValue<int>(out var count))
                    inventory._spares[id] = Math.Clamp(count, 0, 1000000);
        if (source?["racks"] is JsonObject racks)
            foreach (var (target, row) in racks)
            {
                if (row is not JsonArray parts || (target != Modules.Hold && !config.Ships.Ships.Any(s => s.Id == target)))
                    continue;
                foreach (var part in parts)
                    if (part is JsonValue v && v.TryGetValue<string>(out var id))
                        inventory.RestoreFitted(target, id);
            }
        return inventory;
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
    public ModuleDef? ForSale => Sold ? null : Modules.Find(Offer);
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
