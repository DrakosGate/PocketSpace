namespace PocketSpace.Game;

/// <summary>
/// Keep the seeded System.Random sequence used by the balance runner. Each draw the game uses consumes
/// one sample (all integer ranges are small). Replaying those samples on restore lets a background save
/// leave both the live field and the upcoming hands alone. CardRoller accepts a Random.
/// </summary>
internal sealed class RoundRandom(int seed) : Random(seed)
{
    public int Seed { get; } = seed;
    public int Draws { get; private set; }

    public override int Next() { Draws++; return base.Next(); }
    public override int Next(int maxValue) { Draws++; return base.Next(maxValue); }
    public override int Next(int minValue, int maxValue) { Draws++; return base.Next(minValue, maxValue); }
    public override double NextDouble() { Draws++; return base.NextDouble(); }

    public static RoundRandom Sync(SnapshotStream stream, RoundRandom current, bool legacy)
    {
        var initial = stream.Int(current.Seed);
        // v3 stored a new starting seed for each stream. Bound work on damaged or edited files.
        var position = legacy ? 0 : stream.Count(current.Draws, 20_000_000);
        if (!stream.Reading)
            return current;
        var restored = new RoundRandom(initial);
        for (var i = 0; i < position; i++)
            restored.Next();
        return restored;
    }
}
