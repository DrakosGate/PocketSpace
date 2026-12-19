using System.Text.Json;
using PocketSpace.Game;

// Replay the opening conditions of a real round with a bot. Never load a save or feed the bot future offers.
internal static class MatchedRound
{
    public static int Run(string[] args)
    {
        var count = 1;
        var warpAt = 0;
        if (args.Length is < 3 or > 5 || !int.TryParse(args[2], out var first) || first < 0
            || (args.Length >= 4 && !int.TryParse(args[3], out count)) || count < 1 || (long)first + count - 1 > int.MaxValue
            || (args.Length == 5 && (!int.TryParse(args[4], out warpAt) || warpAt <= 0)))
        {
            Console.Error.WriteLine("Usage: Balance match <player.jsonl> <first seed> [count] [warp at second]");
            return 1;
        }
        var config = GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));
        var profile = File.ReadLines(args[1]).Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => JsonSerializer.Deserialize<Profile>(line))
            .LastOrDefault(row => row?.Source == "player")?.Round
            ?? throw new InvalidDataException("Expected a player round.");
        if (profile.Schema != 1 || profile.Start != 0 ||
            (profile.Limit != config.Difficulty.RoundSeconds && // v1 logs from the five-minute prototype
             profile.Limit != config.Difficulty.RoundSeconds * config.Difficulty.FindWormhole(profile.Sector).Stages) ||
            !config.Ships.Ships.Any(s => s.Id == profile.Ship) || !config.Difficulty.Wormholes.Any(w => w.Id == profile.Sector))
            throw new InvalidDataException("Player round does not match this game's ships, sectors or round length.");
        var view = config.FindShip(profile.Ship).View;
        // Older logs recorded the contents of a four-slot Hold without the facilities.
        int slots = profile.FittedModules is { Length: > 0 } rolls
            ? rolls.Skip(profile.ShipModuleCount ?? 0).Sum(m => Modules.Find(m.Id) is { ForHold: true } def ? def.Slots : 0)
            : profile.Permanent.Where(p => p.Key.StartsWith("module/", StringComparison.Ordinal))
                .Sum(p => Modules.Find(p.Key["module/".Length..]) is { ForHold: true } def ? def.Slots * p.Value : 0);
        if (slots is > 1 and <= 4 && !view.Hold.Upgrades.Any(u => profile.Permanent.ContainsKey(u.Id)))
            foreach (var facility in view.Hold.Upgrades.Take(slots - 1))
                profile.Permanent[facility.Id] = 1;
        if (profile.FittedModules is { Length: > 0 } || profile.Permanent.Keys.Any(k => k.StartsWith("module/", StringComparison.Ordinal)))
            profile.Permanent[HoldMapLayout.Fittings] = 1;
        string[] policies = profile.Ship == "pocket" ? ["rack", "beam", "salvo", "siege", "echo"] : ["weapons"];
        foreach (var seed in Enumerable.Range(first, count))
            foreach (var policy in policies)
            {
                var game = new PocketSpaceGame(view, seed);
                game.SetPlayfieldSize(profile.Width, profile.Height);
                game.Settings.Controls = Enum.Parse<ControlScheme>(profile.Controls);
                game.Settings.AutoFire = profile.AutoFire;
                game.Bank.Hold.Contract = profile.Contract;
                game.Bank.Hold.Experiment = profile.Experiment;
                foreach (var (id, rank) in profile.Permanent)
                    if (!id.StartsWith("module/", StringComparison.Ordinal))
                        game.Upgrades[id] = rank;
                game.ApplyConfig(view);
                foreach (var (id, rank) in profile.Permanent)
                {
                    if (!id.StartsWith("module/", StringComparison.Ordinal))
                        continue;
                    var m = Modules.Find(id["module/".Length..]) ?? throw new InvalidDataException($"Unknown {id}");
                    if (profile.FittedModules is { Length: > 0 })
                        continue;
                    for (int i = 0; i < rank; i++)
                        if (!game.Bank.Modules.RestoreFitted(m.ForHold ? Modules.Hold : profile.Ship, m.Id))
                            throw new InvalidDataException($"Invalid {id} count for {profile.Ship}");
                }
                int index = 0;
                foreach (var item in profile.FittedModules ?? [])
                {
                    var def = Modules.Find(item.Id) ?? throw new InvalidDataException($"Unknown {item.Id}");
                    bool onShip = profile.ShipModuleCount is { } countOnShip ? index++ < countOnShip : !def.ForHold;
                    if (!game.Bank.Modules.RestoreFitted(onShip ? profile.Ship : Modules.Hold, item))
                        throw new InvalidDataException($"Invalid {item.Id} roll for {profile.Ship}");
                }
                BalanceLog? result = null;
                game.RecordBalance = r => result = r;
                game.StartRound(seed, sector: profile.Sector);
                var owned = game.OwnedPermanent().GroupBy(u => u.Def.Id).ToArray();
                if (owned.Length != profile.Permanent.Count ||
                    owned.Any(g => !profile.Permanent.TryGetValue(g.Key, out int rank) || rank != g.Sum(u => u.Level)))
                    throw new InvalidDataException("Profile uses unknown or out-of-range permanent upgrades.");
                var pilot = new Pilot("balanced");
                var random = new Random(seed);
                for (int tick = 0; tick < 60 * (game.RoundDuration + 180) && result == null; tick++)
                {
                    if (game.CardsReady)
                        game.ChooseCard(policy == "weapons" ? Pilot.Pick(game, random, policy) : Pick(game, policy));
                    var input = game.Phase == GamePhase.Playing ? pilot.Fly(game, tick) : default;
                    input.Fire = !game.AutoFire && game.Phase == GamePhase.Playing && !game.LevelUpOpen;
                    if (warpAt > 0 && game.RoundTime >= warpAt)
                        input.Interact = true;
                    game.Step(input, 1f / 60);
                }
                if (result == null)
                    throw new InvalidOperationException($"Timed out on seed {seed}.");
                var trial = new Trial("match", profile.Ship, profile.Sector, "balanced", policy, "player");
                var starter = UpgradeRules.AffordableFirstLevels(view.Upgrades, result.Banked);
                Console.WriteLine(JsonSerializer.Serialize(new { Source = "simulation", Trial = trial, Seed = seed,
                    WarpAt = warpAt, AffordableFirstLevels = starter.Count, Round = result }));
            }
        return 0;
    }

    // Prefer the target evolution, then its partners. No forced offers, rerolls or grants.
    private static int Pick(PocketSpaceGame game, string policy)
    {
        // Keep the original two policies unchanged for historical comparisons.
        var beam = policy is "beam" or "echo";
        int Priority(Card c)
        {
            if (c.Kind == CardKind.WeaponBranch)
            {
                var path = game.Config.FindWeapon(c.Id)!.Branches[c.Branch].Id;
                if (path is "sweep" or "overload" or "twin" || path == (policy == "siege" ? "swarm" : "torpedo"))
                    return -1;
            }
            // The three new builds value defence and the starter equally. Only their target and
            // two preferred support partners differ. Measure every seed, even failed drafts.
            if (policy is "salvo" or "siege" or "echo")
            {
                var (gate, partner) = policy switch
                {
                    "siege" => ("heavy", "magnet"),
                    "echo" => ("hooks", "damper"),
                    _ => ("overcharge", "heavy"),
                };
                if (c.Id == (beam ? "beam" : "seeker"))
                    return 100;
                if (c.Id == "shield" && c.Level == 1)
                    return 99;
                if (c.Id == gate)
                    return 98;
                if (c.Level == 1 && c.Id == partner)
                    return 97;
                if (c.Id == "servos" && c.Level == 1)
                    return 96;
                return c.Id switch
                {
                    "blaster" => 90,
                    "shield" => 85,
                    "overcharge" or "heavy" => 80,
                    "ricochet" or "piercing" or "cryo" or "critical" => 75,
                    "chain" => 70,
                    "seeker" or "beam" => -2,
                    _ => 0
                };
            }
            if (c.Id == (beam ? "beam" : "seeker"))
                return 100;
            if (beam && c.Id == "hooks")
                return 95;
            if (c.Id == "overcharge")
                return 90;
            if (c.Id == "heavy")
                return 85;
            if (c.Id == "chain")
                return 80;
            if (beam && c.Id == "engine" && c.Level == 1)
                return 75;
            return c.Id switch
            {
                "blaster" => 70,
                "ricochet" => 60,
                "piercing" => 50,
                "beam" or "seeker" => -2,
                _ => 0
            };
        }
        return Enumerable.Range(0, game.Cards!.Count).MaxBy(i => Priority(game.Cards[i]));
    }

    private sealed record Profile(string Source, Settings Round);
    private sealed record Settings(int Schema, string Ship, string Sector, int Width, int Height,
        string Controls, bool AutoFire, float Start, float Limit, Dictionary<string, int> Permanent, ModuleRoll[]? FittedModules,
        int? ShipModuleCount, Contract Contract, Experiment Experiment);
}
