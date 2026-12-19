using System.Numerics;
using System.Text.Json;

namespace PocketSpace.Game.Tests;

public class EncounterTests
{
    private const float Dt = 1f / 60;
    private static PocketSpaceGame Arena(float start = 0, string hull = "pocket", string sector = "hard",
        Action<BalanceLog>? log = null)
    {
        var config = GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data")).FindShip(hull).View;
        var diff = config.Difficulty;
        diff.BudgetBase = diff.BudgetPerLevel = diff.BudgetPerMinute = 0;
        diff.Swarms.Clear();
        var g = new PocketSpaceGame(config, 42) { RoundStartTime = start, RecordBalance = log };
        g.StartRound(42, false, sector);
        g.Ship.Invulnerable = 0;
        return g;
    }

    private static Asteroid Rock(PocketSpaceGame g, Vector2 position, AsteroidSize size, float hp = 10, float radius = 6)
    {
        var a = new Asteroid { Type = g.Config.Asteroids.Types[0], Size = size, Hp = hp, Radius = radius, Position = position };
        g.Asteroids.Add(a);
        return a;
    }

    private static void Fire(PocketSpaceGame g, Asteroid a, float damage, int pierce = 0)
    {
        g.Bullets.Add(new Bullet { Life = 1, Kind = ProjectileKind.Bullet, Position = a.Position, Damage = damage, Pierce = pierce });
        g.Step(default, Dt);
        g.Bullets.Clear();
    }

    [Theory]
    [InlineData("calm", 1)]
    [InlineData("standard", 2)]
    [InlineData("hard", 3)]
    public void EachStageHasTimeToFightAndRetiresUnbrokenBosses(string sector, int stages)
    {
        BalanceLog? log = null;
        var g = Arena(sector: sector, log: x => log = x);
        g.Config.Difficulty.Combat.EliteTimes = [];
        g.Ship.Invulnerable = 1e6f;
        var times = new List<float>();
        g.Event += (e, _) =>
        {
            if (e == GameEvent.BossSpawned)
                times.Add(g.RoundTime);
        };
        Assert.Equal(300 * stages, g.RoundRemaining);
        for (int i = 0; i < 60 * 300 * stages; i++)
        {
            g.Step(default, Dt);
            Assert.True(g.Asteroids.Count(a => a.BossPart == BossPart.Core) <= 1);
        }
        Assert.Equal(RoundOutcome.Survived, g.LastResult!.Outcome);
        Assert.Equal(stages * 300, log!.Limit);
        Assert.Equal(0, g.LastResult.MotherlodesCracked);
        Assert.Equal(stages, times.Count);
        Assert.Equal(new[] { "MOTHERLODE", "SPLITJAW", "THE CROWN" }.Take(stages), log.Bosses);
        for (int i = 0; i < stages; i++)
            Assert.InRange(times[i], 240 + i * 300, 240 + i * 300 + Dt);
        Assert.True(log.EnemyShots >= stages);
    }

    [Theory]
    [InlineData(0, 8, 5)]
    [InlineData(1, 6, 4)]
    [InlineData(2, 10, 6)]
    public void BossVolleyFollowsEveryTelegraphedLane(int stage, int plates, int needed)
    {
        var g = Arena(stage * 300 + 239.99f);
        g.Config.Difficulty.Combat.EliteTimes = [];
        g.Ship.Invulnerable = 1e6f;
        g.Step(default, Dt);
        Assert.Equal(plates, g.Boss!.SegmentsTotal);
        Assert.Equal(needed, g.Boss.ExposeAfter);
        for (int i = 0; i < 60 * 20 && g.BossGun.Windup <= 0; i++)
            g.Step(default, Dt);
        Assert.True(g.BossGun.Windup > 0);
        var aim = g.BossGun.Direction;
        for (int i = 0; i < 120 && g.EnemyShots.Count == 0; i++)
            g.Step(default, Dt);
        Assert.Equal(stage + 1, g.EnemyShots.Count);
        Assert.Equal(stage + 1, g.EnemyShots.Select(s => s.Velocity).Distinct().Count());
        for (int i = 0; i <= stage; i++)
            Assert.Equal(g.BossShot(aim, i) * g.Config.Difficulty.Combat.ShotSpeed, g.EnemyShots[i].Velocity);
    }

