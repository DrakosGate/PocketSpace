using System.Numerics;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

public sealed partial class PocketSpaceGame
{
    public Contract ActiveContract { get; private set; }
    public Experiment ActiveExperiment { get; private set; }
    public int CopperBroken { get; private set; }
    public bool HullDamaged { get; private set; }
    private int _bossMask;
    private bool _wreckLocated;
    private Vector2 _wreckPoint;
    private float _recoveryTime;
    private const float RecoverySeconds = 1.5f;
    public Vector2 WreckPosition => new(_wreckPoint.X * Width, _wreckPoint.Y * Height);
    public bool WreckVisible => Phase == GamePhase.Playing && _wreckLocated && !WreckRecovered && Bank.Hold.Wreck.Count > 0;
    public bool WreckRecovered { get; private set; }
    public bool NearWreck => WreckVisible && WrappedDistanceSq(Ship.Position, WreckPosition) <= 38 * 38;
    public float RecoveryProgress => Math.Clamp(_recoveryTime / RecoverySeconds, 0, 1);
    public string ContractStatus => ActiveContract switch
    {
        Contract.Copper => $"COPPER {Math.Min(100, CopperBroken)}/100",
        Contract.Untouched => HullDamaged ? "HULL HIT" : "HULL INTACT",
        Contract.Hunter => MotherlodesCrackedThisRound > 0 ? "BOSS DOWN" : "HUNT A BOSS",
        _ => ""
    };

    private void BeginExpedition(int seed)
    {
        ActiveContract = Upgrades[Facilities.Office] > 0 ? Bank.Hold.Contract : Contract.None;
        ActiveExperiment = Upgrades[Facilities.Reactor] > 0 ? Bank.Hold.Experiment : Experiment.Off;
        CopperBroken = _bossMask = 0;
        HullDamaged = WreckRecovered = false;
        _recoveryTime = 0;
        _wreckLocated = Upgrades[Facilities.Recovery] > 0 && Bank.Hold.Wreck.Count > 0;
        // A separate stream keeps the seeded asteroid field and card offers unchanged.
        var random = new Random(seed ^ 0x5881ac);
        _wreckPoint = Config.Ship.Anchored ? new(0.5f, 0.5f) :
            new(random.Next(2) == 0 ? 0.22f : 0.78f, random.Next(2) == 0 ? 0.23f : 0.77f);
    }

    // The initial press chooses recovery or warp. Keep the button latched after retrieval
    // or leaving the wreck, so a long press can't accidentally start an extraction.
    private bool RecoverWreck(bool held, float dt)
    {
        if (!held || EmergencyWarp || !NearWreck || _fleeTimer > 0 || _fleeLatched)
        {
            if (_recoveryTime > 0 && held && !EmergencyWarp)
                _fleeLatched = true;
            _recoveryTime = 0;
            return false;
        }
        _recoveryTime += dt;
        if (_recoveryTime >= RecoverySeconds - 0.0001f)
        {
            WreckRecovered = true;
            _recoveryTime = 0;
            _fleeLatched = true;
            _salvage.AddRange(Bank.Hold.Wreck);
            _dropTime = RoundTime;
            AddEffect(EffectKind.Ring, WreckPosition, WreckPosition, 38, 0.5f, GameRenderer.HighlightColor);
            Audio.Play(Sfx.Purchase);
        }
        return true;
    }

