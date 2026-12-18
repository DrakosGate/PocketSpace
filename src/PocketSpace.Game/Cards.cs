namespace PocketSpace.Game;

public enum CardKind
{
    NewWeapon,
    WeaponUpgrade,
    Evolution,
    NewPassive,
    PassiveUpgrade,
    Fallback,

    /// <summary>A level-4 path of an owned weapon; dealt as an adjacent pair (one card per branch).</summary>
    WeaponBranch,
    NewMod,
    ModUpgrade,
}

/// <summary>One level-up choice. <see cref="Level"/> is the level the item reaches if picked.</summary>
public sealed record Card(
    CardKind Kind,
    string Id,
    string Name,
    int Level,
    string Effect,
    IReadOnlyList<string> Delta,
    uint Color,
    float[][] Icon,
    int Branch = -1
)
{
    public string Tag =>
        Kind switch
        {
            CardKind.WeaponBranch => $"LV {Level} PATH {(char)('A' + Math.Max(0, Branch))}",
            CardKind.NewMod => "NEW MOD",
            CardKind.ModUpgrade => $"MOD LV {Level}",
            CardKind.NewWeapon when Level > 1 => $"NEW LV {Level}",
            CardKind.NewWeapon or CardKind.NewPassive => "NEW",
            CardKind.Evolution => "EVOLUTION",
            CardKind.Fallback => "",
            _ => $"LV {Level}",
        };

    // Classify the offered weapon, including a path or evolution the pilot hasn't picked yet.
    // Derive this at display time so the save format and the contents of a seeded hand stay unchanged.
    public string WeaponKeywords(GameConfig config)
    {
        if (Kind is not (CardKind.NewWeapon or CardKind.WeaponUpgrade or CardKind.WeaponBranch or CardKind.Evolution))
            return "";
        var weapon = config.FindWeapon(Id);
        if (Kind == CardKind.Evolution && weapon != null)
            weapon = config.FindWeapon(weapon.OfferedEvolution(Branch).Result);
        if (weapon == null)
            return "";
        var path = Kind == CardKind.Evolution ? -1 : Branch;
        var stats = weapon.StatsAt(path, Level);
        return weapon.ParsedKind switch
        {
            WeaponKind.Blaster or WeaponKind.Spread => "AIMED SHOT",
            WeaponKind.Beam => stats.Sweep > 0 ? "SWEEPING BEAM" : "AIMED BEAM",
            WeaponKind.Seeker => weapon.WarheadFor(path) == Warhead.Standard ? "HOMING" : "WARHEAD",
            WeaponKind.Drones => stats.Hunt > 0 ? "HOMING DRONE" : "ORBITING DRONE",
            WeaponKind.Chain or WeaponKind.Nova => "ELEMENTAL",
            WeaponKind.Mine => "MINE",
            _ => "",
        };
    }
}

