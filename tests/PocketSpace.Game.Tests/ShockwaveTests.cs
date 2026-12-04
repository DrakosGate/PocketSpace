using System.Numerics;
using PocketSpace.Game;

namespace PocketSpace.Game.Tests;

/// <summary>Space-warp shockwaves: sim emission per impact size, the fixed ring buffer, and lifetimes.</summary>
public class ShockwaveTests
{
    private const float Dt = 1 / 60f;
    private static string DataDir => Path.Combine(AppContext.BaseDirectory, "data");

    private static PocketSpaceGame Started(int seed = 3)
    {
        var game = new PocketSpaceGame(GameConfig.LoadDirectory(DataDir), seed);
        game.StartRound(seed: seed, countdown: false);
        game.Asteroids.Clear();
        game.Bullets.Clear();
        game.Shockwaves.Clear();
        game.Ship.Invulnerable = 1e6f;
        return game;
    }

    private static Asteroid Rock(PocketSpaceGame game, AsteroidSize size, float hp, Vector2 at, Func<AsteroidTypeDef, bool>? type = null)
    {
        var rock = new Asteroid
        {
            Type = game.Config.Asteroids.Types.First(type ?? (t => t.Explosion == null)),
            Size = size,
            Position = at,
            Radius = 6f,
            Hp = hp,
            Shape = [new Vector2(6, 0), new Vector2(0, 6), new Vector2(-6, 0)],
        };
        game.Asteroids.Add(rock);
        return rock;
    }

    private static void Shoot(PocketSpaceGame game, Vector2 at, float blast = 0f) =>
        game.Bullets.Add(
            new Bullet
            {
                Kind = blast > 0f ? ProjectileKind.Missile : ProjectileKind.Bullet,
                Position = at,
                Life = 1f,
                Damage = 1f,
                Blast = blast,
            }
        );

    private static List<Shockwave> Active(PocketSpaceGame game)
    {
        var list = new List<Shockwave>();
        foreach (var w in game.Shockwaves.Slots)
            if (w.Active)
                list.Add(w);
        return list.OrderBy(w => w.Serial).ToList();
    }

    private static void AssertPreset(Shockwave w, ShockwavePreset p)
    {
        Assert.Equal(p.Strength, w.Strength);
        Assert.Equal(p.Radius, w.MaxRadius);
    }

    // ---------------------------------------------------------------- emission per impact size

    [Fact]
    public void NonLethalBulletHitRaisesATinyWaveTintedNeutral()
    {
        var game = Started();
        var at = new Vector2(100, 60);
        Rock(game, AsteroidSize.Large, hp: 50f, at);
        Shoot(game, at);
        game.Step(default, Dt);

        var wave = Assert.Single(Active(game));
        AssertPreset(wave, game.Config.Crt.Shockwave.Tiny);
        Assert.Equal(ShockwaveColors.Neutral, wave.Color);
        Assert.True(Vector2.Distance(at, wave.Position) < 1f);
    }

    [Theory]
    [InlineData(AsteroidSize.Small, ShockwaveSize.Small)]
    [InlineData(AsteroidSize.Medium, ShockwaveSize.Medium)]
    [InlineData(AsteroidSize.Large, ShockwaveSize.Large)]
    public void BreaksRaiseOneWavePerRockSizeTintedByType(AsteroidSize size, ShockwaveSize expected)
    {
        var game = Started();
        var at = new Vector2(100, 60);
        var rock = Rock(game, size, hp: 0.5f, at);
        Shoot(game, at);
        game.Step(default, Dt);

        var wave = Assert.Single(Active(game)); // the killing hit doesn't also raise a tiny wave
        AssertPreset(wave, game.Config.Crt.Shockwave.Get(expected));
        Assert.Equal(rock.Type.ColorValue, wave.Color);
    }

    [Fact]
    public void VolatileBreakRaisesOneLargeRedWhiteBlastWave()
    {
        var game = Started();
        var at = new Vector2(240, 60);
        Rock(game, AsteroidSize.Small, hp: 0.5f, at, t => t.Explosion != null);
        Shoot(game, at);
        game.Step(default, Dt);

        var wave = Assert.Single(Active(game));
        Assert.Equal(game.Config.Crt.Shockwave.Large.Strength, wave.Strength);
        Assert.True(wave.MaxRadius >= game.Config.Crt.Shockwave.Large.Radius);
        Assert.Equal(ShockwaveColors.Blast, wave.Color);
    }

