using System.Globalization;
using System.Numerics;
using System.Text;
using PocketSpace.Game;

namespace PocketSpace.Game.Tests;

/// <summary>GDD 15 Phase 4: round loop, cargo outcomes, fresh state, within-round escalation, new types.</summary>
public class RoundTests
{
    private const float Dt = 1 / 60f;
    private static string DataDir => Path.Combine(AppContext.BaseDirectory, "data");

    private static GameConfig Config() => GameConfig.LoadDirectory(DataDir);

    private static void Run(PocketSpaceGame game, int steps, InputState input = default, bool god = true)
    {
        for (var i = 0; i < steps; i++)
        {
            if (god)
                game.Ship.Invulnerable = 1e6f;
            game.Step(input, Dt);
            if (game.LevelUpOpen)
                game.ChooseCard(0);
        }
    }

    /// <summary>Presses then releases fire (menus react to the press after a release).</summary>
    private static void Press(PocketSpaceGame game, InputState with = default)
    {
        Run(game, 20, with, god: false);
        with.Fire = true;
        game.Step(with, Dt);
        Run(game, 2, default, god: false);
    }

    // ---------------------------------------------------------------- cargo outcomes (GDD 9.1)

    [Fact]
    public void CargoOutcomeTableMatchesGdd()
    {
        var diff = Config().Difficulty;
        int[] cargo = [7, 4, 0, 1, 15, 3];
        // Survive: 100% + 10% rounded (half away from zero)
        Assert.Equal(new[] { 8, 4, 0, 1, 17, 3 }, CargoRules.Bank(cargo, RoundOutcome.Survived, diff));
        Assert.Equal(new[] { 110, 6, 1 }, CargoRules.Bank([100, 5, 1], RoundOutcome.Survived, diff)); // 0.5 rounds up
        // Return early: exactly 100%
        Assert.Equal(cargo, CargoRules.Bank(cargo, RoundOutcome.ReturnedEarly, diff));
        // Death: 50% of each ore, rounded down
        Assert.Equal(new[] { 3, 2, 0, 0, 7, 1 }, CargoRules.Bank(cargo, RoundOutcome.Died, diff));
        // A raised keep fraction (Emergency Beacon later) doesn't lose units to float error
        diff.DeathCargoKeep = 0.7f;
        Assert.Equal(new[] { 7 }, CargoRules.Bank([10], RoundOutcome.Died, diff));
    }

    [Fact]
    public void SurvivingTheFullRoundEndsAtExactlyFiveMinutesAndBanksTheBonus()
    {
        var game = new PocketSpaceGame(Config(), 5);
        Assert.Equal(300f, game.Config.Difficulty.RoundSeconds);
        game.StartRound(countdown: false, sector: "calm");
        var steps = 0;
        while (game.Phase == GamePhase.Playing && steps < 60 * 400)
        {
            game.Ship.Invulnerable = 1e6f;
            if (steps == 60)
                game.Cargo[0] += 10; // a known hold on top of whatever is collected
            game.Step(default, Dt);
            if (game.LevelUpOpen)
                game.ChooseCard(0);
            steps++;
        }
        Assert.Equal(60 * 300, steps); // auto-return on the tick that reaches 5:00
        Assert.Equal(GamePhase.RoundEnd, game.Phase);
        var r = game.LastResult!;
        Assert.Equal(RoundOutcome.Survived, r.Outcome);
        Assert.Equal(300f, r.Seconds, 3);

        var expected = CargoRules.Bank(r.Collected, RoundOutcome.Survived, game.Config.Difficulty);
        var plasma = game.Config.Resources.Resources.FindIndex(x => x.Id == "plasma");
        Assert.Equal(plasma, r.ChestResource); // richest ore unlocked by 5:00 (Volatile from 3:00)
        expected[plasma] += game.Config.Difficulty.SurvivorChest;
        Assert.Equal(expected, r.Banked);
        Assert.Equal(expected, game.Bank.Amounts);

        // Warp-out, then the summary, then home
        Run(game, (int)(game.Config.Difficulty.WarpOutSeconds * 60) + 2);
        Assert.Equal(GamePhase.Summary, game.Phase);
        Assert.Empty(game.Asteroids);
        Press(game);
        Assert.Equal(GamePhase.Home, game.Phase);
        Assert.Equal(expected, game.Bank.Amounts);
    }