    [Fact]
    public void HunterPursuesAndPaysOneBonusHandWithoutRockLootOrExtraXp()
    {
        BalanceLog? log = null;
        var g = Arena(59.97f, log: x => log = x);
        g.Step(default, Dt);
        Assert.Empty(g.Asteroids);
        g.Step(default, Dt);
        var hunter = Assert.Single(g.Asteroids);
        var pos = hunter.Position;
        Assert.True(hunter.Elite!.Armor > 0);
        for (int i = 0; i < 40; i++)
            g.Step(default, Dt);
        Assert.True(g.WrappedDistanceSq(hunter.Position, g.Ship.Position) < g.WrappedDistanceSq(pos, g.Ship.Position));
        Fire(g, hunter, 1000);
        Assert.Equal(1, g.ElitesDefeated);
        Assert.True(g.EliteHand);
        Assert.Equal(1, g.PendingLevelUps);
        Assert.Equal(1, g.Level);
        Assert.Equal(0, g.AsteroidsBroken);
        Assert.Empty(g.Pickups);
        var resumed = Arena();
        Assert.True(resumed.RestoreRun(g.CaptureRun()));
        Assert.True(resumed.EliteHand);
        g.ChooseCard(0);
        Assert.False(g.LevelUpOpen);
        g.ReturnEarly();
        Assert.True(Assert.Single(log!.Decisions).Elite);
        Assert.NotNull(Assert.Single(log.Elites).Defeated);
        using var data = JsonDocument.Parse(new BalanceRecord("player", log).ToJson());
        Assert.Equal("armour", data.RootElement.GetProperty("Round").GetProperty("Elites")[0].GetProperty("Defence").GetString());
    }

    [Fact]
    public void FlatReductionPunishesSmallHitsAndPiercingStripsPlating()
    {
        var g = Arena(60);
        g.Step(default, Dt);
        var a = Assert.Single(g.Asteroids);
        var e = a.Elite!;
        var armor = e.Armor;
        Fire(g, a, 1);
        Assert.Equal(e.MaxHull, a.Hp);
        var wear = armor - e.Armor;
        Assert.True(wear > 0);
        Fire(g, a, 10, 1);
        Assert.Equal(0, e.Armor);
        Assert.Equal(e.MaxHull - 8.5f, a.Hp);
        Fire(g, a, 1);
        Assert.Equal(e.MaxHull - 9.5f, a.Hp);
    }

    [Fact]
    public void ShieldBlocksStatusResistsEnergyAndRebuildsOnlyAfterAGap()
    {
        var g = Arena(120);
        g.Step(default, Dt);
        var a = Assert.Single(g.Asteroids);
        var e = a.Elite!;
        g.Loadout.Mods.Add(new ModInstance(g.Config.FindMod("incendiary")!));
        g.Loadout.Mods.Add(new ModInstance(g.Config.FindMod("cryo")!));
        g.Loadout.Weapons.Clear();
        var chain = g.Config.FindWeapon("chain")!;
        g.Loadout.Weapons.Add(new WeaponInstance(chain, 1));
        a.Position = g.Ship.Position + new Vector2(0, -48);
        g.Step(new InputState { Fire = true }, Dt);
        Assert.Equal(e.MaxShield - g.Loadout.Weapons[0].Stats.Damage * g.Config.Difficulty.Combat.EnergyMultiplier,
            e.Shield, 3);
        Assert.Equal(0, a.Burn);
        Assert.Equal(0, a.Chill);
        Fire(g, a, e.Shield);
        Assert.Equal(0, e.Shield);
        Assert.Equal(0, a.Burn);
        Fire(g, a, 1);
        Assert.True(a.Chill > 0 && a.Burn > 0);
        a.Burn = 0;
        for (int i = 0; i < 130; i++)
            g.Step(default, Dt);
        Fire(g, a, 1);
        a.Burn = 0;
        for (int i = 0; i < 130; i++)
            g.Step(default, Dt);
        Assert.Equal(0, e.Shield);
        for (int i = 0; i < 80; i++)
            g.Step(default, Dt);
        Assert.InRange(e.Shield, 1, e.MaxShield - 1);
        Assert.Equal(0, a.Chill);
    }

