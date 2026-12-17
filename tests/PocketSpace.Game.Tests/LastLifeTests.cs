using System.Numerics;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game.Tests;

/// <summary>The last-life warning: the HUD icon blinks in a round only, and a soft heartbeat (felt lightly) plays once.</summary>
public class LastLifeTests
{
    private const float Dt = 1 / 60f;

    private sealed class RecordingAudio : IGameAudio
    {
        public List<Sfx> Played { get; } = new();

        public void Play(Sfx sfx, float pan = 0f, float pitchJitter = 0f) => Played.Add(sfx);

        public void SetThrust(float level) { }

        public void SetMusic(MusicMode mode, float intensity) { }
    }

    private sealed class RecordingHaptics : IHaptics
    {
        public List<HapticStrength> Played { get; } = new();

        public void Play(HapticStrength strength) => Played.Add(strength);
    }

    // An empty field with no director spawns, starting on the given number of lives
    private static PocketSpaceGame Arena(int lives, bool countdown = false)
    {
        var config = GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));
        config.Difficulty.BudgetBase = 0f;
        config.Difficulty.BudgetPerMinute = 0f;
        config.Difficulty.BudgetPerLevel = 0f;
        config.Ship.Lives = lives;
        var game = new PocketSpaceGame(config, 6);
        game.StartRound(countdown: countdown);
        if (!countdown)
        {
            game.Step(default, Dt); // release the launch fire latch
            game.Asteroids.Clear();
        }
        return game;
    }

    // A rock dropped on the ship: any contact is fatal without a shield
    private static void Crash(PocketSpaceGame game)
    {
        var radius = game.Config.Asteroids.Sizes.Get(AsteroidSize.Large).Radius;
        game.Ship.Invulnerable = 0f;
        game.Asteroids.Add(
            new Asteroid
            {
                Type = game.Config.Asteroids.Types.Find(t => t.Id == "iron")!,
                Size = AsteroidSize.Large,
                Position = game.Ship.Position,
                Radius = radius,
                Hp = 1000f,
                Shape = [new Vector2(radius, 0), new Vector2(0, radius), new Vector2(-radius, 0)],
            }
        );
        var lives = game.Lives;
        game.Step(default, Dt);
        Assert.Equal(lives - 1, game.Lives);
        game.Asteroids.Clear();
    }

    private static void RespawnShip(PocketSpaceGame game)
    {
        for (var i = 0; i < 60 * 10 && !game.Ship.Alive && game.Phase == GamePhase.Playing; i++)
            game.Step(default, Dt);
        Assert.True(game.Ship.Alive);
    }

    [Fact]
    public void DroppingToTheLastLifeBlinksAndPlaysTheHeartbeatOnceTheShipFlies()
    {
        var game = Arena(2);
        var audio = new RecordingAudio();
        game.Audio = audio;
        Assert.Equal(2, game.Lives);
        Assert.False(game.OnLastLife);
        Assert.Equal(GameRenderer.ShipColor, GameRenderer.LifeIconColor(game));

        Crash(game);
        Assert.True(game.OnLastLife);
        Assert.DoesNotContain(Sfx.LastLife, audio.Played); // not over the explosion: it waits for the respawn

        RespawnShip(game);
        Assert.Single(audio.Played, Sfx.LastLife);
        Assert.Contains(Sfx.Respawn, audio.Played);

        // Played once, not looped; the icon blinks between white and warning red
        var colors = new HashSet<uint>();
        for (var i = 0; i < 120; i++)
        {
            game.Ship.Invulnerable = 1e6f;
            game.Step(default, Dt);
            colors.Add(GameRenderer.LifeIconColor(game));
        }
        Assert.Single(audio.Played, Sfx.LastLife);
        Assert.Equal(new HashSet<uint> { GameRenderer.ShipColor, GameRenderer.WarningColor }, colors);
    }

    [Fact]
    public void TheWarningEndsWithTheRoundAndIsNotShownInTheHub()
    {
        var game = Arena(2);
        Crash(game);
        RespawnShip(game);
        Assert.True(game.OnLastLife);

        Crash(game); // out of lives
        Assert.Equal(0, game.Lives);
        Assert.NotEqual(GamePhase.Playing, game.Phase);
        Assert.False(game.OnLastLife);

        // Fleeing home on the last life: no warning once the round is over (hub, summary)
        game = Arena(1);
        Assert.True(game.OnLastLife);
        game.Pause();
        game.ReturnEarly();
        Assert.Equal(1, game.Lives);
        for (var i = 0; i < 60 * 20 && game.Phase != GamePhase.Home; i++)
        {
            game.Step(default, Dt);
            Assert.False(game.OnLastLife);
            Assert.Equal(GameRenderer.ShipColor, GameRenderer.LifeIconColor(game));
        }
    }

    [Fact]
    public void StartingARoundOnOneLifeWarnsAtLaunchAndEveryRound()
    {
        var game = Arena(1, countdown: true);
        var audio = new RecordingAudio();
        game.Audio = audio;
        Assert.Equal(GamePhase.Countdown, game.Phase);
        Assert.True(game.OnLastLife); // the icon blinks during the countdown too
        for (var i = 0; i < 60 * 5 && game.Phase == GamePhase.Countdown; i++)
            game.Step(default, Dt);
        Assert.Equal(GamePhase.Playing, game.Phase);
        game.Step(default, Dt);
        Assert.Single(audio.Played, Sfx.LastLife);

        game.StartRound(countdown: false);
        game.Step(default, Dt);
        Assert.Equal(2, audio.Played.Count(s => s == Sfx.LastLife));
    }

    [Fact]
    public void TheHeartbeatIsFeltAsALightPulse()
    {
        var device = new RecordingHaptics();
        var audio = new RecordingAudio();
        var game = Arena(2);
        game.Audio = new HapticGameAudio(audio, new HapticFeedback(device, () => true, () => game.Time));
        Crash(game);
        device.Played.Clear();
        RespawnShip(game);
        game.Step(default, Dt); // past the respawn shimmer's own pulse spacing
        Assert.Contains(Sfx.LastLife, audio.Played);
        Assert.Contains(HapticStrength.Light, device.Played);
    }
}
