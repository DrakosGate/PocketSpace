using System.Numerics;

namespace PocketSpace.Game.Tests;

public sealed class UpgradeValueTests
{
    private const float Dt = 1f / 60;

    private static PocketSpaceGame Game(string ship, params (string Id, int Level)[] upgrades)
    {
        var view = GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data")).FindShip(ship).View;
        var diff = view.Difficulty;
        diff.BudgetBase = diff.BudgetPerLevel = diff.BudgetPerMinute = 0;
        var game = new PocketSpaceGame(view, 42);
        foreach (var (id, level) in upgrades)
            game.Upgrades[id] = level;
        game.StartRound(42, false, "calm");
        game.Ship.Invulnerable = 0;
        return game;
    }

    private static IEnumerable<Card> Pool(PocketSpaceGame g) => CardRoller.Pool(g.Loadout, g.Config).Select(p => p.Card);

    private static Card Take(PocketSpaceGame g, string id)
    {
        var card = Pool(g).Single(c => c.Id == id);
        CardRoller.Apply(card, g.Loadout, g.Config);
        g.ApplyConfig(g.Config);
        return card;
    }

    private static void Rock(PocketSpaceGame g, Vector2 at, AsteroidSize size = AsteroidSize.Small, float hp = 1)
    {
        g.Asteroids.Add(new Asteroid { Type = g.Config.Asteroids.Types[0], Size = size, Position = at, Radius = 6, Hp = hp });
    }

    private static void Drop(PocketSpaceGame g, float distance, PickupKind kind = PickupKind.Ore, float pull = 0f)
    {
        g.Pickups.Add(new Pickup
        {
            Position = g.Ship.Position + new Vector2(distance, 0), Kind = kind, Value = 1,
            Life = g.Config.Asteroids.Drops.OreLifetime, Pull = pull,
        });
    }

    [Fact]
    public void HooksCatchPassingOreWithinRangeButDoNotExtendItOrScoopXp()
    {
        var g = Game("pocket");
        Assert.Contains("ORE SCOOP 9PX>36PX", Take(g, "hooks").Delta);
        Drop(g, 35);
        Drop(g, 35, PickupKind.Xp);
        Drop(g, 40);
        g.Step(default, Dt);
        Assert.Equal(1, g.Cargo[0]);
        Assert.Equal(0, g.Xp);
        Assert.True(g.Pickups.Single(p => p.Kind == PickupKind.Xp).Velocity.X < 0);
        Assert.Equal(Vector2.Zero, g.Pickups.Single(p => p.Kind == PickupKind.Ore).Velocity);

        var coil = Take(g, "magnet");
        Assert.Contains("ORE 36>43.2PX", coil.Delta);
        Assert.Contains("XP 54>64.8PX", coil.Delta);
        g.Step(default, Dt);
        Assert.Equal(2, g.Cargo[0]);
        Assert.Equal(PickupKind.Xp, Assert.Single(g.Pickups).Kind);
    }

    [Fact]
    public void HooksShowOnlyDistantOreReelingInAcrossTheScreenEdge()
    {
        var g = Game("pocket");
        Take(g, "hooks");
        for (var i = 0; i < 60; i++)
            g.Step(default, Dt); // past the arrival fade

        g.Ship.Position = new Vector2(10, 120);
        Drop(g, g.Width - 30); // 30 px to the left, across the seam
        Drop(g, 5);
        Drop(g, 5, PickupKind.Xp);
        g.Step(default, Dt);
        Assert.Equal(2, g.Cargo[0]);
        var hook = Assert.Single(g.Effects, e => e.Kind == EffectKind.CargoHook);

        var canvas = new Canvas((int)g.Width, (int)g.Height);
        uint Pixel(int x) => canvas.Pixels[120 * canvas.Width + x];
        GameRenderer.Draw(g, canvas);
        Assert.Equal(GameRenderer.FlashColor, Pixel(canvas.Width - 15));
        Assert.Equal(GameRenderer.FlashColor, Pixel(0));
        Assert.NotEqual(GameRenderer.FlashColor, Pixel(canvas.Width / 2));

        g.Settings.ReduceFlashes = true;
        GameRenderer.Draw(g, canvas);
        Assert.Equal(GameRenderer.HitFlash(hook.Color, true), Pixel(0));

        for (var i = 0; i < 12; i++)
            g.Step(default, Dt);
        Assert.DoesNotContain(g.Effects, e => e.Kind == EffectKind.CargoHook);
    }