/// <summary>Builds level-up hands (GDD 8): weighted pool, slot limits, no duplicates, fallbacks.</summary>
public static class CardRoller
{
    /// <summary>Every valid non-fallback card for the loadout, with its weight.</summary>
    public static List<(Card Card, float Weight)> Pool(Loadout loadout, GameConfig config)
    {
        var rules = config.LevelUp;
        var pool = new List<(Card, float)>();
        var ship = config.Ship;

        var weaponBoost = loadout.Weapons.Count < rules.NewWeaponBoostUntil ? rules.NewWeaponBoost : 1f;
        var before = loadout.BuildStats(ship);
        var maxWeapons = rules.MaxWeapons + before.WeaponSlots;
        foreach (var def in config.Weapons.Weapons)
        {
            var owned = loadout.Weapon(def.Id);
            if (owned == null)
            {
                if (loadout.OwnsWeapon(def) || def.EvolutionOnly || loadout.Weapons.Count >= maxWeapons || def.Weight <= 0f)
                    continue;
                pool.Add((
                    new Card(CardKind.NewWeapon, def.Id, def.Name, 1, def.Desc, [], def.ColorValue, def.Icon),
                    def.Weight * weaponBoost
                ));
            }
            else if (owned.Level < def.MaxLevel && def.HasBranches && owned.Level + 1 == def.BranchLevel)
            {
                // The level-4 choice: one card per branch (dealt together), half the weight each
                for (var b = 0; b < def.Branches.Count; b++)
                {
                    var branch = def.Branches[b];
                    var next = branch.Stats[owned.Level];
                    pool.Add((
                        new Card(
                            CardKind.WeaponBranch,
                            def.Id,
                            branch.Name,
                            owned.Level + 1,
                            branch.Desc,
                            WeaponStats.Delta(owned.Stats, next, def.ParsedKind),
                            def.ColorValue,
                            branch.Icon.Length > 0 ? branch.Icon : def.Icon,
                            b
                        ),
                        MathF.Max(def.Weight, 0.01f) / def.Branches.Count
                    ));
                }
            }
            else if (owned.Level < def.MaxLevel)
            {
                var next = def.StatsAt(owned.Branch, owned.Level + 1);
                pool.Add((
                    new Card(
                        CardKind.WeaponUpgrade,
                        def.Id,
                        def.Name,
                        owned.Level + 1,
                        next.Desc,
                        WeaponStats.Delta(owned.Stats, next, def.ParsedKind),
                        def.ColorValue,
                        owned.BranchDef is { Icon.Length: > 0 } bd ? bd.Icon : def.Icon,
                        owned.EffectiveBranch
                    ),
                    MathF.Max(def.Weight, 0.01f)
                ));
            }
            else if (
                def.EvolutionFor(owned.EffectiveBranch) is { } evo
                && config.FindPassive(evo.RequiresPassive) is { } support
                && loadout.PassiveLevel(evo.RequiresPassive) >= support.MaxLevel
                && config.FindWeapon(evo.Result) is { } result
            )
            {
                pool.Add((
                    new Card(CardKind.Evolution, def.Id, result.Name, 1, result.Desc, [], result.ColorValue, result.Icon, owned.EffectiveBranch),
                    rules.EvolutionWeight
                ));
            }
        }

        foreach (var def in config.Passives.Passives)
        {
            var level = loadout.PassiveLevel(def.Id);
            if (level >= def.MaxLevel || def.Weight <= 0f)
                continue;
            if (level == 0 && def.UsesSlot && loadout.PassiveSlotsUsed >= rules.MaxPassives)
                continue;
            var after = loadout.BuildStats(
                ship,
                loadout.Passives.Where(p => p.Def != def).Select(p => (p.Def, p.Level)).Append((def, level + 1))
            );
            var delta = new List<string>();
            foreach (var stat in Enum.GetValues<Stat>())
                if (MathF.Abs(before[stat] - after[stat]) > 0.0001f)
                    delta.Add($"{StatLabel(stat)} {ShipStats.Format(stat, before[stat])}>{ShipStats.Format(stat, after[stat])}");
            var effect = SupportEffect(def, level, loadout, delta);
            pool.Add((
                new Card(
                    level == 0 ? CardKind.NewPassive : CardKind.PassiveUpgrade,
                    def.Id,
                    def.Name,
                    level + 1,
                    effect,
                    delta,
                    def.ColorValue,
                    def.Icon
                ),
                def.Weight
            ));
        }

        foreach (var def in config.Weapons.Mods)
        {
            var level = loadout.ModLevel(def.Id);
            if (level >= def.MaxLevel || def.Weight <= 0f)
                continue;
            if (level == 0 && loadout.Mods.Count >= rules.MaxMods)
                continue;
            var next = def.Stats[level];
            pool.Add((
                new Card(
                    level == 0 ? CardKind.NewMod : CardKind.ModUpgrade,
                    def.Id,
                    def.Name,
                    level + 1,
                    level == 0 ? def.Desc : next.Desc.Length > 0 ? next.Desc : def.Desc,
                    ModStats.Delta(level == 0 ? null : def.Stats[level - 1], next, def.ParsedEffect),
                    def.ColorValue,
                    def.Icon
                ),
                def.Weight
            ));
        }
        return pool;
    }

