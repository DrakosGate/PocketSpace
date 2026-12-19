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
        game.Upgrades[HoldMapLayout.Fittings] = 1;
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

    private static Bullet Fire(PocketSpaceGame game)
    {
        game.Step(default, Dt);
        game.Step(new InputState { Fire = true }, Dt);
        return game.Bullets[0];
    }

    [Fact]
    public void BroadsideRotatesBulletsAndBeamAndReducesCadence()
    {
        var g = Game(new ModuleRoll("broadside", ModuleRarity.Rare, 80));
        var beam = new WeaponInstance(g.Config.FindWeapon("beam")!);
        g.Loadout.Weapons.Add(beam);
        var main = Fire(g);
        Assert.Equal(3, g.Bullets.Count);
        Assert.Equal(1 / 0.7f, g.Stats.Cooldown, 4);
        Assert.Equal(-g.Bullets[1].Velocity, g.Bullets[2].Velocity);
        for (int lane = 1; lane <= 2; lane++)
        {
            var side = g.Bullets[lane];
            Assert.Equal(main.Damage * 0.8f, side.Damage, 4);
            Assert.Equal(0, Vector2.Dot(main.Velocity, side.Velocity), 3);
            var segment = g.BeamSegment(beam, lane);
            Assert.True(Vector2.Dot(segment.End - segment.Start, side.Velocity) > 0);
        }
    }

    [Fact]
    public void GlassAndKineticTradeSurvivalOrStationaryDamageForPower()
    {
        var basic = Fire(Game()).Damage;
        var g = Game(new ModuleRoll("glass", ModuleRarity.Legendary, 250));
        Assert.Equal(50, g.HullHp);
        Assert.Equal(3.5f * basic, Fire(g).Damage, 4);
        var battery = new ModuleRoll("kinetic", ModuleRarity.Rare, 150);
        Assert.Equal(0.65f * basic, Fire(Game(battery)).Damage, 4);
        g = Game(battery);
        g.Ship.Velocity = new(0, g.Stats.MaxSpeed);
        Assert.InRange(Fire(g).Damage, basic * 2.3f, basic * 2.501f);
    }

    [Fact]
    public void EventHorizonFrontLoadsDamageAndSlowsShotsOverTime()
    {
        var g = Game(new ModuleRoll("horizon", ModuleRarity.Rare, 175));
        var initial = Fire(g);
        var regular = Fire(Game());
        Assert.True(initial.Damage > 2 * regular.Damage);
        for (int i = 0; i < 12; i++)
            g.Step(default, Dt);
        Assert.True(g.Bullets[0].Velocity.Length() < initial.Velocity.Length());
        Assert.True(g.Bullets[0].Damage < initial.Damage);
        Assert.True(g.RestoreRun(g.CaptureRun()));
        Assert.Equal(initial.Damage * MathF.Exp(-3 * Dt * 12), g.Bullets[0].Damage, 3);
    }

    [Theory]
    [InlineData(75, 0)]
    [InlineData(76, 1)]
    public void LastStandRequiresLessThanQuarterHull(int damage, float bonus)
    {
        var g = Game(new ModuleRoll("stand", ModuleRarity.Rare, 100));
        g.Config.Difficulty.Combat.EliteDamage = damage;
        g.EnemyShots.Add(new EnemyShot { Position = g.Ship.Position });
        g.Step(default, Dt);
        Assert.Equal(bonus, g.StandBonus);
        Assert.True(g.HullDamaged);
        Assert.Equal(Fire(Game()).Damage * (1 + bonus), Fire(g).Damage, 3);
        var weapon = g.Loadout.Weapons[0];
        Assert.Equal(weapon.Stats.Cooldown / (1 + bonus), weapon.Cooldown, 4);
    }

    [Fact]
    public void SalvageArmourWaitsForSafetyAndOnlySpendsRunIron()
    {
        var g = Game(new ModuleRoll("salvage", ModuleRarity.Rare, 50));
        g.Bank.Amounts[0] = 80;
        g.Cargo[0] = 9;
        Assert.Equal(1, g.ArmorPlates);
        Rock(g, Vector2.Zero);
        g.Step(default, Dt);
        Assert.Equal(0, g.ArmorPlates);
        Assert.False(g.HullDamaged);
        g.Cargo[0] = 10;
        for (int i = 0; i < 300; i++)
            g.Step(default, Dt);
        Assert.Equal(0, g.ArmorPlates);
        g.Cargo[0] = 9;
        for (int i = 0; i < 90; i++)
            g.Step(default, Dt);
        Assert.Equal(0, g.ArmorPlates);
        g.Cargo[0]++;
        g.Step(default, Dt);
        Assert.Equal(1, g.ArmorPlates);
        Assert.Equal(0, g.Cargo[0]);
        Assert.Equal(80, g.Bank.Amounts[0]);
    }

    [Fact]
    public void GravitonCoreProtectsCapturedRockUntilItStrikesAnother()
    {
        var g = Game(new ModuleRoll("gravity", ModuleRarity.Epic, 270));
        Rock(g, Vector2.Zero);
        g.Step(default, Dt);
        Assert.Equal(100, g.HullHp);
        Assert.Equal(1, Assert.Single(g.Asteroids).Orbit);
        Assert.True(g.RestoreRun(g.CaptureRun()));
        g.Resume();
        var captive = Assert.Single(g.Asteroids);
        Assert.Equal(1, captive.Orbit);
        Assert.False(g.Hittable(captive));
        var target = Rock(g, captive.Position - g.Ship.Position, AsteroidSize.Medium);
        target.Hp = 100;
        g.Step(default, Dt);
        Assert.DoesNotContain(captive, g.Asteroids);
        Assert.Equal(81.5f, target.Hp, 3);
    }

    [Fact]
    public void CorruptionChangesBenefitAndPenaltyTogether()
    {
        var g = Game(new ModuleRoll("bore", ModuleRarity.Epic, 200, true));
        Assert.Equal(4, g.Stats[Stat.ProjectileSize]);
        Assert.Equal(Fire(Game()).Velocity.Length() * 0.6f, Fire(g).Velocity.Length(), 3);
        var corrupted = Game(new ModuleRoll("focus", ModuleRarity.Rare, 130, true));
        Assert.Equal(70, corrupted.HullHp);
        Assert.Equal(3.6f, corrupted.Stats.Damage, 3);
    }

    [Fact]
    public void ReactorChangesThreatOrSpeedAndCopperRushSurvivesResume()
    {
        var g = Game();
        g.Config.Difficulty.BudgetBase = 10;
        float target = g.ThreatTarget;
        g.Upgrades["holdReactor"] = g.Upgrades["holdOffice"] = 1;
        g.Bank.Hold.Experiment = Experiment.Overrun;
        g.StartRound(17, false, "calm");
        Assert.Equal(target * 1.8f, g.ThreatTarget, 3);

        g.Config.Difficulty.BudgetBase = 0;
        g.Bank.Hold.Experiment = Experiment.Velocity;
        g.Bank.Hold.Contract = Contract.Copper;
        g.StartRound(18, false, "calm");
        var moving = Rock(g, new(80, 0));
        moving.BaseVelocity = new(10, 0);
        g.Step(default, Dt);
        g.Step(default, Dt);
        Assert.Equal(16, moving.Velocity.Length(), 3);
        g.Asteroids.Clear();
        var copper = g.Config.Asteroids.Types.First(t => t.Id == "copper");
        for (int i = 0; i < 100; i++)
        {
            var rock = Rock(g, new(55, 0));
            rock.Type = copper;
            g.Bullets.Add(new Bullet { Life = 1, Position = rock.Position, Damage = 15 });
            g.Step(default, Dt);
            g.Pickups.Clear();
            if (i == 49)
            {
                Assert.True(g.RestoreRun(g.CaptureRun()));
                g.Resume();
                Assert.Equal(50, g.CopperBroken);
            }
        }
        Assert.Equal("COPPER 100/100", g.ContractStatus);
        g.ReturnEarly();
        Assert.Equal(1, g.Bank.Hold.ContractsWon);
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
