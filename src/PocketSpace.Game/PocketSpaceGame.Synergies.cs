using System.Numerics;

namespace PocketSpace.Game;

public sealed partial class PocketSpaceGame
{
    public const int CoilCapacity = 6;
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
    private void AimedHit(Asteroid a, float damage, Vector2 velocity, Vector2 at, string? key)
    {
        if (Phase != GamePhase.Playing || a.Hp <= 0f || BossShielded(a))
        {
            WeaponHit(a, damage, velocity, at, key);
            return;
        }
        if (_echoCooldown <= 0f && Loadout.PassiveLevel("damper") > 0)
        {
            _echoCooldown = 0.6f;
            PrimeEcho(a, new EchoFuse
            {
                Kind = EchoKind.Damper, Delay = 0.25f, Radius = 32f, Damage = 3f, Color = MarkColor,
            });
        }
        var count = Asteroids.Count;
        WeaponHit(a, damage, velocity, at, key);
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
            _markTime = 1.25f;
        }
    }

    private Asteroid? MissileTarget(ref Bullet b)
    {
        if (Designated is { } marked && marked != b.LastHit)
            return marked;
        if (b.Warhead == Warhead.Standard)
            return Nearest(b.Position, float.MaxValue, (List<Asteroid>?)null);

        // Hold a reachable target instead of orbiting the closest fragment. Prefer armour,
        // large rocks and exposed boss parts inside the forward 120-degree cone.
        var reach = b.Life * b.Velocity.Length();
        if (b.Target is { Hp: > 0 } locked && locked != b.LastHit && Hittable(locked) && !BossShielded(locked)
            && WrappedDistanceSq(b.Position, locked.Position) <= (reach + locked.Radius) * (reach + locked.Radius))
            return locked;
        var best = float.MaxValue;
        b.Target = null;
        foreach (var a in Asteroids)
        {
            if (a == b.LastHit || !Hittable(a) || BossShielded(a))
                continue;
            var delta = WrappedDelta(b.Position, a.Position);
            var distance = delta.Length();
            var score = distance - a.Radius;
            if (score > reach)
                continue;
            if ((a.Size == AsteroidSize.Large || a.Type.Armor > 0 || a.BossPart != BossPart.None)
                && Vector2.Dot(delta, b.Velocity) >= 0.5f * distance * b.Velocity.Length())
                score -= 120f;
            if (score < best)
            {
                best = score;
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
        var pull = 40f + 4f * Loadout.PassiveLevel("magnet");
        AddEffect(EffectKind.Ring, centre, centre, radius + pull, 0.3f, CoilColor);
        foreach (var a in Asteroids)
        {
            if (a.BossPart != BossPart.None || a.Type.Comet || a.Type.Explosion != null)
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