    [Fact]
    public void MixedEliteTelegraphsThenFiresStraightAndResumesWithShipAndProjectileState()
    {
        var g = Arena(720);
        g.SetPlayfieldSize(286, 407);
        g.Ship.Position = new Vector2(143, 203);
        g.Step(default, Dt);
        var a = Assert.Single(g.Asteroids);
        var e = a.Elite!;
        Assert.True(e.Shield > 0 && e.Armor > 0);
        for (int i = 0; i < 100 && e.Gun.Windup <= 0; i++)
            g.Step(default, Dt);
        Assert.True(e.Gun.Windup > 0);
        Assert.Empty(g.EnemyShots);
        var aim = e.Gun.Direction;
        var canvas = new Canvas(286, 407);
        GameRenderer.Draw(g, canvas);
        Assert.Contains(GameRenderer.HighlightColor, canvas.Pixels);
        Assert.Contains(PocketSpaceGame.ShieldColor, canvas.Pixels);
        g.Ship.Position += new Vector2(0, 55);
        for (int i = 0; i < 60 && g.EnemyShots.Count == 0; i++)
            g.Step(default, Dt);
        var shot = Assert.Single(g.EnemyShots);
        Assert.Equal(aim * g.Config.Difficulty.Combat.ShotSpeed, shot.Velocity);
        g.EnemyShots.Add(new EnemyShot { Position = g.Ship.Position, Boss = true });
        g.Step(default, Dt);
        Assert.True(g.HullHp < g.Stats.Hull);
        var resumed = Arena();
        resumed.SetPlayfieldSize(286, 407);
        g.Pause();
        Assert.True(resumed.RestoreRun(g.CaptureRun()));
        Assert.Equal(g.CaptureRun(), resumed.CaptureRun());
        Assert.Equal(shot.Velocity, Assert.Single(resumed.EnemyShots).Velocity);
        Assert.Equal(e.Gun.Cooldown, Assert.Single(resumed.Asteroids).Elite!.Gun.Cooldown);
    }

    [Fact]
    public void EnemyFireBreaksCoverForNoRewardAndNeverWraps()
    {
        BalanceLog? log = null;
        var g = Arena(log: x => log = x);
        var a = Rock(g, new Vector2(54, 36), AsteroidSize.Large, 1);
        a.Type = g.Config.Asteroids.Types.Single(t => t.Id == "volatile");
        g.EnemyShots.Add(new EnemyShot { Position = a.Position });
        g.EnemyShots.Add(new EnemyShot { Position = new Vector2(1, 42), Velocity = new Vector2(-100, 0) });
        g.Step(default, Dt);
        Assert.Empty(g.EnemyShots);
        Assert.Empty(g.Asteroids);
        Assert.Empty(g.Pickups);
        Assert.Equal(0, g.AsteroidsBroken);
        Assert.Equal(0, g.Xp);
        g.ReturnEarly();
        Assert.Equal(1, log!.EnemyRockKills);
        Assert.Empty(log.Kills);
    }

    [Theory]
    [InlineData("pocket")]
    [InlineData("hauler")]
    [InlineData("carrier")]
    [InlineData("destroyer")]
    [InlineData("swordfish")]
    [InlineData("turret")]
    [InlineData("interceptor")]
    public void LargeRocksKillEveryHullButGunfireDoesNot(string hull)
    {
        var g = Arena(hull: hull);
        g.EnemyShots.Add(new EnemyShot { Position = g.Ship.Position, Boss = true });
        g.Step(default, Dt);
        Assert.True(g.Ship.Alive);
        Assert.Equal(0, g.ShieldHp);
        Rock(g, g.Ship.Position, AsteroidSize.Large, 1);
        g.Step(default, Dt);
        Assert.Equal(RoundOutcome.Died, g.LastResult!.Outcome);
        Assert.False(g.Ship.Alive);
    }

