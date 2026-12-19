using System.Numerics;
using System.Reflection;
using PocketSpace.Game;

namespace PocketSpace.Game.Tests;

/// <summary>Level-4 weapon branches, weapon mods, the Comet and the mothership hub.</summary>
public class ContentTests
{
    private const float Dt = 1 / 60f;

    private static GameConfig Config() => GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));

    private static PocketSpaceGame Started(GameConfig? config = null, int seed = 11)
    {
        var game = new PocketSpaceGame(config ?? Config(), seed);
        game.StartRound(countdown: false);
        game.Step(default, Dt); // release the start latch
        game.Asteroids.Clear();
        game.Ship.Invulnerable = 1e6f;
        game.Ship.Angle = 0f;
        game.Ship.Velocity = Vector2.Zero;
        return game;
    }

    private static Asteroid Rock(PocketSpaceGame game, Vector2 at, AsteroidSize size = AsteroidSize.Large, float hp = 1000f, float radius = 10f)
    {
        var rock = new Asteroid
        {
            Type = game.Config.Asteroids.Types[0],
            Size = size,
            Position = at,
            Radius = radius,
            Hp = hp,
            Shape = [new Vector2(radius, 0), new Vector2(0, radius), new Vector2(-radius, 0)],
        };
        game.Asteroids.Add(rock);
        return rock;
    }

    private static void Hold(PocketSpaceGame game, int steps, bool fire = true, Action? each = null)
    {
        for (var i = 0; i < steps; i++)
        {
            game.Ship.Invulnerable = 1e6f;
            each?.Invoke();
            game.Step(new InputState { Fire = fire }, Dt);
        }
    }

    private static WeaponInstance Arm(PocketSpaceGame game, string weapon, string? branch, int level = 4)
    {
        var def = game.Config.FindWeapon(weapon)!;
        var w = new WeaponInstance(def, level, branch == null ? -1 : def.FindBranch(branch));
        game.Loadout.Weapons.Clear();
        game.Loadout.Weapons.Add(w);
        return w;
    }

    private static void GiveMod(PocketSpaceGame game, string id, int level = 1, Action<ModDef>? tweak = null)
    {
        var def = game.Config.FindMod(id)!;
        tweak?.Invoke(def);
        game.Loadout.Mods.Add(new ModInstance(def, level));
    }

    private static object? Call(PocketSpaceGame game, string method, params object[] args) =>
        typeof(PocketSpaceGame).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance, args.Select(a => a.GetType()).ToArray())!
            .Invoke(game, args);

    // ---------------------------------------------------------------- branches

    [Fact]
    public void TheLevelFourCardIsABranchPairAndThePickPersists()
    {
        var config = Config();
        var loadout = new Loadout();
        loadout.Reset(config);
        loadout.Weapons.Add(new WeaponInstance(config.FindWeapon("spread")!, 3));
        var pair = CardRoller.Pool(loadout, config).Select(p => p.Card).Where(c => c.Id == "spread").ToList();
        Assert.Equal(2, pair.Count);
        Assert.All(pair, c => Assert.Equal(CardKind.WeaponBranch, c.Kind));
        Assert.All(pair, c => Assert.Equal(4, c.Level));
        Assert.Equal(new[] { "WIDE FAN", "CHOKE" }, pair.Select(c => c.Name));
        Assert.Equal(new[] { "LV 4 PATH A", "LV 4 PATH B" }, pair.Select(c => c.Tag));
        Assert.True(CardRoller.IsOwnedUpgrade(pair[0]));

        CardRoller.Apply(pair[1], loadout, config); // Choke
        var spread = loadout.Weapon("spread")!;
        Assert.Equal((4, 1), (spread.Level, spread.Branch));
        Assert.Equal("choke", spread.BranchDef!.Id);
        Assert.Equal(10f, spread.Stats.Spread);

        // Level 5 improves the chosen branch only; no second choice is ever offered
        var next = CardRoller.Pool(loadout, config).Single(p => p.Card.Id == "spread").Card;
        Assert.Equal(CardKind.WeaponUpgrade, next.Kind);
        Assert.Equal(5, next.Level);
        CardRoller.Apply(next, loadout, config);
        Assert.Equal(1, spread.Branch);
        Assert.Equal(config.FindWeapon("spread")!.Branches[1].Stats[4], spread.Stats);
        Assert.DoesNotContain(CardRoller.Pool(loadout, config), p => p.Card.Id == "spread" && p.Card.Kind != CardKind.Evolution);

        // A data hot-reload keeps the pick by id
        loadout.Relink(Config());
        Assert.Equal("choke", loadout.Weapon("spread")!.BranchDef!.Id);
    }

    [Fact]
    public void PickingABranchInGameKeepsItForTheRun()
    {
        var config = Config();
        foreach (var p in config.Passives.Passives)
            p.Weight = 0f;
        foreach (var m in config.Weapons.Mods)
            m.Weight = 0f;
        var game = Started(config);
        game.Loadout.Weapons[0] = new WeaponInstance(game.Config.FindWeapon("blaster")!, 3); // one level before the branch
        game.AddXp(game.XpToNext);
        Assert.True(game.LevelUpOpen);
        var cards = game.Cards!.ToList();
        var twin = cards.FindIndex(c => c.Kind == CardKind.WeaponBranch && c.Name == "TWIN");
        Assert.True(twin >= 0);
        Assert.Equal(CardKind.WeaponBranch, cards[twin + 1].Kind); // the other path sits next to it
        game.ChooseCard(twin);
        Hold(game, 120);
        var blaster = game.Loadout.Weapon("blaster")!;
        Assert.Equal("twin", blaster.BranchDef!.Id);
        Assert.Equal(2f, blaster.Stats.Count);
    }

    [Theory]
    [InlineData("blaster", "count", "damage")]
    [InlineData("spread", "spread", "damage")]
    [InlineData("seeker", "count", "radius")]
    [InlineData("beam", "sweep", "length")]
    [InlineData("drones", "count", "hunt")]
    [InlineData("mines", "count", "push")]
    [InlineData("chain", "fork", "ramp")]
    [InlineData("nova", "push", "echo")]
    public void EachBranchLeadsOnItsDistinguishingStat(string weapon, string statA, string statB)
    {
        var def = Config().FindWeapon(weapon)!;
        float Get(int branch, string stat) =>
            (float)typeof(WeaponStats).GetProperty(stat, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)!
                .GetValue(def.StatsAt(branch, def.MaxLevel))!;
        for (var level = def.BranchLevel; level <= def.MaxLevel; level++)
        {
            Assert.True(Get(0, statA) > Get(1, statA), $"{weapon} path A leads on {statA}");
            Assert.True(Get(1, statB) > Get(0, statB), $"{weapon} path B leads on {statB}");
        }
    }

    [Fact]
    public void SpreadWideFansMorePelletsAndChokeFiresATightConeOfSlugs()
    {
        foreach (var (branch, pellets, maxAngle, size) in new[] { ("wide", 7, 37.5f, 0f), ("choke", 3, 5f, 2f) })
        {
            var game = Started();
            Arm(game, "spread", branch);
            Hold(game, 2);
            var shots = game.Bullets.Where(b => b.Kind == ProjectileKind.Pellet).ToList();
            Assert.Equal(pellets, shots.Count);
            var angles = shots.Select(b => MathF.Atan2(b.Velocity.X, -b.Velocity.Y) * 180f / MathF.PI).ToList();
            Assert.InRange(angles.Max(), maxAngle - 0.5f, maxAngle + 0.5f);
            Assert.All(shots, b => Assert.Equal(size, b.Size));
        }
    }

    [Fact]
    public void SeekerSwarmLaunchesManyAndTorpedoOneBigBlast()
    {
        var game = Started();
        Arm(game, "seeker", "swarm");
        Rock(game, game.Ship.Position + new Vector2(0, -80));
        Hold(game, 2);
        Assert.Equal(6, game.Bullets.Count(b => b.Kind == ProjectileKind.Missile));

        game = Started();
        Arm(game, "seeker", "torpedo");
        var rock = Rock(game, game.Ship.Position + new Vector2(0, -60));
        var far = Rock(game, game.Ship.Position + new Vector2(30, -95)); // inside the torpedo's blast only
        Hold(game, 2);
        var torpedo = Assert.Single(game.Bullets);
        Assert.Equal(48f, torpedo.Blast);
        Hold(game, 120, each: () => rock.Velocity = rock.BaseVelocity = far.Velocity = far.BaseVelocity = Vector2.Zero);
        Assert.True(rock.Hp < 1000f && far.Hp < 1000f);
    }

    [Fact]
    public void BeamSweepTurnsAroundTheShipAndLanceReachesFar()
    {
        var game = Started();
        var sweep = Arm(game, "beam", "sweep");
        Hold(game, 20);
        Assert.True(sweep.Active > 0f);
        Assert.True(Vector2.Dot(game.BeamDirection(sweep), game.Ship.Forward) < 0.5f, "the beam has swung off the nose");

        game = Started();
        var lance = Arm(game, "beam", "lance");
        game.Ship.Angle = MathF.PI / 2f; // pointing right, along the long axis
        var target = Rock(game, game.Ship.Position + new Vector2(200f, 0f), radius: 5f);
        Hold(game, 20, each: () => target.Velocity = target.BaseVelocity = Vector2.Zero);
        Assert.Equal(1f, lance.Stats.Width);
        Assert.True(target.Hp < 1000f, "lance hits a rock 200 px away");
    }

    [Fact]
    public void HunterDronesLeaveTheOrbitToChaseRocks()
    {
        var game = Started();
        var hunters = Arm(game, "drones", "hunters");
        var rock = Rock(game, game.Ship.Position + new Vector2(80, 0));
        Hold(game, 40, each: () => rock.Velocity = rock.BaseVelocity = Vector2.Zero);
        var farthest = game.DronePositions(hunters).ToArray().Max(d => Vector2.Distance(d, game.Ship.Position));
        Assert.True(farthest > hunters.Stats.Radius + 20f, $"drones stayed in orbit ({farthest})");
        Assert.True(rock.Hp < 1000f);

        game = Started();
        var ring = Arm(game, "drones", "ring");
        Hold(game, 10);
        Assert.Equal(5, game.DronePositions(ring).Length);
        Assert.All(game.DronePositions(ring).ToArray(), d => Assert.Equal(18f, Vector2.Distance(d, game.Ship.Position), 0));
    }

    [Fact]
    public void ChainForkHitsMoreRocksAndOverloadRampsDamage()
    {
        int Hits(string branch, out List<float> damage)
        {
            var game = Started();
            Arm(game, "chain", branch);
            var rocks = new List<Asteroid>();
            for (var i = 0; i < 8; i++)
                rocks.Add(Rock(game, game.Ship.Position + new Vector2(-60 + i * 18, -40 - (i % 2) * 14), AsteroidSize.Small, radius: 4f));
            Hold(game, 1);
            damage = rocks.Select(r => 1000f - r.Hp).Where(d => d > 0f).OrderBy(d => d).ToList();
            return damage.Count;
        }
        var forked = Hits("fork", out _);
        var overloaded = Hits("overload", out var ramp);
        Assert.True(forked > overloaded, $"fork {forked} vs overload {overloaded}");
        Assert.True(ramp[^1] > ramp[0] * 1.5f, "overload damage ramps per jump");
    }

    [Fact]
    public void NovaEchoPrimesRocksThatDetonateAndChainAndRepulsorShoves()
    {
        var game = Started();
        Arm(game, "nova", "echo");
        var near = Rock(game, game.Ship.Position + new Vector2(60, 0)); // inside the pulse
        var outer = Rock(game, game.Ship.Position + new Vector2(92, 0)); // outside the pulse, inside near's echo
        Hold(game, 1);
        Assert.True(near.Hp < 1000f, "the pulse hits");
        Assert.True(near.BaseVelocity.X > 0f, "pushed outward, never pulled toward the ship");
        Assert.Equal(1000f, outer.Hp);
        Assert.Single(game.EchoFuses);
        var afterPulse = near.Hp;
        Hold(game, 40, fire: false, each: () => near.Velocity = near.BaseVelocity = outer.Velocity = outer.BaseVelocity = Vector2.Zero);
        Assert.True(near.Hp < afterPulse, "the primed rock detonates");
        Assert.True(outer.Hp < 1000f, "the echo reaches past the pulse");
        Assert.NotEmpty(game.EchoFuses); // level 4 already chains: the echo primes the outer rock

        // Level 5 chains deeper: the outer rock, primed by the echo, detonates in turn
        game = Started();
        Arm(game, "nova", "echo", level: 5);
        near = Rock(game, game.Ship.Position + new Vector2(70, 0));
        outer = Rock(game, game.Ship.Position + new Vector2(110, 0));
        var far = Rock(game, game.Ship.Position + new Vector2(150, 0));
        Hold(game, 1);
        Hold(game, 60, fire: false, each: () =>
        {
            foreach (var r in new[] { near, outer, far })
                r.Velocity = r.BaseVelocity = Vector2.Zero;
        });
        Assert.True(far.Hp < 1000f, "second-generation echo");

        game = Started();
        Arm(game, "nova", "repulsor");
        var rock = Rock(game, game.Ship.Position + new Vector2(60, 0));
        Hold(game, 1);
        Assert.True(rock.BaseVelocity.X >= 150f);
    }

    [Fact]
    public void BeamSweepTestCoversTheArcBetweenFrames()
    {
        var up = new Vector2(0, -1);
        var right = new Vector2(1, 0);
        var mid = Vector2.Normalize(new Vector2(1, -1));
        // Between the two lines, missed by both: only the arc catches it
        Assert.True(PocketSpaceGame.BeamSweepHits(mid * 70f, 4f, up, right, 140f, 1.5f));
        Assert.True(PocketSpaceGame.BeamSweepHits(mid * 70f, 4f, right, up, 140f, 1.5f)); // either turn direction
        Assert.False(PocketSpaceGame.BeamSweepHits(-mid * 70f, 4f, up, right, 140f, 1.5f)); // the other side
        Assert.False(PocketSpaceGame.BeamSweepHits(mid * 200f, 4f, up, right, 140f, 1.5f)); // past the beam's end
        Assert.False(PocketSpaceGame.BeamSweepHits(mid * 70f, 4f, up, up, 140f, 1.5f)); // no turn, off the line
        Assert.True(PocketSpaceGame.BeamSweepHits(up * 70f + right * 4f, 4f, up, up, 140f, 1.5f)); // on the line
    }

    [Fact]
    public void BeamSpunThroughARockHitsItAndAHeldBeamKeepsTicking()
    {
        // Spinning 0.6 rad a frame: the rock sits between two frames' beam lines (the old point sample missed it)
        var game = Started();
        Arm(game, "beam", null, level: 1);
        var heading = 0f;
        var rock = Rock(game, game.Ship.Position + new Vector2(MathF.Sin(0.3f), -MathF.Cos(0.3f)) * 80f, radius: 4f);
        Hold(game, 2, each: () =>
        {
            game.Ship.Angle = heading;
            heading += 0.6f;
            rock.Velocity = rock.BaseVelocity = Vector2.Zero;
        });
        Assert.Equal(999f, rock.Hp);

        // Held on target, the beam hits on contact and then every tick for its whole duration
        game = Started();
        var beam = Arm(game, "beam", null, level: 1);
        rock = Rock(game, game.Ship.Position + new Vector2(0, -80));
        var frames = (int)MathF.Round(beam.Stats.Duration / Dt);
        Hold(game, frames, each: () => rock.Velocity = rock.BaseVelocity = Vector2.Zero);
        var hits = 1000f - rock.Hp;
        Assert.InRange(hits, MathF.Floor(beam.Stats.Duration / beam.Stats.Tick), MathF.Ceiling(beam.Stats.Duration / beam.Stats.Tick));
    }

    [Fact]
    public void ChargeMineShockwavePushesAndFieldDropsMany()
    {
        var game = Started();
        Arm(game, "mines", "field");
        Hold(game, 1);
        Assert.Equal(3, game.Bullets.Count(b => b.Kind == ProjectileKind.Mine));

        game = Started();
        Arm(game, "mines", "charge");
        Hold(game, 1);
        var mine = Assert.Single(game.Bullets);
        Assert.Equal(90f, mine.Push);
        var near = Rock(game, mine.Position + new Vector2(0, 6), radius: 4f);
        var side = Rock(game, mine.Position + new Vector2(40, 0), radius: 4f);
        Hold(game, 90, fire: false, each: () => near.Velocity = near.BaseVelocity = Vector2.Zero);
        Assert.True(side.Hp < 1000f);
        Assert.True(side.BaseVelocity.X > 80f, "the shockwave shoves rocks out");
    }

    [Fact]
    public void EvolutionsAcceptTheirBranches()
    {
        var config = Config();
        var loadout = new Loadout();
        loadout.Permanent.Add((config.Hold.Find("holdLab")!, 1));
        foreach (var branch in new[] { "twin", "charged" })
        {
            loadout.Reset(config);
            loadout.Weapons[0] = new WeaponInstance(config.FindWeapon("blaster")!, 5, config.FindWeapon("blaster")!.FindBranch(branch));
            var servos = config.FindPassive("servos")!;
            loadout.Passives.Add(new PassiveInstance(servos, servos.MaxLevel));
            Assert.Contains(CardRoller.Pool(loadout, config), p => p.Card.Kind == CardKind.Evolution); // default: either
        }
        config.FindWeapon("blaster")!.Evolution!.Branches.Add("twin");
        Assert.DoesNotContain(CardRoller.Pool(loadout, config), p => p.Card.Kind == CardKind.Evolution); // charged now refused
        loadout.Weapons[0] = new WeaponInstance(config.FindWeapon("blaster")!, 5, 0);
        var evo = CardRoller.Pool(loadout, config).Single(p => p.Card.Kind == CardKind.Evolution).Card;
        CardRoller.Apply(evo, loadout, config);
        Assert.Equal(("gatling", -1), (loadout.Weapons[0].Def.Id, loadout.Weapons[0].Branch));
    }

    // GDD 8.1 evolutions: weapon (maxed, either path) + passive -> result
    [Theory]
    [InlineData("blaster", "servos", "gatling")]
    [InlineData("beam", "hooks", "miningbeam")]
    [InlineData("mines", "magnet", "clustermines")]
    [InlineData("chain", "engine", "stormcoil")]
    [InlineData("nova", "shield", "supernova")]
    [InlineData("spread", "damper", "flakcannon")]
    public void EachEvolutionIsOfferedOnEitherPathAndReplacesTheWeapon(string weapon, string passive, string result)
    {
        var config = Config();
        var def = config.FindWeapon(weapon)!;
        var evolved = config.FindWeapon(result)!;
        Assert.Equal((passive, result), (def.Evolution!.RequiresPassive, def.Evolution.Result));
        Assert.True(evolved.EvolutionOnly);
        Assert.Equal(def.ParsedKind, evolved.ParsedKind);
        Assert.NotEmpty(evolved.Icon);
        Assert.DoesNotContain(config.Weapons.Weapons, w => w != evolved && w.ColorValue == evolved.ColorValue); // its own colour

        var loadout = new Loadout();
        loadout.Permanent.Add((config.Hold.Find("holdLab")!, 1));
        foreach (var branch in def.Branches)
        {
            loadout.Reset(config);
            loadout.Weapons.RemoveAll(x => x.Def == def); // the blaster starts owned
            loadout.Weapons.Add(new WeaponInstance(def, 4, def.FindBranch(branch.Id)));
            loadout.Passives.Add(new PassiveInstance(config.FindPassive(passive)!));
            Assert.DoesNotContain(CardRoller.Pool(loadout, config), p => p.Card.Kind == CardKind.Evolution && p.Card.Id == weapon); // not maxed
            loadout.Weapons[^1] = new WeaponInstance(def, 5, def.FindBranch(branch.Id));
            loadout.Passives.Clear();
            Assert.DoesNotContain(CardRoller.Pool(loadout, config), p => p.Card.Kind == CardKind.Evolution && p.Card.Id == weapon); // no passive
            var support = config.FindPassive(passive)!;
            loadout.Passives.Add(new PassiveInstance(support, support.MaxLevel - 1));
            Assert.DoesNotContain(CardRoller.Pool(loadout, config), p => p.Card.Kind == CardKind.Evolution && p.Card.Id == weapon);
            loadout.Passives[^1] = new PassiveInstance(support, support.MaxLevel);
            var card = CardRoller.Pool(loadout, config).Single(p => p.Card.Kind == CardKind.Evolution && p.Card.Id == weapon).Card;
            Assert.Equal(evolved.Name, card.Name);
            CardRoller.Apply(card, loadout, config);
            var w = loadout.Weapons.Single(x => x.Def == evolved);
            Assert.Equal((1, -1), (w.Level, w.Branch));
            Assert.Null(loadout.Weapon(weapon));
            Assert.DoesNotContain(CardRoller.Pool(loadout, config), p => p.Card.Kind == CardKind.Evolution && p.Card.Id == result);
        }
    }

    // Each evolution out-damages its weapon at level 5 on either path, against the same frozen rocks
    [Theory]
    [InlineData("blaster", "gatling")]
    [InlineData("seeker", "swarmrack")]
    [InlineData("seeker", "siege")]
    [InlineData("beam", "miningbeam")]
    [InlineData("mines", "clustermines")]
    [InlineData("chain", "stormcoil")]
    [InlineData("nova", "supernova")]
    [InlineData("spread", "flakcannon")]
    [InlineData("breaker", "orecrusher", "hauler")]
    [InlineData("nova", "quake", "hauler")]
    [InlineData("needler", "raildriver", "interceptor")]
    [InlineData("spread", "flakstorm", "interceptor")]
    [InlineData("escort", "carrierwing", "carrier")]
    [InlineData("battery", "dreadnought", "destroyer")]
    [InlineData("spread", "broadside", "destroyer")]
    [InlineData("harpoon", "trident", "swordfish")]
    [InlineData("autocannon", "citadel", "turret")]
    [InlineData("beam", "lighthouse", "turret")]
    public void EachEvolutionIsAPowerSpikeOverItsMaxedWeapon(string weapon, string result, string ship = "pocket")
    {
        var config = Config().FindShip(ship).View;
        float Damage(string id, string? branch, int level)
        {
            var game = Started(config);
            Arm(game, id, branch, level);
            // A spread of rocks around the nose; mines get one behind, where they drop (a rock pinned that close would
            // only make missiles circle it)
            var behind = game.Config.FindWeapon(id)!.ParsedKind == WeaponKind.Mine ? new Vector2(0, 18) : new Vector2(-110, 60);
            var spots = new[] { new Vector2(0, -50), new Vector2(0, -110), behind, new Vector2(-80, -30), new Vector2(80, -30), new Vector2(50, -90) };
            var rocks = spots.Select(o => Rock(game, game.Ship.Position + o, hp: 1e5f, radius: 8f)).ToList();
            Hold(game, 60 * 8, each: () =>
            {
                for (var i = 0; i < rocks.Count; i++)
                {
                    rocks[i].Position = game.Ship.Position + spots[i];
                    rocks[i].Velocity = rocks[i].BaseVelocity = Vector2.Zero;
                }
                game.Ship.Velocity = Vector2.Zero;
                game.Ship.Angle = 0f;
            });
            return rocks.Sum(r => 1e5f - r.Hp);
        }
        var evolved = Damage(result, null, 1);
        var def = config.FindWeapon(weapon)!;
        var maxed = def.Branches.Where((_, i) => def.EvolutionFor(i)?.Result == result)
            .Select(b => (b.Id, Damage: Damage(weapon, b.Id, 5))).ToList();
        Assert.NotEmpty(maxed);
        Assert.True(maxed.All(m => evolved > m.Damage * 1.2f), $"{result} {evolved} vs {weapon} L5 {string.Join(", ", maxed)}");
    }

    // Flak Cannon: fewer, heavier shells in a tighter cone than Spread; each airbursts at the end of its range into a
    // ring of shrapnel, so a rock just off the shells' path at long range still takes damage
    [Fact]
    public void FlakShellsAirburstIntoShrapnelAtTheEndOfTheirRange()
    {
        var game = Started();
        var flak = Arm(game, "flakcannon", null, 1);
        var s = flak.Stats;
        var range = s.Speed * s.Life;
        Hold(game, 2);
        var shells = game.Bullets.Where(b => b.Kind == ProjectileKind.Pellet).ToList();
        Assert.Equal((int)s.Count, shells.Count);
        Assert.True(s.Count < game.Config.FindWeapon("spread")!.Branches[0].Stats[^1].Count, "fewer shells than the Wide Fan");
        Assert.True(s.Spread < game.Config.FindWeapon("spread")!.Stats[^1].Spread, "a tighter cone than Spread");
        Assert.All(shells, b => Assert.True(b.Size >= 2f));

        // Past the cone's edge at the end of the range: only the airburst can reach it
        var off = Rock(game, game.Ship.Position + new Vector2(range * MathF.Tan(s.Spread * MathF.PI / 360f) + 22f, -range), radius: 4f);
        var flashed = false;
        Hold(game, (int)(s.Life * 60) + 20, fire: false, each: () =>
        {
            off.Velocity = off.BaseVelocity = Vector2.Zero;
            flashed |= game.Effects.Any(e => e.Kind == EffectKind.Airburst) && game.Shockwaves.ActiveCount > 0;
        });
        Assert.True(off.Hp < 1000f, "airburst shrapnel hit the rock beside the shells' path");
        Assert.True(flashed, "each airburst flashes and ripples");

        // Point blank the plain Spread out-damages it on its own pellets alone; at range only the flak connects
        float Damage(string id, string? branch, int level, float distance)
        {
            var g = Started();
            Arm(g, id, branch, level);
            var rock = Rock(g, g.Ship.Position + new Vector2(28f, -distance), hp: 1e5f, radius: 8f);
            Hold(g, 60 * 4, each: () =>
            {
                rock.Position = g.Ship.Position + new Vector2(28f, -distance);
                rock.Velocity = rock.BaseVelocity = Vector2.Zero;
                g.Ship.Velocity = Vector2.Zero;
                g.Ship.Angle = 0f;
            });
            return 1e5f - rock.Hp;
        }
        Assert.Equal(0f, Damage("spread", "choke", 5, range));
        Assert.True(Damage("flakcannon", null, 1, range) > 0f);
    }

    [Fact]
    public void FlakAirburstsTriggerNoModsAndPiercingCarriesTheShellOn()
    {
        // Critical on every hit: only the shell's own hit crits, never its shrapnel
        var game = Started();
        Arm(game, "flakcannon", null, 1);
        game.Loadout.Mods.Add(new ModInstance(CloneMod(game, "critical", chance: 1f)));
        var rock = Rock(game, game.Ship.Position + new Vector2(0, -40), radius: 10f);
        Hold(game, 1);
        var shells = game.Bullets.Count;
        var shrapnel = 0;
        Hold(game, 40, fire: false, each: () =>
        {
            rock.Velocity = rock.BaseVelocity = Vector2.Zero;
            shrapnel = Math.Max(shrapnel, game.Bullets.Count(b => b.Kind == ProjectileKind.Shrapnel));
        });
        Assert.Equal(shells, game.CriticalHits);
        Assert.True(shrapnel > 0, "the shells burst on the rock");

        // Piercing: a shell passes a small rock and airbursts further on, clear of it
        game = Started();
        Arm(game, "flakcannon", null, 1);
        GiveMod(game, "piercing");
        var small = Rock(game, game.Ship.Position + new Vector2(0, -30), AsteroidSize.Small, radius: 4f);
        Hold(game, 1);
        Hold(game, 6, fire: false, each: () => small.Velocity = small.BaseVelocity = Vector2.Zero);
        Assert.True(small.Hp < 1000f);
        Assert.Contains(game.Bullets, b => b.Kind == ProjectileKind.Pellet); // still flying
        Assert.DoesNotContain(game.Bullets, b => b.Kind == ProjectileKind.Shrapnel);
    }

    private sealed class BurstCounter : PocketSpace.Game.Audio.IGameAudio
    {
        public int Bursts;

        public void Play(PocketSpace.Game.Audio.Sfx sfx, float pan = 0f, float pitchJitter = 0f)
        {
            if (sfx == PocketSpace.Game.Audio.Sfx.Airburst)
                Bursts++;
        }

        public void SetThrust(float level) { }

        public void SetMusic(PocketSpace.Game.Audio.MusicMode mode, float intensity) { }
    }

    private static (PocketSpaceGame Game, BurstCounter Bursts) FlakGame()
    {
        var game = Started();
        var counter = new BurstCounter();
        game.Audio = counter;
        Arm(game, "flakcannon", null, 1);
        return (game, counter);
    }

    // Holds fire off until every shell and shard is gone (none may linger)
    private static void Drain(PocketSpaceGame game, params Asteroid[] pinned)
    {
        for (var i = 0; i < 120 && game.Bullets.Count > 0; i++)
            Hold(game, 1, fire: false, each: () => { foreach (var r in pinned) r.Velocity = r.BaseVelocity = Vector2.Zero; });
        Assert.Empty(game.Bullets);
    }

    [Fact]
    public void PelletsInFlightWhenSpreadEvolvesNeverAirburst()
    {
        var game = Started();
        game.Upgrades["holdLab"] = 1;
        game.ApplyConfig(game.Config);
        var counter = new BurstCounter();
        game.Audio = counter;
        Arm(game, "spread", "wide", 5);
        var damper = game.Config.FindPassive("damper")!;
        game.Loadout.Passives.Add(new PassiveInstance(damper, damper.MaxLevel));
        Hold(game, 1);
        var pellets = game.Bullets.Count(b => b.Kind == ProjectileKind.Pellet);
        Assert.True(pellets >= 9);
        var evolve = CardRoller.Pool(game.Loadout, game.Config).Single(p => p.Card.Kind == CardKind.Evolution && p.Card.Id == "spread").Card;
        CardRoller.Apply(evolve, game.Loadout, game.Config);
        Assert.Equal("flakcannon", game.Loadout.Weapons[0].Def.Id);
        Assert.Equal(pellets, game.Bullets.Count(b => b.Kind == ProjectileKind.Pellet && b.Source == game.Loadout.Weapons[0]));
        Assert.All(game.Bullets, b => Assert.Equal(0, b.Shards));
        Drain(game);
        Assert.Equal(0, counter.Bursts);

        // Shells it fires from now on do burst
        Hold(game, 1);
        Assert.All(game.Bullets, b => Assert.Equal(12, b.Shards));
        Drain(game);
        Assert.Equal(4, counter.Bursts);
    }

    [Fact]
    public void EachFlakShellBurstsExactlyOnce()
    {
        // At the end of its range
        var (game, counter) = FlakGame();
        Hold(game, 1);
        var shells = game.Bullets.Count;
        Assert.Equal(4, shells);
        Drain(game);
        Assert.Equal(shells, counter.Bursts);

        // Range running out in the same step the shell reaches a rock
        (game, counter) = FlakGame();
        Hold(game, 1);
        var at = game.Bullets.Aggregate(Vector2.Zero, (sum, b) => sum + b.Position + b.Velocity * Dt) / game.Bullets.Count;
        var rock = Rock(game, at, radius: 30f);
        for (var i = 0; i < game.Bullets.Count; i++)
        {
            var b = game.Bullets[i];
            b.Life = Dt * 0.5f;
            game.Bullets[i] = b;
        }
        Hold(game, 1, fire: false, each: () => rock.Velocity = rock.BaseVelocity = Vector2.Zero);
        Assert.Equal(shells, counter.Bursts);
        Drain(game, rock);
        Assert.Equal(shells, counter.Bursts);

        // On rock contact
        (game, counter) = FlakGame();
        rock = Rock(game, game.Ship.Position + new Vector2(0, -40), radius: 12f);
        Hold(game, 1);
        Drain(game, rock);
        Assert.True(rock.Hp < 1000f);
        Assert.Equal(shells, counter.Bursts);
    }

    [Fact]
    public void FlakShellsRicochetBeforeTheyBurst()
    {
        var (game, counter) = FlakGame();
        GiveMod(game, "ricochet");
        var first = Rock(game, game.Ship.Position + new Vector2(0, -30), radius: 10f);
        var second = Rock(game, game.Ship.Position + new Vector2(60, -30), radius: 6f);
        Hold(game, 1);
        var shells = game.Bullets.Count;
        Hold(game, 4, fire: false, each: () => first.Velocity = first.BaseVelocity = second.Velocity = second.BaseVelocity = Vector2.Zero);
        Assert.Equal(0, counter.Bursts); // bounced off the first rock instead of bursting there
        Assert.Contains(game.Bullets, b => b.Bounced);
        Drain(game, first, second);
        Assert.True(second.Hp < 1000f, "the bounced shells reached the second rock");
        Assert.Equal(shells, counter.Bursts);
    }

    [Fact]
    public void AFlakBurstAtTheScreenEdgeWrapsItsShrapnel()
    {
        var (game, counter) = FlakGame();
        var s = game.Loadout.Weapons[0].Stats;
        game.Ship.Position = new Vector2(game.Width / 2f, s.Speed * s.Life + 2f); // the shells stop 2 px below the top
        var across = Rock(game, new Vector2(game.Width / 2f, game.Height - 20f), radius: 8f); // just over the top edge
        Hold(game, 1);
        var low = float.MaxValue;
        for (var i = 0; i < 120 && game.Bullets.Count > 0; i++)
            Hold(game, 1, fire: false, each: () =>
            {
                across.Velocity = across.BaseVelocity = Vector2.Zero;
                foreach (var b in game.Bullets)
                {
                    Assert.InRange(b.Position.X, 0f, game.Width);
                    Assert.InRange(b.Position.Y, 0f, game.Height);
                    if (b.Kind == ProjectileKind.Shrapnel)
                        low = MathF.Min(low, MathF.Abs(b.Position.Y - game.Height));
                }
            });
        Assert.Equal(4, counter.Bursts);
        Assert.True(low < 30f, "shrapnel wrapped to the bottom edge");
        Assert.True(across.Hp < 1000f, "it hit the rock across the edge");
        Assert.Empty(game.Bullets);
    }

    [Fact]
    public void FlakAirburstFlashesWhiteOnlyWithoutReduceFlashes()
    {
        foreach (var reduce in new[] { false, true })
        {
            var game = Started();
            game.Settings.ReduceFlashes = reduce;
            Hold(game, 60, fire: false); // past the arrival fade
            var at = game.Ship.Position + new Vector2(60, -60);
            var color = game.Config.FindWeapon("flakcannon")!.ColorValue;
            game.Effects.Add(new Effect { Kind = EffectKind.Airburst, A = at, B = at, Radius = 44f, Life = 0.3f, Duration = 0.3f, Color = color });
            var canvas = new Canvas((int)game.Width, (int)game.Height);
            GameRenderer.Draw(game, canvas);
            Assert.Equal(reduce ? GameRenderer.HitFlash(color, true) : GameRenderer.FlashColor, canvas.Pixels[(int)at.Y * canvas.Width + (int)at.X]);
        }
    }

    [Fact]
    public void MiningBeamOreFliesToTheShip()
    {
        int Collected(string id, string? branch, int level)
        {
            var game = Started();
            Arm(game, id, branch, level);
            game.Ship.Angle = MathF.PI / 2f; // pointing right, along the long axis
            var rock = Rock(game, game.Ship.Position + new Vector2(150, 0), AsteroidSize.Small, hp: 0.5f, radius: 4f);
            Hold(game, 20, each: () => rock.Velocity = rock.BaseVelocity = Vector2.Zero);
            Assert.True(rock.Hp <= 0f, $"{id} broke the rock");
            Assert.Equal(id == "miningbeam", game.Pickups.Any(p => p.Kind == PickupKind.Ore && p.Pull > 0f));
            Assert.All(game.Pickups.Where(p => p.Kind == PickupKind.Xp), p => Assert.Equal(0f, p.Pull));
            Hold(game, 150, fire: false);
            return game.Cargo.Sum();
        }
        Assert.Equal(0, Collected("beam", "lance", 5)); // out of magnet range: stays put
        Assert.True(Collected("miningbeam", null, 1) >= 2);

        // Only the beam's own breaks: ore from a rock broken any other way stays put
        var game = Started();
        Arm(game, "miningbeam", null, 1);
        var other = Rock(game, game.Ship.Position + new Vector2(150, 90), AsteroidSize.Small, hp: 0.5f, radius: 4f);
        Call(game, "DamageAsteroid", other, 5f, Vector2.Zero, other.Position, "test");
        Assert.All(game.Pickups, p => Assert.Equal(0f, p.Pull));
    }

    [Fact]
    public void ClusterMinesDriftOntoNearbyRocks()
    {
        float Hit(string id, string? branch, int level)
        {
            var game = Started();
            Arm(game, id, branch, level);
            Hold(game, 1);
            var mine = game.Bullets.First(b => b.Kind == ProjectileKind.Mine);
            var rock = Rock(game, mine.Position + new Vector2(55, 0), radius: 4f);
            Hold(game, 150, fire: false, each: () => rock.Velocity = rock.BaseVelocity = Vector2.Zero);
            return 1000f - rock.Hp;
        }
        Assert.Equal(0f, Hit("mines", "field", 5)); // ordinary mines sit still
        Assert.True(Hit("clustermines", null, 1) > 0f);
    }

    // ---------------------------------------------------------------- guaranteed card with branches and mods

    [Fact]
    public void TheGuaranteedUpgradeCanBeTheBranchPairOrAModLevel()
    {
        var config = Config();
        foreach (var w in config.Weapons.Weapons)
            w.Weight = w.Id is "blaster" or "spread" ? 1f : 1000f;
        var loadout = new Loadout();
        for (var seed = 0; seed < 300; seed++)
        {
            // Only owned upgrade: Spread's branch choice
            loadout.Reset(config);
            loadout.Weapons[0] = new WeaponInstance(config.FindWeapon("blaster")!, 5, 0);
            loadout.Weapons.Add(new WeaponInstance(config.FindWeapon("spread")!, 3));
            var hand = CardRoller.Roll(loadout, config, new Random(seed), damaged: true);
            Assert.Equal(3, hand.Count);
            var at = hand.FindIndex(c => c.Kind == CardKind.WeaponBranch);
            Assert.True(at is 0 or 1, $"seed {seed}");
            Assert.Equal((CardKind.WeaponBranch, "spread", 1), (hand[at + 1].Kind, hand[at + 1].Id, hand[at + 1].Branch));
            Assert.Equal(2, hand.Count(CardRoller.IsOwnedUpgrade));

            // Only owned upgrade: a mod level
            loadout.Weapons.RemoveAt(1);
            loadout.Mods.Add(new ModInstance(config.FindMod("cryo")!));
            hand = CardRoller.Roll(loadout, config, new Random(seed), damaged: true);
            Assert.Contains(hand, c => c.Kind == CardKind.ModUpgrade && c.Id == "cryo" && c.Level == 2);
        }
    }

    [Fact]
    public void ModsLevelToThreeAndUseCappedSlots()
    {
        var config = Config();
        var loadout = new Loadout();
        loadout.Reset(config);
        Assert.Equal(7, config.Weapons.Mods.Count);
        Assert.All(config.Weapons.Mods, m => Assert.Equal(3, m.MaxLevel));
        Assert.All(config.Weapons.Mods, m => Assert.True(m.Icon.Length > 0));
        Assert.Equal(7, config.Weapons.Mods.Select(m => m.ParsedEffect).Distinct().Count());
        foreach (var id in new[] { "piercing", "ricochet", "cryo", "critical" })
            CardRoller.Apply(CardRoller.Pool(loadout, config).Single(p => p.Card.Id == id).Card, loadout, config);
        Assert.Equal(config.LevelUp.MaxMods, loadout.Mods.Count);
        var pool = CardRoller.Pool(loadout, config);
        Assert.DoesNotContain(pool, p => p.Card.Kind == CardKind.NewMod);
        var up = pool.Single(p => p.Card.Id == "cryo").Card;
        Assert.Equal((CardKind.ModUpgrade, 2, "MOD LV 2"), (up.Kind, up.Level, up.Tag));
        Assert.Contains("TIME 1.5>1.8", up.Delta);
    }

    // ---------------------------------------------------------------- mods in action

    [Fact]
    public void PiercingPassesThroughSmallRocks()
    {
        var game = Started();
        Arm(game, "blaster", null, 1);
        GiveMod(game, "piercing");
        var small = Rock(game, game.Ship.Position + new Vector2(0, -30), AsteroidSize.Small, radius: 4f);
        var big = Rock(game, game.Ship.Position + new Vector2(0, -60), AsteroidSize.Large);
        Hold(game, 1);
        Hold(game, 25, fire: false, each: () => small.Velocity = small.BaseVelocity = big.Velocity = big.BaseVelocity = Vector2.Zero);
        Assert.True(small.Hp < 1000f && big.Hp < 1000f, "one bolt hit the small rock and the large one behind it");
        Assert.Empty(game.Bullets); // stopped by the large rock
    }

    [Fact]
    public void RicochetBouncesToTheNearestOtherRock()
    {
        var game = Started();
        Arm(game, "blaster", null, 1);
        GiveMod(game, "ricochet");
        var first = Rock(game, game.Ship.Position + new Vector2(0, -30), radius: 4f);
        var second = Rock(game, game.Ship.Position + new Vector2(50, -30), radius: 4f);
        Hold(game, 1);
        Hold(game, 30, fire: false, each: () => first.Velocity = first.BaseVelocity = second.Velocity = second.BaseVelocity = Vector2.Zero);
        Assert.True(first.Hp < 1000f && second.Hp < 1000f, "the bolt bounced into the second rock");
    }

    [Fact]
    public void FragmentingThrowsShrapnel()
    {
        var game = Started();
        Arm(game, "blaster", null, 1);
        GiveMod(game, "fragmenting", 3);
        game.Loadout.Mods[0] = new ModInstance(CloneMod(game, "fragmenting", chance: 1f), 1);
        var rock = Rock(game, game.Ship.Position + new Vector2(0, -30), radius: 4f);
        Hold(game, 1);
        for (var i = 0; i < 10 && !game.Bullets.Any(b => b.Kind == ProjectileKind.Shrapnel); i++)
            Hold(game, 1, fire: false, each: () => rock.Velocity = rock.BaseVelocity = Vector2.Zero);
        Assert.Equal(3, game.Bullets.Count(b => b.Kind == ProjectileKind.Shrapnel));
        Assert.All(game.Bullets.Where(b => b.Kind == ProjectileKind.Shrapnel), b => Assert.Equal(game.Config.FindMod("fragmenting")!.ColorValue, b.Tint));
    }

    private static ModDef CloneMod(PocketSpaceGame game, string id, float chance)
    {
        var src = game.Config.FindMod(id)!;
        var clone = new ModDef { Id = src.Id, Name = src.Name, Effect = src.Effect, Color = src.Color, Icon = src.Icon };
        typeof(ModDef).GetProperty(nameof(ModDef.ParsedEffect))!.SetValue(clone, src.ParsedEffect);
        typeof(ModDef).GetProperty(nameof(ModDef.ColorValue))!.SetValue(clone, src.ColorValue);
        typeof(ModDef).GetProperty(nameof(ModDef.Stats))!.SetValue(clone, new[] { src.Stats[0] with { Chance = chance } });
        return clone;
    }

    [Fact]
    public void CryoSlowsHitRocksBriefly()
    {
        var game = Started();
        Arm(game, "blaster", null, 1);
        GiveMod(game, "cryo");
        var rock = Rock(game, game.Ship.Position + new Vector2(0, -30), radius: 4f);
        Hold(game, 8, each: () => { rock.Position = game.Ship.Position + new Vector2(0, -30); rock.Velocity = rock.BaseVelocity = Vector2.Zero; });
        Assert.True(rock.Chill > 0f);
        Assert.Equal(0.6f, rock.ChillMul);
        rock.BaseVelocity = rock.Velocity = new Vector2(60f, 0f);
        var before = rock.Position;
        Hold(game, 10, fire: false);
        Assert.Equal(60f * 0.6f * 10 * Dt, rock.Position.X - before.X, 1);
        Hold(game, 120, fire: false);
        Assert.True(rock.Chill <= 0f);
    }

    [Fact]
    public void IncendiaryBurnsOverTime()
    {
        var game = Started();
        Arm(game, "blaster", null, 1);
        GiveMod(game, "incendiary", 3);
        var rock = Rock(game, game.Ship.Position + new Vector2(0, -30), radius: 4f);
        Hold(game, 8, each: () => rock.Velocity = rock.BaseVelocity = Vector2.Zero);
        Assert.True(rock.Burn > 0f);
        game.Bullets.Clear(); // only the burn from here on
        var hp = rock.Hp;
        Hold(game, 60, fire: false, each: () => rock.Velocity = rock.BaseVelocity = Vector2.Zero);
        Assert.Equal(hp - 2f * game.Stats.Damage * 2 * PocketSpaceGame.BurnTickSeconds, rock.Hp, 2); // 2 ticks of 2 dmg/s in 1 s
        Assert.Contains(game.Particles, p => p.Color == game.Config.FindMod("incendiary")!.ColorValue); // embers
    }

    [Theory]
    [InlineData(AsteroidSize.Small, 3, 1f)]
    [InlineData(AsteroidSize.Medium, 3, 1f)]
    [InlineData(AsteroidSize.Large, 1, 1.15f)]
    [InlineData(AsteroidSize.Large, 2, 1.30f)]
    [InlineData(AsteroidSize.Large, 3, 1.50f)]
    public void CoreDrillBoostsHitsOnlyOnLargeTargets(AsteroidSize size, int rank, float multiplier)
    {
        var game = Started();
        Arm(game, "blaster", null, 1);
        GiveMod(game, "coreDrill", rank);
        var rock = Rock(game, game.Ship.Position + new Vector2(0, -30), size, radius: 4f);
        Hold(game, 1);
        Hold(game, 6, fire: false);
        Assert.Equal(1000f - multiplier * game.Stats.Damage, rock.Hp, 3);
    }

    [Fact]
    public void CriticalHitsDoubleDamageWithAFlash()
    {
        var game = Started();
        Arm(game, "blaster", null, 1);
        game.Loadout.Mods.Add(new ModInstance(CloneMod(game, "critical", chance: 1f)));
        var rock = Rock(game, game.Ship.Position + new Vector2(0, -30), radius: 4f);
        Hold(game, 1);
        Hold(game, 6, fire: false, each: () => rock.Velocity = rock.BaseVelocity = Vector2.Zero);
        Assert.Equal(1000f - 2f * game.Stats.Damage, rock.Hp, 3);
        Assert.Equal(1, game.CriticalHits);
        Assert.Contains(game.Effects, e => e.Kind == EffectKind.Crit);
    }

    [Fact]
    public void BranchesAndModsAddNoPerFrameAllocations()
    {
        // The sim has a small fixed per-step cost elsewhere; branch weapons and mods must add nothing on top of it
        long Measure(bool modded)
        {
            var config = Config();
            config.Difficulty.BudgetBase = config.Difficulty.BudgetPerMinute = config.Difficulty.BudgetPerLevel = 0f; // no spawns
            var game = Started(config);
            game.Loadout.Weapons.Clear();
            if (modded)
            {
                foreach (var (id, branch) in new[] { ("blaster", "charged"), ("beam", "sweep"), ("drones", "hunters"), ("chain", "fork") })
                    game.Loadout.Weapons.Add(new WeaponInstance(game.Config.FindWeapon(id)!, 5, game.Config.FindWeapon(id)!.FindBranch(branch)));
                foreach (var id in new[] { "piercing", "ricochet", "cryo", "critical" })
                    GiveMod(game, id);
            }
            else
                game.Loadout.Weapons.Add(new WeaponInstance(game.Config.FindWeapon("blaster")!));
            void Field()
            {
                while (game.Asteroids.Count < 8)
                    Rock(game, game.Ship.Position + new Vector2(-70 + game.Asteroids.Count * 20, -50), AsteroidSize.Small, radius: 4f);
                foreach (var a in game.Asteroids)
                    a.Velocity = a.BaseVelocity = Vector2.Zero;
            }
            for (var i = 0; i < 240; i++)
            {
                Field();
                game.Ship.Invulnerable = 1e6f;
                game.Step(new InputState { Fire = true }, Dt);
            }
            var allocated = 0L;
            for (var i = 0; i < 120; i++)
            {
                Field();
                game.Ship.Invulnerable = 1e6f;
                var before = GC.GetAllocatedBytesForCurrentThread();
                game.Step(new InputState { Fire = true }, Dt);
                allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Assert.True(game.Effects.Count > 0 || game.Bullets.Count > 0); // things were happening
            return allocated;
        }
        Measure(true); // warm up (JIT)
        Assert.Equal(Measure(false), Measure(true));
    }

    // ---------------------------------------------------------------- comet

    private static AsteroidTypeDef CometType(PocketSpaceGame game) => game.Config.Asteroids.Types.Single(t => t.Comet);

    [Fact]
    public void CometCrossesOnceWithoutWrappingAndLeaves()
    {
        for (var seed = 1; seed <= 12; seed++)
        {
            var game = Started(seed: seed);
            game.Loadout.Weapons.Clear();
            var comet = (Asteroid)Call(game, "SpawnComet", CometType(game))!;
            Assert.True(game.CometIncoming(comet));
            Assert.False(game.Hittable(comet)); // can't be hit (or hit you) before it's on screen
            var path = new List<Vector2>();
            var wasOnScreen = false;
            for (var i = 0; i < 60 * 20 && game.Asteroids.Contains(comet); i++)
            {
                game.Ship.Invulnerable = 1e6f;
                game.Step(default, Dt);
                path.Add(comet.Position);
                wasOnScreen |= comet.Position.X is > 0 and < 480 && comet.Position.Y is > 0 and < 270;
                if (game.Asteroids.Contains(comet))
                    Assert.True(Vector2.Distance(path[^1], path.Count > 1 ? path[^2] : path[^1]) < 10f, $"seed {seed}: the comet jumped (wrapped)");
            }
            Assert.True(wasOnScreen, $"seed {seed}");
            Assert.DoesNotContain(comet, game.Asteroids); // gone after one pass
            // Straight line: every point on the line from the first to the last
            var dir = Vector2.Normalize(path[^1] - path[0]);
            Assert.All(path, p => Assert.True(MathF.Abs((p - path[0]).X * dir.Y - (p - path[0]).Y * dir.X) < 0.5f));
            Assert.Contains(game.Particles, p => p.Color == PocketSpaceGame.CometTail); // the tail
        }
    }

    [Fact]
    public void BreakingACometPaysARareBundleAndBigXpWithNoChildren()
    {
        var game = Started();
        var type = CometType(game);
        var comet = (Asteroid)Call(game, "SpawnComet", type)!;
        comet.Position = game.Ship.Position + new Vector2(0, -60);
        Assert.True(comet.Hp >= 6f, "tough-ish");
        Call(game, "DamageAsteroid", comet, 1000f, Vector2.Zero, comet.Position, "test");
        Assert.Empty(game.Asteroids);
        var ore = game.Pickups.Where(p => p.Kind == PickupKind.Ore).GroupBy(p => game.Config.Resources.Resources[p.Resource].Id)
            .ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(type.Bundle, ore);
        Assert.True(ore.Count >= 3, "a mixed bundle");
        Assert.Equal(type.Xp[1], game.Pickups.Single(p => p.Kind == PickupKind.Xp).Value);
        Assert.True(type.Xp[1] >= 10);
    }

    [Fact]
    public void CometsAreRareGatedAndScaledByTheWormholeRisk()
    {
        float Weight(string sector)
        {
            var game = new PocketSpaceGame(Config(), 3);
            game.StartRound(countdown: false, sector: sector);
            for (var i = 0; i < 60 * 45; i++)
            {
                game.Ship.Invulnerable = 1e6f;
                game.Step(default, Dt);
            }
            var comet = CometType(game);
            return game.TypeWeight(comet) / game.TypeWeight(game.Config.Asteroids.Types[0]);
        }
        var calm = Weight("calm");
        var standard = Weight("standard");
        var hard = Weight("hard");
        Assert.True(calm < standard && standard < hard, $"{calm} {standard} {hard}");
        Assert.Equal(1.6f, hard / standard, 2);
        Assert.Equal(0.4f, calm / standard, 2);
        Assert.True(standard < 0.02f, "rare");

        var early = new PocketSpaceGame(Config(), 3);
        early.StartRound(countdown: false);
        Assert.Equal(0f, early.TypeWeight(CometType(early))); // gated
    }

    [Fact]
    public void TheDirectorSendsCometsOneAtATimeAndSwarmsNever()
    {
        var spawned = 0;
        foreach (var seed in new[] { 2, 5, 9 })
        {
            var game = new PocketSpaceGame(Config(), seed);
            var pilot = new DemoPilot();
            game.StartRound(countdown: false, sector: "hard");
            var seen = new HashSet<Asteroid>();
            while (game.Phase == GamePhase.Playing && game.RoundTime < 299f)
            {
                game.Ship.Invulnerable = 1e6f;
                game.Step(pilot.Read(game), Dt); // shooting keeps the director spawning
                if (game.LevelUpOpen)
                    game.ChooseCard(0);
                Assert.True(game.Asteroids.Count(a => a.Type.Comet) <= 1);
                foreach (var a in game.Asteroids)
                    if (a.Type.Comet && seen.Add(a))
                    {
                        spawned++;
                        Assert.True(game.RoundTime >= CometType(game).MinTimeSec);
                    }
            }
        }
        Assert.True(spawned >= 1, "no comet in three HIGH RISK rounds");
    }

    // ---------------------------------------------------------------- mothership hub

    private static PocketSpaceGame InHub(int seed, int w, int h)
    {
        var game = new PocketSpaceGame(Config(), seed);
        game.SetPlayfieldSize(w, h);
        game.Step(default, Dt);
        for (var i = 0; i < 30 && game.Phase == GamePhase.Title; i++)
        {
            game.Step(new InputState { Fire = true }, Dt);
            game.Step(default, Dt);
        }
        Assert.Equal(GamePhase.Home, game.Phase);
        return game;
    }

    [Theory]
    [InlineData(480, 270)]
    [InlineData(360, 360)]
    [InlineData(600, 270)]
    [InlineData(270, 480)]
    public void TheMothershipDrawsInsideItsExtentAndLeavesFlyingRoom(int w, int h)
    {
        for (var seed = 1; seed <= 20; seed++)
        {
            var game = InHub(seed, w, h);
            var layout = game.Layout;
            var plain = new Canvas(w, h);
            var with = new Canvas(w, h);
            game.Stars.Draw(plain, game.Config.Starfield, game.Time);
            ScreenRenderer.DrawHubBackdrop(game, with);
            var ext = HubLayout.HullExtent(layout.Hull);
            var hullPixels = 0;
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    if (with.Pixels[y * w + x] == 0u)
                        continue;
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    if (layout.Wormholes.Any(c => Vector2.Distance(p, c) <= HubLayout.WormholeLabelBottom(30f)))
                        continue;
                    Assert.True(HubLayout.RectDistance(p, layout.Base, ext) <= 1f, $"seed {seed} {w}x{h}: mothership pixel at {x},{y} outside its extent");
                    hullPixels++;
                }
            Assert.True(hullPixels > layout.Hull.X * layout.Hull.Y, "a large, filled hull");
            // Flying room: the hull takes well under a quarter of the canvas
            Assert.True(ext.X * 2 * ext.Y * 2 < w * h * 0.25f, $"{w}x{h}");
        }
    }

    [Fact]
    public void TheHangarBayIsTheInteractZoneAndTheShipLaunchesFromIt()
    {
        var game = InHub(4, 480, 270);
        var layout = game.Layout;
        Assert.True(game.Launching);
        Assert.True(Vector2.Distance(game.Ship.Position, layout.Hangar) < 6f, "starts in the hangar");
        for (var i = 0; i < 70; i++)
            game.Step(default, Dt);
        Assert.False(game.Launching);
        Assert.True(Vector2.Distance(game.Ship.Position, layout.Hangar) > 40f, "flew out of the bay");
        Assert.True(MathF.Sign(game.Ship.Position.Y - layout.Hangar.Y) == layout.BayDir, "out toward the middle");

        // The bay is the Interact point; the far end of the hull is not
        game.Ship.Position = layout.Hangar + new Vector2(0, layout.BayDir * 20f);
        game.Ship.Velocity = Vector2.Zero;
        Assert.Equal(HubTarget.Base, game.NearbyTarget);
        Assert.Equal(game.BasePosition, layout.Hangar);
        game.Ship.Position = layout.Base + new Vector2(layout.Facing * (layout.Hull.X - 4f), 0f);
        Assert.NotEqual(HubTarget.Base, game.NearbyTarget);
    }

    [Fact]
    public void SteeringTakesOverTheLaunchAtOnce()
    {
        var game = InHub(4, 480, 270);
        game.Step(new InputState { Turn = 1f }, Dt);
        Assert.False(game.Launching); // any input takes control at once
    }

}
