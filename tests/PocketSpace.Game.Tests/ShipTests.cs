using System.Numerics;
using System.Reflection;

namespace PocketSpace.Game.Tests;

/// <summary>Ships (ships.json): per-ship tuning, unlocking by winning HIGH RISK, the Workshop picker, saves and snapshots.</summary>
public sealed class ShipTests
{
    private const float Dt = 1 / 60f;

    private static GameConfig Config() => GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));

    private static void EndRound(PocketSpaceGame game, RoundOutcome outcome) =>
        typeof(PocketSpaceGame).GetMethod("EndRound", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, [outcome]);

    private static void SetCracked(PocketSpaceGame game, int count) =>
        typeof(PocketSpaceGame).GetProperty(nameof(PocketSpaceGame.MotherlodesCrackedThisRound))!.SetValue(game, count);

    private static void ToHub(PocketSpaceGame game)
    {
        for (var i = 0; i < 30 && game.Phase is GamePhase.Title or GamePhase.Summary; i++)
        {
            game.Step(default, Dt);
            game.Step(new InputState { Fire = true }, Dt);
        }
        if (game.Phase == GamePhase.RoundEnd)
        {
            for (var i = 0; i < 60 * 5 && game.Phase == GamePhase.RoundEnd; i++)
                game.Step(default, Dt);
            ToHub(game);
        }
        Assert.Equal(GamePhase.Home, game.Phase);
    }

    /// <summary>Plays a round in <paramref name="sector"/> to its end: a win cracks the Motherlode first.</summary>
    private static RoundResult PlayRound(PocketSpaceGame game, string sector = "hard", bool crack = true, RoundOutcome outcome = RoundOutcome.Survived)
    {
        game.StartRound(countdown: false, sector: sector);
        if (crack)
            SetCracked(game, 1);
        EndRound(game, outcome);
        ToHub(game);
        return game.LastResult!;
    }

    // ---------------------------------------------------------------- data

    [Fact]
    public void TheRosterIsThePocketThenTheNewShipsInUnlockOrder()
    {
        var config = Config();
        Assert.Equal(["pocket", "hauler", "interceptor", "carrier", "destroyer", "swordfish", "turret"], config.Ships.Ships.Select(s => s.Id));
        // The Pocket is the main data files, untouched
        var pocket = config.Ships.Ships[0];
        Assert.Same(config, pocket.View);
        Assert.Same(config.Ship, pocket.Handling);
        Assert.Equal("blaster", config.LevelUp.StartingWeapon);
        Assert.DoesNotContain(config.Weapons.Weapons, w => w.Id is "breaker" or "needler" or "escort");
        Assert.DoesNotContain(config.Passives.Passives, p => p.Id is "plating" or "targeting" or "dronebay");
    }

    [Theory]
    [InlineData("hauler", "breaker", "blaster", "engine")]
    [InlineData("interceptor", "needler", "beam", "magnet")]
    [InlineData("carrier", "escort", "spread", "servos")]
    [InlineData("destroyer", "battery", "beam", "engine")]
    [InlineData("swordfish", "harpoon", "beam", "shield")]
    [InlineData("turret", "autocannon", "spread", "magnet")]
    public void EachShipHasItsOwnStarterPoolsAndTree(string id, string starter, string missingWeapon, string missingPassive)
    {
        var config = Config();
        var view = config.FindShip(id).View;
        Assert.Equal(starter, view.LevelUp.StartingWeapon);
        Assert.NotNull(view.FindWeapon(starter));
        Assert.Null(view.FindWeapon(missingWeapon));
        Assert.Null(view.FindPassive(missingPassive));
        Assert.NotSame(config.Upgrades, view.Upgrades);
        Assert.NotEmpty(view.Upgrades.Upgrades);
        Assert.DoesNotContain(view.Upgrades.Upgrades, u => config.Upgrades.Find(u.Id) != null);
        // Level-up cards only ever offer the ship's own pools
        var game = new PocketSpaceGame(config, 2);
        game.Bank.ShipsUnlocked = 7;
        Assert.True(game.SelectShip(id));
        game.StartRound(countdown: false, sector: "standard");
        var weapons = view.Weapons.Weapons.Select(w => w.Id).ToHashSet();
        var passives = view.Passives.Passives.Select(p => p.Id).ToHashSet();
        for (var i = 0; i < 40; i++)
            foreach (var (card, _) in CardRoller.Pool(game.Loadout, game.Config))
                Assert.True(
                    card.Kind is CardKind.NewMod or CardKind.ModUpgrade
                    || (card.Kind is CardKind.NewPassive or CardKind.PassiveUpgrade ? passives : weapons).Contains(card.Id),
                    $"{id} offered {card.Kind} {card.Id}");
    }

    [Fact]
    public void ShipsLookAndFlyDifferently()
    {
        var ships = Config().Ships.Ships;
        var pocket = ships[0].Handling;
        var hauler = ships[1].Handling;
        var interceptor = ships[2].Handling;
        var carrier = ships[3].Handling;
        Assert.True(hauler.MaxSpeed < pocket.MaxSpeed && hauler.TurnSpeed < pocket.TurnSpeed && hauler.Radius > pocket.Radius);
        Assert.Equal(0, hauler.Armor);
        Assert.True(interceptor.MaxSpeed > pocket.MaxSpeed && interceptor.TurnSpeed > pocket.TurnSpeed && interceptor.Radius < pocket.Radius);
        Assert.True(interceptor.ReplacementIron < hauler.ReplacementIron);
        Assert.Equal(0, carrier.Shield);
        Assert.True(carrier.TurnSpeed < pocket.TurnSpeed);
        // Every outline and colour differs; unspecified handling comes from ship.json
        Assert.Equal(ships.Count, ships.Select(s => s.Handling.Color).Distinct().Count());
        for (var i = 0; i < ships.Count; i++)
            for (var j = i + 1; j < ships.Count; j++)
                Assert.False(ships[i].Handling.Segments.SequenceEqual(ships[j].Handling.Segments), $"{ships[i].Id} and {ships[j].Id} share an outline");
        Assert.Equal(2, hauler.CargoMultiplier);
        Assert.Equal(2, carrier.Nozzles.Length);
    }

    [Theory]
    [InlineData("hauler", "nova", "plating", "quake")]
    [InlineData("hauler", "breaker", "yield", "orecrusher")]
    [InlineData("hauler", "beam", "hooks", "miningbeam")]
    [InlineData("interceptor", "spread", "targeting", "flakstorm")]
    [InlineData("hauler", "spread", "damper", "flakcannon")]
    [InlineData("swordfish", "spread", "damper", "flakcannon")]
    [InlineData("interceptor", "needler", "servos", "raildriver")]
    [InlineData("interceptor", "chain", "engine", "stormcoil")]
    [InlineData("carrier", "escort", "dronebay", "carrierwing")]
    [InlineData("carrier", "nova", "shield", "supernova")]
    [InlineData("destroyer", "battery", "heavy", "dreadnought")]
    [InlineData("destroyer", "spread", "firecontrol", "broadside")]
    [InlineData("swordfish", "harpoon", "engine", "trident")]
    [InlineData("turret", "autocannon", "overcharge", "citadel")]
    [InlineData("turret", "beam", "servos", "lighthouse")]
    public void ThemedEvolutionsAreOfferedAndReplaceTheWeapon(string ship, string weapon, string passive, string result)
    {
        var config = Config().FindShip(ship).View;
        var loadout = new Loadout();
        loadout.Permanent.Add((config.Hold.Find("holdLab")!, 1));
        loadout.Reset(config);
        var def = config.FindWeapon(weapon)!;
        loadout.Weapons.RemoveAll(w => w.Def.Id == weapon);
        loadout.Weapons.Add(new WeaponInstance(def, def.MaxLevel, def.HasBranches ? 0 : -1));
        var support = config.FindPassive(passive)!;
        loadout.Passives.Add(new PassiveInstance(support, support.MaxLevel));
        var evolution = CardRoller.Pool(loadout, config).Single(p => p.Card.Kind == CardKind.Evolution && p.Card.Id == weapon).Card;
        CardRoller.Apply(evolution, loadout, config);
        Assert.Null(loadout.Weapon(weapon));
        Assert.NotNull(loadout.Weapon(result));
    }

    [Fact]
    public void ASharedWeaponLosesAnEvolutionWhoseRequiredPassiveTheShipLacks()
    {
        // The Pocket's Gatling needs Overcharge, which the Hauler doesn't have; its Nova goes to the Quake instead
        var hauler = Config().FindShip("hauler").View;
        Assert.Null(hauler.FindPassive("overcharge"));
        Assert.Equal("quake", hauler.FindWeapon("nova")!.Evolution!.Result);
        Assert.Equal("supernova", Config().FindWeapon("nova")!.Evolution!.Result); // the Pocket's own is unchanged
        Assert.Null(hauler.FindWeapon("gatling"));
    }

    [Fact]
    public void BadShipDataIsRefusedAtLoad()
    {
        string? Read(string name, string ship) =>
            name switch
            {
                "ships.json" => """{ "ships": [ { "id": "pocket" }, { "id": "x", "file": "x.json" } ] }""",
                "x.json" => ship,
                _ => File.Exists(Path.Combine(AppContext.BaseDirectory, "data", name))
                    ? File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", name))
                    : null,
            };
        Assert.Throws<InvalidDataException>(() => GameConfig.Load(n => Read(n, """{ "startingWeapon": "nope" }""")));
        Assert.Throws<InvalidDataException>(() => GameConfig.Load(n => Read(n, """{ "shared": { "weapons": ["nope"] } }""")));
        Assert.Throws<InvalidDataException>(() => GameConfig.Load(n => Read(n, """{ "shared": { "weapons": ["blaster"] }, "weapons": [ { "id": "blaster", "levels": [ {} ] } ] }""")));
        Assert.Throws<InvalidDataException>(() => GameConfig.Load(n => Read(n, """{ "shared": { "weapons": ["blaster"] }, "evolutions": { "blaster": { "requiresPassive": "heavy", "result": "gatling" } } }""")));
        Assert.Throws<InvalidDataException>(() => GameConfig.Load(n => Read(n, """{ "shared": { "weapons": ["blaster"] }, "upgrades": { "upgrades": [ { "id": "spareParts", "branch": "a", "maxLevel": 1 } ] } }""")));
        // A minimal valid ship: ship.json handling, the Pocket's tree
        var ok = GameConfig.Load(n => Read(n, """{ "name": "X", "ship": { "maxSpeed": 99 }, "shared": { "weapons": ["blaster"] } }"""));
        Assert.Equal(99, ok.FindShip("x").Handling.MaxSpeed);
        Assert.Same(ok.Upgrades, ok.FindShip("x").View.Upgrades);
    }

    // ---------------------------------------------------------------- unlocking

    [Fact]
    public void WinningHighRiskWithTheNewestShipUnlocksTheNextOneAtATime()
    {
        var game = new PocketSpaceGame(Config(), 4);
        ToHub(game);
        Assert.Equal(1, game.ShipsUnlocked);
        Assert.False(game.SelectShip("hauler"));

        // Not a win: fleeing, dying, another sector, or no Motherlode cracked
        Assert.Null(PlayRound(game, outcome: RoundOutcome.ReturnedEarly).UnlockedShip);
        Assert.Null(PlayRound(game, sector: "standard").UnlockedShip);
        Assert.Null(PlayRound(game, crack: false).UnlockedShip);
        Assert.Equal(1, game.ShipsUnlocked);

        // A win with the Pocket unlocks the Hauler
        var win = PlayRound(game);
        Assert.True(PocketSpaceGame.IsWin(win));
        Assert.Equal("hauler", win.UnlockedShip!.Id);
        Assert.Equal(2, game.ShipsUnlocked);

        // Winning again with the Pocket unlocks nothing more: the newest ship has to win
        Assert.Null(PlayRound(game).UnlockedShip);
        Assert.Equal(2, game.ShipsUnlocked);
        Assert.Equal(2, game.Bank.WinsByShip["pocket"]);

        Assert.True(game.SelectShip("hauler"));
        Assert.Equal("interceptor", PlayRound(game).UnlockedShip!.Id);
        Assert.True(game.SelectShip("interceptor"));
        Assert.Equal("carrier", PlayRound(game).UnlockedShip!.Id);
        Assert.True(game.SelectShip("carrier"));
        Assert.Equal("destroyer", PlayRound(game).UnlockedShip!.Id);
        Assert.True(game.SelectShip("destroyer"));
        Assert.Equal("swordfish", PlayRound(game).UnlockedShip!.Id);
        Assert.True(game.SelectShip("swordfish"));
        Assert.Equal("turret", PlayRound(game).UnlockedShip!.Id);
        Assert.True(game.SelectShip("turret"));
        Assert.Null(PlayRound(game).UnlockedShip); // every ship unlocked
        Assert.Equal(7, game.ShipsUnlocked);
    }

    [Fact]
    public void CrackingTheCrownAndLastingToTheEndUnlocks()
    {
        var game = new PocketSpaceGame(Config(), 3);
        game.RoundStartTime = 600 + game.Config.Boss.SpawnTime - 0.001f;
        game.StartRound(countdown: false, sector: "hard");
        game.Ship.Invulnerable = 1e6f;
        game.Step(default, Dt);
        var boss = game.Boss!;
        var damage = typeof(PocketSpaceGame).GetMethod("DamageAsteroid", BindingFlags.NonPublic | BindingFlags.Instance)!;
        for (var i = 0; i < boss.ExposeAfter; i++)
            damage.Invoke(game, [boss.Segments[0], 1000f, Vector2.Zero, boss.Segments[0].Position, "test"]);
        damage.Invoke(game, [boss.Core, 1e6f, Vector2.Zero, boss.Core.Position, "test"]);
        Assert.Null(game.Boss);
        // Run the clock out
        var pilot = new DemoPilot();
        for (var i = 0; i < 60 * 120 && game.Phase == GamePhase.Playing; i++)
        {
            game.Ship.Invulnerable = 1e6f;
            game.Step(pilot.Read(game), Dt);
        }
        Assert.Equal(RoundOutcome.Survived, game.LastResult!.Outcome);
        Assert.Equal("hauler", game.LastResult.UnlockedShip!.Id);
    }

    // ---------------------------------------------------------------- flying them

    [Fact]
    public void SwitchingShipChangesTheHubLoadoutHandlingAndTree()
    {
        var game = new PocketSpaceGame(Config(), 5);
        game.Bank.ShipsUnlocked = 7;
        ToHub(game);
        Assert.Equal("blaster", game.Loadout.Weapons.Single().Def.Id);
        Assert.True(game.SelectShip("carrier"));
        Assert.Equal("carrier", game.CurrentShip.Id);
        Assert.Equal("carrier", game.Bank.SelectedShip);
        Assert.Equal("escort", game.Loadout.Weapons.Single().Def.Id);
        Assert.Equal(game.Config.Ship.TurnSpeed, game.Stats.TurnSpeed);
        Assert.Equal(3.0f, game.Stats.TurnSpeed);
        Assert.NotNull(game.Config.Upgrades.Find("cvLaunchBay"));
        Assert.Equal(game.Config.Ship.Segments, game.ShipSegments.ToArray());

        // Round start: the ship's hull and built-in shield
        game.StartRound(countdown: false, sector: "standard");
        Assert.Equal(game.Stats.Hull, game.HullHp);
        Assert.Equal(0, game.ShieldCharges);
        Assert.False(game.SelectShip("pocket"), "no switching mid-round");
    }

    [Fact]
    public void ArmourTakesOneHitThenTheRoundEnds()
    {
        var game = new PocketSpaceGame(Config(), 6);
        game.Bank.ShipsUnlocked = 2;
        Assert.True(game.SelectShip("hauler"));
        game.Upgrades["hlPlates"] = 1;
        game.StartRound(countdown: false, sector: "calm");
        game.Asteroids.Clear();
        var hull = game.HullHp;
        Assert.Equal(1, game.ArmorPlates);
        var hit = typeof(PocketSpaceGame).GetMethod("HitShip", BindingFlags.NonPublic | BindingFlags.Instance)!;
        game.Ship.Invulnerable = 0f;
        hit.Invoke(game, ["test"]);
        Assert.Equal(hull, game.HullHp);
        Assert.Equal(0, game.ArmorPlates);
        Assert.True(game.Ship.Alive && game.Ship.Invulnerable > 0f);
        game.Ship.Invulnerable = 0f;
        hit.Invoke(game, ["test"]);
        Assert.Equal(RoundOutcome.Died, game.LastResult!.Outcome);
        Assert.False(game.Ship.Alive);
        Assert.Equal(GamePhase.RoundEnd, game.Phase);
        Assert.True(game.NeedsReplacement(game.CurrentShip));
    }

    [Fact]
    public void DroneBayAddsADroneToEveryDroneWeapon()
    {
        var game = new PocketSpaceGame(Config(), 7);
        game.Bank.ShipsUnlocked = 7;
        Assert.True(game.SelectShip("carrier"));
        game.StartRound(countdown: false, sector: "calm");
        game.Step(default, Dt);
        var escort = game.Loadout.Weapons.Single();
        Assert.Equal(2, escort.DroneCount);
        var card = CardRoller.Pool(game.Loadout, game.Config).First(p => p.Card.Id == "dronebay").Card;
        CardRoller.Apply(card, game.Loadout, game.Config);
        typeof(PocketSpaceGame).GetMethod("RebuildStats", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, null);
        game.Step(default, Dt);
        Assert.Equal(3, escort.DroneCount);
    }

    // ---------------------------------------------------------------- the Destroyer

    private static PocketSpaceGame Destroyer(ControlScheme controls = ControlScheme.Classic)
    {
        var game = new PocketSpaceGame(Config(), 12);
        game.Settings.Controls = controls;
        game.Bank.ShipsUnlocked = 7;
        Assert.True(game.SelectShip("destroyer"));
        game.StartRound(countdown: false, sector: "calm");
        game.Step(default, Dt);
        game.Asteroids.Clear();
        game.Ship.Invulnerable = 1e6f;
        return game;
    }

    [Fact]
    public void TheDestroyersTurnBuildsUpAndKeepsSwingingAfterTheStickIsLetGo()
    {
        var game = Destroyer();
        var cfg = game.Config.Ship;
        Assert.True(cfg.TurnAccel > 0f);
        game.Step(new InputState { Turn = 1f }, Dt);
        Assert.InRange(game.Ship.Spin, 0f, cfg.TurnAccel * Dt * 1.01f); // a fraction of its full rate after one step
        for (var i = 0; i < 120; i++)
            game.Step(new InputState { Turn = 1f }, Dt);
        Assert.Equal(game.Stats.TurnSpeed, game.Ship.Spin, 3);
        var released = game.Ship.Angle;
        game.Step(default, Dt);
        game.Step(default, Dt);
        Assert.True(game.Ship.Angle > released + 0.05f, "still swinging after release");
        for (var i = 0; i < 120; i++)
            game.Step(default, Dt);
        Assert.Equal(0f, game.Ship.Spin);

        // The Pocket turns at once and stops at once
        var pocket = new PocketSpaceGame(Config(), 12);
        pocket.StartRound(countdown: false, sector: "calm");
        pocket.Step(default, Dt);
        var before = pocket.Ship.Angle;
        pocket.Step(new InputState { Turn = 1f }, Dt);
        Assert.Equal(before + pocket.Stats.TurnSpeed * Dt, pocket.Ship.Angle, 4);
        var after = pocket.Ship.Angle;
        pocket.Step(default, Dt);
        Assert.Equal(after, pocket.Ship.Angle);
    }

    [Fact]
    public void DirectionalControlsBringTheDestroyerToRestOnTheAskedHeading()
    {
        var game = Destroyer(ControlScheme.Directional);
        var target = MathF.PI / 2f; // right
        for (var i = 0; i < 60 * 4; i++)
            game.Step(new InputState { Move = ShipSteering.Direction(target, 0.3f) }, Dt);
        Assert.Equal(target, game.Ship.Angle, 1);
        Assert.InRange(MathF.Abs(game.Ship.Spin), 0f, 0.2f);
    }

    [Fact]
    public void TheBatteryFiresFromTheBowAndTheStern()
    {
        var game = Destroyer();
        game.Bullets.Clear();
        game.Step(new InputState { Fire = true }, Dt);
        var shots = game.Bullets.Where(b => b.Source?.Def.Id == "battery").ToList();
        Assert.Equal(2, shots.Count);
        var forward = game.Ship.Forward;
        Assert.Contains(shots, b => Vector2.Dot(b.Velocity - game.Ship.Velocity, forward) > 0f && Vector2.Dot(b.Position - game.Ship.Position, forward) > 10f);
        Assert.Contains(shots, b => Vector2.Dot(b.Velocity - game.Ship.Velocity, forward) < 0f && Vector2.Dot(b.Position - game.Ship.Position, forward) < -10f);
    }

    [Fact]
    public void TheDestroyersLongHullIsHitAtItsEnds()
    {
        var game = Destroyer();
        game.Ship.Angle = 0f;
        var stern = game.Ship.Position + new Vector2(0, 11f);
        Assert.True(game.ShipTouches(stern, 2f), "the stern is part of the hull");
        Assert.False(game.ShipTouches(game.Ship.Position + new Vector2(9f, 0f), 2f), "the long hull is narrow");
        // Turned side-on, the same spot clears it
        game.Ship.Angle = MathF.PI / 2f;
        Assert.False(game.ShipTouches(stern, 2f));
    }

    // ---------------------------------------------------------------- the Swordfish and the Turret

    private static PocketSpaceGame Flying(string ship)
    {
        var game = new PocketSpaceGame(Config(), 12);
        game.Bank.ShipsUnlocked = 7;
        Assert.True(game.SelectShip(ship));
        game.StartRound(countdown: false, sector: "calm");
        game.Step(default, Dt);
        game.Asteroids.Clear();
        game.Ship.Invulnerable = 0f;
        return game;
    }

    private static Asteroid Rock(PocketSpaceGame game, Vector2 at, float hp, float radius = 6f)
    {
        var rock = new Asteroid
        {
            Type = game.Config.Asteroids.Types[0],
            Size = AsteroidSize.Medium,
            Position = at,
            Radius = radius,
            Hp = hp,
            Shape = [new Vector2(radius, 0), new Vector2(0, radius), new Vector2(-radius, 0)],
        };
        game.Asteroids.Add(rock);
        return rock;
    }

    [Fact]
    public void TheSwordfishNeverStopsMoving()
    {
        var game = Flying("swordfish");
        game.Ship.Invulnerable = 1e6f;
        game.Ship.Velocity = Vector2.Zero;
        for (var i = 0; i < 60 * 5; i++)
            game.Step(default, Dt);
        var min = game.Config.Ship.MinSpeed;
        Assert.InRange(game.Ship.Velocity.Length(), min - 0.5f, min + 0.5f);
        Assert.True(Vector2.Dot(Vector2.Normalize(game.Ship.Velocity), game.Ship.Forward) > 0.99f, "along its heading");
        // The Pocket coasts to a stop
        var pocket = Flying("pocket");
        pocket.Ship.Invulnerable = 1e6f;
        for (var i = 0; i < 60 * 5; i++)
            pocket.Step(default, Dt);
        Assert.True(pocket.Ship.Velocity.Length() < 1f);
    }

    [Fact]
    public void TheSwordfishSlicesThroughRocksHeadOnButNotSideOn()
    {
        var game = Flying("swordfish");
        var hull = game.HullHp;
        game.Ship.Angle = 0f;
        var ahead = Rock(game, game.Ship.Position + new Vector2(0, -20f), hp: 5f);
        game.Step(default, Dt);
        Assert.DoesNotContain(ahead, game.Asteroids);
        Assert.Equal(hull, game.HullHp);
        Assert.Equal(0, game.ArmorPlates);
        Assert.True(game.Ship.Alive);

        // A rock tougher than the ram: the ship is hit
        var tough = Flying("swordfish");
        tough.Ship.Angle = 0f;
        Rock(tough, tough.Ship.Position + new Vector2(0, -20f), hp: 1000f);
        tough.Step(default, Dt);
        Assert.False(tough.Ship.Alive);

        // The flank grazes a rock outside the ram arc.
        var side = Flying("swordfish");
        side.Ship.Angle = 0f;
        Rock(side, side.Ship.Position + new Vector2(6f, 1f), hp: 1f, radius: 4f);
        side.Step(default, Dt);
        Assert.True(side.Ship.Alive);
        Assert.InRange(side.HullHp, 1, hull - 1);
    }

    [Fact]
    public void TheTurretIsAnchoredInRoundsButFliesInTheHub()
    {
        var game = Flying("turret");
        game.Ship.Invulnerable = 1e6f;
        var at = game.Ship.Position;
        var angle = game.Ship.Angle;
        for (var i = 0; i < 60; i++)
            game.Step(new InputState { Thrust = 1f, Turn = 1f }, Dt);
        Assert.Equal(at, game.Ship.Position);
        Assert.Equal(Vector2.Zero, game.Ship.Velocity);
        Assert.NotEqual(angle, game.Ship.Angle);
        Assert.False(game.Ship.Thrusting);

        // In the hub it moves, to reach the base and the wormholes
        var hub = new PocketSpaceGame(Config(), 3);
        hub.Bank.ShipsUnlocked = 7;
        ToHub(hub);
        Assert.True(hub.SelectShip("turret"));
        var start = hub.Ship.Position;
        for (var i = 0; i < 30; i++)
            hub.Step(new InputState { Thrust = 1f }, Dt);
        Assert.NotEqual(start, hub.Ship.Position);
    }

    // ---------------------------------------------------------------- Workshop picker

    [Fact]
    public void TheWorkshopShipPickerSwitchesShipsAndTheirTrees()
    {
        var game = new PocketSpaceGame(Config(), 6);
        game.Bank.ShipsUnlocked = 2;
        ToHub(game);
        game.Ship.Position = game.BasePosition + new Vector2(0, 30);
        HubTests.Interact(game);
        Assert.True(game.WorkshopOpen);
        Assert.NotNull(game.WorkshopSelected);

        // Up from the top row reaches the page tabs, then the picker; right flies the next ship
        game.Step(new InputState { Vertical = -1f }, Dt);
        game.Step(default, Dt);
        Assert.True(game.WorkshopTabsRow);
        game.Step(new InputState { Vertical = -1f }, Dt);
        game.Step(default, Dt);
        Assert.True(game.WorkshopShipRow);
        Assert.Null(game.WorkshopSelected);
        game.Step(new InputState { Turn = 1f }, Dt);
        game.Step(default, Dt);
        Assert.Equal("hauler", game.CurrentShip.Id);
        Assert.Equal("breaker", game.Loadout.Weapons.Single().Def.Id);
        // Fire on the picker cycles too (wrapping back to the Pocket), and never buys
        var owned = game.Upgrades.All.Count;
        game.Bank.Amounts[0] += 10000;
        game.Step(new InputState { Fire = true }, Dt);
        for (var i = 0; i < 60; i++)
            game.Step(new InputState { Fire = true }, Dt);
        game.Step(default, Dt);
        Assert.Equal("pocket", game.CurrentShip.Id);
        Assert.Equal(owned, game.Upgrades.All.Count);

        // Down goes back through the tabs into the (Pocket's) tree
        game.Step(new InputState { Vertical = 1f }, Dt);
        game.Step(default, Dt);
        Assert.True(game.WorkshopTabsRow);
        game.Step(new InputState { Vertical = 1f }, Dt);
        game.Step(default, Dt);
        Assert.Equal("spareParts", game.WorkshopSelected!.Id);

        // Touch: the picker's arrows
        var next = game.WorkshopLayout.ShipNext;
        game.Step(new InputState { Tap = true, TapPosition = new Vector2(next.X + next.W / 2f, next.Y + next.H / 2f) }, Dt);
        Assert.Equal("hauler", game.CurrentShip.Id);
        Assert.True(game.WorkshopShipRow);
        Assert.NotNull(game.Config.Upgrades.Find("hlPlates"));
    }

    [Fact]
    public void WithOneShipThePickerRefusesToChange()
    {
        var game = new PocketSpaceGame(Config(), 6);
        ToHub(game);
        Assert.False(game.CycleShip(1));
        Assert.Equal("pocket", game.CurrentShip.Id);
    }

    // ---------------------------------------------------------------- Workshop pages: masteries, the Mothership, paint

    private static PocketSpaceGame InWorkshop(int unlocked = 1)
    {
        var game = new PocketSpaceGame(Config(), 6) { Saves = new SaveSystem(new MemorySaveStorage()) };
        game.Bank.ShipsUnlocked = unlocked;
        ToHub(game);
        game.Ship.Position = game.BasePosition + new Vector2(0, 30);
        HubTests.Interact(game);
        Assert.True(game.WorkshopOpen);
        return game;
    }

    private static void Rich(PocketSpaceGame game) => Array.Fill(game.Bank.Amounts, 1_000_000);

    private static void Press(PocketSpaceGame game, InputState input)
    {
        game.Step(input, Dt);
        game.Step(default, Dt);
    }

    [Fact]
    public void EveryShipHasTheSixPages()
    {
        var config = Config();
        foreach (var ship in config.Ships.Ships)
        {
            Assert.NotNull(ship.View.Upgrades.Mastery);
            Assert.Equal(ship.View.Upgrades.Branches.Count, ship.View.Upgrades.Mastery!.Upgrades.Count);
            Assert.Same(ship.View.Upgrades, ship.View.Upgrades.Mastery.RequiresMaxed);
            Assert.All(ship.PaintTree.Upgrades, p => Assert.StartsWith(ship.Id + ".", p.Id));
        }
        var game = InWorkshop();
        Assert.Equal([WorkshopPage.Upgrades, WorkshopPage.Mastery, WorkshopPage.Fleet, WorkshopPage.Paint, WorkshopPage.Hold, WorkshopPage.Modules], game.WorkshopPages);
    }

    [Fact]
    public void TheTabsChangePageByKeysAndTouch()
    {
        var game = InWorkshop();
        Press(game, new InputState { Vertical = -1f });
        Assert.True(game.WorkshopTabsRow);
        Press(game, new InputState { Turn = 1f });
        Assert.Equal(WorkshopPage.Mastery, game.WorkshopPageShown);
        Press(game, new InputState { Turn = 1f });
        Assert.Equal(WorkshopPage.Fleet, game.WorkshopPageShown);
        Press(game, new InputState { Vertical = 1f });
        Assert.Equal("flSmelter", game.WorkshopSelected!.Id);
        Assert.Same(game.Config.Fleet, game.WorkshopTree);
        // Fire on the tabs shows the next page, including the Module inventory.
        Press(game, new InputState { Vertical = -1f });
        game.Step(new InputState { Fire = true }, Dt);
        game.Step(default, Dt);
        Assert.Equal(WorkshopPage.Paint, game.WorkshopPageShown);
        game.Step(new InputState { Fire = true }, Dt);
        game.Step(default, Dt);
        Assert.Equal(WorkshopPage.Hold, game.WorkshopPageShown);
        game.Step(new InputState { Fire = true }, Dt);
        game.Step(default, Dt);
        Assert.Equal(HubPanel.Modules, game.Panel);
        Press(game, new InputState { Back = true });
        Assert.True(game.WorkshopOpen);
        game.ShowWorkshopPage(WorkshopPage.Upgrades);
        // Touch: tap a tab
        var tab = game.WorkshopLayout.Tab(3);
        game.Step(new InputState { Tap = true, TapPosition = new Vector2(tab.X + tab.W / 2f, tab.Y + tab.H / 2f) }, Dt);
        Assert.Equal(WorkshopPage.Paint, game.WorkshopPageShown);
    }

    [Fact]
    public void MasteriesOpenOnlyOnceTheShipsTreeIsMaxedAndStackSmallBonuses()
    {
        var game = InWorkshop();
        Rich(game);
        var mastery = game.Config.Upgrades.Mastery!.Find("msWeapons")!;
        Assert.Equal(PurchaseStatus.Locked, game.WorkshopStatus(mastery));
        foreach (var u in game.Config.Upgrades.Upgrades)
            game.Upgrades[u.Id] = u.MaxLevel;
        Assert.Equal(PurchaseStatus.Locked, game.Buy(mastery));
        Assert.Equal(PurchaseStatus.Ok, game.Buy(game.Config.Hold.Find("holdAcademy")!));
        Assert.Equal(PurchaseStatus.Ok, game.WorkshopStatus(mastery));
        var iron = game.Bank.Amounts[0];
        Assert.Equal(PurchaseStatus.Ok, game.Buy(mastery));
        Assert.Equal(80, iron - game.Bank.Amounts[0]); // level 1 at the Pocket's costScale 1
        var first = game.Stats.Damage;
        Assert.Equal(PurchaseStatus.Ok, game.Buy(mastery));
        Assert.Equal(first + 0.01f, game.Stats.Damage, 3); // +1% damage a level (additive with the tree's)
        // Each level costs masteryGrowth times the last
        var tree = game.TreeOf(mastery);
        Assert.Equal(Math.Round(80 * 1.32 * 1.32), UpgradeRules.NextCost(tree, mastery, game.Upgrades)[0]);
        for (var i = 2; i < mastery.MaxLevel; i++)
            Assert.Equal(PurchaseStatus.Ok, game.Buy(mastery));
        Assert.Equal(PurchaseStatus.Maxed, game.WorkshopStatus(mastery));
        // Masteries belong to their ship: the Hauler's tree isn't touched
        Assert.Equal(PurchaseStatus.Locked, UpgradeRules.Status(game.Ships[1].View.Upgrades.Mastery!, game.Ships[1].View.Upgrades.Mastery!.Upgrades[0], game.Upgrades, game.Bank.Amounts));
    }

    [Fact]
    public void FleetUpgradesUseSharedOreAndHelpEveryShip()
    {
        var game = InWorkshop(unlocked: 2);
        Rich(game);
        var range = game.Config.Fleet.Find("flTestRange")!;
        Assert.Equal(PurchaseStatus.Locked, game.Buy(range));
        Assert.Equal(PurchaseStatus.Ok, game.Buy(game.Config.Hold.Find("holdHangar")!));
        var pocketDamage = game.Stats.Damage;
        Assert.Equal(PurchaseStatus.Ok, game.Buy(range));
        Assert.Equal(pocketDamage * 1.02f, game.Stats.Damage, 3);
        var remaining = game.Bank.Amounts.ToArray();
        Assert.True(game.SelectShip("hauler"));
        Assert.Equal(remaining, game.Bank.Amounts);
        Assert.Equal(PurchaseStatus.Ok, game.WorkshopStatus(range));
        Assert.Equal(1f * 1.02f, game.Stats.Damage, 3);
        Assert.Equal(PurchaseStatus.Ok, game.Buy(game.Config.Fleet.Find("baseStorage")!));
        Assert.Equal(1998, game.Stats.BaseCapacity);
        Assert.True(game.SelectShip("pocket"));
        Assert.Equal(1998, game.Stats.BaseCapacity);
    }

    [Fact]
    public void PaintIsBoughtPerShipWornAtOnceAndTakenOffWithAPress()
    {
        var game = InWorkshop(unlocked: 2);
        Rich(game);
        var normal = game.HullColor;
        Assert.Equal(game.Config.Ship.ColorValue, normal);
        game.ShowWorkshopPage(WorkshopPage.Paint);
        game.SelectWorkshopNode(0, 0);
        var crimson = game.WorkshopSelected!;
        Assert.Equal(PurchaseStatus.Locked, game.Buy(crimson));
        Assert.Equal(PurchaseStatus.Ok, game.Buy(game.Config.Hold.Find("holdLivery")!));
        Assert.Equal("pocket.pnCrimson", crimson.Id);
        for (var i = 0; i < 60; i++)
            game.Step(new InputState { Fire = true }, Dt);
        game.Step(default, Dt);
        Assert.Equal(1, game.Upgrades[crimson.Id]);
        Assert.Equal(Canvas.ParseHex("#ff4a5a"), game.HullColor);
        // Paint changes nothing in play
        Assert.Equal(1f, game.Stats.Damage);
        // A press on owned paint takes it off, another puts it back, and nothing more is spent
        var iron = game.Bank.Amounts[0];
        Press(game, new InputState { Fire = true });
        Assert.Equal(normal, game.HullColor);
        Press(game, new InputState { Fire = true });
        Assert.Equal(Canvas.ParseHex("#ff4a5a"), game.HullColor);
        Assert.Equal(iron, game.Bank.Amounts[0]);
        // Each ship buys its own: the Hauler hasn't got it
        Assert.True(game.SelectShip("hauler"));
        Assert.Equal(game.Config.Ship.ColorValue, game.HullColor);
        Assert.Equal(0, game.Upgrades["hauler.pnCrimson"]);
        // Worn paint is saved
        Assert.True(game.SelectShip("pocket"));
        Assert.True(game.Save());
        var loaded = new PocketSpaceGame(Config(), 2) { Saves = game.Saves };
        loaded.LoadSave();
        Assert.Equal(Canvas.ParseHex("#ff4a5a"), loaded.HullColor);
    }

    [Fact]
    public void AWornTrailLeavesSparksWhileThrusting()
    {
        var game = InWorkshop();
        Rich(game);
        var trail = game.CurrentShip.PaintTree.Find("pocket.trAurora")!;
        Assert.Equal(PurchaseStatus.Ok, game.Buy(game.Config.Hold.Find("holdLivery")!));
        Assert.Equal(PurchaseStatus.Ok, game.Buy(trail));
        Assert.Equal(Canvas.ParseHex("#4fe3e0"), game.TrailColor);
        game.StartRound(countdown: false, sector: "calm");
        game.Particles.Clear();
        for (var i = 0; i < 20; i++)
            game.Step(new InputState { Thrust = 1f }, Dt);
        Assert.Contains(game.Particles, p => p.Color == Canvas.ParseHex("#4fe3e0"));
    }

    // ---------------------------------------------------------------- saves and snapshots

    [Fact]
    public void UnlocksThePickedShipAndWinsAreSavedAndLoaded()
    {
        var storage = new MemorySaveStorage();
        var game = new PocketSpaceGame(Config(), 8) { Saves = new SaveSystem(storage) };
        ToHub(game);
        PlayRound(game);
        Assert.True(game.SelectShip("hauler"));
        game.Upgrades["hlPlates"] = 1;
        Assert.True(game.Save());

        var loaded = new PocketSpaceGame(Config(), 9) { Saves = new SaveSystem(storage) };
        loaded.LoadSave();
        Assert.Equal(2, loaded.ShipsUnlocked);
        Assert.Equal("hauler", loaded.CurrentShip.Id);
        Assert.Equal(1, loaded.Bank.WinsByShip["pocket"]);
        Assert.Equal(1, loaded.Upgrades["hlPlates"]);
        Assert.Equal(1, loaded.Stats.Armor); // only the purchased plate
        // The Pocket's levels are kept apart from the Hauler's tree
        Assert.DoesNotContain(loaded.Loadout.Permanent, p => loaded.Ships[0].View.Upgrades.Find(p.Def.Id) != null);
    }

    [Fact]
    public void ShipsShareDepositsAndPurchasesButKeepTheirOwnStow()
    {
        var storage = new MemorySaveStorage();
        var game = new PocketSpaceGame(Config(), 8) { Saves = new SaveSystem(storage) };
        game.Bank.ShipsUnlocked = 2;
        ToHub(game);
        Assert.Equal(99, game.HoldCapacity);
        game.Bank.Deposit(0, 80);
        Assert.True(game.SelectShip("hauler"));
        Assert.Equal(198, game.HoldCapacity);
        game.StartRound(11, false, "calm");
        game.Cargo[0] = 30;
        Assert.Equal(80, game.Bank.Amounts[0]);
        game.ReturnEarly();
        ToHub(game);
        Assert.Equal(110, game.Bank.Amounts[0]);
        var tractor = game.Config.Upgrades.Find("hlTractor")!;
        var cost = UpgradeRules.Cost(game.Config.Upgrades, tractor, 1)[0];
        Assert.Equal(PurchaseStatus.Ok, game.WorkshopStatus(tractor));
        Assert.Equal(PurchaseStatus.Ok, game.Buy(tractor));
        Assert.True(game.SelectShip("pocket"));
        Assert.Equal(110 - cost, game.Bank.Amounts[0]);
        Assert.DoesNotContain(game.Loadout.Permanent, p => p.Def.Id == tractor.Id);

        Assert.True(game.Save());
        var loaded = new PocketSpaceGame(Config(), 9) { Saves = new SaveSystem(storage) };
        loaded.LoadSave();
        Assert.Equal(110 - cost, loaded.Bank.Amounts[0]);
        Assert.True(loaded.SelectShip("hauler"));
        Assert.Equal(110 - cost, loaded.Bank.Amounts[0]);
        Assert.Equal(1, loaded.Upgrades[tractor.Id]);
    }

    [Fact]
    public void OldShipReservesMergeOnceEvenAboveTheSharedLimit()
    {
        var storage = new MemorySaveStorage();
        storage.WriteAtomic(SaveSystem.FileName, """
            {
              "version": 1,
              "resources": { "iron": 80, "copper": 900 },
              "banks": {
                "pocket": { "iron": 80 },
                "hauler": { "iron": 30, "copper": 200 },
                "interceptor": { "gold": 4 }
              },
              "ships": { "unlocked": 3, "selected": "hauler", "lostHulls": ["interceptor"] },
              "stats": { "totalOre": 1300, "oreByType": { "iron": 150 }, "haulerDelivered": 120 }
            }
            """);
        var game = new PocketSpaceGame(Config(), 1) { Saves = new SaveSystem(storage) };
        game.LoadSave();
        Assert.Equal("hauler", game.CurrentShip.Id);
        Assert.Equal(999, game.Stats.BaseCapacity);
        Assert.Equal([110, 1100, 0, 4, 0, 0], game.Bank.Amounts);
        game.Bank.Deposit(1, 50, game.Stats.BaseCapacity);
        Assert.True(game.Save());
        Assert.DoesNotContain("\"banks\"", storage.Read(SaveSystem.FileName)!);
        game.LoadSave();
        Assert.Equal([110, 1100, 0, 4, 0, 0], game.Bank.Amounts);
        Assert.Equal(1300, game.Bank.TotalOre);
        Assert.Equal(150, game.Bank.LifetimeOre[0]);
        Assert.Equal(120, game.Bank.HaulerDelivered);
        Assert.True(game.SelectShip("pocket"));
        Assert.Equal(999, game.Stats.BaseCapacity);
        Assert.Equal(110, game.Bank.Amounts[0]);
        game.Bank.Deposit(0, 885, game.Stats.BaseCapacity);
        Assert.True(game.SelectShip("hauler"));
        game.StartRound(12, false, "calm");
        game.Cargo[0] = 10;
        game.ReturnEarly();
        Assert.Equal(999, game.Bank.Amounts[0]);
        Assert.Equal(4, game.LastResult!.Banked[0]);
        Assert.Equal(6, game.LastResult.Overflow);
    }

    [Fact]
    public void ALockedOrUnknownSavedShipFallsBackToThePocket()
    {
        var storage = new MemorySaveStorage();
        storage.WriteAtomic(SaveSystem.FileName, """{ "version": 1, "ships": { "unlocked": 1, "selected": "carrier" } }""");
        var game = new PocketSpaceGame(Config(), 1) { Saves = new SaveSystem(storage) };
        game.LoadSave();
        Assert.Equal("pocket", game.CurrentShip.Id);
        // An old save without ships: just the Pocket
        storage.WriteAtomic(SaveSystem.FileName, """{ "version": 1, "resources": { "iron": 5 } }""");
        game.LoadSave();
        Assert.Equal(1, game.ShipsUnlocked);
        Assert.Equal("pocket", game.CurrentShip.Id);
    }

    [Fact]
    public void ARunSnapshotRestoresTheShipItWasFlying()
    {
        var live = new PocketSpaceGame(Config(), 10);
        live.Bank.ShipsUnlocked = 3;
        Assert.True(live.SelectShip("interceptor"));
        live.StartRound(countdown: false, sector: "standard");
        var pilot = new DemoPilot();
        for (var i = 0; i < 60 * 20 && live.Phase == GamePhase.Playing; i++)
        {
            live.Ship.Invulnerable = 1e6f;
            live.Step(pilot.Read(live), Dt);
        }
        live.Pause();
        var text = live.CaptureRun();

        var restored = new PocketSpaceGame(Config(), 77);
        restored.Bank.Deposit(0, 80);
        Assert.True(restored.RestoreRun(text));
        Assert.Equal("interceptor", restored.CurrentShip.Id);
        Assert.Equal(80, restored.Bank.Amounts[0]);
        Assert.Equal(live.Loadout.Weapons.Select(w => w.Def.Id), restored.Loadout.Weapons.Select(w => w.Def.Id));
        Assert.Equal(live.CaptureRun(), restored.CaptureRun());
    }

    [Theory]
    [InlineData("calm", 109)]
    [InlineData("standard", 124)]
    [InlineData("hard", 149)]
    public void BonusOnlyAtCompletionAndNeverOverfillsBase(string sector, int expected)
    {
        var g = new PocketSpaceGame(Config(), 11);
        g.StartRound(1, false, sector);
        g.Cargo[0] = g.Cargo[1] = 99;
        g.Bank.Amounts[1] = 989;
        EndRound(g, RoundOutcome.Survived);
        Assert.Equal(expected, g.LastResult!.Banked[0]);
        Assert.Equal(expected - 10, g.LastResult.Overflow);
        Assert.Equal(999, g.Bank.Amounts[1]);
        g.StartRound(2, false, sector);
        g.Cargo[0] = 99;
        g.ReturnEarly();
        Assert.Equal(99, g.LastResult!.Banked[0]);
        Assert.Equal(0, g.LastResult.CompletionBonus);
    }

    [Fact]
    public void RiskUnlocksFollowEachHullAndRequireABossAndASafeFinish()
    {
        var g = new PocketSpaceGame(Config(), 11);
        Assert.True(g.CanLaunch(0));
        Assert.False(g.CanLaunch(1));
        Assert.Equal("", g.RiskRequirement(0));
        Assert.Equal("Locked: Beat Low Risk with Pocket", g.RiskRequirement(1));
        Assert.Equal("Locked: Beat Mid Risk with Pocket", g.RiskRequirement(2));
        PlayRound(g, "calm", crack: false);
        PlayRound(g, "calm", outcome: RoundOutcome.ReturnedEarly);
        Assert.False(g.CanLaunch(1));
        PlayRound(g, "calm");
        Assert.True(g.CanLaunch(1));
        Assert.False(g.CanLaunch(2));
        Assert.Equal("", g.RiskRequirement(1));
        Assert.Equal("Locked: Beat Mid Risk with Pocket", g.RiskRequirement(2));
        PlayRound(g, "standard");
        Assert.True(g.CanLaunch(2));
        g.Bank.ShipsUnlocked = 2;
        Assert.True(g.SelectShip("hauler"));
        Assert.False(g.CanLaunch(1));
        Assert.Equal("Locked: Beat Mid Risk with Hauler", g.RiskRequirement(2));
        Assert.True(g.SelectShip("pocket"));
        Assert.True(g.CanLaunch(2));
        g.Bank.ClearedRisk.Clear();
        g.Bank.WinsByShip["pocket"] = 1;
        Assert.True(g.CanLaunch(2));
    }

    [Fact]
    public void HaulerCountsOnlyDeliveredCargoAcrossReturnsLossReloadAndResume()
    {
        var storage = new MemorySaveStorage();
        var g = new PocketSpaceGame(Config(), 7) { Saves = new SaveSystem(storage) };
        Assert.Equal("[Next Unlock] Hauler: Deliver 200 Ore back to The Hold", g.FeatHint);
        Assert.DoesNotContain("Two returns", MetaRenderer.UnlockText(g));
        g.StartRound(48, false, "calm");
        g.Cargo[0] = 99;
        g.ReturnEarly();
        Assert.Equal(99, g.Bank.HaulerDelivered);
        Assert.EndsWith("(99/200)", g.FeatHint);

        var restored = new PocketSpaceGame(Config(), 3) { Saves = new SaveSystem(storage) };
        restored.LoadSave();
        Assert.Equal(99, restored.Bank.HaulerDelivered);
        restored.Bank.Amounts[0] = 0; // Spending Ore doesn't erase past deliveries.
        restored.StartRound(42, false, "calm");
        restored.Cargo[0] = 99;
        EndRound(restored, RoundOutcome.Died);
        Assert.Equal(99, restored.Bank.HaulerDelivered);
        restored.StartRound(43, false, "calm");
        restored.Cargo[0] = 99;
        restored.Cargo[1] = 1;
        EndRound(restored, RoundOutcome.Survived);
        Assert.True(restored.LastResult!.Banked.Sum() > 100);
        Assert.Equal(199, restored.Bank.HaulerDelivered);
        Assert.Equal(1, restored.ShipsUnlocked);

        restored.StartRound(44, false, "calm");
        restored.Cargo[0] = 1;
        Assert.True(restored.RestoreRun(restored.CaptureRun()));
        restored.Resume();
        restored.ReturnEarly();
        Assert.Equal("hauler", restored.LastResult!.UnlockedShip!.Id);
        Assert.Equal(2, restored.ShipsUnlocked);
        Assert.Empty(restored.Bank.FeatMethods);
        Assert.False(restored.CanLaunch(1));
    }

    [Fact]
    public void HaulerCanUnlockFromOneDeliveryAndLogsOnlyAcceptedOre()
    {
        BalanceLog? recorded = null;
        var g = new PocketSpaceGame(Config(), 4) { RecordBalance = r => recorded = r };
        g.Bank.Deposit(0, 996);
        g.StartRound(42, false, "calm");
        g.Cargo[0] = g.Cargo[1] = g.Cargo[2] = 99;
        g.ReturnEarly();
        Assert.Equal("hauler", g.LastResult!.UnlockedShip!.Id);
        Assert.Equal("hauler", recorded!.FeatHull);
        Assert.Equal(201, recorded.OreDelivered);
        Assert.Equal(200, Assert.Single(recorded.FeatProgress));
        Assert.True(recorded.FeatCompleted);
        Assert.Equal(200, g.Bank.HaulerDelivered);
        g.Bank.Clear();
        Assert.Equal(0, g.Bank.HaulerDelivered);
    }

    [Fact]
    public void LowRiskPaysCompletionBonusBeyondStowButOnlyActualDeliveryUnlocksHauler()
    {
        BalanceLog? log = null;
        var g = new PocketSpaceGame(Config(), 7) { RecordBalance = r => log = r };
        g.StartRound(43, false, "calm");
        g.Cargo[0] = g.HoldCapacity;
        EndRound(g, RoundOutcome.Survived);
        var result = g.LastResult!;
        Assert.Equal(99, result.Collected[0]);
        Assert.Equal(10, result.BonusOre(0));
        Assert.Equal(109, result.Banked[0]);
        Assert.Equal(109, g.Bank.Amounts[0]);
        Assert.Equal(99, log!.OreDelivered);
        Assert.Equal(10, log.BonusOre[0]);
        Assert.Equal(result.ChestAmount, log.BonusOre[result.ChestResource]);
        g.Bank.Deposit(0, 888); // Room for only two more Iron at The Hold.
        g.StartRound(44, false, "calm");
        g.Cargo[0] = 99;
        EndRound(g, RoundOutcome.Survived);
        Assert.Equal(2, log.Banked[0]);
        Assert.Equal(2, log.OreDelivered);
        Assert.Equal(0, log.BonusOre[0]);
        Assert.Equal(101, g.Bank.HaulerDelivered);
    }

    [Fact]
    public void LegacyFreightMethodsCountAsOneGuaranteedDelivery()
    {
        var storage = new MemorySaveStorage();
        storage.WriteAtomic(SaveSystem.FileName, """{ "version": 1, "stats": { "featMethods": { "hauler": 5 } } }""");
        var g = new PocketSpaceGame(Config(), 4) { Saves = new SaveSystem(storage) };
        g.LoadSave();
        Assert.Equal(100, g.Bank.HaulerDelivered);
        Assert.Empty(g.Bank.FeatMethods);
        Assert.Equal(1, g.ShipsUnlocked);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void DestroyerNeedsThreeDifferentTargetsInTheSamePulse(int count, bool qualifies)
    {
        var g = new PocketSpaceGame(Config(), 42);
        g.Bank.ShipsUnlocked = 4;
        g.Config.Difficulty.BudgetBase = g.Config.Difficulty.BudgetPerMinute = g.Config.Difficulty.BudgetPerLevel = 0;
        g.StartRound(42, false, "calm");
        g.Loadout.Weapons.Clear();
        g.Loadout.Weapons.Add(new WeaponInstance(g.Config.FindWeapon("nova")!));
        g.Ship.Invulnerable = 100;
        for (int i = 0; i < count; i++)
            g.Asteroids.Add(new Asteroid { Type = g.Config.Asteroids.Types[0], Size = AsteroidSize.Small,
                Position = g.Ship.Position + new Vector2(i * 6, -28), Hp = 999, Radius = 5 });
        g.Step(default, Dt);
        for (int i = 0; i < 300; i++)
            g.Step(new InputState { Fire = true }, Dt);
        g.ReturnEarly();
        Assert.Equal(qualifies ? 4 : 0, g.Bank.FeatMethods.GetValueOrDefault("destroyer"));
    }

    [Theory]
    [InlineData(2, "blaster", "charged", 10)]
    [InlineData(3, "seeker", "swarm", 10)]
    [InlineData(5, "blaster", "twin", 5)]
    [InlineData(6, "drones", "ring", 10)]
    public void EachWeaponFeatTracksItsOwnMethodWithoutTelemetry(int unlocked, string id, string branch, int kills)
    {
        var g = new PocketSpaceGame(Config(), 42);
        g.Bank.ShipsUnlocked = unlocked;
        g.Config.Xp.Base = 1000; // keep every break attributable to the single weapon under test
        g.Config.Difficulty.BudgetBase = g.Config.Difficulty.BudgetPerMinute = g.Config.Difficulty.BudgetPerLevel = 0;
        g.StartRound(42, false, "calm");
        var target = g.NextLockedShip!.Id;
        var def = g.Config.FindWeapon(id)!;
        var w = new WeaponInstance(def, 5, def.FindBranch(branch));
        g.Loadout.Weapons.Clear();
        g.Loadout.Weapons.Add(w);
        g.Ship.Invulnerable = 100;
        var reach = id == "drones" ? w.Stats.Radius : 32;
        for (int i = 0; i < kills; i++)
        {
            var rock = new Asteroid { Type = g.Config.Asteroids.Types[0], Size = AsteroidSize.Small,
                Position = g.Ship.Position + new Vector2(0, -reach), Hp = 0.1f, Radius = 8 };
            g.Asteroids.Add(rock);
            for (int j = 0; j < 300 && g.Asteroids.Contains(rock); j++)
            {
                if (g.LevelUpOpen) g.ChooseCard(0);
                g.Step(new InputState { Fire = j > 0 }, Dt);
            }
            Assert.DoesNotContain(rock, g.Asteroids);
        }
        g.ReturnEarly();
        Assert.True(g.Bank.FeatMethods.ContainsKey(target), g.FeatHint);
    }
}