    [Theory]
    [InlineData("pocket", 1)]
    [InlineData("hauler", 0)]
    public void SmallRockRequiresAProtectionCharge(string hull, int lost)
    {
        var g = Arena(hull: hull);
        Rock(g, g.Ship.Position, AsteroidSize.Small);
        g.Step(default, Dt);
        Assert.Equal(lost == 0, g.Ship.Alive);
        Assert.Equal(0, g.ArmorPlates);
    }

    [Theory]
    [InlineData(AsteroidSize.Small, 6)]
    [InlineData(AsteroidSize.Medium, 12)]
    [InlineData(AsteroidSize.Large, 21)]
    public void OnlyDirectImpactsObliteratePocket(AsteroidSize size, float radius)
    {
        PocketSpaceGame Pass(float fraction)
        {
            var g = Arena();
            float reach = g.Config.Ship.Radius + radius;
            // The rock travels one pixel per step. Start it just outside first contact.
            float x = MathF.Sqrt(1 - fraction * fraction) * reach + 0.8f;
            var rock = Rock(g, g.Ship.Position + new Vector2(x, fraction * reach), size, radius: radius);
            rock.BaseVelocity = new(-60, 0);
            g.Step(default, Dt);
            return g;
        }
        Assert.False(Pass(0).Ship.Alive);
        var solid = Pass(0.6f);
        var skim = Pass(0.95f);
        Assert.InRange(solid.HullHp, 1, skim.HullHp - 1);
        Assert.InRange(skim.HullHp, 90, 99);
        Assert.Equal(skim.Stats[Stat.ImpactGrace], skim.Ship.Invulnerable);
        if (size == AsteroidSize.Large)
        {
            Assert.Single(skim.Asteroids);
            Assert.Equal(0, skim.AsteroidsBroken);
            var hp = skim.HullHp;
            for (int i = 0; i < 60; i++)
                skim.Step(default, Dt);
            Assert.Equal(hp, skim.HullHp);
        }
    }

    [Fact]
    public void GrazesUseRelativeMotionAcrossTheSeamAndChipArmourDespiteGunGrace()
    {
        var g = Arena();
        g.Upgrades[HoldMapLayout.Fittings] = 1;
        Assert.True(g.Bank.Modules.RestoreFitted("pocket", "shell"));
        g.StartRound(42, false, "hard");
        g.Ship.Invulnerable = 0;
        g.Ship.Position = new(1, 100);
        g.Ship.Velocity = new(0, 120);
        var rock = Rock(g, new(g.Width - 9.5f, 100), AsteroidSize.Small);
        rock.BaseVelocity = new(0, 60);
        g.Step(default, Dt);
        Assert.Equal(g.Stats.Hull, g.HullHp);
        Assert.InRange(g.ArmorHp, 1, g.Config.Ship.ArmorHp - 1);
        Assert.Equal(1, g.ArmorPlates);

        var bare = Arena();
        bare.EnemyShots.Add(new EnemyShot { Position = bare.Ship.Position });
        bare.Step(default, Dt);
        float afterGun = bare.HullHp;
        Rock(bare, bare.Ship.Position + new Vector2(10, 0), AsteroidSize.Small);
        bare.Step(default, Dt);
        Assert.InRange(bare.HullHp, 1, afterGun - 1);
    }

    [Fact]
    public void FinishingGraceOnARecedingEdgeDoesNotReplayADirectHit()
    {
        var g = Arena();
        g.Ship.Invulnerable = Dt;
        var rock = Rock(g, g.Ship.Position + new Vector2(24, 0), AsteroidSize.Large, radius: 21);
        rock.BaseVelocity = new(60, 0);
        g.Step(default, Dt);
        Assert.InRange(g.HullHp, 90, 99);
        Assert.Contains(rock, g.Asteroids);
    }

