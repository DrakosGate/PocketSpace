using System.Numerics;
using PocketSpace.Game;

namespace PocketSpace.Game.Tests;

public class SynergyTests
{
    private static GameConfig Config() => GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));

    [Theory]
    [InlineData("swarm", "overcharge", "heavy", "swarmrack")]
    [InlineData("torpedo", "heavy", "overcharge", "siege")]
    public void EachSeekerPathHasItsOwnRecipeOnEveryEligibleHull(string path, string gate, string other, string result)
    {
        var eligible = 0;
        foreach (var ship in Config().Ships.Ships)
        {
            var view = ship.View;
            if (view.FindWeapon("seeker") is not { } def)
                continue;
            eligible++;
            var l = new Loadout();
            l.Permanent.Add((view.Hold.Find("holdLab")!, 1));
            l.Weapons.Add(new WeaponInstance(def, 5, def.FindBranch(path)));
            l.Passives.Add(new PassiveInstance(view.FindPassive(other)!));
            Assert.DoesNotContain(CardRoller.Pool(l, view), p => p.Card.Kind == CardKind.Evolution);
            var support = view.FindPassive(gate)!;
            l.Passives.Add(new PassiveInstance(support, support.MaxLevel - 1));
            Assert.DoesNotContain(CardRoller.Pool(l, view), p => p.Card.Kind == CardKind.Evolution);
            l.Passives[^1] = new PassiveInstance(support, support.MaxLevel);
            var evo = CardRoller.Pool(l, view).Single(p => p.Card.Kind == CardKind.Evolution).Card;
            Assert.Equal(result, def.OfferedEvolution(evo.Branch).Result);
            CardRoller.Apply(evo, l, view);
            Assert.Equal(result, Assert.Single(l.Weapons).Def.Id);
            Assert.DoesNotContain(CardRoller.Pool(l, view), p => p.Card.Id == "seeker");
        }
        Assert.Equal(6, eligible);
    }

    [Fact]
    public void LoaderAndTwoPassivesAddRateWithoutCompounding()
    {
        var view = Config().FindShip("interceptor").View;
        var l = new Loadout();
        l.Permanent.Add((view.Upgrades.Upgrades.Single(u => u.Effects.Any(e => e.ParsedStat == Stat.FireRate)), 5));
        foreach (var id in new[] { "overcharge", "targeting" })
            l.Passives.Add(new PassiveInstance(view.FindPassive(id)!, 5));
        Assert.Equal(1f / 1.9f, l.BuildStats(view.Ship).Cooldown, 4);
    }

    private static PocketSpaceGame Arena(string weapon, string branch, params string[] passives)
    {
        var config = Config();
        config.Difficulty.BudgetBase = config.Difficulty.BudgetPerMinute = 0;
        var g = new PocketSpaceGame(config, 11);
        g.StartRound(11, countdown: false);
        g.Step(default, 1 / 60f);
        g.Asteroids.Clear();
        g.Ship.Invulnerable = 100;
        g.Ship.Angle = 0;
        var w = config.FindWeapon(weapon)!;
        g.Loadout.Weapons.Clear();
        g.Loadout.Weapons.Add(new WeaponInstance(w, w.MaxLevel, w.FindBranch(branch)));
        foreach (var id in passives)
            g.Loadout.Passives.Add(new PassiveInstance(config.FindPassive(id)!));
        g.ApplyConfig(config);
        return g;
    }

    private static Asteroid Rock(PocketSpaceGame g, float x, float y, float hp = 100, AsteroidSize size = AsteroidSize.Large)
    {
        var a = new Asteroid
        {
            Type = g.Config.Asteroids.Types[0], Size = size, Hp = hp, Radius = 6,
            Position = g.Ship.Position + new Vector2(x, y), Shape = [Vector2.UnitX, Vector2.UnitY, -Vector2.UnitX],
        };
        g.Asteroids.Add(a);
        return a;
    }

    private static void Fly(PocketSpaceGame g, int steps, bool fire = false)
    {
        for (var i = 0; i < steps; i++)
            g.Step(new InputState { Fire = fire }, 1 / 60f);
    }

    private static void Sparks(PocketSpaceGame g, int count)
    {
        for (var i = 0; i < count; i++)
            g.Pickups.Add(new Pickup { Kind = PickupKind.Ore, Value = 1, Life = 5, Position = g.Ship.Position, Spark = true });
        Fly(g, 1);
    }

    [Fact]
    public void CoilOnlyUsesSparkOreAndCountsEachBreakOnce()
    {
        var g = Arena("seeker", "torpedo", "magnet", "yield");
        g.Pickups.Add(new Pickup { Kind = PickupKind.Ore, Value = 30, Life = 5, Position = g.Ship.Position });
        g.Pickups.Add(new Pickup { Kind = PickupKind.Xp, Value = 1, Life = 5, Position = g.Ship.Position });
        Fly(g, 1);
        Assert.Equal(0, g.CoilCharge);
        Rock(g, 0, -80, hp: 1).Type.OreBase = 3;
        Fly(g, 30, fire: true);
        Assert.Single(g.Pickups, p => p.Spark);
        Assert.True(g.Pickups.Count(p => p.Kind == PickupKind.Ore) > 1);
        var swarm = Arena("seeker", "swarm", "magnet");
        Sparks(swarm, 8);
        Assert.Equal(0, swarm.CoilCharge);
    }

    [Fact]
    public void CoilDrawsInAnExtraTargetAndLocksRefill()
    {
        var g = Arena("seeker", "torpedo", "magnet");
        Sparks(g, 9);
        Assert.Equal(6, g.CoilCharge);
        Rock(g, 0, -90);
        var side = Rock(g, 86, -80);
        var volatileRock = Rock(g, -86, -80);
        volatileRock.Type = g.Config.Asteroids.Types.First(t => t.Explosion != null);
        var original = volatileRock.Position;
        Fly(g, 40, fire: true);
        Assert.True(side.Hp < 100);
        Assert.Equal(original, volatileRock.Position);
        Assert.Equal(100, volatileRock.Hp);
        Sparks(g, 6);
        Assert.Equal(0, g.CoilCharge);
        Fly(g, 185);
        Sparks(g, 1);
        Assert.Equal(1, g.CoilCharge);
    }

    [Fact]
    public void PointBlankImpactKeepsTheCharge()
    {
        var g = Arena("seeker", "torpedo", "magnet");
        Sparks(g, 6);
        Rock(g, 0, -32);
        Fly(g, 16, fire: true);
        Assert.Empty(g.Bullets);
        Assert.Equal(6, g.CoilCharge);
    }

    [Fact]
    public void HeavyPassesAnInterceptingFragmentAndDetonatesOnce()
    {
        var g = Arena("seeker", "torpedo", "heavy");
        var chip = Rock(g, 0, -25, 10, AsteroidSize.Small);
        var target = Rock(g, 0, -109);
        Fly(g, 12, fire: true);
        Assert.Equal(8, chip.Hp);
        Assert.Same(target, Assert.Single(g.Bullets).Target);
        Fly(g, 38);
        Assert.Empty(g.Bullets);
        Assert.InRange(target.Hp, 87, 89);
    }

    [Fact]
    public void SiegeSpendsExcessOnceAndCannotDamageTheBossTwice()
    {
        var g = Arena("siege", "", "heavy");
        Rock(g, 0, -90, hp: 1);
        Fly(g, 28, fire: true);
        var fuse = Assert.Single(g.EchoFuses);
        Assert.Equal(EchoKind.Siege, fuse.Kind);
        Assert.Equal(4f, fuse.Damage);
        var boss = Rock(g, 0, -80);
        boss.BossPart = BossPart.Core;
        var fragment = Rock(g, 0, -80, 1, AsteroidSize.Small);
        g.Pickups.Clear();
        Fly(g, 26);
        Assert.Equal(100, boss.Hp);
        Assert.Equal(0, fragment.Hp);
        Assert.Empty(g.EchoFuses);
        Assert.DoesNotContain(g.Pickups, p => p.Spark);
    }

    [Fact]
    public void AimedHitFollowsThroughATurnAndRestoresItsTargetAndMeter()
    {
        var g = Arena("blaster", "charged", "servos", "damper", "magnet");
        g.Loadout.Weapons.Add(new WeaponInstance(g.Config.FindWeapon("seeker")!, 5, 1));
        Sparks(g, 4);
        var target = Rock(g, 0, -86);
        Fly(g, 1, true);
        Fly(g, 17);
        Assert.Same(target, g.Designated);
        Assert.Equal(EchoKind.Damper, Assert.Single(g.EchoFuses).Kind);
        var hp = target.Hp;
        g.Ship.Angle = MathF.PI;
        g.Pause();
        var restored = new PocketSpaceGame(Config(), 42);
        Assert.True(restored.RestoreRun(g.CaptureRun()));
        Assert.Equal(4, restored.CoilCharge);
        Assert.Same(restored.Designated, Assert.Single(restored.EchoFuses).Rock);
        Assert.Same(restored.Designated, restored.Bullets.Single(b => b.Kind == ProjectileKind.Missile).Target);
        restored.Resume();
        restored.Bullets.Clear();
        Fly(restored, 19);
        Assert.Equal(hp - 3, restored.Designated!.Hp);
        Assert.Empty(restored.EchoFuses);
        Fly(restored, 70);
        Assert.Null(restored.Designated);
    }

    [Fact]
    public void DirectBreakTransfersDesignationToAChildButARicochetCannotMark()
    {
        var g = Arena("blaster", "charged", "servos");
        var a = Rock(g, 0, -45, 1);
        Fly(g, 1, true);
        Fly(g, 10);
        Assert.Equal(0, a.Hp);
        Assert.NotNull(g.Designated);
        Assert.Contains(g.Designated, g.Asteroids);
        Assert.Equal(AsteroidSize.Medium, g.Designated.Size);

        var bounce = Arena("blaster", "charged", "servos", "damper");
        var b = Rock(bounce, 60, 0);
        bounce.Bullets.Add(new Bullet { Position = b.Position, Damage = 2f, Life = 1f, Bounced = true });
        Fly(bounce, 1);
        Assert.Equal(98, b.Hp);
        Assert.Null(bounce.Designated);
        Assert.Empty(bounce.EchoFuses);
    }

    [Fact]
    public void DamageFromDamperDoesNotReapplyModsOrChain()
    {
        var g = Arena("blaster", "charged", "damper");
        g.Loadout.Mods.Add(new ModInstance(g.Config.FindMod("cryo")!));
        var a = Rock(g, 0, -62);
        var b = Rock(g, 24, -62);
        Fly(g, 1, true);
        Fly(g, 33);
        Assert.True(a.Chill > 0);
        Assert.Equal(97, b.Hp);
        Assert.Equal(0, b.Chill);
        Assert.Empty(g.EchoFuses);
    }

    [Theory]
    [InlineData("beam", "sweep")]
    [InlineData("seeker", "swarm")]
    public void AutomaticHitsDoNotPrimeAimedEffects(string weapon, string branch)
    {
        var g = Arena(weapon, branch, "servos", "damper");
        var a = Rock(g, 0, -55);
        Fly(g, 40, true);
        Assert.True(a.Hp < 100);
        Assert.Null(g.Designated);
        Assert.Empty(g.EchoFuses);
    }
}
