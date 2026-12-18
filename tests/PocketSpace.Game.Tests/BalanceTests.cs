using Xunit.Abstractions;

namespace PocketSpace.Game.Tests;

/// <summary>
/// Balance pass #1 (GDD 15 Phase 5, 14.1): the demo pilot plays three full rounds from the hub with fixed seeds;
/// three successful trips should fund at least five starter upgrades. Losses return nothing.
/// </summary>
public class BalanceTests(ITestOutputHelper output)
{
    private const float Dt = 1 / 60f;

    internal sealed record SimResult(List<RoundResult> Rounds, int[] Bank, int Affordable, List<string> Bought);

    internal static SimResult SimulateRounds(GameConfig config, int seed, int rounds, bool god)
    {
        var game = new PocketSpaceGame(config, seed);
        game.SetPlayfieldSize(480, 270);
        // Flies hub -> wormhole -> round, no shopping; the balance target is for the Standard sector
        game.Bank.ClearedRisk["pocket"] = 1;
        var pilot = new DemoPilot { Dodge = !god, Wormhole = "standard" };
        var results = new List<RoundResult>();
        game.Event += (e, _) =>
        {
            if (e == GameEvent.RoundEnded && game.LastResult is { } r)
                results.Add(r);
        };
        var limit = rounds * 60 * (config.Difficulty.RoundSeconds * config.Difficulty.FindWormhole("standard").Stages + 180);
        for (var i = 0; i < limit && !(results.Count >= rounds && game.Phase == GamePhase.Home); i++)
        {
            if (god)
                game.Ship.Invulnerable = 0.5f; // like --god: the bot doesn't dodge, so this stands in for a player who survives
            game.Step(pilot.Read(game), Dt);
        }
        Assert.Equal(rounds, results.Count);
        var (count, bought) = UpgradeRules.AffordableFirstLevels(config.Upgrades, game.Bank.Amounts);
        return new SimResult(results, (int[])game.Bank.Amounts.Clone(), count, bought);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlySuccessfulTripsFundTheWorkshop(bool survivor)
    {
        var config = GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));
        var names = config.Resources.Resources.Select(r => r.Name[..2]).ToArray();
        var affordable = new List<int>();
        foreach (var seed in new[] { 11, 22, 33, 44, 55 })
        {
            var sim = SimulateRounds(config, seed, 3, survivor);
            foreach (var r in sim.Rounds)
                output.WriteLine(
                    $"seed {seed}: {r.Outcome,-13} {(int)r.Seconds / 60}:{(int)r.Seconds % 60:00} lv {r.Level,2} broken {r.AsteroidsBroken,3} "
                        + $"hold [{string.Join(' ', r.Collected)}] banked [{string.Join(' ', r.Banked)}]"
                );
            output.WriteLine(
                $"seed {seed}: bank after 3 rounds [{string.Join(' ', sim.Bank.Select((a, i) => $"{names[i]} {a}"))}] -> "
                    + $"{sim.Affordable} first-level upgrades ({string.Join(", ", sim.Bought)})"
            );
            foreach (var loss in sim.Rounds.Where(r => r.Outcome == RoundOutcome.Died))
                Assert.All(loss.Banked, amount => Assert.Equal(0, amount));
            affordable.Add(sim.Affordable);
        }
        affordable.Sort();
        output.WriteLine($"affordable after 3 rounds: {string.Join(' ', affordable)} (median {affordable[2]})");
        if (survivor)
            Assert.True(affordable[2] >= 5, $"median {affordable[2]} first-level upgrades after 3 rounds; target is 5");
    }
}
