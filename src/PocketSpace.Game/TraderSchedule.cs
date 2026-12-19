using System.Text.Json.Nodes;

namespace PocketSpace.Game;

/// <summary>One shared Exchange. Only settled Belt time advances the next arrival.</summary>
public sealed class TraderSchedule
{
    public const int MaxOffers = 5;
    public static readonly IReadOnlyList<string> Names = Array.AsReadOnly(["Rivet", "Kite", "Vesper"]);
    private readonly int[] _offers = new int[3];
    public int Offers => _offers.Sum();
    public double Seconds { get; private set; }
    internal int? NomadSeed { get; set; }
    public bool NomadDue => NomadSeed.HasValue;

    // All six Ore values divide 24. Each offer reserves one tenth of the next regular draw.
    public static int Cost(int ore) => 24 / TraderVisit.Values[ore];

    internal bool Offer(Inventory bank, int trader, int ore)
    {
        if ((uint)trader >= Names.Count || (uint)ore >= TraderVisit.Values.Count ||
            Offers >= MaxOffers || bank.Amounts[ore] < Cost(ore))
            return false;
        bank.Amounts[ore] -= Cost(ore);
        _offers[trader]++;
        return true;
    }

    // The remaining tenths use the original roll. A Beacon advances empty -> Rivet -> Kite -> Vesper.
    // Index 3 is an empty dock. Keep hundredths for fractional Beacon odds.
    public decimal Percent(int trader, int beacon, int preview = -1)
    {
        decimal bonus = Math.Clamp(beacon, 0, 100) / 5m;
        decimal normal = trader switch { 0 => 20 + bonus, 1 => 20, 2 => 20 + bonus, _ => 40 - 2 * bonus };
        int count = Offers;
        bool extra = (uint)preview < Names.Count && count < MaxOffers;
        int reserved = trader == Names.Count ? 0 : _offers[trader];
        return 10 * (reserved + (extra && preview == trader ? 1 : 0)) + normal * (10 - count - (extra ? 1 : 0)) / 10;
    }

    internal TraderVisit? Return(double elapsed, float interval, int seed, int beacon, int stock)
    {
        Seconds += Math.Max(0, elapsed);
        if (Seconds + 1e-6 < interval)
            return null;
        // One return can host only one visit. A long trip cannot bank instant future rerolls.
        Seconds = 0;
        if (NomadSeed is { } special)
        {
            NomadSeed = null;
            return TraderVisit.Nomad(special, stock);
        }
        int ticket = new Random(seed ^ 0x37d54962).Next(10);
        int trader = 0;
        while (trader < _offers.Length && ticket >= _offers[trader])
            ticket -= _offers[trader++];
        Array.Clear(_offers);
        return trader < Names.Count ? TraderVisit.Invited(seed, trader, stock) : TraderVisit.Roll(seed, beacon, stock);
    }

    internal JsonObject Write() => new()
    {
        ["seconds"] = Seconds, ["nomad"] = NomadSeed,
        ["offers"] = new JsonArray(_offers[0], _offers[1], _offers[2])
    };

    internal void Load(JsonObject? data, float interval)
    {
        if (data?["seconds"] is JsonValue time && time.TryGetValue<double>(out var seconds) && seconds >= 0 && seconds < interval)
            Seconds = seconds;
        if (data?["nomad"] is JsonValue pending && pending.TryGetValue<int>(out int seed))
            NomadSeed = seed;
        if (data?["offers"] is JsonArray { Count: 3 } offers)
            for (int i = 0; i < offers.Count; i++)
                if (offers[i] is JsonValue value && value.TryGetValue<int>(out int n) && n >= 0 && n <= MaxOffers - Offers)
                    _offers[i] = n;
    }
}