    [Fact]
    public void MissileBlastRaisesAMediumWaveAtLeastAsWideAsTheBlast()
    {
        var game = Started();
        var at = new Vector2(100, 60);
        Rock(game, AsteroidSize.Large, hp: 50f, at);
        Shoot(game, at, blast: 80f);
        game.Step(default, Dt);

        var waves = Active(game);
        var blast = waves[0]; // the explosion, then a tiny wave for the non-lethal hit
        Assert.Equal(game.Config.Crt.Shockwave.Medium.Strength, blast.Strength);
        Assert.Equal(80f, blast.MaxRadius);
        Assert.Equal(2, waves.Count);
        AssertPreset(waves[1], game.Config.Crt.Shockwave.Tiny);
    }

    [Fact]
    public void ShipDeathRaisesALargeWave()
    {
        var game = Started();
        game.Ship.Invulnerable = 0f;
        Rock(game, AsteroidSize.Large, hp: 50f, game.Ship.Position);
        game.Step(default, Dt);

        Assert.False(game.Ship.Alive);
        var wave = Assert.Single(Active(game), w => w.Color == ShockwaveColors.Blast); // (plus the rammed rock's hit)
        AssertPreset(wave, game.Config.Crt.Shockwave.Large);
        Assert.True(Vector2.Distance(game.Ship.Position, wave.Position) < 1f);
    }

    [Fact]
    public void EmissionIsDeterministic()
    {
        static string Trace(int seed)
        {
            var game = Started(seed);
            var input = new InputState { Fire = true, Turn = 0.3f };
            var log = new System.Text.StringBuilder();
            game.Step(default, Dt); // fire must be released once after a round starts
            for (var i = 0; i < 1200; i++)
            {
                game.Ship.Invulnerable = 1e6f;
                game.Step(input, Dt);
                if (game.LevelUpOpen)
                    game.ChooseCard(0);
                foreach (var w in game.Shockwaves.Slots)
                    if (w.Active)
                        log.Append($"{w.Serial}:{w.Position.X:F3},{w.Position.Y:F3},{w.Age:F3};");
            }
            Assert.True(game.Shockwaves.Emitted > 0);
            return log.ToString();
        }
        Assert.Equal(Trace(11), Trace(11));
    }

    // ---------------------------------------------------------------- ring buffer

    [Fact]
    public void BufferCapsAtCapacityAndReplacesTheOldestFirst()
    {
        var buffer = new ShockwaveBuffer();
        for (var i = 0; i < 40; i++)
        {
            buffer.Add(new Vector2(i, 0), 1f, 10f, 1f);
            buffer.Update(0.001f);
        }
        Assert.Equal(ShockwaveBuffer.Capacity, buffer.Slots.Length);
        Assert.Equal(ShockwaveBuffer.Capacity, buffer.ActiveCount);
        Assert.Equal(40, buffer.Emitted);
        var xs = new List<float>();
        foreach (var w in buffer.Slots)
            xs.Add(w.Position.X);
        Assert.Equal(Enumerable.Range(40 - ShockwaveBuffer.Capacity, ShockwaveBuffer.Capacity).Select(i => (float)i), xs.Order());
    }

    [Fact]
    public void FreeSlotsAreReusedBeforeReplacingLiveWaves()
    {
        var buffer = new ShockwaveBuffer();
        buffer.Add(Vector2.Zero, 1f, 10f, 0.1f); // expires first
        for (var i = 1; i < ShockwaveBuffer.Capacity; i++)
            buffer.Add(new Vector2(i, 0), 1f, 10f, 5f);
        buffer.Update(0.2f);
        Assert.Equal(ShockwaveBuffer.Capacity - 1, buffer.ActiveCount);
        buffer.Add(new Vector2(99, 0), 1f, 10f, 5f);
        Assert.Equal(ShockwaveBuffer.Capacity, buffer.ActiveCount);
        Assert.Contains(1f, Xs(buffer)); // the oldest live wave survived
        Assert.Contains(99f, Xs(buffer));

        static List<float> Xs(ShockwaveBuffer b)
        {
            var list = new List<float>();
            foreach (var w in b.Slots)
                list.Add(w.Position.X);
            return list;
        }
    }

