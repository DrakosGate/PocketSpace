namespace PocketSpace.Game;

public enum RoundOutcome
{
    /// <summary>Lasted the full round: auto-return with the completion bonus.</summary>
    Survived,

    /// <summary>Held Interact for fleeHoldSeconds and warped home (100% cargo, no bonus).</summary>
    ReturnedEarly,

    /// <summary>The hull was destroyed.</summary>
    Died,
}

/// <summary>What one round produced; shown on the Round Summary screen.</summary>
public sealed class RoundResult
{
    public RoundOutcome Outcome { get; init; }
    public float Seconds { get; init; }
    public int AsteroidsBroken { get; init; }
    public int Level { get; init; }

    /// <summary>Id and label of the wormhole difficulty profile the round was played on.</summary>
    public string Sector { get; init; } = "";
    public string SectorLabel { get; init; } = "";

    /// <summary>Ore in the Stow when the round ended.</summary>
    public required int[] Collected { get; init; }

    /// <summary>Ore added to the inventory (outcome rule, bonus and chest included).</summary>
    public required int[] Banked { get; init; }

    /// <summary>Survivor chest resource index, or -1.</summary>
    public int ChestResource { get; init; } = -1;
    public int ChestAmount { get; init; }

    /// <summary>Accepted bonus Ore, including the Survivor Chest. Excess Stow is never a bonus.</summary>
    public int BonusOre(int i) => Math.Max(0, Banked[i] - Collected[i]);

    public int Overflow { get; init; }
    public float CompletionBonus { get; init; }
    public ModuleRoll[] Salvage { get; init; } = [];
    public int BlackBoxSaved { get; internal set; }
    public int WreckCount { get; internal set; }
    public string ContractReward { get; internal set; } = "";

    /// <summary>Motherlode bosses cracked this round.</summary>
    public int MotherlodesCracked { get; init; }

    /// <summary>The sector sends the Motherlode.</summary>
    public bool Boss { get; init; }

    /// <summary>Id of the ship flown.</summary>
    public string Ship { get; init; } = "";

    /// <summary>The ship unlocked by a Feat or a High Risk win, or null.</summary>
    public ShipDef? UnlockedShip { get; set; }
}

/// <summary>The cargo outcome table (GDD 9.1).</summary>
public static class CargoRules
{
    /// <summary>Ore banked from <paramref name="cargo"/> for an outcome, before the Survivor chest.</summary>
    public static int[] Bank(int[] cargo, RoundOutcome outcome, DifficultyConfig difficulty, WormholeDef? sector = null)
    {
        var banked = new int[cargo.Length];
        for (var i = 0; i < cargo.Length; i++)
            banked[i] = outcome switch
            {
                // 100% + bonus, rounded half away from zero
                RoundOutcome.Survived => cargo[i]
                    + (int)Math.Round(cargo[i] * (double)(sector?.Bonus(difficulty) ?? difficulty.SurviveBonus), MidpointRounding.AwayFromZero),
                RoundOutcome.ReturnedEarly => cargo[i],
                _ => 0,
            };
        return banked;
    }

    /// <summary>The richest resource any type can drop by the round end (resources.json is ordered by value).</summary>
    public static int RichestUnlocked(GameConfig config)
    {
        var best = -1;
        foreach (var t in config.Asteroids.Types)
            if (t.Weight > 0f && t.MinTimeSec < config.Difficulty.RoundSeconds)
                best = Math.Max(best, t.ResourceIndex);
        return best;
    }
}

/// <summary>
/// Ore at The Hold and lifetime stats (GDD 10.1 / 13.5). All ships share the same reserves.
/// Cargo in Stow only reaches them on a safe return.
/// </summary>
public sealed class Inventory(int resourceCount)
{
    public int[] Amounts { get; private set; } = new int[resourceCount];

    /// <summary>All ore ever banked, by resource (rounds and hub pickups; spending doesn't lower it).</summary>
    public long[] LifetimeOre { get; private set; } = new long[resourceCount];
    public ModuleInventory Modules { get; internal set; } = new();
    public HoldProgress Hold { get; private set; } = new();
    public TraderVisit? Visitor { get; internal set; }