    [Fact]
    public void APassThroughTheSternIsDirectEvenWhenItMissesTheShipCentre()
    {
        var g = Arena(hull: "destroyer");
        g.Ship.Angle = 0;
        var rock = Rock(g, g.Ship.Position + new Vector2(9, 9), AsteroidSize.Large);
        rock.BaseVelocity = new(-60, 0);
        g.Step(default, Dt);
        Assert.False(g.Ship.Alive);
    }

    [Fact]
    public void MaxedRecipeWaitsForOneMinuteAndCannotBeAppliedWithAMissingSupport()
    {
        var g = Arena();
        var w = g.Config.FindWeapon("seeker")!;
        var p = g.Config.FindPassive("heavy")!;
        g.Loadout.Weapons.Clear();
        g.Loadout.Weapons.Add(new WeaponInstance(w, w.MaxLevel, w.FindBranch("torpedo")));
        g.Loadout.Passives.Add(new PassiveInstance(p, p.MaxLevel));
        g.Config.LevelUp.HandSize = 40;
        Assert.DoesNotContain(CardRoller.Pool(g.Loadout, g.Config), p => p.Card.Kind == CardKind.Evolution);
        g.Upgrades["holdLab"] = 1;
        g.ApplyConfig(g.Config);
        var before = CardRoller.Roll(g.Loadout, g.Config, new Random(1), false, 59.99f);
        Assert.DoesNotContain(before, c => c.Kind == CardKind.Evolution);
        var after = CardRoller.Roll(g.Loadout, g.Config, new Random(1), false, 60);
        var card = Assert.Single(after, c => c.Kind == CardKind.Evolution);
        g.Loadout.Passives.Clear();
        Assert.Throws<InvalidOperationException>(() => CardRoller.Apply(card, g.Loadout, g.Config));
    }

    [Fact]
    public void FullHullLayersSitUnderTheShipAndShatterOnlyOnBreak()
    {
        var g = Arena();
        g.Upgrades["spareParts"] = 2;
        g.StartRound(42, false, "calm");
        g.Ship.Invulnerable = 0;
        for (int i = 0; i < 90; i++)
            g.Step(default, Dt); // arrival white-out
        var canvas = new Canvas(g.Width, g.Height);
        GameRenderer.Draw(g, canvas);
        int x = (int)g.Ship.Position.X;
        int y = (int)MathF.Round(g.Ship.Position.Y + Math.Max(11f, g.Config.Ship.Extent + 4));
        Assert.Equal(6, canvas.Pixels.Skip(y * g.Width + x - 8).Take(16).Count(p => p == Canvas.ParseHex("#80edb3")));
        g.EnemyShots.Add(new EnemyShot { Position = g.Ship.Position });
        g.Step(default, Dt);
        Assert.Equal(116, g.HullHp);
        Assert.Single(g.Effects, e => e.Kind == EffectKind.Shatter);
        var copy = Arena();
        copy.Upgrades["spareParts"] = 2;
        Assert.True(copy.RestoreRun(g.CaptureRun()));
        copy.Resume();
        Assert.Single(copy.Effects, e => e.Kind == EffectKind.Shatter);
        for (int i = 0; i < 40; i++)
            copy.Step(default, Dt);
        Assert.DoesNotContain(copy.Effects, e => e.Kind == EffectKind.Shatter);
    }

    [Fact]
    public void ThirdStageEliteShattersAllThreeLayersOfEachDefenceOnOverkill()
    {
        var g = Arena(720);
        g.Step(default, Dt);
        var elite = Assert.Single(g.Asteroids);
        Fire(g, elite, 1000);
        var breaks = g.Effects.Where(e => e.Kind == EffectKind.Shatter).ToArray();
        Assert.Equal(9, breaks.Length);
        Assert.Equal(3, breaks.Count(e => e.Color == PocketSpaceGame.ShieldColor));
        Assert.Equal(3, breaks.Count(e => e.Color == GameRenderer.HighlightColor));
    }

