namespace PocketSpace.Game;

/// <summary>
/// A simple autopilot (aim at the nearest rock, fire in bursts, occasional thrust). Used for
/// smoke tests and soak runs; a candidate for an attract mode later.
/// </summary>
public sealed class DemoPilot
{
    private int _tick;
    private int _inRange;

    /// <summary>Holds Interact from 2 s into each round, so the 5 s flee warp ends it (smoke tests).</summary>
    public bool Flee { get; init; }

    /// <summary>After each round, flies to the base and buys the cheapest affordable Workshop upgrade (smoke tests).</summary>
    public bool Shop { get; init; }

    /// <summary>Steers away from rocks on a collision course (a stand-in for a typical player in the balance sim).</summary>
    public bool Dodge { get; init; }

    /// <summary>Wormhole id to always launch from; null cycles through them (round N uses wormhole N mod count).</summary>
    public string? Wormhole { get; init; }

    /// <summary>The wormhole the pilot flies to next.</summary>
    public int TargetWormhole(PocketSpaceGame game)
    {
        var count = game.Wormholes.Count;
        var fixedIndex = Wormhole == null ? -1 : game.Config.Difficulty.Wormholes.FindIndex(w => w.Id == Wormhole);
        var target = fixedIndex >= 0 ? fixedIndex : game.Bank.RoundsPlayed % Math.Max(1, count);
        return game.CanLaunch(target) ? target : 0;
    }

    private int _shoppedAfterRound;
    private int _upgradesAtOpen = -1;
    private int _waitTicks;
    private int _closeTick;

    public InputState Read(PocketSpaceGame game)
    {
        _tick++;
        if (game.Phase == GamePhase.Home)
            return Hub(game);
        // Start (or restart) the game: fire must be pressed, not held
        if (game.Phase != GamePhase.Playing)
            return new InputState { Fire = _tick % 20 < 10 };

        // Level-up cards: nudge the highlight a pseudo-random number of steps, release, then press fire
        if (game.LevelUpOpen && game.LevelUpStage != LevelUpStage.Intro)
        {
            var t = _tick % 48;
            if (PreferredCard(game) is var want and >= 0)
            {
                // Walk the highlight to the preferred card (one step per press), then release and press fire
                if (game.CardSelection != want)
                    return new InputState { Turn = _tick % 8 < 4 ? MathF.Sign(want - game.CardSelection) : 0f };
                return new InputState { Fire = t >= 36 };
            }
            return new InputState
            {
                Turn = t < 24 && (t / 6 + _tick / 48) % 3 == 0 ? 1f : 0f,
                Fire = t >= 36,
            };
        }

        Asteroid? nearest = null;
        var best = float.MaxValue;
        Asteroid? bossPart = null;
        var bossBest = float.MaxValue;
        foreach (var a in game.Asteroids)
        {
            var d = game.WrappedDistanceSq(game.Ship.Position, a.Position);
            if (a.BossPart != BossPart.None)
            {
                // The Motherlode: its nearest segment, or the core once exposed (never the armoured core)
                if (!game.BossShielded(a) && game.Hittable(a) && d < bossBest)
                {
                    bossBest = d;
                    bossPart = a;
                }
                continue;
            }
            if (d < best)
            {
                best = d;
                nearest = a;
            }
        }
        // Fight the boss unless a normal rock is close
        if (bossPart != null && (nearest == null || best > 45f * 45f))
            nearest = bossPart;
        var state = new InputState
        {
            Fire = _tick % 150 < 135, // mostly held (weapons fire while held), with short releases
            Thrust = _tick / 120 % 4 == 0 ? 0.5f : 0f,
            Interact = Flee && game.RoundTime > 2f,
        };
        float? heading = null;
        if (nearest != null)
        {
            var to = game.WrappedDelta(game.Ship.Position, nearest.Position);
            var want = MathF.Atan2(to.X, -to.Y);
            heading = want;
            state.Turn = TurnToward(game, MathF.IEEERemainder(want - game.Ship.Angle, MathF.Tau), 3f);
        }
        // A ship that rams (the Swordfish) meets rocks head on instead of dodging them
        var rams = game.Config.Ship.RamArc > 0f && game.Config.Ship.RamDamage > 0f;
        if (Dodge && !rams && game.Ship.Alive && Threat(game) is { } escape)
        {
            // Turn toward the escape direction and burn once roughly lined up; keep shooting
            heading = MathF.Atan2(escape.X, -escape.Y);
            var error = MathF.IEEERemainder(heading.Value - game.Ship.Angle, MathF.Tau);
            state.Turn = TurnToward(game, error, 4f);
            state.Thrust = MathF.Abs(error) < 0.7f ? 1f : 0f;
        }
        state.Move = Directional(heading, state.Thrust);
        return state;
    }