    private void FinishExpedition(RoundResult result)
    {
        var hold = Bank.Hold;
        for (int stage = 0; stage < 3; stage++)
            if ((_bossMask & (1 << stage)) != 0)
                hold.Bosses.Add(stage switch { 0 => Config.Boss.Name, 1 => "SPLITJAW", _ => "THE CROWN" });
        foreach (var item in result.Salvage)
            Bank.Modules.Discovered.Add(item.Id);
        hold.Contract = Contract.None;
        hold.Experiment = Experiment.Off;
        if (result.Outcome == RoundOutcome.Died)
        {
            hold.Retired[CurrentShip.Id] = hold.Retired.GetValueOrDefault(CurrentShip.Id) + 1;
            hold.Wreck.Clear();
            hold.WreckHull = CurrentShip.Id;
            // The box itself burns up. Never put saved fittings in both the wreck and inventory.
            var parts = Bank.Modules.Fitted(CurrentShip.Id).Select(f => f.Item).Where(m => m.Id != "box")
                .OrderByDescending(m => m.Rarity).ThenByDescending(m => m.Power).ToList();
            int saved = 0;
            if (Stats[Stat.BlackBox] > 0)
            {
                int limit = new Random(SalvageSeed ^ 0x5b07).NextDouble() < Stats[Stat.BlackBox] ? 2 : 1;
                saved = Math.Min(parts.Count, limit);
                foreach (var part in parts.Take(saved))
                    Bank.Modules.Collect(part);
            }
            hold.Wreck.AddRange(parts.Skip(saved));
            result.BlackBoxSaved = saved;
            result.WreckCount = hold.Wreck.Count;
            return;
        }
        if (WreckRecovered)
        {
            hold.Wreck.Clear();
            hold.WreckHull = "";
        }
        bool completed = ActiveContract switch
        {
            Contract.Copper => CopperBroken >= 100,
            Contract.Untouched => !HullDamaged && result.Outcome == RoundOutcome.Survived,
            Contract.Hunter => result.MotherlodesCracked > 0,
            _ => false
        };
        if (ActiveContract == Contract.None)
            return;
        if (!completed)
        {
            result.ContractReward = "Bounty incomplete";
            return;
        }
        hold.ContractsWon++;
        var random = new Random(SalvageSeed ^ (int)ActiveContract * 0x26a71);
        int roll = random.Next(100);
        if (roll < 4 && result.UnlockedShip == null && NextLockedShip is { } next)
        {
            Bank.FeatMethods.Remove(next.Id);
            Bank.ShipsUnlocked = next.Index + 1;
            result.UnlockedShip = next;
            result.ContractReward = "Bounty hull / " + next.Name;
        }
        else if (roll < 12 && Upgrades[Facilities.Exchange] > 0)
        {
            Bank.Visitor = TraderVisit.Nomad(random.Next(), (int)Stats[Stat.TraderStock]);
            result.ContractReward = "Bounty / Nomad visiting";
        }
        else if (roll < 25)
        {
            var choices = Modules.All.Where(m => m.Rarity != ModuleRarity.Legendary).ToArray();
            var def = choices[random.Next(choices.Length)];
            var (min, max) = def.Range(ModuleRarity.Rare);
            Bank.Modules.Collect(new(def.Id, ModuleRarity.Rare, random.Next(min, max + 1)));
            result.ContractReward = "Bounty / Rare " + def.Name;
        }
        else
        {
            int iron = IronIndex;
            int award = Math.Min(120, Math.Max(0, Stats.BaseCapacity - Bank.Amounts[iron]));
            Bank.Deposit(iron, award, Stats.BaseCapacity);
            result.ContractReward = award == 0 ? "Bounty / Iron storage full" : $"Bounty / +{award} Iron";
        }
    }

    // The captured rocks stay in the field and retain their type, shape and ore.
    private void UpdateOrbits()
    {
        if (Stats[Stat.Gravity] <= 0 || !Ship.Alive)
            return;
        Span<Asteroid?> orbit = _orbit;
        orbit.Clear();
        foreach (var a in Asteroids)
            if (a.Orbit > 0)
                orbit[a.Orbit - 1] = a;
        float radius = Config.Ship.Extent + 22;
        foreach (var a in Asteroids)
        {
            if (a.Orbit != 0 || a.Size != AsteroidSize.Small || a.Elite != null ||
                a.BossPart != BossPart.None || a.Type.Comet || WrappedDistanceSq(Ship.Position, a.Position) > radius * radius)
                continue;
            int free = Array.IndexOf(_orbit, null);
            if (free == -1)
                break;
            a.Orbit = free + 1;
            a.Burn = 0;
            orbit[free] = a;
        }
        for (int i = 0; i < orbit.Length; i++)
        {
            if (orbit[i] is not { } a)
                continue;
            float phase = RoundTime * 3 + i * MathF.Tau / 3;
            var arm = new Vector2(MathF.Cos(phase), MathF.Sin(phase)) * radius;
            a.Position = Wrap(Ship.Position + arm);
            a.Velocity = Ship.Velocity + new Vector2(-arm.Y, arm.X) * 3;
            for (int j = Asteroids.Count - 1; j >= 0; j--)
            {
                var target = Asteroids[j];
                float reach = a.Radius + target.Radius;
                if (!Hittable(target) || target.Elite != null || WrappedDistanceSq(a.Position, target.Position) > reach * reach)
                    continue;
                DamageAsteroid(target, 5 * (1 + Stats[Stat.Gravity]) * WeaponPower, a.Velocity, a.Position, "gravity");
                int index = Asteroids.IndexOf(a);
                if (index >= 0)
                    DestroyAsteroid(index, a.Velocity);
                break;
            }
        }
    }

    private readonly Asteroid?[] _orbit = new Asteroid?[3];
}