    [Fact]
    public void FullyUpgradedHaulerStillHasToFlyForDistantOre()
    {
        var g = Game("hauler", ("hlTractor", 5), ("hlmCargo", 15), ("flTugs", 5));
        g.SetPlayfieldSize(286, 407);
        g.Ship.Position = new Vector2(5, 200);
        for (var i = 0; i < 5; i++)
            Take(g, "magnet");
        Take(g, "hooks");
        Take(g, "coreDrill");
        Assert.Equal(130f, g.Stats.OreScoopRadius(g.Config.Ship), 3);
        Drop(g, 160); // Wraps to 126px.
        Drop(g, 140);
        for (var i = 0; i < 120; i++)
            g.Step(default, Dt);
        Assert.Equal(1, g.Cargo[0]);
        Assert.Equal(Vector2.Zero, Assert.Single(g.Pickups).Velocity);
    }

    [Fact]
    public void TugsStrengthenThePullAndTheLocalMagnetHelpsRetrieveWeaponDrops()
    {
        var g = Game("pocket", ("flTugs", 5));
        var preview = MetaRenderer.Preview(g, g.Config.Upgrades.Find("magnetCoil")!);
        Assert.Contains("ORE 36>39.6PX", preview);
        Assert.Contains("XP 54>59.4PX", preview);
        Assert.Equal(36f, g.Stats.OreRange(g.Config.Ship));
        Drop(g, 30);
        Drop(g, 50, PickupKind.Xp);
        Drop(g, 60, pull: 420);
        g.Step(default, Dt);
        Assert.Equal(-8f, g.Pickups[0].Velocity.X, 3);
        Assert.Equal(-8f, g.Pickups[1].Velocity.X, 3);
        Assert.Equal(Vector2.Zero, g.Pickups[2].Velocity);
        for (var i = 0; i < 20; i++)
            g.Step(default, Dt);
        Assert.True(g.Pickups[^1].Velocity.X < 0);
        var previous = g.Pickups[^1].Velocity.X;
        for (var i = 0; i < 4; i++)
            Take(g, "magnet");
        g.Step(default, Dt);
        Assert.True(previous - g.Pickups[^1].Velocity.X > 420 * 1.5f * Dt);
    }

    [Theory]
    [InlineData("pocket", "msMining")]
    [InlineData("hauler", "hlmCargo")]
    [InlineData("destroyer", "ddmSalvage")]
    [InlineData("interceptor", "ibmSalvage")]
    public void MasteryImprovesCloseCollectionWithoutExtendingTheMagnet(string ship, string id)
    {
        var g = Game(ship, (id, 1));
        var radius = g.Config.Ship.Radius + g.Config.Ship.PickupRadius;
        Assert.Equal(1f, g.Stats.Magnet);
        Assert.Equal(radius + 0.5f, g.Stats.ScoopRadius);
        Drop(g, radius + 0.25f);
        Drop(g, radius + 0.25f, PickupKind.Xp);
        g.Step(default, Dt);
        Assert.Empty(g.Pickups);
        Assert.Equal(1, g.Cargo[0]);
        Assert.Equal(1, g.Xp);
    }

    [Fact]
    public void OldMagnetisedRanksBecomeCoreDrillAndCarrierStillHasFiveModChoices()
    {
        var old = Game("carrier");
        var mod = old.Config.FindMod("coreDrill")!;
        mod.Id = "magnetised";
        old.Loadout.Mods.Add(new ModInstance(mod, 2));
        var restored = Game("carrier");
        Assert.Equal(5, Pool(restored).Count(c => c.Kind == CardKind.NewMod));
        Assert.True(restored.RestoreRun(old.CaptureRun()));
        Assert.Equal(2, restored.Loadout.ModLevel("coreDrill"));
        Assert.DoesNotContain(Pool(restored), c => c.Id == "magnetised");
        Assert.Contains("BONUS 30%>50%", Pool(restored).Single(c => c.Id == "coreDrill").Delta);
    }

