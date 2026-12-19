namespace PocketSpace.Game;

public sealed partial class PocketSpaceGame
{
    public const int HaulerGoal = 200;

    // After Hauler, one qualifying return can match several methods. Keep every possible pairing until
    // a different return can supply the other method. Only the next hull is ever in play.
    private sealed record Feat(string Goal, string[] Routes, int Target);
    private static readonly Dictionary<string, Feat> Feats = new()
    {
        ["interceptor"] = new("10 kills", ["CHARGED", "CHOKE", "LANCE"], 10),
        ["carrier"] = new("10 kills", ["HUNTERS", "SWARM", "CLUSTER MINES"], 10),
        ["destroyer"] = new("3 targets in one hit", ["TORPEDO", "FORK", "NOVA"], 3),
        ["swordfish"] = new("5 kills within 45 px", ["WIDE FAN", "RING", "FORWARD GUN"], 5),
        ["turret"] = new("10 kills inside the circle", ["SWEEP", "MINE LAYER", "ORBIT DRONES"], 10),
    };

    private readonly double[] _featCounts = new double[3];
    private string? _featHull;
    public bool ShowHoldZone => _featHull == "turret" && Phase == GamePhase.Playing;
    public const float HoldZoneRadius = 38;

    public string FeatHint
    {
        get
        {
            if (NextLockedShip is not { } next)
                return "EVERY SHIP UNLOCKED";
            var label = $"[Next Unlock] {DisplayName(next.Name)}:";
            if (next.Id == "hauler")
            {
                var progress = Bank.HaulerDelivered > 0 ? $" ({Bank.HaulerDelivered}/{HaulerGoal})" : "";
                return $"{label} Deliver {HaulerGoal} Ore back to {HoldName}{progress}";
            }
            if (!Feats.TryGetValue(next.Id, out var feat))
                return label;
            var prior = Bank.FeatMethods.GetValueOrDefault(next.Id);
            var routes = feat.Routes.Where((_, i) => prior != (1 << i));
            return $"{label} {feat.Goal} ({(prior == 0 ? 0 : 1)}/2)\n{string.Join(" / ", routes.Select(DisplayName))}";
        }
    }

    private void ResetFeat()
    {
        _featHull = NextLockedShip?.Id;
        Array.Clear(_featCounts);
    }

    // Only direct weapon breaks count. The launch key freezes the path before any upgrade.
    private void FeatBreak(Asteroid rock, string? source)
    {
        if (_featHull is null or "hauler" || source == null || rock.Elite != null || rock.BossPart != BossPart.None)
            return;
        var key = source.AsSpan();
        var split = key.IndexOf('/');
        if (split < 0)
            return;
        var weapon = key[..split];
        var path = key[(split + 1)..];
        var end = path.IndexOf('/');
        if (end < 0)
            return;
        path = path[..end];
        int slot = _featHull switch
        {
            "interceptor" => path switch { "charged" => 0, "choke" => 1, "lance" => 2, _ => -1 },
            "carrier" => path switch { "hunters" => 0, "swarm" => 1, _ => weapon is "clustermines" ? 2 : -1 },
            "swordfish" when WrappedDistanceSq(Ship.Position, rock.Position) <= 45 * 45 =>
                path is "wide" ? 0 : path is "ring" ? 1 :
                weapon is "blaster" or "gatling" or "breaker" or "orecrusher" or "needler" or "raildriver"
                    or "battery" or "dreadnought" or "harpoon" or "trident" or "autocannon" or "citadel" ? 2 : -1,
            "turret" when WrappedDistanceSq(Ship.Position, Centre) <= HoldZoneRadius * HoldZoneRadius =>
                path is "sweep" ? 0 : weapon is "mines" ? 1 : weapon is "drones" ? 2 : -1,
            _ => -1,
        };
        if (slot >= 0)
            _featCounts[slot]++;
    }

    private void FeatFormation(int method, List<Asteroid> targets)
    {
        if (_featHull != "destroyer")
            return;
        int hits = 0;
        foreach (var rock in targets)
            if (rock.Hp > 0 && !BossShielded(rock))
                hits++;
        _featCounts[method] = Math.Max(_featCounts[method], hits);
    }

    private bool CompleteFeat(RoundResult result)
    {
        if (NextLockedShip is not { } next || _featHull != next.Id)
            return false;
        if (next.Id == "hauler")
        {
            // Only physical cargo accepted into the Hold counts. Exclude bonuses, chest and overflow.
            var delivered = result.Outcome == RoundOutcome.Died ? 0 :
                result.Banked.Select((n, i) => Math.Min(n, result.Collected[i])).Sum();
            Bank.HaulerDelivered = Math.Min(HaulerGoal, Bank.HaulerDelivered + delivered);
            if (_balance != null)
            {
                _balance.FeatHull = next.Id;
                _balance.OreDelivered = delivered;
                _balance.FeatProgress = [Bank.HaulerDelivered];
                _balance.FeatCompleted = Bank.HaulerDelivered >= HaulerGoal;
            }
            return Bank.HaulerDelivered >= HaulerGoal;
        }
        if (!Feats.TryGetValue(next.Id, out var feat))
            return false;
        int eligible = 0;
        for (int i = 0; i < 3; i++)
            if (_featCounts[i] >= feat.Target)
                eligible |= 1 << i;
        var prior = Bank.FeatMethods.GetValueOrDefault(next.Id);
        if (result.Outcome == RoundOutcome.Died)
            eligible = 0;
        var complete = prior != 0 && eligible != 0 && System.Numerics.BitOperations.PopCount((uint)(prior | eligible)) >= 2;
        if (eligible != 0)
            Bank.FeatMethods[next.Id] = prior | eligible;
        if (_balance != null)
        {
            _balance.FeatHull = next.Id;
            _balance.FeatProgress = [.. _featCounts];
            _balance.FeatEligible = eligible;
            _balance.FeatCompleted = complete;
        }
        return complete;
    }
}