    [Fact]
    public void PauseMenuOnlyResumesAndFreezesTheRound()
    {
        var game = new PocketSpaceGame(Config(), 9);
        game.StartRound(countdown: false);
        Run(game, 40);
        game.Step(new InputState { Pause = true }, Dt); // Esc / P / Start
        Assert.True(game.Paused);
        Assert.Equal(["RESUME"], game.PauseMenu.Items); // no early exit from the pause menu
        var time = game.RoundTime;
        Run(game, 30);
        Assert.Equal(time, game.RoundTime); // frozen while paused
        Press(game);
        Assert.False(game.Paused);
        Assert.Equal(GamePhase.Playing, game.Phase);
    }

    [Fact]
    public void PauseResumesWithThePauseButtonAndExposesAnEntryPoint()
    {
        var game = new PocketSpaceGame(Config(), 2);
        game.StartRound(countdown: false);
        Run(game, 60);
        game.Pause(); // e.g. Android app backgrounded
        Assert.True(game.Paused);
        game.Pause(); // idempotent
        Run(game, 10);
        game.Step(new InputState { Pause = true }, Dt);
        Assert.False(game.Paused);

        // A tap on the touch pause button pauses too
        Run(game, 5, default);
        game.Step(new InputState { FieldTap = true, FieldTapPosition = new Vector2(game.PauseButton.X + 4, game.PauseButton.Y + 4) }, Dt);
        Assert.True(game.Paused);
        // Tap RESUME
        var resume = game.PauseMenu.ItemRect(0);
        Run(game, 20);
        game.Step(new InputState { Tap = true, TapPosition = new Vector2(resume.X + 5, resume.Y + 5) }, Dt);
        Assert.False(game.Paused);

        // Outside a round Pause() does nothing
        var title = new PocketSpaceGame(Config(), 2);
        title.Pause();
        Assert.False(title.Paused);
    }

    [Fact]
    public void ScreenFlowTitleHubCountdownRoundSummaryHub()
    {
        var game = new PocketSpaceGame(Config(), 4);
        Assert.Equal(GamePhase.Title, game.Phase);
        Press(game);
        Assert.Equal(GamePhase.Home, game.Phase);

        // Interact near the base opens the Workshop; Interact closes it
        game.Ship.Position = game.BasePosition + new Vector2(0, 30);
        Assert.Equal(HubTarget.Base, game.NearbyTarget);
        HubTests.Interact(game);
        Assert.True(game.WorkshopOpen);
        HubTests.Interact(game);
        Assert.False(game.WorkshopOpen);

        // Interact near the wormhole warps to a sector, then the countdown
        HubTests.LaunchFromWormhole(game);
        Assert.Equal(GamePhase.Countdown, game.Phase);
        // The first-zone controls hint holds the countdown until it's dismissed
        Assert.True(game.ControlsHintOpen);
        Run(game, 60);
        Assert.Equal(game.Config.Difficulty.CountdownSeconds, game.CountdownRemaining, 3);
        game.Step(new InputState { Confirm = true }, Dt);
        Assert.False(game.ControlsHintOpen);
        var start = game.Asteroids.Select(a => a.Position).ToList();
        Run(game, 60);
        Assert.Equal(start, game.Asteroids.Select(a => a.Position)); // field frozen during 3-2-1
        Assert.Equal(0f, game.RoundTime);
        Run(game, 2 * 60 + 5);
        Assert.Equal(GamePhase.Playing, game.Phase);
        game.Ship.Invulnerable = 0f;

        // Die (no god mode) -> death beat -> summary -> hub
        for (var i = 0; i < 60 * 600 && game.Phase == GamePhase.Playing; i++)
        {
            game.Step(default, Dt);
            if (game.LevelUpOpen)
                game.ChooseCard(0);
        }
        Assert.Equal(RoundOutcome.Died, game.LastResult!.Outcome);
        // The death beat, after the fatal hit's hit-stop
        Run(game, (int)((game.Config.Difficulty.DeathBeatSeconds + game.Config.Juice.HitStop.Max) * 60) + 3, default, god: false);
        Assert.Equal(GamePhase.Summary, game.Phase);
        // Tap anywhere continues
        Run(game, 20, default, god: false);
        game.Step(new InputState { Tap = true, TapPosition = new Vector2(10, 10) }, Dt);
        Assert.Equal(GamePhase.Home, game.Phase);
        HubTests.LaunchFromWormhole(game);
        Assert.Equal(GamePhase.Countdown, game.Phase);
        Assert.Equal(1, game.Bank.RoundsPlayed);
    }

