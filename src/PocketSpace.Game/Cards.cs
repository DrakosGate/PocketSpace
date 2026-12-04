namespace PocketSpace.Game;

public enum CardKind
{
    NewWeapon,
    WeaponUpgrade,
    Evolution,
    NewPassive,
    PassiveUpgrade,
    Fallback,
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
    float[][] Icon
)
{
    public string Tag =>
        Kind switch
        {
            CardKind.NewWeapon when Level > 1 => $"NEW LV {Level}",
            CardKind.NewWeapon or CardKind.NewPassive => "NEW",
            CardKind.Evolution => "EVOLUTION",
            CardKind.Fallback => "",
            _ => $"LV {Level}",
        };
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
                if (def.EvolutionOnly || loadout.Weapons.Count >= maxWeapons || def.Weight <= 0f)
                    continue;
                pool.Add((
                    new Card(CardKind.NewWeapon, def.Id, def.Name, 1, def.Desc, [], def.ColorValue, def.Icon),
                    def.Weight * weaponBoost
                ));
            }
            else if (owned.Level < def.MaxLevel)
            {
                var next = def.Stats[owned.Level];
                pool.Add((
                    new Card(
                        CardKind.WeaponUpgrade,
                        def.Id,
                        def.Name,
                        owned.Level + 1,
                        next.Desc,
                        WeaponStats.Delta(owned.Stats, next),
                        def.ColorValue,
                        def.Icon
                    ),
                    MathF.Max(def.Weight, 0.01f)
                ));
            }
            else if (
                def.Evolution is { } evo
                && loadout.PassiveLevel(evo.RequiresPassive) > 0
                && config.FindWeapon(evo.Result) is { } result
            )
            {
                pool.Add((
                    new Card(CardKind.Evolution, def.Id, result.Name, 1, result.Desc, [], result.ColorValue, result.Icon),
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
            pool.Add((
                new Card(
                    level == 0 ? CardKind.NewPassive : CardKind.PassiveUpgrade,
                    def.Id,
                    def.Name,
                    level + 1,
                    def.Desc,
                    delta,
                    def.ColorValue,
                    def.Icon
                ),
                def.Weight
            ));
        }
        return pool;
    }

    /// <summary>An upgrade of something the loadout already owns: a weapon level, a passive level or an evolution.</summary>
    public static bool IsOwnedUpgrade(Card card) =>
        card.Kind is CardKind.WeaponUpgrade or CardKind.PassiveUpgrade or CardKind.Evolution;

    /// <summary>
    /// Draws up to handSize distinct cards by weight. When the loadout owns anything that can still level (or
    /// evolve), exactly one card is guaranteed to be such an upgrade (picked by weight among them and dealt at a
    /// random position); the others are drawn from the rest of the pool as usual and may be upgrades too. If the
    /// pool runs short, fills with fallback cards (Extra Life only while below maxLives).
    /// </summary>
    public static List<Card> Roll(Loadout loadout, GameConfig config, Random rng, int lives)
    {
        var rules = config.LevelUp;
        var pool = Pool(loadout, config);
        var hand = new List<Card>(rules.HandSize);
        Card? guaranteed = null;
        if (rules.HandSize > 0)
        {
            var upgrades = pool.FindAll(p => IsOwnedUpgrade(p.Card));
            if (upgrades.Count > 0)
            {
                guaranteed = upgrades[WeightedIndex(upgrades, rng)].Card;
                pool.RemoveAll(p => ReferenceEquals(p.Card, guaranteed));
            }
        }
        var randomCount = rules.HandSize - (guaranteed != null ? 1 : 0);
        while (hand.Count < randomCount && pool.Count > 0)
        {
            var index = WeightedIndex(pool, rng);
            hand.Add(pool[index].Card);
            pool.RemoveAt(index);
        }
        if (guaranteed != null)
            hand.Insert(rng.Next(hand.Count + 1), guaranteed);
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
            case CardKind.Evolution:
            {
                var weapon = loadout.Weapon(card.Id)!;
                weapon.Def = config.FindWeapon(weapon.Def.Evolution!.Result)!;
                weapon.Level = 1;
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
            _ => stat.ToString().ToUpperInvariant(),
        };
}
