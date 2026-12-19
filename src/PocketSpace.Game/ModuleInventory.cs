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
    internal HashSet<string> Discovered { get; } = [];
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
        Discovered.Add(item.Id);
        int index = _spares.BinarySearch(item, Comparer<ModuleRoll>.Create(Compare));
        if (index < 0)
            index = ~index;
        _spares.Insert(index, item);
        return index;
    }

    internal void Lose(string ship) => _racks.Remove(ship);

    // The final ship socket accepts only that hull's specialty. Masks keep old layouts intact.
    private int Available(string target, ModuleDef def)
    {
        if (def.Unique && Installed(target, def.Id) > 0)
            return 0;
        if (def.Id == "drones" && Installed(target == Modules.Hold ? "carrier" : Modules.Hold, def.Id) > 0)
            return 0;
        int allowed;
        if (target == Modules.Hold)
            allowed = def.ForHold ? (1 << HoldSlots) - 1 : 0;
        else
        {
            int special = 1 << Modules.ShipSlots(target);
            allowed = def.ForHold ? 0 : special - 1;
            if (Modules.SpecialtyFits(target, def.Id))
                allowed |= special;
        }
        foreach (var part in Fitted(target))
            allowed &= ~part.Mask;
        return allowed;
    }

    internal bool CanFit(string target, ModuleDef def, int slot = -1)
    {
        int free = Available(target, def);
        return (slot < 0 || (free & (1 << slot)) != 0) && BitOperations.PopCount((uint)free) >= def.Slots;
    }

    private int Capacity(string target) => target == Modules.Hold ? HoldSlots : Modules.ShipSlots(target) + 1;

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
        int free = Available(target, def);
        if ((mask & ~free) != 0 || BitOperations.PopCount((uint)free) < def.Slots)
            return false;
        int needed = def.Slots - BitOperations.PopCount((uint)mask);
        if (needed < 0)
            return false;
        int special = 1 << Modules.ShipSlots(target);
        if (target != Modules.Hold && needed > 0 && (free & ~mask & special) != 0)
        {
            mask |= special;
            needed--;
        }
        for (int i = 0; needed > 0; i++)
        {
            if ((free & ~mask & (1 << i)) == 0)
                continue;
            mask |= 1 << i;
            needed--;
        }
        if (!_racks.TryGetValue(target, out var rack))
            _racks[target] = rack = [];
        rack.Add(new(item, mask));
        Discovered.Add(item.Id);
        return true;
    }

    internal void Scrap(int index) => _spares.RemoveAt(index);

    private (string, ModuleRarity, bool) FusionKey(int i) => (_spares[i].Id, _spares[i].Rarity, _spares[i].Corrupted);

    internal ILookup<(string, ModuleRarity, bool), int> FusionGroups() =>
        Enumerable.Range(0, _spares.Count).Reverse().ToLookup(FusionKey);

    internal int[] FusionInputs(int index, ILookup<(string, ModuleRarity, bool), int> groups)
    {
        if ((uint)index >= _spares.Count || _spares[index].Rarity == ModuleRarity.Legendary)
            return [];
        // Spares are sorted strongest first, so the reversed lookup spends the weakest partners.
        return groups[FusionKey(index)].Where(i => i != index).Take(2).Prepend(index).ToArray();
    }

    internal ModuleRoll? Fuse(int index)
    {
        var inputs = FusionInputs(index, FusionGroups());
        if (inputs.Length != 3)
            return null;
        var item = _spares[index];
        var tier = item.Rarity + 1;
        var (min, max) = item.Definition.Range(tier);
        var (low, high) = item.Definition.Range(item.Rarity);
        float quality = inputs.Average(i => Math.Clamp((_spares[i].Amount - low) / (float)Math.Max(1, high - low), 0, 1));
        var result = item with { Rarity = tier, Amount = min + (int)MathF.Round((max - min) * quality) };
        foreach (int i in inputs.OrderDescending())
            _spares.RemoveAt(i);
        Collect(result);
        return result;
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

    internal static JsonObject WriteItem(ModuleRoll item) => new()
    {
        ["id"] = item.Id, ["rarity"] = (int)item.Rarity, ["amount"] = item.Amount, ["corrupted"] = item.Corrupted
    };

    internal static ModuleRoll? ReadItem(JsonObject node)
    {
        if (node["id"] is not JsonValue id || !id.TryGetValue<string>(out var key) ||
            node["rarity"] is not JsonValue tier || !tier.TryGetValue<int>(out var rarity) ||
            node["amount"] is not JsonValue value || !value.TryGetValue<int>(out var amount))
            return null;
        var roll = new ModuleRoll(key, (ModuleRarity)rarity, amount, node["corrupted"] is JsonValue c && c.TryGetValue<bool>(out var bad) && bad);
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
        inventory.Discovered.UnionWith(inventory._spares.Select(m => m.Id));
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
