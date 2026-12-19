using System.Text.Json;
using PocketSpace.Game;

if (args.FirstOrDefault() == "match")
    return MatchedRound.Run(args);

if (args is ["catalog"])
{
    var root = GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));
    Console.WriteLine(JsonSerializer.Serialize(Catalog.Items(root)));
    return 0;
}

if (args.Length is < 2 or > 4 || !int.TryParse(args[1], out var count) || count < 1)
{
    Console.Error.WriteLine("Usage: Balance <draft|arsenal|support|boss|build|synergy|all> <seed count> [first seed] [workers] > runs.jsonl");
    return 1;
}
var start = args.Length >= 3 ? int.Parse(args[2]) : 101;
var workers = args.Length >= 4 ? int.Parse(args[3]) : Math.Clamp(Environment.ProcessorCount / 2, 1, 6);
var data = Path.Combine(AppContext.BaseDirectory, "data");
var normal = GameConfig.LoadDirectory(data);
var field = GameConfig.LoadDirectory(data);
var build = GameConfig.LoadDirectory(data);
build.Xp.Base = 1_000_000;
// Hold director pressure at level 14, including in the no-support control.
build.Difficulty.BudgetBase += 13 * build.Difficulty.BudgetPerLevel;
// Isolate the loadout by suppressing level-ups, retaining pickup physics and counting actual XP.
// A separate instance per scenario keeps configuration read-only across concurrent runs.
field.Xp.Base = 1_000_000;
// Keep the weapons fixed in artificial trials. Full drafts and matched playtests include all encounters.
foreach (var fixedConfig in new[] { field, build })
{
    fixedConfig.Difficulty.Combat.EliteTimes = [];
    foreach (var sector in fixedConfig.Difficulty.Wormholes)
        sector.Stages = 1;
}

var scenarios = Experiments.Cases(normal).Where(t => args[0] == "all" || t.Suite == args[0]).ToArray();
if (scenarios.Length == 0)
    throw new ArgumentException("Unknown suite");
Console.Error.WriteLine($"{scenarios.Length} scenarios x {count} seeds, {workers} workers");
int completed = 0;
var timer = System.Diagnostics.Stopwatch.StartNew();
Parallel.ForEach(scenarios.SelectMany(t => Enumerable.Range(start, count).Select(seed => (t, seed))),
    new ParallelOptions { MaxDegreeOfParallelism = workers }, item =>
{
    var (trial, seed) = item;
    var config = trial.Suite switch { "draft" => normal, "build" => build, _ => field };
    var log = Run(config, trial, seed);
    Console.WriteLine(JsonSerializer.Serialize(new { Source = "simulation", Trial = trial, Seed = seed, Round = log }));
    if (Interlocked.Increment(ref completed) % 500 == 0)
        Console.Error.WriteLine($"{completed} rounds in {timer.Elapsed.TotalSeconds:F1}s");
});
Console.Error.WriteLine($"Finished {completed} in {timer.Elapsed.TotalSeconds:F1}s");
return 0;

static BalanceLog Run(GameConfig config, Trial trial, int seed)
{
    var view = config.FindShip(trial.Ship).View;
    var game = new PocketSpaceGame(view, seed);
    var pilot = new Pilot(trial.Pilot);
    var random = new Random(seed);
    if (trial.Workshop == "max")
    {
        foreach (var tree in new[] { view.Upgrades, view.Upgrades.Mastery, view.Fleet, view.Hold })
            if (tree != null)
                foreach (var upgrade in tree.Upgrades)
                    game.Upgrades[upgrade.Id] = upgrade.MaxLevel;
    }
    else if (trial.Workshop == "loader")
    {
        foreach (var upgrade in view.Upgrades.Upgrades.Where(u => u.Effects.Any(e => e.ParsedStat == Stat.FireRate)))
            game.Upgrades[upgrade.Id] = upgrade.MaxLevel;
    }
    BalanceLog? result = null;
    game.RecordBalance = log => result = log;
    game.Settings.AutoFire = true;
    game.RoundStartTime = trial.Suite switch { "draft" => 0, "boss" => 210, _ => 120 };
    game.StartRound(seed, countdown: false, sector: trial.Sector);
    if (trial.Suite != "draft")
    {
        var loadout = game.Loadout;
        loadout.Weapons.Clear();
        if (trial.Suite == "build")
        {
            loadout.Weapons.Add(new WeaponInstance(view.FindWeapon(view.LevelUp.StartingWeapon)!, 3));
            foreach (var token in trial.Weapon.Split('+'))
            {
                var pair = token.Split(':');
                var weapon = view.FindWeapon(pair[0])!;
                loadout.Weapons.Add(new WeaponInstance(weapon, weapon.MaxLevel, weapon.FindBranch(pair[1])));
            }
        }
        else
        {
            var def = view.FindWeapon(trial.Weapon)!;
            loadout.Weapons.Add(new WeaponInstance(def, trial.Level, def.FindBranch(trial.Branch)));
        }
        foreach (var token in trial.Support.Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = token.Split(':');
            var level = int.Parse(pair[1]);
            if (view.FindPassive(pair[0]) is { } passive)
                loadout.Passives.Add(new PassiveInstance(passive, level));
            else
                loadout.Mods.Add(new ModInstance(view.FindMod(pair[0])!, level));
        }
        game.ApplyConfig(view); // rebuild through the game's regular stat pipeline
    }
    for (int tick = 0; tick < 60 * (game.RoundDuration + 180) && result == null; tick++)
    {
        if (trial.Suite is not ("draft" or "build"))
            game.Ship.Invulnerable = 1;
        if (game.CardsReady)
            game.ChooseCard(Pilot.Pick(game, random, trial.Policy));
        game.Step(pilot.Fly(game, tick), 1f / 60);
        if (trial.Suite is "arsenal" or "support" or "synergy" && game.RoundTime >= 210)
            game.ReturnEarly(); // leave the 300s speed ramp alone
    }
    return result ?? throw new InvalidOperationException($"Timed out: {trial}, seed {seed}");
}