    [Fact]
    public void GunsWearDownShieldThenPlatingThenHullAndOnlyTheShieldRegenerates()
    {
        var g = Arena();
        g.Upgrades["phaseShieldCore"] = 1;
        g.StartRound(42, false, "hard");
        g.Ship.Invulnerable = 0;
        g.Config.Passives.Passives.ForEach(p => p.Weight = p.Id == "spare" ? 1 : 0);
        g.Config.Weapons.Weapons.ForEach(w => w.Weight = 0);
        g.Config.Weapons.Mods.ForEach(m => m.Weight = 0);
        g.AddXp(g.XpToNext);
        g.ChooseCard(g.Cards!.ToList().FindIndex(c => c.Id == "spare"));
        Assert.Equal(0, g.ShieldHp);
        for (int i = 0; i < 60 * 28; i++)
            g.Step(default, Dt);
        Assert.Equal(24, g.ShieldHp);
        Assert.Equal(20, g.ArmorHp);
        void Hit()
        {
            g.EnemyShots.Add(new EnemyShot { Position = g.Ship.Position });
            g.Step(default, Dt);
            for (int i = 0; i < 30; i++)
                g.Step(default, Dt);
        }
        Hit();
        Assert.Equal(0, g.ShieldHp);
        Assert.Equal(20, g.ArmorHp);
        Hit();
        Assert.Equal(0, g.ArmorHp);
        Assert.Equal(96, g.HullHp);
        for (int i = 0; i < 60 * 13; i++)
            g.Step(default, Dt);
        Assert.Equal(24, g.ShieldHp);
        Assert.Equal(0, g.ArmorHp);
        Assert.Equal(96, g.HullHp);
        for (int i = 0; i < 5; i++)
            Hit();
        Assert.Equal(RoundOutcome.Died, g.LastResult!.Outcome);
        Assert.False(g.Ship.Alive);
        for (int i = 0; i < 120; i++)
            g.Step(default, Dt);
        Assert.Equal(0, g.HullHp);
        Assert.False(g.Ship.Alive);
    }

    [Fact]
    public void AStationaryTurretCanInterceptAnIncomingShot()
    {
        var g = Arena(hull: "turret");
        var p = g.Ship.Position + new Vector2(0, -25);
        g.EnemyShots.Add(new EnemyShot { Position = p, Velocity = new(0, 80) });
        g.Bullets.Add(new Bullet { Position = p, Life = 1, Kind = ProjectileKind.Bullet });
        g.Step(default, Dt);
        Assert.Empty(g.EnemyShots);
        Assert.Empty(g.Bullets);
        Assert.Equal(g.Stats.Hull, g.HullHp);
    }

