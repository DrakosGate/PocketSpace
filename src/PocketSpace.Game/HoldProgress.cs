using System.Text.Json.Nodes;

namespace PocketSpace.Game;

public enum Contract { None, Copper, Untouched, Hunter }
public enum Experiment { Off, Overrun, Velocity }

/// <summary>Shared across ships. Run progress is kept separately until settlement.</summary>
public sealed class HoldProgress
{
    public TraderSchedule Traders { get; } = new();
    public Contract Contract { get; set; }
    public Experiment Experiment { get; set; }
    public int ContractsWon { get; internal set; }
    public string WreckHull { get; internal set; } = "";
    public List<ModuleRoll> Wreck { get; } = [];
    public HashSet<string> Bosses { get; } = [];
    public Dictionary<string, int> Retired { get; } = [];

    internal JsonObject Write(ModuleInventory inventory)
    {
        var parts = new JsonArray();
        foreach (var item in Wreck)
            parts.Add((JsonNode)ModuleInventory.WriteItem(item));
        var retired = new JsonObject();
        foreach (var (id, count) in Retired)
            retired[id] = count;
        static JsonArray Names(IEnumerable<string> names) =>
            new(names.Order(StringComparer.Ordinal).Select(n => (JsonNode?)JsonValue.Create(n)).ToArray());
        return new JsonObject
        {
            ["contract"] = (int)Contract, ["experiment"] = (int)Experiment, ["completed"] = ContractsWon,
            ["traders"] = Traders.Write(),
            ["wreckHull"] = WreckHull, ["wreck"] = parts, ["retired"] = retired,
            ["bosses"] = Names(Bosses), ["discovered"] = Names(inventory.Discovered)
        };
    }

    internal void Load(JsonObject? data, Inventory bank, GameConfig config)
    {
        if (data == null)
        {
            foreach (string id in bank.LostHulls)
                Retired[id] = 1;
            // Old saves counted cores together. Only a boss-exclusive drop identifies its source.
            foreach (string id in bank.Modules.Discovered)
                switch (Modules.Find(id)?.Source)
                {
                    case "Motherlode": Bosses.Add(config.Boss.Name); break;
                    case "Splitjaw": Bosses.Add("SPLITJAW"); break;
                    case "The Crown": Bosses.Add("THE CROWN"); break;
                }
            return;
        }
        static int Number(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out int i) && i > 0 ? i : 0;
        static string Name(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var id) ? id : "";
        var contract = (Contract)Number(data["contract"]);
        var experiment = (Experiment)Number(data["experiment"]);
        Contract = Enum.IsDefined(contract) ? contract : Contract.None;
        Experiment = Enum.IsDefined(experiment) ? experiment : Experiment.Off;
        Traders.Load(data["traders"] as JsonObject, config.Difficulty.TraderRotationSeconds);
        ContractsWon = Number(data["completed"]);
        foreach (var ship in config.Ships.Ships)
        {
            if (data["retired"] is JsonObject retired && Number(retired[ship.Id]) is var count && count > 0)
                Retired[ship.Id] = count;
            if (Name(data["wreckHull"]) == ship.Id && data["wreck"] is JsonArray parts)
            {
                WreckHull = ship.Id;
                foreach (var node in parts.OfType<JsonObject>().Take(Modules.ShipSlots(ship.Id) + 1))
                    if (ModuleInventory.ReadItem(node) is { } roll)
                        Wreck.Add(roll);
            }
        }
        if (data["bosses"] is JsonArray bosses)
            foreach (var n in bosses)
                if (Name(n) is var name && (name == config.Boss.Name || name is "SPLITJAW" or "THE CROWN"))
                    Bosses.Add(name);
        if (data["discovered"] is JsonArray found)
            foreach (var n in found)
                if (Modules.Find(Name(n)) is { } def)
                    bank.Modules.Discovered.Add(def.Id);
    }
}
