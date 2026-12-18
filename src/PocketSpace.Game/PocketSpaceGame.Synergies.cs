using System.Numerics;

namespace PocketSpace.Game;

public sealed partial class PocketSpaceGame
{
    public const int CoilCapacity = 6;
    internal const int WarheadPasses = 2;
    internal const float MarkSeconds = 1.25f;
    internal const float DamperDelay = 0.25f;
    internal const float DamperCooldown = 0.6f;
    internal static int CoilPull(int level) => 40 + 4 * level;
    public static readonly uint CoilColor = Canvas.ParseHex("#4fe3e0");
    public static readonly uint MarkColor = Canvas.ParseHex("#b9d4ee");
    public int CoilCharge { get; private set; }
    public bool CoilActive
    {
        get
        {
            if (Phase != GamePhase.Playing || Loadout.PassiveLevel("magnet") == 0)
                return false;
            foreach (var w in Loadout.Weapons)
                if (w.Warhead != Warhead.Standard)
                    return true;
            return false;
        }
    }

    private float _coilLock, _echoCooldown, _markTime;
    private Asteroid? _mark;
    public Asteroid? Designated => _mark is { Hp: > 0 } a && Hittable(a) && !BossShielded(a) ? a : null;

    private void ResetSynergies()
    {
        CoilCharge = 0;
        _coilLock = _echoCooldown = _markTime = 0f;
        _mark = null;
    }

    private void UpdateSynergies(float dt)
    {
        _coilLock = MathF.Max(0f, _coilLock - dt);
        _echoCooldown = MathF.Max(0f, _echoCooldown - dt);
        _markTime = MathF.Max(0f, _markTime - dt);
        if (_markTime == 0f || _mark is { Hp: <= 0 })
            _mark = null;
    }

    // Only original gun and forward beam contacts reach this point. A break can leave a fuse
    // on the fragments even when the pilot immediately turns away to dodge.
    private void AimedHit(Asteroid a, float damage, Vector2 velocity, Vector2 at, string? key, HitKind kind = HitKind.Kinetic)
    {
        if (Phase != GamePhase.Playing || a.Hp <= 0f || a.Elite is { Shield: > 0 } || BossShielded(a))
        {
            WeaponHit(a, damage, velocity, at, key, kind);
            return;
        }
        if (_echoCooldown <= 0f && Loadout.PassiveLevel("damper") > 0)
        {
            _echoCooldown = DamperCooldown;
            PrimeEcho(a, new EchoFuse
            {
                Kind = EchoKind.Damper, Delay = DamperDelay, Radius = 32f, Damage = 3f, Color = MarkColor,
            });
        }
        var count = Asteroids.Count;
        WeaponHit(a, damage, velocity, at, key, kind);
        if (Loadout.PassiveLevel("servos") == 0)
            return;

        // A large rock is removed before its children are appended. Transfer at most once,
        // only to a child of this direct shot, never a later split caused by the fuse.
        Asteroid? target = a.Hp > 0f ? a : null;
        if (target == null && a.Size == AsteroidSize.Large && a.BossPart == BossPart.None)
            for (var i = count - 1; i < Asteroids.Count; i++)
                if (target == null || Asteroids[i].Radius > target.Radius)
                    target = Asteroids[i];
        if (target != null)
        {
            _mark = target;
            _markTime = MarkSeconds;
        }
    }

    private Asteroid? MissileTarget(ref Bullet b)
    {
        if (b.Warhead == Warhead.Standard)
            return Designated is { } marked && marked != b.LastHit ? marked : Nearest(b.Position, float.MaxValue, (List<Asteroid>?)null);

        // Re-evaluate on every steering step. A mark or an earlier lock never overrides a tougher target.
        b.Target = null;
        var nearest = float.MaxValue;
        foreach (var a in Asteroids)
        {
            if (a == b.LastHit || a.Hp <= 0 || !Hittable(a) || BossShielded(a))
                continue;
            var distance = WrappedDistanceSq(b.Position, a.Position);
            if (b.Target is not { } best || a.Hp > best.Hp ||
                (a.Hp == best.Hp && (a.Radius > best.Radius || (a.Radius == best.Radius && distance < nearest))))
            {
                nearest = distance;
                b.Target = a;
            }
        }
        return b.Target;
    }

    private void CollectSpark()
    {
        if (_coilLock <= 0f && CoilCharge < CoilCapacity && CoilActive)
            CoilCharge++;
    }

    // Do the pull immediately before the blast, never moving a hazard into the ship's safety zone.
    // The separate list credits only hits the original blast would have missed.
    private readonly List<Asteroid> _drawnIn = [];
    private void GravityBurst(Vector2 centre, float radius)
    {
        const float safe = 50f;
        _drawnIn.Clear();
        if (CoilCharge < CoilCapacity || WrappedDistanceSq(Ship.Position, centre) < safe * safe)
            return;
        CoilCharge = 0;
        _coilLock = 3f;
        if (_balance != null)
            _balance.Source("magnet").Activations++;
        var pull = CoilPull(Loadout.PassiveLevel("magnet"));
        AddEffect(EffectKind.Ring, centre, centre, radius + pull, 0.3f, CoilColor);
        foreach (var a in Asteroids)
        {
            if (a.Elite != null || a.BossPart != BossPart.None || a.Type.Comet || a.Type.Explosion != null)
                continue;
            var delta = WrappedDelta(a.Position, centre);
            var distance = delta.Length();
            if (distance < 0.01f || distance > radius + pull + a.Radius)
                continue;
            var to = Wrap(a.Position + delta * MathF.Min(1f, pull / distance));
            var end = WrappedDistanceSq(Ship.Position, to);
            if (end < safe * safe && end < WrappedDistanceSq(Ship.Position, a.Position))
                continue;
            if (distance > radius + a.Radius)
                _drawnIn.Add(a);
            AddEffect(EffectKind.Arc, a.Position, to, 0f, 0.12f, CoilColor);
            a.Position = to;
        }
    }
}
