using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PocketSpace.Game;

// The iOS runtime trims unused members. Generate metadata for the entire record, including nested
// decisions and per-weapon counters. A null Pick (reroll) or BossCrackedAt is meaningful to report.py.
public sealed record BalanceRecord(string Source, BalanceLog Round, string? AppBuild = null)
{
    public string ToJson() => JsonSerializer.Serialize(this, BalanceRecordJson.Default.BalanceRecord);
}

[JsonSerializable(typeof(BalanceLog))]
[JsonSerializable(typeof(BalanceRecord))]
internal sealed partial class BalanceRecordJson : JsonSerializerContext;

// Optional local playtest instrumentation. No clock, random draws, device IDs or save data.
// Each record is self-contained so a partial or resumed round need never be joined to another run.
public sealed class BalanceLog
{
    public int Schema => 1;
    // Only checkpointed playtests need to distinguish multiple attempts at the same seed.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RunId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool MissingOpening { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EndOutcome { get; private set; }
    private static readonly string BuildVersion = typeof(BalanceLog).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "dev";
    public string Version { get; init; } = BuildVersion;
    public int? Seed { get; init; }
    public bool SeedSelected { get; init; }
    public string Ship { get; init; } = "";
    public string Sector { get; init; } = "";
    public string Controls { get; init; } = "";
    public bool AutoFire { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public float Start { get; init; }
    public float Limit { get; init; }
    public Dictionary<string, int> Permanent { get; init; } = [];
    public ModuleRoll[] FittedModules { get; init; } = [];
    public int ShipModuleCount { get; init; }
    public Experiment Experiment { get; init; }
    public Contract Contract { get; init; }
    public List<Decision> Decisions { get; init; } = [];
    public List<Impact> Impacts { get; init; } = [];
    public Dictionary<string, Output> Sources { get; init; } = [];
    public Dictionary<string, int> Kills { get; init; } = [];
    public Dictionary<int, Period> Minutes { get; init; } = [];
    public string[] Build { get; private set; } = [];
    public List<string> Bosses { get; init; } = [];
    public List<float> BossCracks { get; init; } = [];
    public List<Encounter> Elites { get; init; } = [];
    public sealed record Encounter(float Start, string Defence, bool Armed)
    {
        public bool Beacon { get; init; }
        [JsonInclude] public float? Defeated { get; internal set; }
        [JsonInclude] public int Regenerations { get; internal set; }
    }
    [JsonInclude] public float HullRegenerated { get; internal set; }
    [JsonInclude] public float LifeStolen { get; internal set; }
    [JsonInclude] public int EnemyShots { get; internal set; }
    [JsonInclude] public int EnemyRockKills { get; internal set; }
    [JsonInclude] public float? BossCrackedAt { get; internal set; }
    public string Outcome { get; private set; } = "";
    public float Seconds { get; private set; }
    public int Level { get; private set; }
    public int Broken { get; private set; }
    [JsonInclude] public int HoldOverflow { get; internal set; }
    public float CompletionBonus { get; private set; }
    public int BaseOverflow { get; private set; }
    public int HoldCapacity { get; init; }
    public int BaseCapacity { get; init; }
    [JsonInclude] public int MarkedHits { get; internal set; } // missile contacts and Hunter hits while the target is marked
    public int[] Collected { get; private set; } = [];
    public int[] Banked { get; private set; } = [];
    public int[] BonusOre { get; private set; } = [];
    public int ChestResource { get; private set; } = -1;
    public int ChestAmount { get; private set; }

    public sealed record Decision(float Time, int Level, bool Cache, string[] Before, string[] Offered, int? Pick, bool Elite);
    public sealed record Impact(float Time, string Cause, string Lost, string[] Build, string? Size);
    public sealed class Output
    {
        [JsonInclude] public int Activations { get; internal set; } // support triggers, including bursts that missed
        [JsonInclude] public int Projectiles { get; internal set; }
        [JsonInclude] public int Connected { get; internal set; } // first contact, including blasts and blocked shots
        [JsonInclude] public int ExpiredUnhit { get; internal set; }
        [JsonInclude] public int Hits { get; internal set; } // individual targets after armour and immunity
        [JsonInclude] public int Kills { get; internal set; }
        [JsonInclude] public double Damage { get; internal set; }
        [JsonInclude] public double Overkill { get; internal set; }
        [JsonInclude] public double BossDamage { get; internal set; }
    }
    public sealed class Period
    {
        [JsonInclude] public double Damage { get; internal set; }
        [JsonInclude] public int Xp { get; internal set; }
        [JsonInclude] public int Ore { get; internal set; }
        [JsonInclude] public int Kills { get; internal set; }
    }

    [JsonConstructor]
    internal BalanceLog() { }

    internal BalanceLog(PocketSpaceGame game)
    {
        if (game.RecordCheckpoint != null)
            RunId = Guid.NewGuid().ToString("N");
        HoldCapacity = game.HoldCapacity;
        BaseCapacity = game.Stats.BaseCapacity;
        Seed = game.RoundSeed;
        SeedSelected = game.SeedSelected;
        Ship = game.CurrentShip.Id;
        Sector = game.Sector.Id;
        Controls = game.Controls.ToString();
        AutoFire = game.AutoFire;
        if (game.Bank.Visitor is { } visit)
        {
            Trader = visit.Name;
            TraderOpened = visit.Opened;
            ModuleOffer = visit.Offer;
            ModuleBought = visit.Sold;
            OrePaid = [.. visit.Paid];
            var start = visit.InitialStock;
            OreTradedIn = start.Select((n, i) => n - visit.Stock[i]).ToArray();
        }
        Width = game.Width;
        Height = game.Height;
        Start = game.RoundTime;
        Limit = game.RoundDuration;
        FittedModules = game.ModulesUnlocked ? [.. game.Bank.Modules.Active(Ship)] : [];
        ShipModuleCount = game.ModulesUnlocked ? game.Bank.Modules.Fitted(Ship).Count : 0;
        Experiment = game.ActiveExperiment;
        Contract = game.ActiveContract;
        Permanent = game.OwnedPermanent().GroupBy(u => u.Def.Id).ToDictionary(g => g.Key, g => g.Sum(u => u.Level));
    }

    public string? Trader { get; init; }
    public bool TraderOpened { get; init; }
    public string? ModuleOffer { get; init; }
    public bool ModuleBought { get; init; }
    public int[] OrePaid { get; init; } = [];
    public int[] OreTradedIn { get; init; } = [];
    public string[] ModuleDrops { get; private set; } = [];
    public string? FeatHull { get; internal set; }
    public int? OreDelivered { get; internal set; }
    public double[] FeatProgress { get; internal set; } = [];
    public int FeatEligible { get; internal set; }
    public bool FeatCompleted { get; internal set; }

    private string[] Snapshot(Loadout loadout) => loadout.Weapons.Select(w => w.LaunchKey)
        .Concat(loadout.Passives.Select(p => $"passive/{p.Def.Id}/{p.Level}"))
        .Concat(loadout.Mods.Select(m => $"mod/{m.Def.Id}/{m.Level}")).ToArray();

    internal void Hand(PocketSpaceGame game, int? index)
    {
        string Name(Card c)
        {
            var id = c.Kind switch
            {
                CardKind.WeaponBranch => game.Config.FindWeapon(c.Id)!.Branches[c.Branch].Id,
                CardKind.Evolution => game.Config.FindWeapon(c.Id)!.OfferedEvolution(c.Branch).Result,
                _ => "",
            };
            return $"{c.Kind}/{c.Id}/{id}/{c.Level}";
        }
        Decisions.Add(new(game.RoundTime, game.Level, game.CacheHand, Snapshot(game.Loadout),
            game.Cards!.Select(Name).ToArray(), index, game.EliteHand));
    }

    internal void Hit(PocketSpaceGame game, string cause, string? lost = null, AsteroidSize? size = null) =>
        Impacts.Add(new(game.RoundTime, cause, lost ?? (game.ShieldCharges > 0 ? "shield" : game.ArmorPlates > 0 ? "armour" : "life"),
            Snapshot(game.Loadout), size?.ToString()));

    internal Output Source(string name)
    {
        if (!Sources.TryGetValue(name, out var output))
            Sources[name] = output = new();
        return output;
    }

    internal Period Minute(float time)
    {
        int index = (int)(time / 60);
        if (!Minutes.TryGetValue(index, out var period))
            Minutes[index] = period = new();
        return period;
    }

    internal void Damage(float time, string? key, Asteroid a, float damage)
    {
        var output = Source(key ?? "other");
        var applied = MathF.Min(a.Hp, damage);
        output.Hits++;
        output.Damage += applied;
        output.Overkill += damage - applied;
        if (a.BossPart != BossPart.None)
            output.BossDamage += applied;
        var minute = Minute(time);
        minute.Damage += applied;
        if (damage >= a.Hp)
        {
            output.Kills++;
            minute.Kills++;
            var type = a.Elite != null ? "elite" : a.BossPart == BossPart.None ? a.Type.Id : a.BossPart.ToString();
            Kills[type] = Kills.GetValueOrDefault(type) + 1;
        }
    }

    internal void Checkpoint(PocketSpaceGame game)
    {
        Build = Snapshot(game.Loadout);
        Outcome = "Partial";
        Seconds = game.RoundTime - Start;
        Level = game.Level;
        Broken = game.AsteroidsBroken;
        Collected = [.. game.Cargo];
        ModuleDrops = game.ModuleCargo.Select(m => m.Id).ToArray();
        // No cargo has been banked. Finish supplies the actual result.
    }

    internal void Finish(PocketSpaceGame game, RoundResult result)
    {
        Build = Snapshot(game.Loadout);
        Outcome = MissingOpening ? "Partial" : result.Outcome.ToString();
        if (MissingOpening)
            EndOutcome = result.Outcome.ToString();
        Seconds = result.Seconds - Start;
        Level = result.Level;
        Broken = result.AsteroidsBroken;
        Collected = result.Collected;
        ModuleDrops = result.Salvage.Select(m => m.Id).ToArray();
        Banked = result.Banked;
        BonusOre = new int[Banked.Length];
        for (var i = 0; i < Banked.Length; i++)
            BonusOre[i] = result.BonusOre(i);
        ChestResource = result.ChestResource;
        ChestAmount = result.ChestAmount;
        BaseOverflow = result.Overflow;
        CompletionBonus = result.CompletionBonus;
    }
}

public sealed partial class PocketSpaceGame
{
    /// <summary>Set before StartRound to observe complete rounds, including playtests with restored history.</summary>
    public Action<BalanceLog>? RecordBalance { get; set; }
    /// <summary>Optional alongside RecordBalance. Serialize immediately, as the live log keeps changing.</summary>
    public Action<BalanceLog>? RecordCheckpoint { get; set; }
    private BalanceLog? _balance;
    private float _nextCheckpoint;

    private void CheckpointRound()
    {
        if (_balance == null || RecordCheckpoint == null)
            return;
        _nextCheckpoint = RoundTime + 5f;
        _balance.Checkpoint(this);
        RecordCheckpoint(_balance);
    }
}