    [Theory]
    [InlineData(Warhead.Siege)]
    [InlineData(Warhead.Torpedo)]
    public void WarheadReacquiresHighestCurrentHpThenLargestRadius(Warhead warhead)
    {
        var g = Arena();
        var at = g.Ship.Position;
        var rock = Rock(g, at + new Vector2(0, 88), AsteroidSize.Large, 50, 14);
        var larger = Rock(g, at + new Vector2(0, -120), AsteroidSize.Large, 50, 19);
        var tough = Rock(g, at + new Vector2(130, 35), AsteroidSize.Medium, 60);
        g.Bullets.Add(new Bullet { Kind = ProjectileKind.Missile, TurnRate = 4, Warhead = warhead, Life = 2,
            Velocity = new Vector2(0, 100), Position = at, Target = rock });
        g.Step(default, Dt);
        Assert.Same(tough, Assert.Single(g.Bullets).Target);
        tough.Hp = 4;
        g.Step(default, Dt);
        Assert.Same(larger, Assert.Single(g.Bullets).Target);
    }
    [Fact]
    public void EmptyShieldChargesVisiblyAndResumesWithoutGivingFreeHealth()
    {
        var g = Arena();
        g.Upgrades["phaseShieldCore"] = 1;
        g.StartRound(42, false, "calm");
        Assert.Equal(0, g.ShieldHp);
        Assert.Equal(0, g.ShieldCharges);
        for (int i = 0; i < 240; i++)
            g.Step(default, Dt);
        Assert.InRange(g.ShieldHp, 3, 5);
        var resumed = Arena();
        resumed.Upgrades["phaseShieldCore"] = 1;
        Assert.True(resumed.RestoreRun(g.CaptureRun()));
        Assert.Equal(g.ShieldHp, resumed.ShieldHp);
        Assert.Equal(0, resumed.ShieldCharges);
        var canvas = new Canvas(g.Width, g.Height);
        GameRenderer.Draw(g, canvas);
        var x = (int)g.Ship.Position.X;
        var y = (int)g.Ship.Position.Y;
        var radius = (int)MathF.Round(Math.Max(11, g.Config.Ship.Extent + 4));
        var full = canvas.Pixels[y * canvas.Width + x - radius];
        var empty = canvas.Pixels[y * canvas.Width + x + radius];
        for (int i = 0; i < 60 * 23; i++)
            g.Step(default, Dt);
        Assert.Equal(g.MaxShieldHp, g.ShieldHp);
        GameRenderer.Draw(g, canvas);
        Assert.Equal(full, canvas.Pixels[y * canvas.Width + x - radius]);
        Assert.NotEqual(empty, canvas.Pixels[y * canvas.Width + x + radius]);
    }

    [Fact]
    public void RepairWaitsForSafetyAndLifeStealCapsActualDamageAcrossHits()
    {
        BalanceLog? log = null;
        var g = Arena(log: l => log = l);
        g.Upgrades["flRepair"] = 2;
        g.StartRound(42, false, "calm");
        g.Config.Passives.Passives.ForEach(p => p.Weight = p.Id == "leech" ? 1 : 0);
        g.Config.Weapons.Weapons.ForEach(w => w.Weight = 0);
        g.Config.Weapons.Mods.ForEach(m => m.Weight = 0);
        g.AddXp(g.XpToNext);
        g.ChooseCard(g.Cards!.ToList().FindIndex(c => c.Id == "leech"));
        for (int i = 0; i < 100; i++)
            g.Step(default, Dt);
        g.Ship.Invulnerable = 0;
        g.EnemyShots.Add(new EnemyShot { Position = g.Ship.Position });
        g.Step(default, Dt);
        var after = g.HullHp;
        Assert.True(after < g.Stats.Hull);
        var point = g.Ship.Position + new Vector2(60, 0);
        Fire(g, Rock(g, point, AsteroidSize.Small, 1), 500);
        Assert.Equal(after + 0.05f, g.HullHp, 3);
        for (int i = 0; i < 5; i++)
            Fire(g, Rock(g, point, AsteroidSize.Small, 100), 90);
        Assert.InRange(g.HullHp - after, 0.49f, 0.56f);
        var healed = g.HullHp;
        for (int i = 0; i < 5 * 60; i++)
            g.Step(default, Dt);
        Assert.Equal(healed, g.HullHp);
        for (int i = 0; i < 3 * 60; i++)
            g.Step(default, Dt);
        Assert.InRange(g.HullHp - healed, 0.99f, 1.1f);
        g.ReturnEarly();
        Assert.InRange(log!.LifeStolen, 0.49f, 0.56f);
        Assert.InRange(log.HullRegenerated, 0.99f, 1.1f);
    }

