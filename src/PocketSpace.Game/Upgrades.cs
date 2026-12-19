using System.Text.Json.Serialization;

namespace PocketSpace.Game;

internal static class Facilities
{
    internal const string Exchange = "holdExchange", Hangar = "holdHangar", Lab = "holdLab", Academy = "holdAcademy";
    internal const string Livery = "holdLivery";
    internal const string Yard = "holdYard", Office = "holdOffice", Recovery = "holdRecovery",
        Reactor = "holdReactor", Museum = "holdMuseum";
    internal static bool Interactive(string id) => id is Yard or Office or Recovery or Reactor or Museum;
    internal static readonly string[] All = [Exchange, Hangar, Lab, Academy, Livery];
    internal static int Slots(UpgradeLevels levels) => 1 + All.Count(id => levels[id] > 0);
}

/// <summary>A permanent Workshop node (GDD 10.2, upgrades.json).</summary>
public sealed class UpgradeDef : IEffectSource
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>Shorter name for narrow canvases (falls back to <see cref="Name"/>).</summary>
    public string Short { get; set; } = "";
    public string Branch { get; set; } = "";
    public string Desc { get; set; } = "";
    public int MaxLevel { get; set; } = 1;

    /// <summary>Level-1 cost by resource id; level n costs base * costGrowth^(n-1) * costScale, rounded.</summary>
    public Dictionary<string, int> Cost { get; set; } = new();

    /// <summary>Node that must be owned first (empty = none), at <see cref="PrereqLevel"/> or higher.</summary>
    public string Prereq { get; set; } = "";
    public int PrereqLevel { get; set; } = 1;

    public List<EffectDef> Effects { get; set; } = [];
    public List<EffectDef> FirstLevel { get; set; } = [];

    /// <summary>Paint (paint.json): the colour it paints its slot (the branch: hull, flame or trail).</summary>
    public string Color { get; set; } = "";

    [JsonIgnore]
    public uint ColorValue { get; internal set; }

    [JsonIgnore]
    public int BranchIndex { get; internal set; }

    /// <summary>Position in its branch column (Workshop row).</summary>
    [JsonIgnore]
    public int Row { get; internal set; }

    /// <summary>Level-1 cost indexed like resources.json.</summary>
    [JsonIgnore]
    public int[] BaseCost { get; internal set; } = [];

    /// <summary>A copy under another id (each ship's own paint shop).</summary>
    internal UpgradeDef CopyAs(string id)
    {
        var copy = (UpgradeDef)MemberwiseClone();
        copy.Id = id;
        return copy;
    }
}

public sealed class BranchDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#e8ecf4";

    [JsonIgnore]
    public uint ColorValue { get; internal set; }

    [JsonIgnore]
    public List<UpgradeDef> Nodes { get; } = new();
}

/// <summary>upgrades.json: the permanent upgrade tree (GDD 10.2).</summary>
public sealed class UpgradesConfig
{
    /// <summary>Each level costs this much more than the last (GDD: base * 1.5^(level-1)).</summary>
    public float CostGrowth { get; set; } = 1.5f;

    /// <summary>Global cost multiplier for balance passes.</summary>
    public float CostScale { get; set; } = 1f;

    /// <summary>Seconds to hold the upgrade, Buy button or fire control for one purchase.</summary>
    public float HoldSeconds { get; set; } = 0.6f;

    /// <summary>Cap on cargo kept at death after Emergency Beacon (GDD 9.1: up to 80%).</summary>
    public List<BranchDef> Branches { get; set; } = [];
    public List<UpgradeDef> Upgrades { get; set; } = [];

    /// <summary>
    /// Masteries (GDD 10.3): endless-feeling nodes, one per branch (named by branch id), that open once every node of
    /// this tree is maxed. Each level costs <see cref="MasteryGrowth"/> times the last.
    /// </summary>
    public List<UpgradeDef> Masteries { get; set; } = [];
    public float MasteryGrowth { get; set; } = 1.3f;

    /// <summary>The masteries as a tree of their own (null if there are none).</summary>
    [JsonIgnore]
    public UpgradesConfig? Mastery { get; internal set; }

    /// <summary>Every node of this tree must be maxed before any of these can be bought (masteries).</summary>
    [JsonIgnore]
    public UpgradesConfig? RequiresMaxed { get; internal set; }

    [JsonIgnore]
    public UpgradeDef? Facility { get; internal set; }

    public UpgradeDef? Find(string id) => Upgrades.Find(u => u.Id == id);

    public bool Contains(UpgradeDef def) => Upgrades.Contains(def);

    /// <summary>Every node is at its max level.</summary>
    public bool Complete(UpgradeLevels levels) => Upgrades.TrueForAll(u => levels[u.Id] >= u.MaxLevel);
}

