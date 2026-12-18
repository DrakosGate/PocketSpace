namespace PocketSpace.Game;

public sealed partial class PocketSpaceGame
{
    // One qualifying return can match several methods. Keep every possible pairing until
    // a different return can supply the other method. Only the next hull is ever in play.
    private sealed record Feat(string Goal, string[] Routes, int Target);
    private static readonly Dictionary<string, Feat> Feats = new()
    {
        ["hauler"] = new("BANK 100 ORE. CARRY FOR 45S", ["MAGNET COIL", "ORE YIELD", "CARGO HOOKS"], 45),
        ["interceptor"] = new("10 KILLS", ["CHARGED", "CHOKE", "LANCE"], 10),
        ["carrier"] = new("10 KILLS", ["HUNTERS", "SWARM", "CLUSTER MINES"], 10),
        ["destroyer"] = new("3 TARGETS IN ONE HIT", ["TORPEDO", "FORK", "NOVA"], 3),
        ["swordfish"] = new("5 KILLS WITHIN 45 PX", ["WIDE FAN", "RING", "FORWARD GUN"], 5),
        ["turret"] = new("10 KILLS INSIDE THE CIRCLE", ["SWEEP", "MINE LAYER", "ORBIT DRONES"], 10),
    };

    private readonly double[] _featCounts = new double[3];
    private string? _featHull;
    public bool ShowHoldZone => _featHull == "turret" && Phase == GamePhase.Playing;
    public const float HoldZoneRadius = 38;

    public string FeatHint
    {
        get
        {
            if (NextLockedShip is not { } next || !Feats.TryGetValue(next.Id, out var feat))
                return "EVERY SHIP UNLOCKED";
            var prior = Bank.FeatMethods.GetValueOrDefault(next.Id);
            var routes = feat.Routes.Where((_, i) => prior != (1 << i));
            return $"{next.Name} {(prior == 0 ? 0 : 1)}/2   {feat.Goal}\n{string.Join(" / ", routes)}";
        }
    }

    private void ResetFeat()
    {
        _featHull = NextLockedShip?.Id;
        Array.Clear(_featCounts);
    }

    private void TrackFreight(float dt)
    {
        if (_featHull != "hauler")
            return;
        if (Loadout.PassiveLevel("magnet") > 0) _featCounts[0] += dt;
        if (Loadout.PassiveLevel("yield") > 0) _featCounts[1] += dt;
        if (Loadout.PassiveLevel("hooks") > 0) _featCounts[2] += dt;
    }

    // Only direct weapon breaks count. The launch key freezes the path before any upgrade.
    private void FeatBreak(Asteroid rock, string? source)
    {
        if (_featHull == null || source == null || rock.Elite != null || rock.BossPart != BossPart.None)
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
        if (NextLockedShip is not { } next || _featHull != next.Id || !Feats.TryGetValue(next.Id, out var feat))
            return false;
        int eligible = 0;
        for (int i = 0; i < 3; i++)
            if (_featCounts[i] >= feat.Target)
                eligible |= 1 << i;
        var prior = Bank.FeatMethods.GetValueOrDefault(next.Id);
        // Chest and completion pay cannot substitute for bringing home the ore.
        var cargo = result.Banked.Select((n, i) => Math.Min(n, result.Collected[i])).Sum();
        if (result.Outcome == RoundOutcome.Died || (next.Id == "hauler" && cargo < 100))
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