    [Fact]
    public void AddingAndUpdatingDoesNotAllocate()
    {
        var buffer = new ShockwaveBuffer();
        var settings = new ShockwaveSettings();
        buffer.Add(Vector2.Zero, 1f, 10f, 1f); // warm up (JIT)
        buffer.Update(Dt);
        _ = ShockwaveBuffer.Evaluate(buffer.Slots[0], settings);
        _ = buffer.ActiveCount;

        var before = GC.GetAllocatedBytesForCurrentThread();
        var sum = 0f;
        for (var i = 0; i < 1000; i++)
        {
            buffer.Add(new Vector2(i, i), 1f, 10f, 0.5f);
            buffer.Update(Dt);
            foreach (var w in buffer.Slots)
                sum += ShockwaveBuffer.Evaluate(w, settings).Amplitude;
            sum += buffer.ActiveCount;
        }
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
        Assert.True(sum > 0f);
    }

    [Fact]
    public void GameKeepsAtMostCapacityWavesUnderHeavyFire()
    {
        var game = Started();
        var before = game.Shockwaves.Emitted; // the arrival ripple out of the wormhole
        for (var i = 0; i < 30; i++)
        {
            var at = new Vector2(20 + i * 12, 40);
            Rock(game, AsteroidSize.Large, hp: 50f, at);
            Shoot(game, at);
        }
        game.Step(default, Dt);
        Assert.Equal(30, game.Shockwaves.Emitted - before);
        Assert.Equal(ShockwaveBuffer.Capacity, game.Shockwaves.ActiveCount);
    }

    // ---------------------------------------------------------------- lifetime

    [Fact]
    public void WavesExpandFadeAndExpireAfterTheirDuration()
    {
        var buffer = new ShockwaveBuffer();
        var settings = new ShockwaveSettings();
        buffer.Add(new Vector2(50, 50), 2f, 40f, 0.5f);

        var last = ShockwaveBuffer.Evaluate(buffer.Slots[0], settings);
        Assert.Equal(0f, last.Radius);
        Assert.Equal(0f, last.Amplitude); // fades in, no pop at the centre
        var peaked = false;
        for (var t = 0f; t < 0.49f; t += 0.01f)
        {
            buffer.Update(0.01f);
            var s = ShockwaveBuffer.Evaluate(buffer.Slots[0], settings);
            Assert.True(s.Radius >= last.Radius); // always expanding
            Assert.InRange(s.Radius, 0f, 40f);
            Assert.InRange(s.Fade, 0f, 1f);
            peaked |= s.Fade < last.Fade;
            last = s;
        }
        Assert.True(peaked);
        Assert.Equal(1, buffer.ActiveCount);

        buffer.Update(0.02f);
        Assert.Equal(0, buffer.ActiveCount);
        var end = ShockwaveBuffer.Evaluate(buffer.Slots[0], settings);
        Assert.Equal(0f, end.Amplitude);
        Assert.Equal(0f, end.Fade);
    }

    [Fact]
    public void DurationAndSpeedMultipliersScaleTheLifetime()
    {
        var game = Started();
        game.Config.Crt.Shockwave.DurationMul = 2f;
        game.Config.Crt.Shockwave.SpeedMul = 4f;
        var at = new Vector2(100, 60);
        Rock(game, AsteroidSize.Large, hp: 0.5f, at);
        Shoot(game, at);
        game.Step(default, Dt);
        var wave = Assert.Single(Active(game));
        Assert.Equal(game.Config.Crt.Shockwave.Large.Duration * 0.5f, wave.Duration, 4);
    }

    [Fact]
    public void WavesClearWhenARoundEndsOrStarts()
    {
        var game = Started();
        game.Shockwaves.Add(new Vector2(1, 1), 1f, 10f, 10f);
        game.StartRound(countdown: false);
        // Only the new round's arrival ripple, centred on the ship
        Assert.Equal(1, game.Shockwaves.ActiveCount);
        Assert.Equal(game.Ship.Position, game.Shockwaves.Slots.ToArray().Single(w => w.Active).Position);
    }
}
