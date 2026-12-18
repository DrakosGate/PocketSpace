using System.Numerics;
using PocketSpace.Game;

// Baseline pilots auto-fire. The only differences are how they spend steering time and how often they react.
// Classic input still goes through the real hull turn limits, thrust and inertia.
internal sealed class Pilot(string style)
{
    private InputState _previous;

    internal InputState Fly(PocketSpaceGame game, int tick)
    {
        if (style == "slow" && tick % 15 != 0)
            return _previous;
        var ship = game.Ship;
        var cfg = game.Config.Ship;
        var danger = 0.9f;
        var escape = Vector2.Zero;
        var aim = Vector2.Zero;
        var best = float.PositiveInfinity;
        foreach (var rock in game.Asteroids)
        {
            if (!game.Hittable(rock))
                continue;
            var delta = game.WrappedDelta(ship.Position, rock.Position);
            var relative = rock.Velocity - ship.Velocity;
            var t = -Vector2.Dot(delta, relative) / Math.Max(0.001f, relative.LengthSquared());
            var miss = delta + relative * t;
            if (t > 0 && t < danger && miss.Length() < rock.Radius + cfg.Extent + 9)
            {
                danger = t;
                escape = miss.LengthSquared() < 1 ? new(-relative.Y, relative.X) : -miss;
            }
            if (game.BossShielded(rock))
                continue;
            var distance = delta.Length();
            var score = rock.BossPart == BossPart.None ? distance : distance * 0.2f;
            if (score >= best)
                continue;
            best = score;
            var speed = game.Loadout.Weapons[0].Stats.Speed;
            aim = speed > 0 && style != "slow" ? delta + relative * Math.Min(0.65f, distance / speed) : delta;
        }

        var thrust = tick % 480 < 120 ? 0.5f : 0;
        if (style == "evade")
            aim = Vector2.Zero; // coast when safe, never seek a target
        if (style == "collect")
        {
            var nearest = float.PositiveInfinity;
            foreach (var pickup in game.Pickups)
            {
                var delta = game.WrappedDelta(ship.Position, pickup.Position);
                if (delta.LengthSquared() < nearest)
                {
                    nearest = delta.LengthSquared();
                    aim = delta;
                    thrust = 0.8f;
                }
            }
        }
        if (danger < 0.9f && style != "track" && !cfg.Anchored && cfg.RamArc <= 0)
        {
            aim = escape;
            thrust = 1f;
        }
        var angle = MathF.Atan2(aim.X, -aim.Y);
        var error = aim == Vector2.Zero ? 0 : MathF.IEEERemainder(angle - ship.Angle, MathF.Tau);
        var turn = Math.Clamp(error * 5, -1, 1);
        if (cfg.TurnAccel > 0)
            turn = MathF.Sign(error) * Math.Min(1f, MathF.Sqrt(2 * cfg.TurnAccel * MathF.Abs(error)) / game.Stats.TurnSpeed);
        if (game.Controls == ControlScheme.Directional)
        {
            // Just beyond the stick dead zone to rotate while coasting.
            var tilt = Math.Abs(error) < 0.7f ? thrust : 0;
            return _previous = new InputState { Move = aim == Vector2.Zero ? Vector2.Zero : ShipSteering.Direction(angle,
                ShipSteering.DeadZone + Math.Max(0.01f, tilt * (1 - ShipSteering.DeadZone))) };
        }
        return _previous = new InputState { Turn = turn, Thrust = Math.Abs(error) < 0.7f ? thrust : 0 };
    }

    // Draft preferences only. Same tie-break RNG for each seed, independent of game RNG.
    internal static int Pick(PocketSpaceGame game, Random random, string policy)
    {
        var cards = game.Cards!;
        int Score(Card c)
        {
            if (policy == "random")
                return 0;
            if (policy == c.Id)
                return 10;
            if (c.Kind == CardKind.Evolution)
                return 6;
            if (game.Config.FindWeapon(c.Id) is { } w)
            {
                var aimed = w.ParsedKind is WeaponKind.Blaster or WeaponKind.Beam or WeaponKind.Spread;
                var preferred = policy == "aimed" && aimed || policy == "auto" && !aimed;
                return (preferred ? 4 : 1) + (c.Kind == CardKind.NewWeapon ? 0 : 1);
            }
            return 0;
        }
        int best = -1, index = 0, ties = 0;
        for (int i = 0; i < cards.Count; i++)
        {
            int score = Score(cards[i]);
            if (score > best)
                (best, index, ties) = (score, i, 1);
            else if (score == best && random.Next(++ties) == 0)
                index = i;
        }
        return index;
    }
}
