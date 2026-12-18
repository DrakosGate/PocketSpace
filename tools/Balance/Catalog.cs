using PocketSpace.Game;

// Use each hull's resolved view, so a new item appears in coverage even before its first logged offer.
internal static class Catalog
{
    internal sealed record Item(string Id, string Kind, string Name, string Weapon, string Family, List<string> Hulls);

    public static IEnumerable<Item> Items(GameConfig root)
    {
        var items = new Dictionary<string, Item>();
        foreach (var hull in root.Ships.Ships)
        {
            var view = hull.View;
            void Add(string id, string kind, string name, string weapon = "", string family = "")
            {
                if (!items.TryGetValue(id, out var entry))
                    items[id] = entry = new(id, kind, name, weapon, family, []);
                if (entry.Name != name || entry.Kind != kind || entry.Weapon != weapon || entry.Family != family)
                    throw new InvalidDataException($"Conflicting catalogue entry {id}");
                entry.Hulls.Add(hull.Id);
            }

            foreach (var w in view.Weapons.Weapons)
            {
                Add(w.Id, w.EvolutionOnly ? "Evolution" : "Weapon", w.Name, w.Name, w.Kind);
                foreach (var b in w.Branches)
                    Add($"{w.Id}/{b.Id}", "Path", b.Name, w.Name, w.Kind);
            }
            foreach (var p in view.Passives.Passives)
                Add($"passive/{p.Id}", "Support", p.Name);
            foreach (var m in view.Weapons.Mods)
                Add($"mod/{m.Id}", "Mod", m.Name);
            foreach (var u in view.Upgrades.Upgrades.Where(u => u.Effects.Any(e => e.ParsedStat == Stat.FireRate)))
                Add($"workshop/{u.Id}", "Loader", u.Name);
        }
        return items.Values;
    }
}