    // Classic turn input toward a heading error: proportional, or for a ship with turn inertia (turnAccel) the rate
    // that can still stop on the heading, so it doesn't swing past it forever
    private static float TurnToward(PocketSpaceGame game, float error, float gain)
    {
        var cfg = game.Config.Ship;
        if (cfg.TurnAccel <= 0f)
            return Math.Clamp(error * gain, -1f, 1f);
        var speed = game.Stats.TurnSpeed;
        var accel = cfg.TurnAccel * speed / MathF.Max(0.01f, cfg.TurnSpeed);
        var want = MathF.Sign(error) * MathF.Min(speed, MathF.Sqrt(2f * accel * MathF.Abs(error)) * 0.8f);
        return Math.Clamp(want / MathF.Max(0.01f, speed), -1f, 1f);
    }

    // Hub: after a round, shop at the base if something is affordable; then fly to the next wormhole in the cycle
    // (shooting on the way) and press Interact to launch the next round
    private InputState Hub(PocketSpaceGame game)
    {
        if (game.WorkshopOpen)
            return Workshop(game);
        if (game.Paused)
            return new InputState { Fire = _tick % 20 < 10 };
        if (game.Departing)
            return default;
        var shopping = Shop && game.Bank.RoundsPlayed > _shoppedAfterRound && Cheapest(game) != null;
        var target = shopping ? HubTarget.Base : HubTarget.Wormhole;
        var wormhole = TargetWormhole(game);
        if (game.NearbyTarget == target && (shopping || game.NearbyWormhole == wormhole))
        {
            // Linger a moment (shows the prompt), then press Interact
            _inRange++;
            return new InputState { Interact = _inRange > 45 && (!shopping || _tick % 20 < 10) };
        }
        _inRange = 0;
        var to = game.WrappedDelta(game.Ship.Position, shopping ? game.BasePosition : game.WormholePositions[wormhole]);
        if (game.Config.Ship.TurnAccel > 0f)
        {
            // A heavy-turning ship drifts past: steer the velocity instead (toward the speed it should have there)
            var distance = to.Length();
            var desired = distance > 1f ? to / distance * MathF.Min(60f, distance * 0.6f) : System.Numerics.Vector2.Zero;
            var correction = desired - game.Ship.Velocity;
            if (correction.LengthSquared() > 4f)
                to = correction;
        }
        var heading = MathF.Atan2(to.X, -to.Y);
        var error = MathF.IEEERemainder(heading - game.Ship.Angle, MathF.Tau);
        var thrust = MathF.Abs(error) < 0.4f && (game.Config.Ship.TurnAccel > 0f || game.Ship.Velocity.Length() < 60f) ? 1f : 0f;
        return new InputState
        {
            Turn = TurnToward(game, error, 3f),
            Thrust = thrust,
            Move = Directional(heading, thrust),
            Fire = _tick % 30 < 20,
        };
    }

