using System.Text.Json;
using PocketSpace.Game;

// Replay the opening conditions of a real round with a bot. Never load a save or feed the bot future offers.
internal static class MatchedRound
{
    public static int Run(string[] args)
    {
        var count = 1;
        if (args.Length is < 3 or > 4 || !int.TryParse(args[2], out var first) || first < 0
            || (args.Length == 4 && !int.TryParse(args[3], out count)) || count < 1 || (long)first + count - 1 > int.MaxValue)
        {
            Console.Error.WriteLine("Usage: Balance match <player.jsonl> <first seed> [count]");
            return 1;
        }
        var config = GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));
        var profile = File.ReadLines(args[1]).Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => JsonSerializer.Deserialize<Profile>(line))
            .LastOrDefault(row => row?.Source == "player")?.Round
            ?? throw new InvalidDataException("Expected a player round.");
        if (profile.Schema != 1 || profile.Start != 0 || profile.Limit != config.Difficulty.RoundSeconds ||
            !config.Ships.Ships.Any(s => s.Id == profile.Ship) || !config.Difficulty.Wormholes.Any(w => w.Id == profile.Sector))
            throw new InvalidDataException("Player round does not match this game's ships, sectors or round length.");
        var view = config.FindShip(profile.Ship).View;
        string[] policies = profile.Ship == "pocket" ? ["rack", "beam"] : ["weapons"];
        foreach (var seed in Enumerable.Range(first, count))
            foreach (var policy in policies)
            {
                var game = new PocketSpaceGame(view, seed);
                game.SetPlayfieldSize(profile.Width, profile.Height);
                game.Settings.Controls = Enum.Parse<ControlScheme>(profile.Controls);
                game.Settings.AutoFire = profile.AutoFire;
                foreach (var (id, rank) in profile.Permanent)
                    game.Upgrades[id] = rank;
                BalanceLog? result = null;
                game.RecordBalance = r => result = r;
                game.StartRound(seed, sector: profile.Sector);
                if (game.OwnedPermanent().Count() != profile.Permanent.Count ||
                    game.OwnedPermanent().Any(u => profile.Permanent[u.Def.Id] != u.Level))
                    throw new InvalidDataException("Profile uses unknown or out-of-range permanent upgrades.");
                var pilot = new Pilot("balanced");
                var random = new Random(seed);
                for (int tick = 0; tick < 60 * 420 && result == null; tick++)
                {
                    if (game.CardsReady)
                        game.ChooseCard(policy == "weapons" ? Pilot.Pick(game, random, policy) : Pick(game, policy));
                    var input = game.Phase == GamePhase.Playing ? pilot.Fly(game, tick) : default;
                    input.Fire = !game.AutoFire && game.Phase == GamePhase.Playing && !game.LevelUpOpen;
                    game.Step(input, 1f / 60);
                }
                if (result == null)
                    throw new InvalidOperationException($"Timed out on seed {seed}.");
                var trial = new Trial("match", profile.Ship, profile.Sector, "balanced", policy, "player");
                Console.WriteLine(JsonSerializer.Serialize(new { Source = "simulation", Trial = trial, Seed = seed, Round = result }));
            }
        return 0;
    }

    // Prefer the target evolution, then its partners. No forced offers, rerolls or grants.
    private static int Pick(PocketSpaceGame game, string policy)
    {
        var beam = policy == "beam";
        int Priority(Card c)
        {
            if (c.Kind == CardKind.WeaponBranch &&
                game.Config.FindWeapon(c.Id)!.Branches[c.Branch].Id is "sweep" or "torpedo" or "overload" or "twin")
                return -1;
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
        string Controls, bool AutoFire, float Start, float Limit, Dictionary<string, int> Permanent);
}