    // A new support can grant a rule. Later ranks only advertise what improves.
    private static string SupportEffect(PassiveDef def, int level, Loadout loadout, List<string> delta)
    {
        if (level > 0 && def.Id == "shield")
            return "SHORTER SHIELD RECHARGE";
        if (def.Id == "magnet" && loadout.Weapons.Any(w => w.Warhead != Warhead.Standard))
        {
            var pull = PocketSpaceGame.CoilPull(level + 1);
            delta.Add(level == 0 ? $"PULL {pull}" : $"PULL {PocketSpaceGame.CoilPull(level)}>{pull}");
            return level == 0
                ? $"{def.Desc}. WITH {PocketSpaceGame.CoilCapacity} ORE SPARKS, WARHEADS PULL ROCKS IN"
                : $"{def.Desc}. STRONGER WARHEAD PULL";
        }
        if (level > 0)
            return def.Desc;
        return def.Id switch
        {
            "heavy" when loadout.Weapons.Any(w => w.Warhead != Warhead.Standard)
                => $"{def.Desc}. WARHEADS PASS THROUGH {PocketSpaceGame.WarheadPasses} SMALL ROCKS",
            "servos" => $"{def.Desc}. AIMED HITS MARK TARGETS FOR {WeaponStats.Format(PocketSpaceGame.MarkSeconds)}S",
            "damper" => $"{def.Desc}. AIMED HITS ECHO AFTER {WeaponStats.Format(PocketSpaceGame.DamperDelay)}S",
            _ => def.Desc,
        };
    }

    /// <summary>An upgrade of something the loadout already owns: a weapon level, a passive level or an evolution.</summary>
    public static bool IsOwnedUpgrade(Card card) =>
        card.Kind is CardKind.WeaponUpgrade or CardKind.PassiveUpgrade or CardKind.Evolution or CardKind.WeaponBranch
            or CardKind.ModUpgrade;

    // A branch card's group: every branch card of that weapon in the pool (branch order); otherwise just the card.
    private static List<Card> Group(List<(Card Card, float Weight)> pool, Card card)
    {
        var group = new List<Card>(2);
        if (card.Kind != CardKind.WeaponBranch)
        {
            group.Add(card);
            return group;
        }
        foreach (var (c, _) in pool)
            if (c.Kind == CardKind.WeaponBranch && c.Id == card.Id)
                group.Add(c);
        group.Sort((a, b) => a.Branch.CompareTo(b.Branch));
        return group;
    }

    /// <summary>
    /// Draws up to handSize distinct cards by weight. When the loadout owns anything that can still level (or
    /// evolve), exactly one card is guaranteed to be such an upgrade (picked by weight among them and dealt at a
    /// random position); the others are drawn from the rest of the pool as usual and may be upgrades too. If the
    /// pool runs short, fills with fallback cards (Extra Life only while below maxLives).
    /// </summary>
    public static List<Card> Roll(Loadout loadout, GameConfig config, Random rng, int lives, float time = float.MaxValue)
    {
        var rules = config.LevelUp;
        var pool = Pool(loadout, config);
        if (time < rules.EvolutionTime)
            pool.RemoveAll(p => p.Card.Kind == CardKind.Evolution);
        var hand = new List<Card>(rules.HandSize);
        List<Card>? guaranteed = null;
        if (rules.HandSize > 0)
        {
            var upgrades = pool.FindAll(p => IsOwnedUpgrade(p.Card));
            if (upgrades.Count > 0)
            {
                // A level-4 branch choice counts as one upgrade: both paths are dealt side by side
                guaranteed = Group(pool, upgrades[WeightedIndex(upgrades, rng)].Card);
                if (guaranteed.Count > rules.HandSize)
                    guaranteed.RemoveRange(rules.HandSize, guaranteed.Count - rules.HandSize);
                pool.RemoveAll(p => guaranteed.Contains(p.Card));
            }
        }
        var randomCount = rules.HandSize - (guaranteed?.Count ?? 0);
        while (hand.Count < randomCount && pool.Count > 0)
        {
            var group = Group(pool, pool[WeightedIndex(pool, rng)].Card);
            pool.RemoveAll(p => group.Contains(p.Card));
            if (hand.Count + group.Count <= randomCount)
                hand.AddRange(group); // a branch pair that doesn't fit is skipped
        }
        if (guaranteed != null)
        {
            // At a random boundary that doesn't split another branch pair
            var spots = new List<int>(hand.Count + 1);
            for (var i = 0; i <= hand.Count; i++)
                if (i == 0 || i == hand.Count || !(hand[i - 1].Kind == CardKind.WeaponBranch && hand[i].Kind == CardKind.WeaponBranch && hand[i - 1].Id == hand[i].Id))
                    spots.Add(i);
            hand.InsertRange(spots[rng.Next(spots.Count)], guaranteed);
        }
        foreach (var f in rules.Fallbacks)
        {
            if (hand.Count >= rules.HandSize)
                break;
            if (f.Lives > 0 && lives >= rules.MaxLives)
                continue;
            hand.Add(new Card(CardKind.Fallback, f.Id, f.Name, 0, f.Desc, [], f.ColorValue, f.Icon));
        }
        return hand;
    }

