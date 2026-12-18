using System.Numerics;

namespace PocketSpace.Game.Tests;

public class HullLossTests
{
    private const float Dt = 1 / 60f;

    private static GameConfig Config() => GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));

    [Fact]
    public void AllHullsLaunchBareAndStayBareWithoutResearchOrCards()
    {
        foreach (var ship in Config().Ships.Ships)
        {
            var g = new PocketSpaceGame(ship.View, 9);
            g.StartRound(9, false, "calm");
            for (var i = 0; i < 120; i++)
                g.Step(default, Dt);
            Assert.Equal(0, g.ShieldCharges);
            Assert.Equal(0, g.ArmorPlates);
            Assert.Equal(0, g.ShieldHp);
            Assert.Equal(0, g.ArmorHp);
        }
    }

    [Fact]
    public void CriticalHullWarnsAfterGunfireAndArcsFadeWithoutRestoringHealth()
    {
        var game = new PocketSpaceGame(Config(), 9);
        game.StartRound(9, false, "calm");
        game.Ship.Invulnerable = 0;
        game.Asteroids.Clear();
        for (var i = 0; i < 3; i++)
        {
            game.EnemyShots.Add(new EnemyShot { Position = game.Ship.Position });
            for (var t = 0; t < 32; t++)
                game.Step(default, Dt);
        }
        Assert.True(game.HullCritical);
        Assert.True(game.DamageDisplay > 0);
        var hull = game.HullHp;
        for (var i = 0; i < 155; i++)
            game.Step(default, Dt);
        Assert.Equal(0, game.DamageDisplay);
        Assert.Equal(hull, game.HullHp);
        Assert.Equal(0, game.ShieldHp);
    }

    [Fact]
    public void HoldAndBaseCapEachOreWithoutTrimmingAnOlderBalance()
    {
        BalanceLog? result = null;
        var g = new PocketSpaceGame(Config(), 9) { RecordBalance = entry => result = entry };
        g.Bank.Amounts[0] = 980;
        g.Bank.Amounts[1] = 1400;
        g.StartRound(9, false, "calm");
        g.Ship.Invulnerable = 1000;
        g.Step(default, Dt);
        for (var i = 0; i < 3; i++)
            g.Pickups.Add(new Pickup { Kind = PickupKind.Ore, Resource = i, Value = 120, Position = g.Ship.Position, Life = 5f });
        g.Step(default, Dt);
        Assert.Equal(new[] { 99, 99, 99 }, g.Cargo.Take(3));
        for (var t = 0; t < 360 && g.Phase == GamePhase.Playing; t++)
            g.Step(new InputState { Interact = true }, Dt);
        Assert.Equal(RoundOutcome.ReturnedEarly, g.LastResult!.Outcome);
        Assert.Equal(new[] { 999, 1400, 99 }, g.Bank.Amounts.Take(3));
        Assert.Equal(179, g.LastResult.Overflow);
        Assert.Equal(63, result!.HoldOverflow);
        Assert.Equal(179, result.BaseOverflow);
        g.Bank.Deposit(1, 100);
        Assert.Equal(1400, g.Bank.Amounts[1]);
    }

    [Fact]
    public void EveryRankCanBeFundedWithFullyExpandedStorage()
    {
        var config = Config();
        foreach (var ship in config.Ships.Ships)
            foreach (var tree in new[] { ship.View.Upgrades, ship.View.Upgrades.Mastery!, ship.PaintTree, config.Fleet })
                foreach (var def in tree.Upgrades)
                    Assert.True(UpgradeRules.Cost(tree, def, def.MaxLevel).Max() <= 3996, def.Id);
    }

    [Fact]
    public void LossStripsTheHullButKeepsMasteryResearchAndBankedOre()
    {
        var g = new PocketSpaceGame(Config(), 9);
        g.Bank.ShipsUnlocked = 2;
        Assert.True(g.SelectShip("hauler"));
        var paint = g.CurrentShip.PaintTree.Upgrades[0];
        g.Upgrades[paint.Id] = 1;
        g.Bank.Wearing["hauler"] = new() { [paint.Branch] = paint.Id };
        g.Upgrades["spareParts"] = 1;
        g.Upgrades["hlPlates"] = 1;
        g.Upgrades["hlmHull"] = 1;
        g.Upgrades["flSalvage"] = 3;
        g.Upgrades["baseStorage"] = 1;
        g.Bank.Amounts[0] = 71;
        g.StartRound(9, false, "calm");
        g.Cargo[0] = 99;
        Assert.Equal(198, g.HoldCapacity);
        Assert.Equal(1998, g.Stats.BaseCapacity);
        Crash(g);
        Assert.Equal(0, g.Upgrades["hlPlates"]);
        Assert.Equal(0, g.Upgrades[paint.Id]);
        Assert.Null(g.Worn(paint.Branch));
        Assert.Equal(1, g.Upgrades["hlmHull"]);
        Assert.Equal(1, g.Upgrades["spareParts"]);
        Assert.Equal(3, g.Upgrades["flSalvage"]);
        Assert.Equal(71, g.Bank.Amounts[0]);
        Assert.Equal(2, g.ShipsUnlocked);
        Assert.Equal(56, g.HullPrice(g.CurrentShip));
        Assert.Equal(0, g.HullPrice(g.Ships[0]));
        Assert.Equal("pocket", g.Bank.SelectedShip);
        Assert.True(g.NeedsReplacement(g.CurrentShip));
        Assert.All(g.LastResult!.Banked, amount => Assert.Equal(0, amount));
    }

    [Fact]
    public void PocketReplacementIsFreeEvenWithAnEmptyBank()
    {
        var g = new PocketSpaceGame(Config(), 9);
        g.Upgrades["spareParts"] = 1;
        g.StartRound(9, false, "calm");
        Crash(g);
        Assert.Equal(0, g.Upgrades["spareParts"]);
        Assert.False(g.NeedsReplacement(g.CurrentShip));
        Assert.Empty(g.Bank.LostHulls);
        g.StartRound(9, false, "calm");
        Assert.Equal(100, g.HullHp);
    }

    // A large rock destroys even a protected ship.
    private static void Crash(PocketSpaceGame game)
    {
        var radius = game.Config.Asteroids.Sizes.Get(AsteroidSize.Large).Radius;
        game.Ship.Invulnerable = 0f;
        game.Asteroids.Add(
            new Asteroid
            {
                Type = game.Config.Asteroids.Types.Find(t => t.Id == "iron")!,
                Size = AsteroidSize.Large,
                Position = game.Ship.Position,
                Radius = radius,
                Hp = 1000f,
                Shape = [new Vector2(radius, 0), new Vector2(0, radius), new Vector2(-radius, 0)],
            }
        );
        game.Step(default, Dt);
        Assert.Equal(RoundOutcome.Died, game.LastResult!.Outcome);
    }
}
