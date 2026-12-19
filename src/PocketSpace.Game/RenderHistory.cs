using System.Numerics;
using System.Runtime.InteropServices;

namespace PocketSpace.Game;

/// <summary>
/// The last pair of fixed ticks. Capture just before the last step, then reuse it across presents.
/// Moving list entries carry their own previous pose, so removals, splits and spawns can't mix identities.
/// These fields never feed back into physics, saves or hit tests.
/// </summary>
public sealed class RenderHistory
{
    private PocketSpaceGame? _game;
    private GamePhase _phase;
    private int _width, _height;
    private bool _docking;
    internal Vector2 ShipPosition;
    internal float ShipAngle, Time, BayScale;
    internal readonly Vector2[] Stars = new Vector2[Starfield.MaxLayers];

    public void Capture(PocketSpaceGame game)
    {
        _game = null;
        if (game.Paused || game.Panel != HubPanel.None || game.Phase is GamePhase.Summary or GamePhase.Title)
            return;
        _game = game;
        _phase = game.Phase;
        _width = game.Width;
        _height = game.Height;
        _docking = game.Docking;
        ShipPosition = game.Ship.Position;
        ShipAngle = game.Ship.Angle;
        Time = game.Time;
        BayScale = game.BayScale;
        for (int i = 0; i < Stars.Length; i++)
            Stars[i] = game.Stars.Offset(i);
        foreach (var rock in game.Asteroids)
            rock.Previous = (rock.Position, rock.Angle);
        foreach (ref var shot in CollectionsMarshal.AsSpan(game.Bullets))
            shot.Previous = shot.Position;
        foreach (ref var shot in CollectionsMarshal.AsSpan(game.EnemyShots))
            shot.Previous = shot.Position;
        foreach (ref var pickup in CollectionsMarshal.AsSpan(game.Pickups))
        {
            pickup.Previous = pickup.Position;
            pickup.PreviousDrone = pickup.Drone;
        }
        foreach (ref var particle in CollectionsMarshal.AsSpan(game.Particles))
            particle.Previous = (particle.Position, particle.Angle);
        foreach (var weapon in game.Loadout.Weapons)
        {
            weapon.PreviousDroneCount = weapon.DroneCount;
            weapon.Drones.AsSpan(0, weapon.DroneCount).CopyTo(weapon.PreviousDrones);
            weapon.PreviousPhase = weapon.Phase;
        }
    }

    internal bool Matches(PocketSpaceGame game) =>
        game == _game && game.Phase == _phase && !game.Paused && game.Panel == HubPanel.None &&
        game.Width == _width && game.Height == _height && (!_docking || game.Docking);
}

/// <summary>Read-only samples of movement. Discrete events, prompts and menus always use the current tick.</summary>
internal readonly struct RenderFrame
{
    private readonly PocketSpaceGame _game;
    private readonly RenderHistory? _history;
    private readonly float _alpha;
    public readonly Vector2 Ship;
    public readonly float Heading, Time, BayScale;

    public RenderFrame(PocketSpaceGame game, RenderHistory? history, float alpha)
    {
        _game = game;
        _history = history != null && history.Matches(game) && alpha < 1 ? history : null;
        _alpha = _history == null ? 1 : Math.Max(0, alpha);
        Ship = Position(_history?.ShipPosition, game.Ship.Position);
        Heading = Angle(_history?.ShipAngle, game.Ship.Angle);
        Time = float.Lerp(_history?.Time ?? game.Time, game.Time, _alpha);
        BayScale = float.Lerp(_history?.BayScale ?? game.BayScale, game.BayScale, _alpha);
    }

    public Vector2 Position(Vector2? previous, Vector2 current, bool wrap = true)
    {
        if (_history == null || previous is not { } start)
            return current;
        if (!wrap)
            return Vector2.Lerp(start, current, _alpha);
        var delta = _game.WrappedDelta(start, current);
        var p = start + delta * _alpha;
        return p.X < 0 || p.X >= _game.Width || p.Y < 0 || p.Y >= _game.Height ? _game.Wrap(p) : p;
    }

    public float Angle(float? previous, float current) => _history != null && previous is { } start
        ? start + MathF.IEEERemainder(current - start, MathF.Tau) * _alpha : current;

    public Vector2 Rock(Asteroid a) => Position(a.Previous?.Position, a.Position,
        !a.Type.Comet && !(a.BossPart != BossPart.None && _game.Boss is { Entering: true }));
    public float Rotation(Asteroid a) => Angle(a.Previous?.Angle, a.Angle);
    public Vector2 Star(int layer, Vector2 offset) => Position(_history?.Stars[layer], offset);
}