    public int RoundsPlayed { get; set; }
    public int RoundsSurvived { get; set; }
    public int RoundsReturned { get; set; }
    public int RoundsDied { get; set; }
    public int BestLevel { get; set; }

    /// <summary>Motherlode bosses cracked (counted when the round ends, like the ore).</summary>
    public int MotherlodesCracked { get; set; }
    public float BestSeconds { get; set; }
    public long TotalOre { get; set; }

    /// <summary>Rounds played per wormhole profile id.</summary>
    public Dictionary<string, int> RoundsBySector { get; } = new();

    /// <summary>Ships unlocked (the first n of ships.json); at least 1.</summary>
    public int ShipsUnlocked { get; set; } = 1;

    // Unlocks are permanent. Only a lost non-starter hull needs replacing.
    public HashSet<string> LostHulls { get; } = [];

    /// <summary>Id of the ship picked in the Workshop ("" = the first).</summary>
    public string SelectedShip { get; set; } = "";

    /// <summary>Ore delivered to The Hold toward the Hauler Feat.</summary>
    public int HaulerDelivered { get; internal set; }
    public Dictionary<string, int> FeatMethods { get; } = new();
    public Dictionary<string, int> ClearedRisk { get; } = new();
    /// <summary>HIGH RISK wins per ship id.</summary>
    public Dictionary<string, int> WinsByShip { get; } = new();

    /// <summary>Paint worn per ship id: slot (hull, flame, trail) to the paint node's id.</summary>
    public Dictionary<string, Dictionary<string, string>> Wearing { get; } = new();

    /// <summary>Banks ore directly (hub pickups); doesn't count as a round.</summary>
    public void Deposit(int resource, int amount, int capacity = 999)
    {
        if ((uint)resource >= (uint)Amounts.Length || amount <= 0)
            return;
        amount = Math.Min(amount, Math.Max(0, capacity - Amounts[resource]));
        Amounts[resource] += amount;
        LifetimeOre[resource] += amount;
        TotalOre += amount;
    }

    public void Add(RoundResult result)
    {
        for (var i = 0; i < Amounts.Length && i < result.Banked.Length; i++)
        {
            Amounts[i] += result.Banked[i];
            LifetimeOre[i] += result.Banked[i];
            TotalOre += result.Banked[i];
        }
        RoundsPlayed++;
        if (result.Sector.Length > 0)
            RoundsBySector[result.Sector] = RoundsBySector.GetValueOrDefault(result.Sector) + 1;
        switch (result.Outcome)
        {
            case RoundOutcome.Survived:
                RoundsSurvived++;
                break;
            case RoundOutcome.ReturnedEarly:
                RoundsReturned++;
                break;
            default:
                RoundsDied++;
                break;
        }
        BestSeconds = MathF.Max(BestSeconds, result.Seconds);
        BestLevel = Math.Max(BestLevel, result.Level);
        MotherlodesCracked += result.MotherlodesCracked;
    }

    /// <summary>Back to a new game (loading a save starts from here).</summary>
    public void Clear()
    {
        Modules = new();
        Hold = new();
        Visitor = null;
        LostHulls.Clear();
        Array.Clear(Amounts);
        Array.Clear(LifetimeOre);
        RoundsPlayed = RoundsSurvived = RoundsReturned = RoundsDied = BestLevel = MotherlodesCracked = 0;
        BestSeconds = 0f;
        TotalOre = 0;
        RoundsBySector.Clear();
        ShipsUnlocked = 1;
        SelectedShip = "";
        WinsByShip.Clear();
        HaulerDelivered = 0;
        FeatMethods.Clear();
        ClearedRisk.Clear();
        Wearing.Clear();
    }

    /// <summary>Keeps amounts by index when resources.json gains or loses entries (hot reload).</summary>
    public void Resize(int count)
    {
        if (count == Amounts.Length)
            return;
        var amounts = Amounts;
        var lifetime = LifetimeOre;
        Array.Resize(ref amounts, count);
        Array.Resize(ref lifetime, count);
        Amounts = amounts;
        LifetimeOre = lifetime;
    }
}