    [Theory]
    [InlineData("interceptor", "ibHardpoint", "MOD SLOTS 4>5", CardKind.NewMod)]
    [InlineData("carrier", "cvMagazine", "SUPPORT SLOTS 4>5", CardKind.NewPassive)]
    public void FourWeaponHullsCanActuallyUseTheirFifthSlot(string ship, string id, string preview, CardKind kind)
    {
        var g = Game(ship);
        var node = g.Config.Upgrades.Find(id)!;
        Assert.Contains(preview, MetaRenderer.Preview(g, node));
        IEnumerable<Card> Choices() => Pool(g).Where(c => c.Kind == kind && c.Id != "spare");
        for (var i = 0; i < 4; i++)
            Take(g, Choices().First().Id);
        Assert.Empty(Choices());
        g.Upgrades[id] = 1;
        g.ApplyConfig(g.Config);
        Take(g, Choices().First().Id);
        Assert.Empty(Choices());
        Assert.Equal(5, kind == CardKind.NewMod ? g.Loadout.Mods.Count : g.Loadout.PassiveSlotsUsed);
        var restored = Game(ship, (id, 1));
        Assert.True(restored.RestoreRun(g.CaptureRun()));
        Assert.Equal(g.Loadout.Mods.Count, restored.Loadout.Mods.Count);
        Assert.Equal(g.Loadout.PassiveSlotsUsed, restored.Loadout.PassiveSlotsUsed);
    }

    [Fact]
    public void DiademAddsOneUsableSlotOnEveryShipEvenWithItsWorkshopSlot()
    {
        foreach (var ship in Game("pocket").Ships)
        {
            var g = Game(ship.Id);
            foreach (var node in g.Config.Upgrades.Upgrades.Where(n => n.Effects.Any(e =>
                e.ParsedStat is Stat.WeaponSlots or Stat.PassiveSlots or Stat.ModSlots)))
                g.Upgrades[node.Id] = node.MaxLevel;
            g.ApplyConfig(g.Config);
            var before = g.Stats.DraftSlots(g.Config);
            g.Upgrades[HoldMapLayout.Fittings] = 1;
            Assert.True(g.Bank.Modules.RestoreFitted(ship.Id, "diadem"));
            g.ApplyConfig(g.Config);
            var after = g.Stats.DraftSlots(g.Config);
            var weapons = g.Config.Weapons.Weapons.Count(w => !w.EvolutionOnly);
            Assert.Equal(Math.Min(weapons, before.Weapons + 1), after.Weapons);
            Assert.Equal(before.Passives + (weapons == before.Weapons ? 1 : 0), after.Passives);
        }
    }

    [Fact]
    public void ShotModsRequireShotsAndOldIncompatibleHandsAreRedealt()
    {
        var g = Game("carrier");
        Assert.DoesNotContain(Pool(g), c => c.Id is "piercing" or "ricochet");
        Assert.Contains(Pool(g), c => c.Id == "critical");
        var pocket = Game("pocket");
        Assert.Contains(Pool(pocket), c => c.Id == "piercing");
        Assert.Contains(Pool(pocket), c => c.Id == "ricochet");
        g.AddXp(g.XpToNext);
        var hand = Assert.IsType<List<Card>>(g.Cards);
        hand[0] = Pool(pocket).Single(c => c.Id == "piercing");
        var restored = Game("carrier");
        Assert.True(restored.RestoreRun(g.CaptureRun()));
        Assert.Equal(3, restored.Cards!.Count);
        Assert.DoesNotContain(restored.Cards, c => c.Id is "piercing" or "ricochet");
    }

    [Fact]
    public void CarrierDroneBayFitsEveryWingAndFlightControlExtendsPursuit()
    {
        var g = Game("carrier", ("cvLaunchBay", 2));
        Take(g, "dronebay");
        Take(g, "dronebay");
        var wing = g.Loadout.Weapons.Single();
        foreach (var def in g.Config.Weapons.Weapons.Where(w => w.ParsedKind == WeaponKind.Drones))
            foreach (var stats in def.Stats.Concat(def.Branches.SelectMany(b => b.Stats)))
                Assert.InRange(stats.Count + g.Stats.Drones, 1, WeaponInstance.MaxDrones);
        // A target beyond the base 80 px range, but within the upgraded 104 px.
        Rock(g, g.Ship.Position + new Vector2(100, 0));
        g.Step(default, Dt);
        for (var i = 0; i < 16; i++)
            g.Step(new InputState { Fire = true }, Dt);
        Assert.Equal(4, wing.DroneCount);
        Assert.True(Vector2.Distance(g.Ship.Position, wing.Drones[0]) > wing.Stats.Radius + 20);
    }