    // ---------------------------------------------------------------- fresh state, no cross-round difficulty

    private static string Snapshot(PocketSpaceGame g)
    {
        var sb = new StringBuilder();
        var c = CultureInfo.InvariantCulture;
        sb.Append(c, $"{g.Phase} lives{g.Lives} lv{g.Level} xp{g.Xp}/{g.XpToNext} pend{g.PendingLevelUps} cards{g.LevelUpOpen} ");
        sb.Append(c, $"t{g.RoundTime:R} spd{g.SpeedMultiplier:R} threat{g.ThreatTarget:R}/{g.ThreatCurrent:R} shield{g.ShieldCharges} ");
        sb.Append(c, $"cargo[{string.Join(',', g.Cargo)}] broken{g.AsteroidsBroken} swarms{g.SwarmsSpawned}/{g.SwarmMarkers.Count} ");
        sb.Append(c, $"bullets{g.Bullets.Count} pickups{g.Pickups.Count} effects{g.Effects.Count} paused{g.Paused} ");
        sb.Append(c, $"stats{g.Stats.Damage:R},{g.Stats.MaxSpeed:R},{g.Stats.Magnet:R},{g.Stats.Shield} ");
        foreach (var w in g.Loadout.Weapons)
            sb.Append(c, $"W{w.Def.Id}{w.Level} ");
        foreach (var p in g.Loadout.Passives)
            sb.Append(c, $"P{p.Def.Id}{p.Level} ");
        var s = g.Ship;
        sb.Append(c, $"ship{s.Position}{s.Velocity}{s.Angle:R}{s.Alive}{s.Invulnerable:R} ");
        foreach (var a in g.Asteroids)
            sb.Append(c, $"[{a.Type.Id} {a.Size} {a.Position} {a.BaseVelocity} {a.Hp:R}]");
        return sb.ToString();
    }

    [Theory]
    [InlineData("calm")]
    [InlineData("standard")]
    [InlineData("hard")]
    public void RoundOneAndRoundFiftyStartIdentically(string sector)
    {
        var fresh = new PocketSpaceGame(Config(), 1);
        fresh.StartRound(seed: 77, countdown: false, sector: sector);
        var round1 = Snapshot(fresh);

        // Fifty messy rounds on every sector: levels, cards, passives, cargo, swarms, deaths and early returns
        var veteran = new PocketSpaceGame(Config(), 2);
        var pilot = new DemoPilot();
        var sectors = veteran.Config.Difficulty.Wormholes.Select(w => w.Id).ToArray();
        for (var round = 0; round < 49; round++)
        {
            veteran.StartRound(countdown: false, sector: sectors[round % sectors.Length]);
            veteran.AddXp(50 + round * 7);
            for (var i = 0; i < 60 * (round % 5 == 0 ? 100 : 4) && veteran.Phase == GamePhase.Playing; i++)
            {
                if (round % 3 != 0)
                    veteran.Ship.Invulnerable = 1e6f;
                veteran.Step(pilot.Read(veteran), Dt);
                if (veteran.LevelUpOpen)
                    veteran.ChooseCard(round % 3);
            }
            veteran.Cargo[0] += 5;
            veteran.ReturnEarly();
            Run(veteran, 200, default, god: false);
            Assert.Equal(GamePhase.Summary, veteran.Phase);
        }
        Assert.True(veteran.Bank.RoundsPlayed == 49 && veteran.Bank.Amounts[0] > 0);

        veteran.StartRound(seed: 77, countdown: false, sector: sector);
        Assert.Equal(round1, Snapshot(veteran));

        // Hidden state (spawn timers, swarm index, shield timers) must match too: play both on
        for (var i = 0; i < 60 * 100; i++)
        {
            foreach (var g in new[] { fresh, veteran })
            {
                g.Ship.Invulnerable = 1e6f;
                g.Step(new InputState { Fire = i % 90 < 70, Turn = MathF.Sin(i * 0.01f), Thrust = i % 200 < 30 ? 1f : 0f }, Dt);
                if (g.LevelUpOpen)
                    g.ChooseCard(1);
            }
            if (i % 600 == 0)
                Assert.Equal(Snapshot(fresh), Snapshot(veteran));
        }
        Assert.Equal(Snapshot(fresh), Snapshot(veteran));
    }

