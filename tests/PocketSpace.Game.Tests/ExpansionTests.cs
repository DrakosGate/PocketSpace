using System.Numerics;
using System.Text.Json;

namespace PocketSpace.Game.Tests;

public sealed class ExpansionTests
{
    private const float Dt = 1f / 60;
    private static PocketSpaceGame Game(params ModuleRoll[] items)
    {
        var config = GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));
        config.Difficulty.BudgetBase = config.Difficulty.BudgetPerLevel = config.Difficulty.BudgetPerMinute = 0;
        config.Difficulty.Swarms.Clear();
        var game = new PocketSpaceGame(config, 42);
        foreach (var item in items)
            Assert.True(game.Bank.Modules.RestoreFitted(item.Definition.ForHold ? Modules.Hold : "pocket", item));
        game.StartRound(42, false, "calm");
        game.Ship.Invulnerable = 0;
        return game;
    }

    private static Asteroid Rock(PocketSpaceGame game, Vector2 offset, AsteroidSize size = AsteroidSize.Small)
    {
        var rock = new Asteroid { Type = game.Config.Asteroids.Types[0], Radius = 6, Hp = 10, Size = size,
            Position = game.Ship.Position + offset };
        game.Asteroids.Add(rock);
        return rock;
    }

    [Fact]
    public void FocusCountsWeaponsButNotRanksAndNeverReducesBaseDamage()
    {
        var game = Game(new ModuleRoll("focus", ModuleRarity.Rare, 130));
        Assert.Equal(2.3f, game.Stats.Damage, 3);
        void Pick(CardKind kind)
        {
            var card = CardRoller.Pool(game.Loadout, game.Config).First(p => p.Card.Kind == kind).Card;
            if (kind == CardKind.NewWeapon && game.Loadout.Weapons.Count == 1)
                Assert.Contains("FOCUSED FIRE +130%>+80%", card.Delta);
            CardRoller.Apply(card, game.Loadout, game.Config);
            game.ApplyConfig(game.Config);
        }
        Pick(CardKind.WeaponUpgrade);
        Assert.Equal(2.3f, game.Stats.Damage, 3);
        Pick(CardKind.NewWeapon);
        Assert.Equal(1.8f, game.Stats.Damage, 3);
        var saved = game.CaptureRun();
        Assert.True(game.RestoreRun(saved));
        Assert.Equal(1.8f, game.Stats.Damage, 3);
        for (int i = 0; i < 2; i++)
            Pick(CardKind.NewWeapon);
        Assert.Equal(1, game.Stats.Damage);
    }

    [Fact]
    public void RapidCycleDoublesCadenceAndHalvesProjectileBeamAndDroneReach()
    {
        var game = Game(new ModuleRoll("rapid", ModuleRarity.Epic, 46));
        Assert.Equal(146, game.Stats.Hull);
        Assert.Equal(0.5f, game.Stats.Cooldown);
        var beam = new WeaponInstance(game.Config.FindWeapon("beam")!);
        var drones = new WeaponInstance(game.Config.FindWeapon("drones")!);
        game.Loadout.Weapons.AddRange([beam, drones]);
        game.Step(default, Dt);
        game.Step(new InputState { Fire = true }, Dt);
        var blaster = game.Loadout.Weapons[0];
        Assert.Equal(blaster.Stats.Cooldown / 2, blaster.Cooldown, 4);
        var shot = game.Bullets.First(b => b.Source == blaster);
        Assert.Equal(blaster.Stats.Life / 2 - Dt, shot.Life, 4);
        var segment = game.BeamSegment(beam);
        Assert.Equal(beam.Stats.Length / 2, Vector2.Distance(segment.Start, segment.End), 3);
        Assert.Equal((beam.Stats.Cooldown + beam.Stats.Duration) / 2, beam.Cooldown, 4);
        Assert.Equal(drones.Stats.Radius / 2, Vector2.Distance(game.Ship.Position, game.DronePositions(drones)[0]), 3);
    }

    [Theory]
    [InlineData(ProjectileKind.Bullet)]
    [InlineData(ProjectileKind.Pellet)]
    [InlineData(ProjectileKind.Shrapnel)]
    public void WideBoreCatchesAnOtherwiseMissedEdge(ProjectileKind kind)
    {
        float Hit(PocketSpaceGame g)
        {
            var rock = Rock(g, new(50, 0));
            g.Bullets.Add(new Bullet { Life = 1, Position = rock.Position + new Vector2(0, 7.5f), Kind = kind, Damage = 3 });
            g.Step(default, Dt);
            return rock.Hp;
        }
        Assert.Equal(10, Hit(Game()));
        Assert.Equal(7, Hit(Game(new ModuleRoll("bore", ModuleRarity.Epic, 200))));
    }

    [Fact]
    public void PlatingReducesImpactsAndGrazesWithoutReducingGunfire()
    {
        var plate = new ModuleRoll("plating", ModuleRarity.Rare, 50);
        var game = Game(plate);
        Rock(game, Vector2.Zero);
        game.Step(default, Dt);
        Assert.Equal(45, game.HullHp);
        float Graze(PocketSpaceGame g)
        {
            Rock(g, new Vector2(10, 0));
            g.Step(default, Dt);
            return 100 - g.HullHp;
        }
        Assert.Equal(Graze(Game()) / 2, Graze(Game(plate)));
        var heavy = Game(new ModuleRoll("plating", ModuleRarity.Epic, 79));
        Rock(heavy, Vector2.Zero, AsteroidSize.Large);
        heavy.Step(default, Dt);
        Assert.Equal(7.6f, heavy.HullHp, 2);
        game = Game(plate);
        game.EnemyShots.Add(new EnemyShot { Position = game.Ship.Position });
        game.Step(default, Dt);
        Assert.Equal(100 - game.Config.Difficulty.Combat.EliteDamage, game.HullHp);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EvasionCanDodgeBothLethalRocksAndEnemyProjectiles(bool gun)
    {
        var game = Game(new ModuleRoll("evasion", ModuleRarity.Epic, 39));
        int dodges = 0;
        for (int seed = 0; seed < 100; seed++)
        {
            game.StartRound(seed, false, "calm");
            game.Ship.Invulnerable = 0;
            if (gun)
                game.EnemyShots.Add(new EnemyShot { Position = game.Ship.Position, Boss = true });
            else
                Rock(game, Vector2.Zero, AsteroidSize.Large);
            game.Step(default, Dt);
            if (game.HullHp == 100)
                dodges++;
            if (!game.Ship.Alive)
                Assert.True(game.Bank.Modules.RestoreFitted("pocket", new ModuleRoll("evasion", ModuleRarity.Epic, 39)));
        }
        Assert.InRange(dodges, 20, 60);
    }

    [Fact]
    public void EmergencyWarpResumesWithoutInputButCannotSaveALethalHit()
    {
        var escape = new ModuleRoll("escape", ModuleRarity.Epic, 75);
        var game = Game(escape);
        var normal = game.WarpSeconds;
        game.Config.Difficulty.Combat.EliteDamage = 75;
        game.EnemyShots.Add(new EnemyShot { Position = game.Ship.Position });
        game.Step(default, Dt);
        Assert.True(game.EmergencyWarp);
        Assert.Equal(normal / 4, game.WarpSeconds);
        float progress = game.FleeProgress;
        Assert.True(game.RestoreRun(game.CaptureRun()));
        Assert.Equal(progress, game.FleeProgress);
        game.Resume();
        for (int i = 0; i < 180 && game.Phase == GamePhase.Playing; i++)
            game.Step(default, Dt);
        Assert.Equal(RoundOutcome.ReturnedEarly, game.LastResult!.Outcome);
        game = Game(escape);
        Rock(game, Vector2.Zero);
        game.Step(default, Dt);
        Assert.Equal(RoundOutcome.Died, game.LastResult!.Outcome);
    }

    [Fact]
    public void DronesFetchOnlyNearbyIronAcrossTheSeamAndResumeInFlight()
    {
        var g = Game(new ModuleRoll("drones", ModuleRarity.Common, 90));
        g.Ship.Position = new(10, 100);
        void Drop(int resource, int dx) => g.Pickups.Add(new Pickup { Kind = PickupKind.Ore, Resource = resource,
            Position = g.Wrap(g.Ship.Position + new Vector2(dx, 0)), Value = 1, Life = 8 });
        Drop(0, -86);
        Drop(0, 96);
        Drop(1, 80);
        for (int i = 0; i < 20; i++)
            g.Step(default, Dt);
        Assert.Equal(0, g.Cargo[0]);
        Assert.True(g.RestoreRun(g.CaptureRun()));
        g.Resume();
        for (int i = 0; i < 20; i++)
            g.Step(default, Dt);
        Assert.Equal(1, g.Cargo[0]);
        Assert.Equal(0, g.Cargo[1]);
        Assert.Equal(2, g.Pickups.Count);
    }

    [Fact]
    public void OldSaveKeepsPurchasedFeaturesAndFittedSlots()
    {
        var storage = new MemorySaveStorage();
        storage.WriteAtomic(SaveSystem.FileName, JsonSerializer.Serialize(new { version = 1,
            upgrades = new Dictionary<string, int> { ["flSalvage"] = 1, ["pocket.pnCrimson"] = 1, ["msWeapons"] = 1 },
            modules = new { racks = new { hold = new[] { new { id = "locker", rarity = 0, amount = 135, mask = 8 } } } } }));
        var game = Game();
        game.Saves = new SaveSystem(storage);
        game.LoadSave();
        Assert.Equal(4, game.Bank.Modules.HoldSlots);
        Assert.Equal(1, game.Upgrades["holdHangar"]);
        Assert.Equal(1, game.Upgrades["holdAcademy"]);
        Assert.Equal(1, game.Upgrades["holdLivery"]);
        Assert.Equal(135, game.Bank.Modules.At(Modules.Hold, 3)!.Item.Amount);
    }
}