    [Fact]
    public void CarrierShieldUpgradesHaveDistinctEffectsEvenAtMaximumRanks()
    {
        var g = Game("carrier", ("cvEmitters", 4), ("cvCapacitor", 2), ("cvmShields", 15));
        var tree = g.Config.Upgrades;
        Assert.False(UpgradeRules.PrereqMet(tree, tree.Find("cvEmitters")!, new UpgradeLevels()));
        for (var i = 0; i < 5; i++)
            Take(g, "shield");
        Assert.Equal(2.4f, g.Stats.ShieldRecharge, 3);
        Assert.Equal(4.5f, g.Stats[Stat.ShieldDelay], 3);
        for (var i = 0; i < 8 * 60; i++)
            g.Step(default, Dt);
        Assert.Equal(3, g.ShieldCharges);
        g.EnemyShots.Add(new EnemyShot { Position = g.Ship.Position });
        g.Step(default, Dt);
        var drained = g.ShieldHp;
        for (var i = 0; i < 4 * 60; i++)
            g.Step(default, Dt);
        Assert.Equal(drained, g.ShieldHp);
        for (var i = 0; i < 60; i++)
            g.Step(default, Dt);
        Assert.True(g.ShieldHp > drained);
    }

    [Fact]
    public void TurretKeepsEchoOnceAndSeparatesGunfireFromImpactProtection()
    {
        var g = Game("turret", ("tuMedic", 3), ("tumSupply", 15));
        var echo = Take(g, "damper");
        Assert.Contains("Echo", echo.Effect);
        Assert.Empty(echo.Delta);
        Assert.DoesNotContain(Pool(g), c => c.Id == "damper");
        Assert.Equal(1, g.Stats.BrakeDrag);
        g.EnemyShots.Add(new EnemyShot { Position = g.Ship.Position, Boss = true });
        g.Step(default, Dt);
        Assert.Equal(g.Stats.Hull - 26, g.HullHp);
        Take(g, "bunker");
        Rock(g, g.Ship.Position);
        g.Step(default, Dt);
        Assert.Equal(0, g.ArmorPlates);
        Assert.Equal(0.75f + 0.3f + 0.15f, g.Ship.Invulnerable, 3);
    }

    [Fact]
    public void SwordfishCanSliceAtAWiderAngleAndThrowShardsButLargeRocksStillKill()
    {
        var g = Game("swordfish", ("sfHoned", 5), ("sfTempered", 2), ("sfmBill", 15));
        Take(g, "serrated");
        Take(g, "serrated");
        Assert.Equal(75, g.Stats[Stat.RamArc]);
        Assert.Equal(1.12f, g.Stats.Ram, 3);
        // After the first forward step this is about 64 degrees off the bow.
        Rock(g, g.Ship.Position + new Vector2(8, -6));
        g.Step(default, Dt);
        Assert.True(g.Ship.Alive);
        Assert.Equal(0.24f, g.Ship.Invulnerable, 3);
        Assert.Equal(4, g.Bullets.Count(b => b.Kind == ProjectileKind.Shrapnel));
        g.Ship.Invulnerable = 0;
        Rock(g, g.Ship.Position + g.Ship.Forward * 14, AsteroidSize.Large);
        g.Step(default, Dt);
        Assert.False(g.Ship.Alive);
    }

    [Fact]
    public void HaulerPlatingAddsUsableStowAndExcessYieldPaysWithoutExtraSparks()
    {
        var g = Game("hauler", ("hlSmelter", 5), ("flSmelter", 5), ("holdHangar", 1), ("holdExchange", 1), ("holdLab", 1));
        g.Upgrades[HoldMapLayout.Fittings] = 1;
        Assert.True(g.Bank.Modules.RestoreFitted(Modules.Hold, "foundry"));
        Assert.True(g.Bank.Modules.RestoreFitted(Modules.Hold, "vein"));
        var card = Take(g, "plating");
        Assert.Contains("STOW PER ORE 198>218", card.Delta);
        Assert.Equal(218, g.HoldCapacity);
        for (var i = 0; i < 4; i++)
            Take(g, "yield");
        Assert.Contains("20% chance of a second", Take(g, "yield").Effect);
        Assert.Equal(1.2f, g.Stats.OreYield, 4);
        var at = g.Ship.Position + new Vector2(100, 0);
        for (var i = 0; i < 40; i++)
        {
            Rock(g, at);
            g.Bullets.Add(new Bullet { Kind = ProjectileKind.Bullet, Life = 1, Position = at, Damage = 5 });
            g.Step(default, Dt);
        }
        var ore = g.Pickups.Where(p => p.Kind == PickupKind.Ore).ToList();
        Assert.Equal(40, ore.Count(p => p.Spark));
        Assert.Equal(160, ore.Count);
        Assert.Contains(ore, p => p.Value == 2 && !p.Spark);
    }
}
