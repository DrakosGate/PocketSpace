namespace PocketSpace.Game;

public enum RoundOutcome
{
    /// <summary>Lasted the full round: auto-return with the completion bonus.</summary>
    Survived,

    /// <summary>Held Interact for fleeHoldSeconds and warped home (100% cargo, no bonus).</summary>
    ReturnedEarly,

    /// <summary>Lost the last life.</summary>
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

    /// <summary>Ore in the hold when the round ended.</summary>
    public required int[] Collected { get; init; }

    /// <summary>Ore added to the inventory (outcome rule, bonus and chest included).</summary>
    public required int[] Banked { get; init; }

    /// <summary>Survivor chest resource index, or -1.</summary>
    public int ChestResource { get; init; } = -1;
    public int ChestAmount { get; init; }

    /// <summary>Fraction of each ore kept on death this round (base plus Emergency Beacon).</summary>
    public float DeathKeep { get; init; } = 0.5f;

    /// <summary>Motherlode bosses cracked this round.</summary>
    public int MotherlodesCracked { get; init; }

    /// <summary>The sector sends the Motherlode (HIGH RISK).</summary>
    public bool Boss { get; init; }

    /// <summary>Id of the ship flown.</summary>
    public string Ship { get; init; } = "";

    /// <summary>The ship this round unlocked (a win with the newest ship), or null.</summary>
    public ShipDef? UnlockedShip { get; set; }
}

/// <summary>The cargo outcome table (GDD 9.1).</summary>
public static class CargoRules
{
    /// <summary>Ore banked from <paramref name="cargo"/> for an outcome, before the Survivor chest.</summary>
    public static int[] Bank(int[] cargo, RoundOutcome outcome, DifficultyConfig difficulty) =>
        Bank(cargo, outcome, difficulty, difficulty.DeathCargoKeep);

    /// <param name="deathKeep">Fraction kept on death (difficulty.json deathCargoKeep plus Emergency Beacon).</param>
    public static int[] Bank(int[] cargo, RoundOutcome outcome, DifficultyConfig difficulty, float deathKeep)
    {
        var banked = new int[cargo.Length];
        for (var i = 0; i < cargo.Length; i++)
            banked[i] = outcome switch
            {
                // 100% + bonus, rounded half away from zero
                RoundOutcome.Survived => cargo[i]
                    + (int)Math.Round(cargo[i] * (double)difficulty.SurviveBonus, MidpointRounding.AwayFromZero),
                RoundOutcome.ReturnedEarly => cargo[i],
                // Each ore rounded down; the epsilon guards against 0.7f * 10 = 6.9999
                _ => (int)Math.Floor(cargo[i] * (double)deathKeep + 1e-6),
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
/// Resources banked across rounds plus lifetime stats (GDD 10.1 / 13.5). Persisted in save.json; it never holds
/// in-round cargo, which only reaches it when a round ends.
/// </summary>
public sealed class Inventory(int resourceCount)
{
    public int[] Amounts { get; private set; } = new int[resourceCount];

    /// <summary>All ore ever banked, by resource (rounds and hub pickups; spending doesn't lower it).</summary>
    public long[] LifetimeOre { get; private set; } = new long[resourceCount];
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

    /// <summary>Id of the ship picked in the Workshop ("" = the first).</summary>
    public string SelectedShip { get; set; } = "";

    /// <summary>HIGH RISK wins (Motherlode cracked, lasted to the end) per ship id.</summary>
    public Dictionary<string, int> WinsByShip { get; } = new();

    /// <summary>Banks ore directly (hub pickups); doesn't count as a round.</summary>
    public void Deposit(int resource, int amount)
    {
        if ((uint)resource >= (uint)Amounts.Length || amount <= 0)
            return;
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
        Array.Clear(Amounts);
        Array.Clear(LifetimeOre);
        RoundsPlayed = RoundsSurvived = RoundsReturned = RoundsDied = BestLevel = MotherlodesCracked = 0;
        BestSeconds = 0f;
        TotalOre = 0;
        RoundsBySector.Clear();
        ShipsUnlocked = 1;
        SelectedShip = "";
        WinsByShip.Clear();
    }

    /// <summary>Keeps amounts by index when resources.json gains or loses entries (hot reload).</summary>
    public void Resize(int count)
    {
        if (count == Amounts.Length)
            return;
        var amounts = new int[count];
        Array.Copy(Amounts, amounts, Math.Min(count, Amounts.Length));
        Amounts = amounts;
        var lifetime = new long[count];
        Array.Copy(LifetimeOre, lifetime, Math.Min(count, LifetimeOre.Length));
        LifetimeOre = lifetime;
    }
}