/// <summary>Why a node can or can't be bought right now.</summary>
public enum PurchaseStatus
{
    Ok,
    Maxed,
    Locked,
    TooExpensive,
}

/// <summary>Owned Workshop levels by node id. Unknown ids (e.g. from a newer save) are kept as-is.</summary>
public sealed class UpgradeLevels
{
    private readonly Dictionary<string, int> _levels = new();

    public IReadOnlyDictionary<string, int> All => _levels;

    public int this[string id]
    {
        get => _levels.GetValueOrDefault(id);
        set
        {
            if (value <= 0)
                _levels.Remove(id);
            else
                _levels[id] = value;
        }
    }

    public void Clear() => _levels.Clear();

    /// <summary>Owned upgrades with their defs (for the stat pipeline), clamped to each node's max level.</summary>
    public IEnumerable<(UpgradeDef Def, int Level)> Owned(UpgradesConfig config)
    {
        foreach (var def in config.Upgrades)
            if (this[def.Id] is > 0 and var level)
                yield return (def, Math.Min(level, def.MaxLevel));
    }
}

/// <summary>Costs, prerequisites and the purchase transaction (GDD 10.2).</summary>
public static class UpgradeRules
{
    /// <summary>Cost of reaching <paramref name="level"/> (1-based), indexed like resources.json.</summary>
    public static int[] Cost(UpgradesConfig config, UpgradeDef def, int level)
    {
        var scale = config.CostScale * Math.Pow(config.CostGrowth, Math.Max(0, level - 1));
        var cost = new int[def.BaseCost.Length];
        for (var i = 0; i < cost.Length; i++)
            cost[i] = def.BaseCost[i] <= 0 ? 0 : Math.Max(1, (int)Math.Round(def.BaseCost[i] * scale, MidpointRounding.AwayFromZero));
        return cost;
    }

    /// <summary>Cost of the next level (the level after the one owned).</summary>
    public static int[] NextCost(UpgradesConfig config, UpgradeDef def, UpgradeLevels levels) =>
        Cost(config, def, levels[def.Id] + 1);

    public static bool PrereqMet(UpgradesConfig config, UpgradeDef def, UpgradeLevels levels) =>
        (string.IsNullOrEmpty(def.Prereq) || levels[def.Prereq] >= def.PrereqLevel)
        && (config.Facility == null || levels[config.Facility.Id] > 0)
        && (config.RequiresMaxed == null || config.RequiresMaxed.Complete(levels));

    public static PurchaseStatus Status(UpgradesConfig config, UpgradeDef def, UpgradeLevels levels, int[] bank)
    {
        if (levels[def.Id] >= def.MaxLevel)
            return PurchaseStatus.Maxed;
        if (!PrereqMet(config, def, levels))
            return PurchaseStatus.Locked;
        var cost = NextCost(config, def, levels);
        for (var i = 0; i < cost.Length; i++)
            if (cost[i] > (i < bank.Length ? bank[i] : 0))
                return PurchaseStatus.TooExpensive;
        return PurchaseStatus.Ok;
    }

    /// <summary>Deducts the exact cost and raises the level by one, or changes nothing if it can't be bought.</summary>
    public static PurchaseStatus TryBuy(UpgradesConfig config, UpgradeDef def, UpgradeLevels levels, Inventory bank)
    {
        var status = Status(config, def, levels, bank.Amounts);
        if (status != PurchaseStatus.Ok)
            return status;
        var cost = NextCost(config, def, levels);
        for (var i = 0; i < cost.Length; i++)
            bank.Amounts[i] -= cost[i];
        levels[def.Id] = levels[def.Id] + 1;
        return PurchaseStatus.Ok;
    }

    /// <summary>
    /// How many first-level nodes the bank can buy, cheapest first and respecting prerequisites
    /// (balance check, GDD 15 Phase 5: about 5 after three rounds).
    /// </summary>
    public static (int Count, List<string> Bought) AffordableFirstLevels(UpgradesConfig config, int[] bank)
    {
        var left = (int[])bank.Clone();
        var levels = new UpgradeLevels();
        var bought = new List<string>();
        while (true)
        {
            UpgradeDef? best = null;
            var bestTotal = int.MaxValue;
            foreach (var def in config.Upgrades)
            {
                if (levels[def.Id] > 0 || Status(config, def, levels, left) != PurchaseStatus.Ok)
                    continue;
                var total = Cost(config, def, 1).Sum();
                if (total < bestTotal)
                {
                    best = def;
                    bestTotal = total;
                }
            }
            if (best == null)
                return (bought.Count, bought);
            var cost = Cost(config, best, 1);
            for (var i = 0; i < cost.Length; i++)
                left[i] -= cost[i];
            levels[best.Id] = 1;
            bought.Add(best.Id);
        }
    }
}
