using System.Numerics;

namespace PocketSpace.Game;

/// <summary>How movement input steers the ship (hub Settings "CONTROLS", saved).</summary>
public enum ControlScheme
{
    /// <summary>Asteroids-style: left/right rotate, up thrusts (default).</summary>
    Classic,

    /// <summary>The input direction is a target heading: the ship turns toward it and thrusts as it lines up.</summary>
    Directional,
}

/// <summary>
/// Input -> ship turn and thrust, shared by the keyboard, gamepad and touch stick. Inertia, drag and the speed cap
/// are the ship physics' job and the same for both schemes.
/// </summary>
public static class ShipSteering
{
    /// <summary>Directional: shorter inputs than this (length of <see cref="InputState.Move"/>) do nothing.</summary>
    public const float DeadZone = 0.15f;

    /// <summary>
    /// The turn (radians, this step) and thrust (0..1) for one step. Classic: Turn x turn rate, Thrust. Directional:
    /// turn toward the input direction the short way round at the classic turn rate, and thrust along the facing
    /// scaled by the input's tilt and by max(0, cos(angle to the target)), so the ship never thrusts away from
    /// where it's asked to go. No input: no turn, no thrust (the ship coasts).
    /// </summary>
    public static (float Turn, float Thrust) Steer(ControlScheme scheme, in InputState input, float angle, float turnSpeed, float dt)
    {
        if (scheme == ControlScheme.Classic)
            return (Math.Clamp(input.Turn, -1f, 1f) * turnSpeed * dt, Math.Clamp(input.Thrust, 0f, 1f));

        var length = input.Move.Length();
        if (length <= DeadZone)
            return (0f, 0f);
        var tilt = Math.Clamp((length - DeadZone) / (1f - DeadZone), 0f, 1f);
        var target = MathF.Atan2(input.Move.X, -input.Move.Y); // Ship.Forward is (sin a, -cos a)
        var error = MathF.IEEERemainder(target - angle, MathF.Tau);
        var maxTurn = turnSpeed * dt;
        var turn = Math.Clamp(error, -maxTurn, maxTurn);
        var alignment = MathF.Max(0f, MathF.Cos(error - turn));
        return (turn, tilt * alignment);
    }

    /// <summary>
    /// <see cref="Steer"/> for a ship with turn inertia (<paramref name="turnAccel"/> rad/s^2 &gt; 0): the turn rate
    /// <paramref name="spin"/> builds up and dies away at that rate instead of following the stick at once. Classic
    /// keeps swinging after the stick is let go; Directional brakes in time to stop on the asked heading.
    /// </summary>
    public static (float Turn, float Thrust) SteerInertial(
        ControlScheme scheme, in InputState input, float angle, ref float spin, float turnSpeed, float turnAccel, float dt)
    {
        if (turnAccel <= 0f)
        {
            spin = 0f;
            return Steer(scheme, input, angle, turnSpeed, dt);
        }
        float want,
            thrust;
        if (scheme == ControlScheme.Classic)
        {
            want = Math.Clamp(input.Turn, -1f, 1f) * turnSpeed;
            thrust = Math.Clamp(input.Thrust, 0f, 1f);
        }
        else
        {
            var length = input.Move.Length();
            if (length <= DeadZone)
            {
                want = 0f;
                thrust = 0f;
            }
            else
            {
                var tilt = Math.Clamp((length - DeadZone) / (1f - DeadZone), 0f, 1f);
                var target = MathF.Atan2(input.Move.X, -input.Move.Y);
                var error = MathF.IEEERemainder(target - angle, MathF.Tau);
                // The fastest rate that can still stop on the target heading
                want = MathF.Sign(error) * MathF.Min(turnSpeed, MathF.Sqrt(2f * turnAccel * MathF.Abs(error)));
                thrust = tilt * MathF.Max(0f, MathF.Cos(error));
            }
        }
        var step = turnAccel * dt;
        spin = spin < want ? MathF.Min(want, spin + step) : MathF.Max(want, spin - step);
        return (spin * dt, thrust);
    }

    /// <summary>
    /// Shapes an analog thrust (0..1) so small stick tilts accelerate gently and full tilt is unchanged:
    /// thrust^<paramref name="curve"/> (ship.json thrustCurve; 1 = linear). Digital thrust (0 or 1) is unaffected.
    /// </summary>
    public static float ThrustResponse(float thrust, float curve) =>
        curve <= 0f || curve == 1f ? thrust : MathF.Pow(Math.Clamp(thrust, 0f, 1f), curve);

    /// <summary>The input that points the ship along <paramref name="heading"/> (radians) with the given tilt.</summary>
    public static Vector2 Direction(float heading, float tilt = 1f) => new Vector2(MathF.Sin(heading), -MathF.Cos(heading)) * tilt;
}