    [Theory]
    [InlineData(460, 100, 40, 20, 0, 110, 1, 0)]
    [InlineData(20, 237, -40, 10, 479, 242, -1, 0)]
    [InlineData(65, 20, -10, -40, 60, 269, 0, -1)]
    [InlineData(25, 250, 10, 40, 30, 0, 0, 1)]
    public void WrappingWarningsAreStemlessAndStayOnTheActualEdge(int x, int y, int vx, int vy,
        int edgeX, int edgeY, int dx, int dy)
    {
        var game = Arena();
        game.TouchUi = true;
        game.Safe = new(8, 14, 8, 14);
        var rock = Rock(game, new(x, y), AsteroidSize.Large);
        rock.Velocity = rock.BaseVelocity = new(vx, vy);
        var canvas = new Canvas(game.Width, game.Height);
        GameRenderer.Draw(game, canvas);
        uint At(int normal, int tangent) =>
            canvas.Pixels[(edgeY + normal * dy + tangent * dx) * game.Width + edgeX + normal * dx - tangent * dy];
        var red = GameRenderer.Scale(GameRenderer.WarningColor, 0.55f + 0.45f * (1 - 0.5f / 0.85f));
        Assert.Equal(red, At(0, -6));
        Assert.Equal(red, At(0, 6));
        Assert.Equal(red, At(6, 0));
        Assert.NotEqual(red, At(2, 0));
        Assert.Equal(new Vector2(x, y), rock.Position);
    }

    [Fact]
    public void CometWarnsAtItsObliqueEntryButNeverWraps()
    {
        var g = Arena();
        var comet = new Asteroid
        {
            Type = g.Config.Asteroids.Types.First(t => t.Comet), Size = AsteroidSize.Medium,
            Radius = 8, Position = new(-20, 80), Velocity = new(80, 40)
        };
        g.Asteroids.Add(comet);
        var canvas = new Canvas(g.Width, g.Height);
        GameRenderer.Draw(g, canvas);
        var lead = comet.Type.WarnSeconds + 10 / comet.Velocity.Length();
        var red = GameRenderer.Scale(GameRenderer.WarningColor, 0.55f + 0.45f * (1 - 0.25f / lead));
        Assert.Equal(red, canvas.Pixels[90 * g.Width + 4]);
        Assert.NotEqual(red, canvas.Pixels[90 * g.Width + 1]);
        comet.Position = new(g.Width - 20, 80);
        GameRenderer.Draw(g, canvas);
        Assert.NotEqual(red, canvas.Pixels[90 * g.Width + 4]);
    }

    [Fact]
    public void CornerCrossingWarnsOnTheOppositeCornerOnlyWhenClose()
    {
        var g = Arena();
        var rock = Rock(g, new(460, 250), AsteroidSize.Medium);
        rock.Velocity = rock.BaseVelocity = new(40, 40);
        var canvas = new Canvas(g.Width, g.Height);
        GameRenderer.Draw(g, canvas);
        var red = GameRenderer.Scale(GameRenderer.WarningColor, 0.55f + 0.45f * (1 - 0.5f / 0.85f));
        Assert.Equal(red, canvas.Pixels[4 * g.Width + 4]);
        rock.Chill = 2;
        rock.ChillMul = 0.25f;
        GameRenderer.Draw(g, canvas);
        Assert.NotEqual(red, canvas.Pixels[4 * g.Width + 4]);
    }

    [Fact]
    public void EdgeApproachReservesThreatAndSurvivesResumeBeforeEntry()
    {
        var g = Arena();
        g.Config.Difficulty.BudgetBase = 1;
        g.Step(default, Dt);
        Assert.Empty(g.Asteroids);
        Assert.True(g.ThreatCurrent > 0);
        var copy = Arena();
        copy.Config.Difficulty.BudgetBase = 1;
        Assert.True(copy.RestoreRun(g.CaptureRun()));
        copy.Resume();
        for (int i = 0; i < 60; i++)
        {
            if (i < 45)
                Assert.Empty(g.Asteroids);
            g.Step(default, Dt);
            copy.Step(default, Dt);
        }
        var rock = Assert.Single(g.Asteroids);
        Assert.Equal(rock.Position, Assert.Single(copy.Asteroids).Position);
        Assert.Equal(rock.Size, copy.Asteroids[0].Size);
    }
}