    [Fact]
    public void NewRoundHasNoLeftoversFromThePreviousOne()
    {
        var game = new PocketSpaceGame(Config(), 8);
        game.StartRound(countdown: false);
        Run(game, 60 * 95, new InputState { Fire = true }); // past the first swarm
        game.AddXp(500);
        while (game.LevelUpOpen)
            game.ChooseCard(0);
        Assert.True(game.Level > 5 && game.Loadout.Weapons.Count + game.Loadout.Passives.Count > 2);
        var oldRocks = game.Asteroids.ToHashSet();
        game.Pause();
        game.ReturnEarly();
        Run(game, 120);

        game.StartRound();
        Assert.Equal(GamePhase.Countdown, game.Phase);
        Assert.Equal(1, game.Level);
        Assert.Equal(0, game.Xp);
        Assert.Equal(0f, game.RoundTime);
        Assert.Equal(game.Config.Ship.Lives, game.Lives);
        Assert.Equal(new[] { game.Config.LevelUp.StartingWeapon }, game.Loadout.Weapons.Select(w => w.Def.Id));
        Assert.Equal(1, game.Loadout.Weapons[0].Level);
        Assert.Empty(game.Loadout.Passives);
        Assert.Empty(game.Pickups);
        Assert.Empty(game.Bullets);
        Assert.Empty(game.Effects);
        Assert.All(game.Cargo, c => Assert.Equal(0, c));
        Assert.Equal(0, game.SwarmsSpawned);
        Assert.Equal(0, game.AsteroidsBroken);
        Assert.DoesNotContain(game.Asteroids, oldRocks.Contains);
        Assert.Equal(game.Config.Difficulty.SpeedStartMul, game.SpeedMultiplier);
        Assert.Equal(game.Config.Difficulty.BudgetBase, game.ThreatTarget);
        Assert.False(game.Paused || game.LevelUpOpen);
    }

    // ---------------------------------------------------------------- within-round escalation

    private sealed class Window
    {
        public readonly Dictionary<string, int> Types = new();
        public double SpeedRatio;
        public int Spawned;
        public double Count;
        public int Samples;
        public float Threat;

        public double Share(string id) => Types.GetValueOrDefault(id) / (double)Math.Max(1, Spawned);
    }

    [Fact]
    public void LateRoundHasMoreFasterRicherRocksThanEarly()
    {
        var early = new Window();
        var late = new Window();
        foreach (var seed in new[] { 3, 13, 23, 33, 43 })
        {
            var config = Config();
            foreach (var m in config.Weapons.Mods)
                m.Weight = 0f; // measure the director, not how mods change what gets broken
            var game = new PocketSpaceGame(config, seed);
            var pilot = new DemoPilot();
            game.StartRound(countdown: false);
            var seen = game.Asteroids.ToHashSet();
            while (game.RoundTime < game.RoundDuration - 15)
            {
                game.Ship.Invulnerable = 1e6f;
                game.Step(pilot.Read(game), Dt);
                if (game.LevelUpOpen)
                    game.ChooseCard(0);
                var t = game.RoundTime;
                var window = t is >= 10f and < 50f ? early : t >= game.RoundDuration - 60 ? late : null;
                foreach (var a in game.Asteroids)
                {
                    if (!seen.Add(a) || window == null)
                        continue;
                    window.Spawned++;
                    window.Types[a.Type.Id] = window.Types.GetValueOrDefault(a.Type.Id) + 1;
                    var size = game.Config.Asteroids.Sizes.Get(a.Size);
                    window.SpeedRatio += a.BaseVelocity.Length() / (size.SpeedMax * a.Type.SpeedMul);
                }
                if (window != null)
                {
                    window.Count += game.Asteroids.Count;
                    window.Samples++;
                    window.Threat = game.ThreatTarget;
                }
            }
        }

        Assert.True(early.Spawned > 100 && late.Spawned > 100, $"{early.Spawned} / {late.Spawned}");
        // Spawn counts: a bigger budget and more rocks on screen
        Assert.True(late.Threat > early.Threat + 10f);
        Assert.True(late.Count / late.Samples > early.Count / early.Samples * 1.3);
        // Speed: 0.5x -> 1.0x ramp
        Assert.True(late.SpeedRatio / late.Spawned > early.SpeedRatio / early.Spawned * 1.3);
        // Type mix: Iron's share falls; gated types only appear after their gates
        // (0.08: the pilot's kills feed this too; the +10% turn speed tune and level-4 branches moved it from ~0.16 to ~0.1)
        Assert.True(late.Share("iron") < early.Share("iron") - 0.08, $"{early.Share("iron")} -> {late.Share("iron")}");
        foreach (var gated in new[] { "dense", "crystal", "volatile" })
        {
            Assert.Equal(0, early.Types.GetValueOrDefault(gated));
            Assert.True(late.Types.GetValueOrDefault(gated) > 0, gated);
        }
        var rich = new[] { "silver", "gold", "crystal" };
        Assert.True(rich.Sum(late.Share) > rich.Sum(early.Share));
    }

