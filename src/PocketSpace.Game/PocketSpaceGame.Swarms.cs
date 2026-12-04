using System.Numerics;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

// Swarm events (GDD 7.3): at configured round times a ring of small/medium rocks converges from the
// edges toward the ship, telegraphed by edge markers for swarmWarning seconds.
public sealed partial class PocketSpaceGame
{
    private int _nextSwarm;
    private readonly List<Vector2> _swarmMarkers = new();

    /// <summary>Edge positions of the incoming swarm while its warning is showing (empty otherwise).</summary>
    public IReadOnlyList<Vector2> SwarmMarkers => _swarmMarkers;

    /// <summary>Swarms spawned this round.</summary>
    public int SwarmsSpawned { get; private set; }

    /// <summary>Types of the rocks in the most recent swarm (tests / debugging).</summary>
    public List<AsteroidTypeDef> LastSwarmTypes { get; } = new();

    private void UpdateSwarms()
    {
        var diff = Config.Difficulty;
        if (_nextSwarm >= diff.Swarms.Count)
            return;
        var swarm = diff.Swarms[_nextSwarm];
        if (_swarmMarkers.Count == 0 && RoundTime >= swarm.Time - diff.SwarmWarning)
        {
            var count = _rng.Next(swarm.CountMin, Math.Max(swarm.CountMin, swarm.CountMax) + 1);
            count = Math.Max(1, (int)MathF.Round(count * ActiveProfile.SwarmMul)); // sector profile
            var start = Rand(0f, MathF.Tau);
            for (var i = 0; i < count; i++)
                _swarmMarkers.Add(EdgePoint(start + i * MathF.Tau / count));
            Event?.Invoke(GameEvent.SwarmWarning, Centre);
            Audio.Play(Sfx.SwarmSiren);
        }
        if (_swarmMarkers.Count > 0 && RoundTime >= swarm.Time)
        {
            SpawnSwarm(swarm);
            _swarmMarkers.Clear();
            _nextSwarm++;
        }
    }

    private void SpawnSwarm(SwarmDef swarm)
    {
        LastSwarmTypes.Clear();
        var rare = swarm.Rare.Select(id => Config.Asteroids.Types.Find(t => t.Id == id)).FirstOrDefault(t => t != null);
        var target = Ship.Alive ? Ship.Position : Centre;
        for (var i = 0; i < _swarmMarkers.Count; i++)
        {
            if (Asteroids.Count >= MaxAsteroids && !(i == 0 && rare != null))
                break;
            var type = i == 0 && rare != null ? rare : PickType();
            var size = _rng.NextDouble() < swarm.MediumChance ? AsteroidSize.Medium : AsteroidSize.Small;
            var position = _swarmMarkers[i];
            var direction = WrappedDelta(position, target);
            direction = direction.LengthSquared() > 0.01f ? Vector2.Normalize(direction) : RandomDirection();
            Asteroids.Add(CreateAsteroid(type, size, position, direction)); // speed follows the round ramp
            LastSwarmTypes.Add(type);
        }
        SwarmsSpawned++;
        Event?.Invoke(GameEvent.SwarmSpawned, target);
        AddShake(Config.Juice.Shake.Swarm);
    }

    /// <summary>Where a ray from the centre at this angle leaves the playfield.</summary>
    private Vector2 EdgePoint(float angle)
    {
        var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        var tx = MathF.Abs(dir.X) > 1e-4f ? (Width / 2f - 1f) / MathF.Abs(dir.X) : float.MaxValue;
        var ty = MathF.Abs(dir.Y) > 1e-4f ? (Height / 2f - 1f) / MathF.Abs(dir.Y) : float.MaxValue;
        return Centre + dir * MathF.Min(tx, ty);
    }
}
