using System.Numerics;
using System.Text.Json.Nodes;

namespace PocketSpace.Game;

// A fitting occupies one or more of the rack's sockets. Keep the occupied
// sockets together so selecting any of them removes precisely that copy.
public sealed record ModuleFitting(ModuleRoll Item, int Mask)
{
    public int FirstSlot => BitOperations.TrailingZeroCount((uint)Mask);
}

public sealed class ModuleInventory
{
    private readonly List<ModuleRoll> _spares = [];
    private readonly Dictionary<string, List<ModuleFitting>> _racks = new();

    public IReadOnlyList<ModuleRoll> Spares => _spares;
    public int HoldSlots { get; internal set; } = 1;
    public IReadOnlyList<ModuleFitting> Fitted(string target) =>
        _racks.TryGetValue(target, out var rack) ? rack : [];
    public int Spare(string id) => _spares.Count(m => m.Id == id);
    public int Installed(string target, string id) => Fitted(target).Count(f => f.Item.Id == id);
    public int Used(string target) => Fitted(target).Sum(f => f.Item.Definition.Slots);
    public ModuleFitting? At(string target, int slot) => (uint)slot < Capacity(target)
        ? Fitted(target).FirstOrDefault(f => (f.Mask & (1 << slot)) != 0) : null;

    internal IEnumerable<ModuleRoll> Active(string ship) =>
        Fitted(ship).Concat(Fitted(Modules.Hold)).Select(f => f.Item);

    private static int Compare(ModuleRoll a, ModuleRoll b)
    {
        int tier = b.Rarity.CompareTo(a.Rarity);
        if (tier != 0)
            return tier;
        int type = string.CompareOrdinal(a.Id, b.Id);
        return type != 0 ? type : b.Amount.CompareTo(a.Amount);
    }

    internal int Collect(ModuleRoll item)
    {
        int index = _spares.BinarySearch(item, Comparer<ModuleRoll>.Create(Compare));
        if (index < 0)
            index = ~index;
        _spares.Insert(index, item);
        return index;
    }

    internal void Lose(string ship) => _racks.Remove(ship);

    internal bool CanFit(string target, ModuleDef def) =>
        def.ForHold == (target == Modules.Hold) &&
        (!def.Unique || Installed(target, def.Id) == 0) &&
        Used(target) + def.Slots <= Capacity(target);

    private int Capacity(string target) => target == Modules.Hold ? HoldSlots : Modules.ShipSlots(target);

    internal ModuleFitting? Fit(string target, int index, int slot)
    {
        if ((uint)index >= _spares.Count || slot < -1 || slot >= Capacity(target) ||
            !Install(target, _spares[index], slot == -1 ? 0 : 1 << slot))
            return null;
        _spares.RemoveAt(index);
        return _racks[target][^1];
    }

    internal int Remove(string target, ModuleFitting part)
    {
        if (!_racks.TryGetValue(target, out var rack) || !rack.Remove(part))
            return -1;
        return Collect(part.Item);
    }

    // Restore legacy saves and historical simulation profiles at their original values.
    public bool RestoreFitted(string target, string id) =>
        Modules.Find(id) is { } def && RestoreFitted(target, def.Legacy);

    public bool RestoreFitted(string target, ModuleRoll item) => item.Valid() && Install(target, item, 0);

    private bool Install(string target, ModuleRoll item, int mask)
    {
        var def = item.Definition;
        if (!CanFit(target, def) || mask < 0 || mask >= 1 << Capacity(target) ||
            Fitted(target).Any(f => (mask & f.Mask) != 0))
            return false;
        int needed = def.Slots - BitOperations.PopCount((uint)mask);
        if (needed < 0)
            return false;
        for (int i = 0; needed > 0; i++)
        {
            if ((mask & (1 << i)) != 0 || At(target, i) != null)
                continue;
            mask |= 1 << i;
            needed--;
        }
        if (!_racks.TryGetValue(target, out var rack))
            _racks[target] = rack = [];
        rack.Add(new(item, mask));
        return true;
    }

    internal JsonObject Write()
    {
        var spares = new JsonArray();
        foreach (var item in _spares)
            spares.Add((JsonNode)WriteItem(item));
        var racks = new JsonObject();
        foreach (var (target, fitted) in _racks)
        {
            var row = new JsonArray();
            foreach (var part in fitted)
            {
                var node = WriteItem(part.Item);
                node["mask"] = part.Mask;
                row.Add((JsonNode)node);
            }
            racks[target] = row;
        }
        return new JsonObject { ["spares"] = spares, ["racks"] = racks };
    }

    private static JsonObject WriteItem(ModuleRoll item) => new()
    {
        ["id"] = item.Id, ["rarity"] = (int)item.Rarity, ["amount"] = item.Amount
    };

    private static ModuleRoll? ReadItem(JsonObject node)
    {
        if (node["id"] is not JsonValue id || !id.TryGetValue<string>(out var key) ||
            node["rarity"] is not JsonValue tier || !tier.TryGetValue<int>(out var rarity) ||
            node["amount"] is not JsonValue value || !value.TryGetValue<int>(out var amount))
            return null;
        var roll = new ModuleRoll(key, (ModuleRarity)rarity, amount);
        return roll.Valid() ? roll : null;
    }

    internal static ModuleInventory Read(JsonObject? source, GameConfig config)
    {
        // Read the previous rack before reconciling its occupied slots with built facilities.
        var inventory = new ModuleInventory { HoldSlots = Modules.HoldSlots };
        if (source?["spares"] is JsonArray copies)
        {
            foreach (var node in copies.OfType<JsonObject>())
                if (ReadItem(node) is { } item)
                    inventory._spares.Add(item);
        }
        else if (source?["spares"] is JsonObject spares)
        {
            foreach (var (id, value) in spares)
                if (Modules.Find(id) is { } def && value is JsonValue v && v.TryGetValue<int>(out var count))
                    inventory._spares.AddRange(Enumerable.Repeat(def.Legacy, Math.Clamp(count, 0, 1000000)));
        }
        inventory._spares.Sort(Compare);
        if (source?["racks"] is JsonObject racks)
            foreach (var (target, row) in racks)
            {
                if (row is not JsonArray parts || (target != Modules.Hold && !config.Ships.Ships.Any(s => s.Id == target)))
                    continue;
                foreach (var part in parts)
                {
                    if (part is JsonValue v && v.TryGetValue<string>(out var id))
                        inventory.RestoreFitted(target, id);
                    else if (part is JsonObject obj && ReadItem(obj) is { } item &&
                        obj["mask"] is JsonValue bits && bits.TryGetValue<int>(out int mask) &&
                        BitOperations.PopCount((uint)mask) == item.Definition.Slots)
                        inventory.Install(target, item, mask);
                }
            }
        return inventory;
    }
}