    [Fact]
    public void TypeWeightsFollowTheGatesAndRarityShift()
    {
        var game = new PocketSpaceGame(Config(), 1);
        game.StartRound(countdown: false);
        AsteroidTypeDef Type(string id) => game.Config.Asteroids.Types.Find(t => t.Id == id)!;
        Assert.Equal(0f, game.TypeWeight(Type("dense")));
        Assert.Equal(0f, game.TypeWeight(Type("crystal")));
        Assert.Equal(0f, game.TypeWeight(Type("volatile")));
        Assert.Equal(14f, game.TypeWeight(Type("silver")));
        Run(game, 60 * 181);
        Assert.True(game.TypeWeight(Type("dense")) > 0f);
        Assert.True(game.TypeWeight(Type("crystal")) > 0f);
        Assert.True(game.TypeWeight(Type("volatile")) > 0f);
        Assert.Equal(100f, game.TypeWeight(Type("iron")));
        Assert.True(game.TypeWeight(Type("silver")) > 14f * 1.5f);
    }

    // ---------------------------------------------------------------- new asteroid types

    private static Asteroid Rock(PocketSpaceGame game, string type, AsteroidSize size, Vector2 position, float hp)
    {
        var radius = game.Config.Asteroids.Sizes.Get(size).Radius;
        return new Asteroid
        {
            Type = game.Config.Asteroids.Types.Find(t => t.Id == type)!,
            Size = size,
            Position = position,
            Radius = radius,
            Hp = hp,
            Shape = [new Vector2(radius, 0), new Vector2(0, radius), new Vector2(-radius, 0)],
        };
    }

    private static PocketSpaceGame Arena(int seed = 6)
    {
        var config = Config();
        config.Difficulty.BudgetBase = 0f; // no director spawns
        config.Difficulty.BudgetPerMinute = 0f;
        config.Difficulty.BudgetPerLevel = 0f;
        var game = new PocketSpaceGame(config, seed);
        game.StartRound(countdown: false);
        game.Step(default, Dt); // release the launch fire latch
        game.Asteroids.Clear();
        return game;
    }

    [Fact]
    public void CrystalBreaksIntoAnEvenBurstOfThree()
    {
        var game = Arena();
        var crystal = Rock(game, "crystal", AsteroidSize.Large, game.Ship.Position + new Vector2(15, 0), 0.01f);
        game.Asteroids.Add(crystal);
        game.Loadout.Weapons.Clear();
        game.Loadout.Weapons.Add(new WeaponInstance(game.Config.FindWeapon("nova")!, 1));
        game.Step(new InputState { Fire = true }, Dt);
        var children = game.Asteroids.Where(a => a.Type.Id == "crystal" && a.Size == AsteroidSize.Medium).ToList();
        Assert.Equal(3, children.Count);
        var angles = children.Select(a => MathF.Atan2(a.BaseVelocity.Y, a.BaseVelocity.X)).Order().ToList();
        Assert.Equal(MathF.Tau / 3f, angles[1] - angles[0], 2);
        Assert.Equal(MathF.Tau / 3f, angles[2] - angles[1], 2);
    }

