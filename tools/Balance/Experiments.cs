using PocketSpace.Game;

internal sealed record Trial(string Suite, string Ship, string Sector, string Pilot, string Policy = "",
    string Workshop = "fresh", string Weapon = "", string Branch = "", int Level = 0, string Support = "");

internal static class Experiments
{
    public static IEnumerable<Trial> Cases(GameConfig config)
    {
        string[] pilots = ["balanced", "track", "evade", "slow", "collect"];
        // Fixed-loadout controls for the support prototype. Same 90-second window as arsenal.
        var pocket = config.FindShip("pocket").View;
        foreach (var (weapon, branch) in new[] { ("blaster", "charged"), ("spread", "choke"), ("beam", "lance"),
                     ("seeker", "torpedo"), ("seeker", "swarm"), ("swarmrack", ""), ("siege", "") })
        {
            if (pocket.FindWeapon(weapon) is not { } def)
                continue; // also run against a pre-prototype assembly
            string[] partners = branch == "torpedo" || weapon == "siege"
                ? ["", "overcharge:1", "heavy:1", "magnet:1", "heavy:1+magnet:1", "overcharge:5"]
                : ["", "overcharge:1", "heavy:1", "damper:1", "overcharge:5"];
            foreach (var pilot in new[] { "balanced", "evade" })
                foreach (var partner in partners)
                    yield return new("synergy", "pocket", "standard", pilot, Weapon: weapon,
                        Branch: branch, Level: def.MaxLevel, Support: partner);
        }
        var seen = new HashSet<string>();
        foreach (var ship in config.Ships.Ships)
        {
            var view = ship.View;
            foreach (var sector in config.Difficulty.Wormholes)
            {
                foreach (var workshop in new[] { "fresh", "max" })
                    yield return new("draft", ship.Id, sector.Id, "balanced", "random", workshop);
                foreach (var preference in new[] { "auto", "aimed" })
                    foreach (var pilot in new[] { "balanced", "evade" })
                        yield return new("draft", ship.Id, sector.Id, pilot, preference);
            }
            // Sweep levels on each weapon's first hull. Repeat shared branches on every eligible hull.
            foreach (var shared in view.Weapons.Weapons.Where(w => seen.Contains(w.Id)))
            {
                if (shared.EvolutionOnly)
                    yield return new("arsenal", ship.Id, "standard", "balanced", Weapon: shared.Id, Level: 1);
                foreach (var b in shared.Branches)
                    yield return new("arsenal", ship.Id, "standard", "balanced", Weapon: shared.Id, Branch: b.Id, Level: shared.MaxLevel);
            }
            foreach (var w in view.Weapons.Weapons.Where(w => seen.Add(w.Id)))
            {
                var baseCase = new Trial("arsenal", ship.Id, "standard", "balanced", Weapon: w.Id, Level: w.MaxLevel);
                if (w.EvolutionOnly)
                {
                    yield return baseCase;
                    yield return baseCase with { Suite = "boss", Sector = "hard" };
                    continue;
                }
                for (var level = 1; level < w.BranchLevel; level++)
                    yield return baseCase with { Level = level };
                foreach (var branch in w.Branches)
                {
                    var path = baseCase with { Branch = branch.Id };
                    yield return path with { Level = w.BranchLevel };
                    foreach (var pilot in pilots)
                        yield return path with { Pilot = pilot };
                    yield return path with { Suite = "boss", Sector = "hard" };

                    // Levels are isolated here. Defence, spare lives and economy also need mortal draft runs.
                    var supported = path with { Suite = "support" };
                    foreach (var p in view.Passives.Passives.Where(p => p.UsesSlot))
                        for (int n = 1; n <= p.MaxLevel; n++)
                            yield return supported with { Support = $"{p.Id}:{n}" };
                    foreach (var m in view.Weapons.Mods.Where(m => m.AppliesTo(w)))
                        for (int n = 1; n <= m.MaxLevel; n++)
                            yield return supported with { Support = $"{m.Id}:{n}" };

                    if (view.FindPassive("overcharge") == null)
                        continue;
                    foreach (var other in new[] { "heavy", "targeting", "firecontrol", "magnet" })
                        if (view.FindPassive(other) != null)
                            yield return supported with { Support = $"overcharge:5+{other}:5" };
                    foreach (var choice in new[] { "", "overcharge:5", "overcharge:5+targeting:5", "overcharge:5+firecontrol:5" })
                        if (choice == "" || choice.Split('+').All(t => view.FindPassive(t.Split(':')[0]) != null))
                            yield return supported with { Workshop = "loader", Support = choice };
                }
            }
            yield return new("draft", ship.Id, "standard", "balanced", "weapons");
            foreach (var passive in view.Passives.Passives)
                yield return new("draft", ship.Id, "standard", "balanced", passive.Id);
        }
        // Pocket, 12 weapon picks. Each build has the L3 starter plus two fully ranked secondaries.
        foreach (var pilot in pilots)
            foreach (var sector in new[] { "standard", "hard" })
                foreach (var pair in new[] { "beam:lance+spread:choke", "chain:fork+drones:hunters",
                    "beam:lance+chain:fork", "seeker:torpedo+mines:charge", "seeker:swarm+chain:fork",
                    "nova:repulsor+drones:ring", "nova:echo+drones:hunters" })
                    foreach (var support in new[] { "", "shield:1", "overcharge:1", "magnet:1", "heavy:1", "servos:1" })
                        yield return new("build", "pocket", sector, pilot, Weapon: pair, Support: support);
        foreach (var pilot in pilots.Where(p => p != "balanced"))
            yield return new("draft", "pocket", "standard", pilot, "random");
    }
}
