using System.Numerics;
using PocketSpace.Game;

namespace PocketSpace.Game.Tests;

public class LevelUpTests
{
    private static string DataDir => Path.Combine(AppContext.BaseDirectory, "data");

    private static GameConfig Config() => GameConfig.LoadDirectory(DataDir);

    [Fact]
    public void CardsNameTheMechanicWithoutRevealingRecipes()
    {
        var config = Config();
        var loadout = new Loadout();
        loadout.Reset(config);
        Card Find(string id) => CardRoller.Pool(loadout, config).Single(p => p.Card.Id == id).Card;
        Assert.Contains("Aimed hits Mark", Find("servos").Effect);
        Assert.Contains("Aimed hits Echo", Find("damper").Effect);
        Assert.DoesNotContain("Warhead", Find("heavy").Effect, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Shots Pierce", Find("piercing").Effect);
        Assert.Contains("SLOW 40%", Find("cryo").Delta);
        Assert.Contains("BURN DPS 1", Find("incendiary").Delta);
        loadout.Weapons.Add(new WeaponInstance(config.FindWeapon("seeker")!, 3));
        var paths = CardRoller.Pool(loadout, config).Select(p => p.Card).Where(c => c.Id == "seeker").ToArray();
        Assert.Equal(new[] { "HOMING", "WARHEAD" }, paths.Select(c => c.WeaponKeywords(config)));
        Assert.Contains("highest HP", paths[1].Effect);
        CardRoller.Apply(paths[1], loadout, config);
        Assert.Contains("Warheads Pierce", Find("heavy").Effect);
        Assert.Contains("Ore Sparks", Find("magnet").Effect);
        CardRoller.Apply(Find("magnet"), loadout, config);
        Assert.Contains("PULL 44>48", Find("magnet").Delta);
        CardRoller.Apply(Find("heavy"), loadout, config);
        Assert.DoesNotContain("Warheads Pierce", Find("heavy").Effect);
        foreach (var c in paths.Concat(CardRoller.Pool(loadout, config).Select(p => p.Card)))
        {
            var text = c.Effect + " " + string.Join(" ", c.Delta);
            foreach (var hint in new[] { "EVOLVE", "MAX +", "GATLING", "TORPEDO PATH", "SIEGE", "> RACK", "STRIP ARMOUR" })
                Assert.DoesNotContain(hint, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static PocketSpaceGame StartedGame(int seed = 11)
    {
        var game = new PocketSpaceGame(Config(), seed);
        game.StartRound(countdown: false);
        game.Step(default, 1 / 60f); // release the start latch
        return game;
    }

    [Fact]
    public void TenThousandSeededDrawsAreAlwaysValid()
    {
        var config = Config();
        var rules = config.LevelUp;
        var rng = new Random(1234);
        var loadout = new Loadout();
        loadout.Reset(config);
        var damaged = true;
        for (var draw = 0; draw < 10_000; draw++)
        {
            if (draw % 40 == 0)
            {
                loadout.Reset(config);
                damaged = true;
            }
            var hand = CardRoller.Roll(loadout, config, rng, damaged);
            var real = hand.Where(c => c.Kind != CardKind.Fallback).ToList();
            var pool = CardRoller.Pool(loadout, config);

            // Exactly handSize cards whenever the pool + fallbacks allow it; real cards first
            // A level-4 branch pair that doesn't fit the last slot is skipped, so a hand can be one real card short
            var fallbacks = rules.Fallbacks.Count(f => f.Repair == 0 || damaged);
            Assert.InRange(hand.Count, Math.Min(rules.HandSize, pool.Count + fallbacks) - 1, Math.Min(rules.HandSize, pool.Count + fallbacks));
            Assert.InRange(real.Count, Math.Min(rules.HandSize, pool.Count) - 1, Math.Min(rules.HandSize, pool.Count));
            Assert.Equal(hand.Count, hand.Select(c => (c.Kind, c.Id, c.Branch)).Distinct().Count());
            Assert.Equal(real.Count, real.Select(c => (c.Id, c.Branch)).Distinct().Count());
            AssertBranchPairs(hand, loadout);

            foreach (var card in real)
            {
                switch (card.Kind)
                {
                    case CardKind.NewWeapon:
                        Assert.False(loadout.OwnsWeapon(config.FindWeapon(card.Id)!));
                        Assert.True(loadout.Weapons.Count < rules.MaxWeapons);
                        Assert.False(config.FindWeapon(card.Id)!.EvolutionOnly);
                        break;
                    case CardKind.WeaponUpgrade:
                        Assert.Equal(loadout.Weapon(card.Id)!.Level + 1, card.Level);
                        Assert.True(card.Level <= config.FindWeapon(card.Id)!.MaxLevel);
                        break;
                    case CardKind.Evolution:
                        var w = loadout.Weapon(card.Id)!;
                        Assert.Equal(w.Def.MaxLevel, w.Level);
                        Assert.True(loadout.PassiveLevel(w.Def.EvolutionFor(w.EffectiveBranch)!.RequiresPassive) > 0);
                        break;
                    case CardKind.NewPassive:
                        var def = config.FindPassive(card.Id)!;
                        Assert.Null(loadout.Passive(card.Id));
                        Assert.True(!def.UsesSlot || loadout.PassiveSlotsUsed < rules.MaxPassives);
                        break;
                    case CardKind.PassiveUpgrade:
                        Assert.Equal(loadout.PassiveLevel(card.Id) + 1, card.Level);
                        Assert.True(card.Level <= config.FindPassive(card.Id)!.MaxLevel);
                        break;
                    case CardKind.WeaponBranch:
                        Assert.Equal(loadout.Weapon(card.Id)!.Def.BranchLevel, card.Level);
                        Assert.Equal(card.Level - 1, loadout.Weapon(card.Id)!.Level);
                        break;
                    case CardKind.NewMod:
                        Assert.Null(loadout.Mod(card.Id));
                        Assert.True(loadout.Mods.Count < rules.MaxMods);
                        break;
                    case CardKind.ModUpgrade:
                        Assert.Equal(loadout.ModLevel(card.Id) + 1, card.Level);
                        Assert.True(card.Level <= config.FindMod(card.Id)!.MaxLevel);
                        break;
                }
            }

            if (hand.Count == 0)
                continue;
            var pick = hand[rng.Next(hand.Count)];
            if (CardRoller.Apply(pick, loadout, config) > 0)
                damaged = false;
            Assert.True(loadout.Weapons.Count <= rules.MaxWeapons);
            Assert.True(loadout.PassiveSlotsUsed <= rules.MaxPassives);
            Assert.All(loadout.Weapons, w => Assert.InRange(w.Level, 1, w.Def.MaxLevel));
            Assert.All(loadout.Passives, p => Assert.InRange(p.Level, 1, p.Def.MaxLevel));
            Assert.True(loadout.Mods.Count <= rules.MaxMods);
            Assert.All(loadout.Mods, m => Assert.InRange(m.Level, 1, m.Def.MaxLevel));
            // Past the branch level every branched weapon has its path picked
            Assert.All(loadout.Weapons, w => Assert.True(!w.Def.HasBranches || w.Level < w.Def.BranchLevel || w.Branch >= 0));
        }
    }

    /// <summary>Branch cards come as a complete, adjacent pair (both paths of one weapon, A then B).</summary>
    private static void AssertBranchPairs(List<Card> hand, Loadout loadout)
    {
        for (var i = 0; i < hand.Count; i++)
        {
            if (hand[i].Kind != CardKind.WeaponBranch)
                continue;
            Assert.True(i + 1 < hand.Count, "branch card without its pair");
            Assert.Equal(CardKind.WeaponBranch, hand[i + 1].Kind);
            Assert.Equal(hand[i].Id, hand[i + 1].Id);
            Assert.Equal((0, 1), (hand[i].Branch, hand[i + 1].Branch));
            i++;
        }
    }

    [Fact]
    public void EverythingMaxedOffersOnlyFallbacksAndExtraLifeIsCapped()
    {
        var config = Config();
        var loadout = new Loadout();
        loadout.Reset(config);
        var rng = new Random(5);
        // Keep taking real cards until the pool is empty
        for (var i = 0; i < 500 && CardRoller.Pool(loadout, config).Count > 0; i++)
            CardRoller.Apply(CardRoller.Pool(loadout, config)[0].Card, loadout, config);
        Assert.Empty(CardRoller.Pool(loadout, config));

        var hand = CardRoller.Roll(loadout, config, rng, damaged: true);
        Assert.Equal(new[] { "repair", "salvage" }, hand.Select(c => c.Id));
        Assert.All(hand, c => Assert.Equal(CardKind.Fallback, c.Kind));

        var capped = CardRoller.Roll(loadout, config, rng, damaged: false);
        Assert.Equal(new[] { "salvage" }, capped.Select(c => c.Id));
    }

    [Fact]
    public void FullSlotsOnlyOfferUpgradesOfOwnedItems()
    {
        var config = Config();
        var loadout = new Loadout();
        loadout.Reset(config);
        foreach (var id in new[] { "spread", "drones", "seeker" })
            loadout.Weapons.Add(new WeaponInstance(config.FindWeapon(id)!));
        foreach (var id in new[] { "engine", "servos", "heavy", "magnet" })
            loadout.Passives.Add(new PassiveInstance(config.FindPassive(id)!));
        var pool = CardRoller.Pool(loadout, config);
        Assert.DoesNotContain(pool, p => p.Card.Kind == CardKind.NewWeapon);
        // Only slot-free passives (Spare Part) may still be new
        Assert.All(
            pool.Where(p => p.Card.Kind == CardKind.NewPassive),
            p => Assert.False(config.FindPassive(p.Card.Id)!.UsesSlot)
        );
    }

    [Fact]
    public void WeaponLevelsInheritAndMatchJson()
    {
        var config = Config();
        Assert.True(config.Weapons.Weapons.Count(w => !w.EvolutionOnly) >= 6);
        foreach (var weapon in config.Weapons.Weapons)
        {
            for (var level = 0; level < weapon.Levels.Count; level++)
                foreach (var prop in typeof(WeaponLevelDef).GetProperties().Where(p => p.PropertyType == typeof(float?)))
                {
                    var written = (float?)prop.GetValue(weapon.Levels[level]);
                    var resolved = (float)typeof(WeaponStats).GetProperty(prop.Name)!.GetValue(weapon.Stats[level])!;
                    if (written is { } value)
                        Assert.Equal(value, resolved);
                    else if (level > 0)
                        Assert.Equal((float)typeof(WeaponStats).GetProperty(prop.Name)!.GetValue(weapon.Stats[level - 1])!, resolved);
                }
            if (!weapon.EvolutionOnly)
            {
                Assert.Equal(5, weapon.MaxLevel);
                Assert.Equal(2, weapon.Branches.Count); // every weapon branches at level 4
                Assert.Equal(4, weapon.BranchLevel);
            }
            // Branch levels inherit from the last base level, then from each other
            foreach (var branch in weapon.Branches)
                for (var level = 0; level < branch.Levels.Count; level++)
                {
                    var index = weapon.Levels.Count + level;
                    foreach (var prop in typeof(WeaponLevelDef).GetProperties().Where(p => p.PropertyType == typeof(float?)))
                    {
                        var written = (float?)prop.GetValue(branch.Levels[level]);
                        var resolved = (float)typeof(WeaponStats).GetProperty(prop.Name)!.GetValue(branch.Stats[index])!;
                        var previous = (float)typeof(WeaponStats).GetProperty(prop.Name)!.GetValue(branch.Stats[index - 1])!;
                        Assert.Equal(written ?? previous, resolved);
                    }
                }
        }

        // GDD 8.1 blaster: -10% cadence per level, L3 +1 damage; Twin path: twin shot
        var blaster = config.FindWeapon("blaster")!;
        Assert.Equal(1f, blaster.Stats[1].Damage);
        Assert.Equal(2f, blaster.Stats[2].Damage);
        Assert.Equal(2f, blaster.StatsAt(blaster.FindBranch("twin"), 5).Count);
        Assert.True(blaster.StatsAt(blaster.FindBranch("twin"), 5).Cooldown < blaster.Stats[0].Cooldown);
    }

    [Fact]
    public void UpgradeCardRaisesLevelAndShowsDelta()
    {
        var config = Config();
        var loadout = new Loadout();
        loadout.Reset(config);
        loadout.Weapons[0] = new WeaponInstance(config.FindWeapon("blaster")!, 2);
        var card = CardRoller.Pool(loadout, config).Single(p => p.Card.Id == "blaster").Card;
        Assert.Equal(CardKind.WeaponUpgrade, card.Kind);
        Assert.Equal(3, card.Level);
        Assert.Contains("DAMAGE 1>2", card.Delta);
        CardRoller.Apply(card, loadout, config);
        Assert.Equal(3, loadout.Weapon("blaster")!.Level);
        Assert.Equal(2f, loadout.Weapon("blaster")!.Stats.Damage);
    }

    [Fact]
    public void EvolutionNeedsMaxLevelAndPassive()
    {
        var config = Config();
        var loadout = new Loadout();
        loadout.Permanent.Add((config.Hold.Find("holdLab")!, 1));
        loadout.Reset(config);
        loadout.Weapons[0] = new WeaponInstance(config.FindWeapon("blaster")!, 5);
        Assert.DoesNotContain(CardRoller.Pool(loadout, config), p => p.Card.Kind == CardKind.Evolution);
        loadout.Passives.Add(new PassiveInstance(config.FindPassive("overcharge")!));
        Assert.DoesNotContain(CardRoller.Pool(loadout, config), p => p.Card.Kind == CardKind.Evolution);
        var servos = config.FindPassive("servos")!;
        loadout.Passives.Add(new PassiveInstance(servos, servos.MaxLevel - 1));
        Assert.DoesNotContain(CardRoller.Pool(loadout, config), p => p.Card.Kind == CardKind.Evolution);
        loadout.Passives[^1] = new PassiveInstance(servos, servos.MaxLevel);
        var evo = CardRoller.Pool(loadout, config).Single(p => p.Card.Kind == CardKind.Evolution).Card;
        CardRoller.Apply(evo, loadout, config);
        Assert.Equal("gatling", loadout.Weapons[0].Def.Id);
        Assert.Equal(3f, loadout.Weapons[0].Stats.Burst);
    }

    [Fact]
    public void AnEvolvedWeaponIsNeverOfferedAgain()
    {
        var config = Config();
        var loadout = new Loadout();
        loadout.Permanent.Add((config.Hold.Find("holdLab")!, 1));
        loadout.Reset(config);
        loadout.Weapons.Add(new WeaponInstance(config.FindWeapon("seeker")!, config.FindWeapon("seeker")!.MaxLevel));
        var support = config.FindPassive("overcharge")!;
        loadout.Passives.Add(new PassiveInstance(support, support.MaxLevel));
        var evo = CardRoller.Pool(loadout, config).Single(p => p.Card.Kind == CardKind.Evolution && p.Card.Id == "seeker").Card;
        CardRoller.Apply(evo, loadout, config);
        Assert.NotNull(loadout.Weapon("swarmrack"));

        // Seeker Missiles became the Swarm Rack: it is still owned, so no NEW card for it
        Assert.True(loadout.OwnsWeapon(config.FindWeapon("seeker")!));
        Assert.DoesNotContain(CardRoller.Pool(loadout, config), p => p.Card.Id == "seeker");
    }

    [Fact]
    public void PassivesChangeStatsThroughThePipeline()
    {
        var config = Config();
        var ship = config.Ship;
        var loadout = new Loadout();
        loadout.Reset(config);
        var baseline = loadout.BuildStats(ship);
        Assert.Equal(ship.ThrustAccel, baseline.Thrust);
        Assert.Equal(1f, baseline.Cooldown);
        Assert.Equal(1f, baseline.BrakeDrag); // ship handling unchanged without passives
        Assert.Equal(0, baseline.Shield);

        void Own(string id, int level) => loadout.Passives.Add(new PassiveInstance(config.FindPassive(id)!, level));
        Own("engine", 2);
        Own("overcharge", 5);
        Own("heavy", 3);
        Own("magnet", 1);
        Own("hooks", 1);
        Own("shield", 2);
        Own("prospector", 4);
        Own("yield", 2);
        var s = loadout.BuildStats(ship);
        Assert.Equal(ship.ThrustAccel * 1.16f, s.Thrust, 3);
        Assert.Equal(ship.MaxSpeed * 1.16f, s.MaxSpeed, 3);
        Assert.Equal(1f / 1.4f, s.Cooldown, 4);
        Assert.Equal(1.3f, s.Damage, 4);
        Assert.Equal(1.2f, s.Magnet, 4);
        Assert.Equal(ship.MagnetRadius * 1.2f, s.OreScoopRadius(ship), 4);
        Assert.Equal(ship.Radius + ship.PickupRadius, s.ScoopRadius);
        Assert.Equal(1, s.Shield);
        Assert.Equal(ship.ShieldRecharge * 0.8f, s.ShieldRecharge, 3);
        Assert.Equal(1.4f, s.XpGain, 4);
        Assert.Equal(0.2f, s.OreYield, 4);
    }

    [Fact]
    public void SparePlateGrantsArmourAndShieldAbsorbsAHit()
    {
        var config = Config();
        foreach (var w in config.Weapons.Weapons)
            w.Weight = 0f;
        foreach (var p in config.Passives.Passives)
            p.Weight = p.Id is "spare" or "shield" ? 1f : 0f;
        foreach (var m in config.Weapons.Mods)
            m.Weight = 0f;
        var game = new PocketSpaceGame(config, 4);
        game.StartRound(countdown: false);
        var plates = game.ArmorPlates;

        game.AddXp(game.XpToNext);
        Assert.True(game.LevelUpOpen);
        game.ChooseCard(game.Cards!.ToList().FindIndex(c => c.Id == "spare"));
        Assert.Equal(plates + 1, game.ArmorPlates);

        game.AddXp(game.XpToNext);
        game.ChooseCard(game.Cards!.ToList().FindIndex(c => c.Id == "shield"));
        Assert.Equal(0, game.ShieldHp);
        game.Ship.Invulnerable = 60;
        for (int i = 0; i < 60 * 29; i++)
            game.Step(default, 1 / 60f);
        Assert.Equal(1, game.ShieldCharges);

        // Ram a rock: the shield breaks instead of the ship
        game.Ship.Invulnerable = 0f;
        var rock = new Asteroid
        {
            Type = config.Asteroids.Types[0],
            Size = AsteroidSize.Small,
            Position = game.Ship.Position,
            Radius = 5f,
            Hp = 1f,
            Shape = [new Vector2(5, 0), new Vector2(0, 5), new Vector2(-5, 0)],
        };
        game.Asteroids.Clear();
        game.Asteroids.Add(rock);
        game.Step(default, 1 / 60f);
        Assert.True(game.Ship.Alive);
        Assert.Equal(0, game.ShieldCharges);
        Assert.Equal(plates + 1, game.ArmorPlates);
    }

    [Fact]
    public void SimultaneousLevelUpsQueueAndPauseTheSim()
    {
        var game = StartedGame();
        var xp = 0;
        for (var l = 1; l <= 4; l++)
            xp += game.Config.Xp.ToNext(l);
        game.AddXp(xp); // four levels at once
        Assert.Equal(5, game.Level);
        Assert.Equal(4, game.PendingLevelUps);
        Assert.True(game.LevelUpOpen);
        Assert.Equal(LevelUpStage.Intro, game.LevelUpStage);

        // The sim eases to a stop first (fire held throughout must not pick)
        for (var i = 0; i < 60 && game.SimTimeScale > 0f; i++)
            game.Step(new InputState { Thrust = 1f, Fire = true }, 1 / 60f);
        Assert.Equal(0f, game.SimTimeScale);
        var roundTime = game.RoundTime;
        var shipPos = game.Ship.Position;
        game.Bullets.Clear();
        // Fire held through the level-up (and past the input guard) must not pick
        for (var i = 0; i < 60; i++)
            game.Step(new InputState { Thrust = 1f, Fire = true }, 1 / 60f);
        Assert.Equal(LevelUpStage.Open, game.LevelUpStage);
        Assert.Equal(roundTime, game.RoundTime); // paused
        Assert.Equal(shipPos, game.Ship.Position);
        Assert.Empty(game.Bullets);
        Assert.Equal(4, game.PendingLevelUps);

        // Release, then press, picks
        game.Step(default, 1 / 60f);
        game.Step(new InputState { Fire = true }, 1 / 60f);
        Assert.Equal(3, game.PendingLevelUps);
        Assert.True(game.LevelUpOpen);

        // The next queued hand slides straight in (no second intro); input waits until it's in
        Assert.Equal(LevelUpStage.Reveal, game.LevelUpStage);
        Assert.True(game.ChainedReveal);
        Assert.Equal(0f, game.SimTimeScale);
        for (var i = 0; i < 60 && !game.CardsReady; i++)
            game.Step(default, 1 / 60f);

        // Directional selection wraps
        var sel = game.CardSelection;
        game.Step(new InputState { Turn = 1f }, 1 / 60f);
        Assert.Equal((sel + 1) % game.Cards!.Count, game.CardSelection);

        for (var i = 0; i < 3; i++)
            game.ChooseCard(0);
        Assert.False(game.LevelUpOpen);
        Assert.Equal(0, game.PendingLevelUps);
    }

    [Fact]
    public void BotPickingCardsNeverCrashesOrDeadlocks()
    {
        for (var seed = 1; seed <= 4; seed++)
        {
            var game = new PocketSpaceGame(Config(), seed);
            var pilot = new DemoPilot();
            var rng = new Random(seed);
            var openTicks = 0;
            var picks = 0;
            game.Event += (e, _) =>
            {
                if (e == GameEvent.CardPicked)
                    picks++;
            };
            for (var tick = 0; tick < 60 * 240; tick++)
            {
                if (game.Phase == GamePhase.Playing && tick % 600 == 0)
                    game.AddXp(rng.Next(1, 400)); // bursts of simultaneous level-ups
                var input = pilot.Read(game);
                if (game.LevelUpOpen && rng.Next(4) == 0)
                    input.Turn = rng.Next(3) - 1;
                var before = picks;
                game.Step(input, 1 / 60f);
                openTicks = game.LevelUpOpen && picks == before ? openTicks + 1 : 0;
                Assert.True(openTicks < 60 * 5, "level-up hand stuck open");
                Assert.True(game.Loadout.Weapons.Count <= game.Config.LevelUp.MaxWeapons);
            }
            Assert.True(picks > 10);
        }
    }

    [Fact]
    public void AsteroidSpeedRampsFromHalfToFullOverTheRound()
    {
        var game = StartedGame();
        Assert.Equal(0.5f, game.SpeedMultiplier, 3);
        foreach (var a in game.Asteroids)
        {
            var size = game.Config.Asteroids.Sizes.Get(a.Size);
            Assert.True(a.BaseVelocity.Length() <= size.SpeedMax * a.Type.SpeedMul * 0.5f + 0.01f);
        }

        var config = Config();
        var late = new PocketSpaceGame(config, 3);
        late.StartRound(countdown: false);
        late.Ship.Invulnerable = 1e6f;
        for (var i = 0; i < 60 * late.RoundDuration / 2 && late.Phase == GamePhase.Playing; i++)
        {
            late.Step(default, 1 / 60f);
            if (late.LevelUpOpen)
                late.ChooseCard(0);
        }
        Assert.Equal(0.75f, late.SpeedMultiplier, 2);
        late = new PocketSpaceGame(config, 3);
        late.StartRound(countdown: false);
        late.Ship.Invulnerable = 1e6f;
        for (var i = 0; i < 60 * (late.RoundDuration + 20); i++)
        {
            late.Step(default, 1 / 60f);
            if (late.LevelUpOpen)
                late.ChooseCard(0);
        }
        Assert.Equal(1f, late.SpeedMultiplier, 3); // clamped at the round end
    }

    [Theory]
    [InlineData("blaster")]
    [InlineData("gatling")]
    [InlineData("spread")]
    [InlineData("drones")]
    [InlineData("seeker")]
    [InlineData("beam")]
    [InlineData("mines")]
    [InlineData("chain")]
    [InlineData("nova")]
    [InlineData("swarmrack")]
    [InlineData("siege")]
    [InlineData("miningbeam")]
    [InlineData("clustermines")]
    [InlineData("stormcoil")]
    [InlineData("supernova")]
    [InlineData("flakcannon")]
    public void EachWeaponDamagesOnlyWhileFireIsHeld(string id)
    {
        foreach (var level in new[] { 1, 5 })
        {
            var game = StartedGame();
            var def = game.Config.FindWeapon(id)!;
            if (level > def.MaxLevel)
                continue;
            game.Loadout.Weapons.Clear();
            game.Loadout.Weapons.Add(new WeaponInstance(def, level));
            game.Ship.Invulnerable = 1e6f;
            game.Ship.Angle = 0f;
            var forward = game.Ship.Forward;
            // Mines drop behind the ship; everything else reaches forward
            var offset = def.ParsedKind == WeaponKind.Mine ? -20f : 30f;
            var target = new Asteroid
            {
                Type = game.Config.Asteroids.Types[0],
                Size = AsteroidSize.Large,
                Position = game.Ship.Position + forward * offset,
                Radius = 10f,
                Hp = 1000f,
                Shape = [new Vector2(10, 0), new Vector2(0, 10), new Vector2(-10, 0)],
            };
            game.Asteroids.Clear();
            game.Asteroids.Add(target);

            for (var i = 0; i < 120; i++)
                game.Step(default, 1 / 60f); // fire released: nothing may fire
            Assert.Equal(1000f, target.Hp);
            Assert.Empty(game.Bullets);

            for (var i = 0; i < 240; i++)
            {
                target.Position = game.Ship.Position + forward * offset;
                target.Velocity = target.BaseVelocity = Vector2.Zero;
                game.Step(new InputState { Fire = true }, 1 / 60f);
                if (game.LevelUpOpen)
                    game.ChooseCard(0);
            }
            Assert.True(target.Hp < 1000f, $"{id} L{level} never hit");
        }
    }

    // ---------------------------------------------------------------- guaranteed owned-upgrade card

    private static bool UpgradesOwnedNonMaxed(Card card, Loadout loadout, GameConfig config) =>
        card.Kind switch
        {
            CardKind.WeaponUpgrade or CardKind.WeaponBranch => loadout.Weapon(card.Id) is { } w && w.Level < w.Def.MaxLevel && card.Level == w.Level + 1,
            CardKind.ModUpgrade => loadout.ModLevel(card.Id) is var m && m > 0 && m < config.FindMod(card.Id)!.MaxLevel,
            CardKind.PassiveUpgrade => loadout.PassiveLevel(card.Id) is var l && l > 0 && l < config.FindPassive(card.Id)!.MaxLevel,
            CardKind.Evolution => loadout.Weapon(card.Id) is { } e && e.Level == e.Def.MaxLevel,
            _ => false,
        };

    [Fact]
    public void EveryHandUpgradesSomethingOwnedWhenPossible()
    {
        var config = Config();
        var rng = new Random(99);
        var loadout = new Loadout();
        var positions = new int[config.LevelUp.HandSize];
        var damaged = true;
        for (var draw = 0; draw < 5_000; draw++)
        {
            if (draw % 30 == 0)
            {
                loadout.Reset(config);
                damaged = true;
            }
            var hand = CardRoller.Roll(loadout, config, rng, damaged);
            Assert.Equal(hand.Count, hand.Select(c => (c.Kind, c.Id, c.Branch)).Distinct().Count());
            AssertBranchPairs(hand, loadout);
            var upgradable = CardRoller.Pool(loadout, config).Any(p => CardRoller.IsOwnedUpgrade(p.Card));
            if (upgradable)
            {
                Assert.Contains(hand, c => UpgradesOwnedNonMaxed(c, loadout, config));
                if (hand.Count(c => CardRoller.IsOwnedUpgrade(c)) == 1)
                    positions[hand.FindIndex(CardRoller.IsOwnedUpgrade)]++;
                // A branch pair counts as one upgrade choice: at most one guaranteed group plus random draws
                Assert.True(hand.Count(c => c.Kind == CardKind.WeaponBranch) is 0 or 2 or 4);
            }
            else
                Assert.DoesNotContain(hand, CardRoller.IsOwnedUpgrade);
            if (CardRoller.Apply(hand[rng.Next(hand.Count)], loadout, config) > 0)
                damaged = false;
        }
        // The guaranteed card's position is shuffled
        Assert.All(positions, n => Assert.True(n > 100, $"positions {string.Join(",", positions)}"));
    }

    [Fact]
    public void GuaranteedUpgradeHoldsEvenWhenUpgradesAreUnlikely()
    {
        // Lots of heavily weighted new cards and one owned passive: the hand must still include its upgrade
        var config = Config();
        foreach (var w in config.Weapons.Weapons)
            w.Weight = w.Id == "blaster" ? 0f : 1000f;
        var loadout = new Loadout();
        for (var seed = 0; seed < 500; seed++)
        {
            loadout.Reset(config);
            loadout.Weapons[0] = new WeaponInstance(config.FindWeapon("blaster")!, 5); // maxed, no evolution passive
            loadout.Passives.Add(new PassiveInstance(config.FindPassive("engine")!));
            var hand = CardRoller.Roll(loadout, config, new Random(seed), damaged: true);
            Assert.Equal(config.LevelUp.HandSize, hand.Count);
            Assert.Contains(hand, c => c.Kind == CardKind.PassiveUpgrade && c.Id == "engine" && c.Level == 2);
            Assert.DoesNotContain(hand, c => c.Id == "blaster");
            Assert.Equal(hand.Count, hand.Select(c => (c.Kind, c.Id)).Distinct().Count());
        }
    }

    [Fact]
    public void NothingUpgradableFallsBackToRandomCards()
    {
        var config = Config();
        var loadout = new Loadout();
        for (var seed = 0; seed < 300; seed++)
        {
            loadout.Reset(config);
            loadout.Weapons[0] = new WeaponInstance(config.FindWeapon("blaster")!, 5); // maxed, no Overcharge
            Assert.DoesNotContain(CardRoller.Pool(loadout, config), p => CardRoller.IsOwnedUpgrade(p.Card));
            var hand = CardRoller.Roll(loadout, config, new Random(seed), damaged: true);
            Assert.Equal(config.LevelUp.HandSize, hand.Count);
            Assert.All(hand, c => Assert.True(c.Kind is CardKind.NewWeapon or CardKind.NewPassive or CardKind.NewMod));
            Assert.Equal(hand.Count, hand.Select(c => c.Id).Distinct().Count());
        }
    }

    [Fact]
    public void RerolledHandsKeepTheGuaranteedUpgrade()
    {
        var game = new PocketSpaceGame(Config(), 8);
        game.Upgrades["levelUpReroll"] = 3;
        game.StartRound(seed: 5, countdown: false);
        game.Step(default, 1 / 60f);
        game.AddXp(game.XpToNext);
        Assert.True(game.LevelUpOpen);
        for (var i = 0; game.CanReroll; i++)
        {
            Assert.Contains(game.Cards!, c => UpgradesOwnedNonMaxed(c, game.Loadout, game.Config));
            Assert.True(game.Reroll());
        }
        Assert.Contains(game.Cards!, c => UpgradesOwnedNonMaxed(c, game.Loadout, game.Config));
    }
}