    // Workshop: walk the highlight to the cheapest affordable node, hold fire until it's bought, then close
    private InputState Workshop(PocketSpaceGame game)
    {
        if (game.HoldMapOpen)
            return game.Docking ? default : _shoppedAfterRound == game.Bank.RoundsPlayed
                ? new InputState { Back = _tick % 2 == 0 }
                : new InputState { Confirm = _tick % 2 == 0 };
        var owned = game.Upgrades.All.Values.Sum();
        if (_upgradesAtOpen < 0)
        {
            _upgradesAtOpen = owned;
            _waitTicks = 0;
        }
        var target = Cheapest(game);
        if (++_waitTicks < 60)
            return default; // look at the Workshop for a second first
        if (owned > _upgradesAtOpen || target == null || _waitTicks > 60 * 20)
        {
            // Bought (or nothing to buy): linger on the result, then close with Interact
            _shoppedAfterRound = game.Bank.RoundsPlayed;
            if (_closeTick == 0)
                _closeTick = _tick + 60;
            var close = _tick > _closeTick && _tick % 40 < 20;
            if (close)
            {
                _upgradesAtOpen = -1;
                _closeTick = 0;
            }
            return new InputState { Interact = close };
        }
        if (game.WorkshopSelected is not { } selected)
            return new InputState { Vertical = _tick % 6 < 3 ? 1f : 0f }; // off the ship picker, into the tree
        if (selected != target)
        {
            // One step per press: alternate pressed / released ticks
            var press = _tick % 6 < 3;
            if (selected.BranchIndex != target.BranchIndex)
                return new InputState { Turn = press ? MathF.Sign(target.BranchIndex - selected.BranchIndex) : 0f };
            return new InputState { Vertical = press ? MathF.Sign(target.Row - selected.Row) : 0f };
        }
        // Release once, then hold fire through the hold-to-buy charge
        return new InputState { Fire = _waitTicks % 120 > 10 };
    }

    /// <summary>
    /// The card the pilot goes for, or -1 to pick pseudo-randomly: a level-4 branch (path A or B alternating by level,
    /// so both get exercised), else a weapon mod (new or upgrade) on even levels and a weapon level on odd ones.
    /// </summary>
    public static int PreferredCard(PocketSpaceGame game)
    {
        if (game.Cards is not { } cards)
            return -1;
        var path = game.Level % 2;
        var branch = -1;
        for (var i = 0; i < cards.Count; i++)
            if (cards[i].Kind == CardKind.WeaponBranch && (branch < 0 || cards[i].Branch == path))
                branch = i;
        if (branch >= 0)
            return branch;
        var want = game.Level % 2 == 0 ? CardKind.NewMod : CardKind.WeaponUpgrade; // mods, or levels toward a branch
        for (var i = 0; i < cards.Count; i++)
            if (cards[i].Kind == want || (want == CardKind.NewMod && cards[i].Kind == CardKind.ModUpgrade))
                return i;
        return -1;
    }

    /// <summary>Direction to flee the rock that will hit the ship soonest (within 0.9 s), or null.</summary>
    private static System.Numerics.Vector2? Threat(PocketSpaceGame game)
    {
        var ship = game.Ship;
        var soonest = 0.9f;
        System.Numerics.Vector2? escape = null;
        foreach (var a in game.Asteroids)
        {
            var d = game.WrappedDelta(ship.Position, a.Position);
            var v = a.Velocity - ship.Velocity;
            var speedSq = v.LengthSquared();
            var t = speedSq > 1e-3f ? Math.Clamp(-System.Numerics.Vector2.Dot(d, v) / speedSq, 0f, 1f) : 0f;
            var closest = d + v * t;
            var reach = a.Radius + game.Config.Ship.Radius + 9f;
            if (closest.LengthSquared() > reach * reach || t >= soonest)
                continue;
            soonest = t;
            // Away from where the rock will be; if it's dead centre, sideways to its path
            escape = closest.LengthSquared() > 1f
                ? System.Numerics.Vector2.Normalize(-closest)
                : System.Numerics.Vector2.Normalize(new System.Numerics.Vector2(-v.Y, v.X) + new System.Numerics.Vector2(0.01f, 0f));
        }
        return escape;
    }

    /// <summary>The cheapest node the bank can buy now (by total ore), or null.</summary>
    private static UpgradeDef? Cheapest(PocketSpaceGame game)
    {
        UpgradeDef? best = null;
        var bestCost = int.MaxValue;
        foreach (var def in game.Config.Upgrades.Upgrades)
        {
            if (game.WorkshopStatus(def) != PurchaseStatus.Ok)
                continue;
            var cost = UpgradeRules.NextCost(game.Config.Upgrades, def, game.Upgrades).Sum();
            if (cost < bestCost)
            {
                best = def;
                bestCost = cost;
            }
        }
        return best;
    }

    // The same intent for the Directional scheme: point at the heading; a light push (just past the dead zone)
    // turns with next to no thrust, a full one burns
    private static System.Numerics.Vector2 Directional(float? heading, float thrust) =>
        heading is { } h ? ShipSteering.Direction(h, thrust > 0f ? 1f : ShipSteering.DeadZone + 0.02f) : default;
}