    /// <summary>Index of a weighted random pick (the last entry if float rounding runs past the total).</summary>
    public static int WeightedIndex(List<(Card Card, float Weight)> pool, Random rng)
    {
        var total = 0f;
        foreach (var (_, w) in pool)
            total += w;
        var roll = (float)rng.NextDouble() * total;
        for (var i = 0; i < pool.Count; i++)
        {
            roll -= pool[i].Weight;
            if (roll < 0f)
                return i;
        }
        return pool.Count - 1;
    }

    internal static bool CanEvolve(Card card, Loadout loadout, GameConfig config) =>
        loadout.Weapon(card.Id) is { } w && w.Level == w.Def.MaxLevel && card.Branch == w.EffectiveBranch &&
        w.Def.EvolutionFor(card.Branch) is { } evo && config.FindPassive(evo.RequiresPassive) is { } support &&
        loadout.PassiveLevel(support.Id) >= support.MaxLevel;

    /// <summary>Applies a picked card to the loadout. Returns lives granted (the caller adds them and fallback ore).</summary>
    public static int Apply(Card card, Loadout loadout, GameConfig config)
    {
        switch (card.Kind)
        {
            case CardKind.NewWeapon:
            {
                // Level > 1 only for Starting Cache picks
                var def = config.FindWeapon(card.Id)!;
                loadout.Weapons.Add(new WeaponInstance(def, Math.Clamp(card.Level, 1, def.MaxLevel)));
                return 0;
            }
            case CardKind.WeaponUpgrade:
                loadout.Weapon(card.Id)!.Level = card.Level;
                return 0;
            case CardKind.WeaponBranch:
            {
                var weapon = loadout.Weapon(card.Id)!;
                weapon.Level = card.Level;
                weapon.Branch = card.Branch; // kept for the run; later levels improve this path
                return 0;
            }
            case CardKind.NewMod:
            case CardKind.ModUpgrade:
            {
                var def = config.FindMod(card.Id)!;
                if (loadout.Mod(card.Id) is { } owned)
                    owned.Level = card.Level;
                else
                    loadout.Mods.Add(new ModInstance(def, card.Level));
                return 0;
            }
            case CardKind.Evolution:
            {
                if (!CanEvolve(card, loadout, config))
                    throw new InvalidOperationException("An evolution requires the maxed weapon and matching maxed support.");
                var weapon = loadout.Weapon(card.Id)!;
                weapon.Def = config.FindWeapon(weapon.Def.OfferedEvolution(card.Branch).Result)!;
                weapon.Level = 1;
                weapon.Branch = -1;
                weapon.Cooldown = 0f;
                return 0;
            }
            case CardKind.NewPassive:
            case CardKind.PassiveUpgrade:
            {
                var def = config.FindPassive(card.Id)!;
                var owned = loadout.Passive(card.Id);
                if (owned == null)
                    loadout.Passives.Add(new PassiveInstance(def));
                else
                    owned.Level = card.Level;
                var lives = 0f;
                foreach (var e in def.Effects)
                    if (e.ParsedStat == Stat.Lives)
                        lives += e.Value;
                if (card.Level == 1)
                    foreach (var e in def.FirstLevel)
                        if (e.ParsedStat == Stat.Lives)
                            lives += e.Value;
                return (int)lives;
            }
            default:
                return config.LevelUp.Fallbacks.Find(f => f.Id == card.Id)?.Lives ?? 0;
        }
    }

    public static string StatLabel(Stat stat) =>
        stat switch
        {
            Stat.FireRate => "FIRE RATE",
            Stat.MaxSpeed => "MAX SPEED",
            Stat.TurnSpeed => "TURN",
            Stat.BrakeDrag => "BRAKING",
            Stat.OreMagnet => "ORE MAGNET",
            Stat.XpGain => "XP",
            Stat.OreYield => "EXTRA ORE",
            Stat.ShieldRecharge => "RECHARGE",
            Stat.ExtraLives => "LIVES",
            Stat.Invulnerability => "RESPAWN SHIELD",
            Stat.DeathKeep => "CARGO KEPT ON DEATH",
            Stat.WeaponSlots => "WEAPON SLOTS",
            Stat.RareWeight => "RARE ROCKS",
            Stat.StartingCache => "CACHE",
            Stat.Armor => "ARMOUR",
            Stat.Ram => "RAM DAMAGE",
            _ => stat.ToString().ToUpperInvariant(),
        };
}