    [Fact]
    public void CrystalSplitsThreeWaysAndDenseArmourChipsDamage()
    {
        var types = Config().Asteroids.Types;
        var crystal = types.Find(t => t.Id == "crystal")!;
        Assert.Equal(3, crystal.Splits);
        Assert.True(crystal.SplitBurst > 1f);

        var game = Arena();
        var dense = Rock(game, "dense", AsteroidSize.Large, game.Ship.Position + new Vector2(0, -30), 20f);
        var iron = Rock(game, "iron", AsteroidSize.Large, game.Ship.Position + new Vector2(0, -30), 20f);
        foreach (var target in new[] { dense, iron })
        {
            game.Asteroids.Clear();
            game.Asteroids.Add(target);
            game.Ship.Angle = 0f;
            for (var i = 0; i < 60; i++)
            {
                target.Position = game.Ship.Position + new Vector2(0, -30);
                target.BaseVelocity = Vector2.Zero;
                game.Ship.Invulnerable = 1e6f;
                game.Step(new InputState { Fire = true }, Dt);
            }
        }
        var denseLoss = 20f - dense.Hp;
        var ironLoss = 20f - iron.Hp;
        Assert.True(denseLoss > 0f, "dense took no damage");
        Assert.True(denseLoss < ironLoss * 0.5f, $"dense {denseLoss} vs iron {ironLoss}");
    }

    [Fact]
    public void VolatileExplodesHurtingTheShipAndChippingAndChainingRocks()
    {
        var game = Arena();
        var ship = game.Ship.Position;
        var shieldless = game.Lives;
        game.Ship.Invulnerable = 0f;
        var volatileRock = Rock(game, "volatile", AsteroidSize.Large, ship + new Vector2(25, 0), 0.5f);
        var chained = Rock(game, "volatile", AsteroidSize.Small, ship + new Vector2(50, 0), 0.5f);
        var bystander = Rock(game, "iron", AsteroidSize.Large, ship + new Vector2(25, 30), 50f);
        game.Asteroids.AddRange([volatileRock, chained, bystander]);
        var explosions = 0;
        game.Event += (e, _) =>
        {
            if (e == GameEvent.Explosion)
                explosions++;
        };
        // Chain Arc L1 strikes the nearest rock: the large volatile
        game.Loadout.Weapons.Clear();
        game.Loadout.Weapons.Add(new WeaponInstance(game.Config.FindWeapon("chain")!, 1));
        for (var i = 0; i < 30 && explosions == 0; i++)
        {
            foreach (var a in game.Asteroids)
                a.BaseVelocity = Vector2.Zero;
            game.Step(new InputState { Fire = true }, Dt);
        }
        Assert.True(explosions >= 2, $"{explosions} explosions"); // the blast chained into the second volatile
        Assert.True(bystander.Hp < 50f); // chipped
        Assert.Equal(shieldless - 1, game.Lives); // the blast destroyed the ship
        Assert.False(game.Ship.Alive);
    }

    [Fact]
    public void HomingBehaviourSteersTowardTheShip()
    {
        // The shipped data moves every type straight; the homing code stays available to the data
        var game = Arena();
        game.Config.Asteroids.Types.Find(t => t.Id == "silver")!.Behaviour = new BehaviourDef { Kind = "homing", TurnRate = 0.35f };
        game.Config.Resolve();
        var silver = Rock(game, "silver", AsteroidSize.Medium, game.Ship.Position + new Vector2(-100, 0), 50f);
        silver.BaseVelocity = new Vector2(0, -40); // moving perpendicular to the ship
        game.Asteroids.Add(silver);
        Run(game, 120);
        // Turned from straight up toward the ship on its right (0.35 rad/s for 2 s ~ 0.7 rad)
        Assert.True(silver.BaseVelocity.X > 15f, $"{silver.BaseVelocity}");
        Assert.Equal(40f, silver.BaseVelocity.Length(), 2); // steers, doesn't accelerate
    }
}
