using System.Numerics;
using PocketSpace.Game;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game.Tests;

/// <summary>Phase 6b juice: hit-stop, the level-up transition, screen shake (setting, determinism), reduce flashes, prewarm.</summary>
public class JuiceTests : IDisposable
{
    private const float Dt = 1 / 60f;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pocketspace-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static GameConfig Data() => GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));

    private sealed class RecordingAudio : IGameAudio
    {
        public List<Sfx> Played { get; } = new();

        public void Play(Sfx sfx, float pan = 0f, float pitchJitter = 0f) => Played.Add(sfx);

        public void SetThrust(float level) { }

        public void SetMusic(MusicMode mode, float intensity) { }
    }

    // An empty, invulnerable round with no swarms or spawns in the way
    private static PocketSpaceGame Started(GameConfig? config = null, int seed = 5)
    {
        var game = new PocketSpaceGame(config ?? Data(), seed);
        game.StartRound(seed: seed, countdown: false);
        game.Step(default, Dt);
        game.Asteroids.Clear();
        game.Bullets.Clear();
        game.Ship.Invulnerable = 1e6f;
        return game;
    }

    private static Asteroid Rock(PocketSpaceGame game, AsteroidSize size, Vector2 at)
    {
        var rock = new Asteroid
        {
            Type = game.Config.Asteroids.Types.First(t => t.Explosion == null),
            Size = size,
            Position = at,
            Radius = 6f,
            Hp = 0.5f,
            Shape = [new Vector2(6, 0), new Vector2(0, 6), new Vector2(-6, 0)],
        };
        game.Asteroids.Add(rock);
        return rock;
    }

    private static void Shoot(PocketSpaceGame game, Vector2 at) =>
        game.Bullets.Add(new Bullet { Kind = ProjectileKind.Bullet, Position = at, Life = 1f, Damage = 1f });

    // ---------------------------------------------------------------- hit-stop

    [Fact]
    public void LargeBreakFreezesTheRoundForTheHitStopThenResumes()
    {
        var game = Started();
        var stop = game.Config.Juice.HitStop.LargeBreak;
        Assert.InRange(stop, 0.04f, 0.08f);
        var at = game.Ship.Position + new Vector2(80, 0);
        Rock(game, AsteroidSize.Large, at);
        Shoot(game, at);
        game.Step(default, Dt); // the hit breaks the rock and raises the hit-stop
        Assert.Equal(stop, game.HitStopRemaining, 4);

        var time = game.RoundTime;
        var frozen = 0;
        while (game.HitStopRemaining > 0f)
        {
            game.Step(default, Dt);
            frozen++;
            Assert.True(frozen < 30);
        }
        Assert.Equal(time, game.RoundTime); // nothing moved while it held
        Assert.Equal((int)MathF.Ceiling(stop / Dt - 1e-3f), frozen);
        game.Step(default, Dt);
        Assert.True(game.RoundTime > time);
    }

    [Fact]
    public void SmallAndMediumBreaksNeverHitStop()
    {
        var game = Started();
        foreach (var size in new[] { AsteroidSize.Small, AsteroidSize.Medium })
        {
            var at = game.Ship.Position + new Vector2(60, 30);
            Rock(game, size, at);
            Shoot(game, at);
            game.Step(default, Dt);
            Assert.Equal(0f, game.HitStopRemaining);
            game.Asteroids.Clear();
        }
    }

    [Fact]
    public void HitStopsStackOnlyUpToTheCap()
    {
        var game = Started();
        var cfg = game.Config.Juice.HitStop;
        // Five large rocks breaking in one tick (e.g. a Nova) don't add up to a long freeze
        for (var i = 0; i < 5; i++)
        {
            var at = game.Ship.Position + new Vector2(40 + i * 20, -40);
            Rock(game, AsteroidSize.Large, at);
            Shoot(game, at);
        }
        game.Step(default, Dt);
        Assert.Equal(cfg.Max, game.HitStopRemaining, 4);
        game.HitStop(1f);
        Assert.Equal(cfg.Max, game.HitStopRemaining, 4);
        Assert.InRange(cfg.Max, cfg.ShipDeath, 0.1f);
    }

    [Fact]
    public void ShipDeathHitStopsAndShakes()
    {
        var game = Started();
        game.Ship.Invulnerable = 0f;
        Rock(game, AsteroidSize.Small, game.Ship.Position);
        game.Step(default, Dt);
        Assert.False(game.Ship.Alive);
        Assert.Equal(game.Config.Juice.HitStop.ShipDeath, game.HitStopRemaining, 4);
        Assert.True(game.Trauma >= game.Config.Juice.Shake.ShipDeath - 0.05f);
    }

    // ---------------------------------------------------------------- level-up transition

    [Fact]
    public void LevelUpEasesTheSimToAStopThenBackUp()
    {
        var game = Started();
        var audio = new RecordingAudio();
        game.Audio = audio;
        var cfg = game.Config.Juice.LevelUp;
        Assert.InRange(cfg.IntroSeconds, 0.3f, 0.4f);
        Assert.InRange(cfg.OutroSeconds, 0.15f, 0.25f);

        game.AddXp(game.XpToNext);
        Assert.True(game.LevelUpOpen);
        Assert.Equal(LevelUpStage.Intro, game.LevelUpStage);
        Assert.Single(audio.Played, Sfx.LevelUpFanfare);
        Assert.DoesNotContain(Sfx.LevelUp, audio.Played);
        Assert.True(game.LevelUpPulse >= 0f);
        Assert.Contains(game.Shockwaves.Slots.ToArray(), w => w.Active && w.Color == game.Config.Xp.OrbColorValue);

        // Intro: the time-scale falls monotonically to exactly 0 within introSeconds; the round clock slows with it
        var scales = new List<float>();
        var clock = game.RoundTime;
        for (var i = 0; i < 120 && game.LevelUpStage == LevelUpStage.Intro; i++)
        {
            game.Step(new InputState { Fire = true }, Dt);
            scales.Add(game.SimTimeScale);
        }
        Assert.Equal(LevelUpStage.Reveal, game.LevelUpStage);
        Assert.InRange(scales.Count, (int)(cfg.IntroSeconds / Dt) - 1, (int)(cfg.IntroSeconds / Dt) + 2);
        for (var i = 1; i < scales.Count; i++)
            Assert.True(scales[i] <= scales[i - 1]);
        Assert.Equal(0f, scales[^1]);
        var played = game.RoundTime - clock;
        Assert.True(played > 0f && played < cfg.IntroSeconds * 0.6f, $"intro advanced the round {played} s");

        // Reveal: frozen, then the cards are in
        var frozenAt = game.RoundTime;
        var revealSteps = 0;
        while (!game.CardsReady && revealSteps < 120)
        {
            game.Step(default, Dt);
            revealSteps++;
        }
        Assert.Equal(frozenAt, game.RoundTime);
        Assert.InRange(revealSteps, (int)(cfg.RevealSeconds / Dt) - 1, (int)(cfg.RevealSeconds / Dt) + 2);

        // Pick: the sim eases back up over outroSeconds
        game.ChooseCard(0);
        Assert.False(game.LevelUpOpen);
        Assert.Equal(LevelUpStage.Outro, game.LevelUpStage);
        scales.Clear();
        for (var i = 0; i < 120 && game.LevelUpStage == LevelUpStage.Outro; i++)
        {
            game.Step(default, Dt);
            scales.Add(game.SimTimeScale);
        }
        Assert.Equal(LevelUpStage.None, game.LevelUpStage);
        Assert.InRange(scales.Count, (int)(cfg.OutroSeconds / Dt) - 1, (int)(cfg.OutroSeconds / Dt) + 2);
        for (var i = 1; i < scales.Count; i++)
            Assert.True(scales[i] >= scales[i - 1]);
        Assert.Equal(1f, game.SimTimeScale);
    }

    [Fact]
    public void CardInputIsGuardedUntilTheCardsAreFullyIn()
    {
        var game = Started();
        var picks = 0;
        game.Event += (e, _) => picks += e == GameEvent.CardPicked ? 1 : 0;
        game.AddXp(game.XpToNext);
        var selection = game.CardSelection;
        // Mash fire and steer through the intro and reveal: nothing is picked or moved
        var i = 0;
        for (; i < 120 && !game.CardsReady; i++)
        {
            game.Step(new InputState { Fire = i % 2 == 0, Turn = 1f }, Dt);
            Assert.True(game.LevelUpOpen);
            Assert.Equal(selection, game.CardSelection);
        }
        Assert.True(game.CardsReady);
        Assert.Equal(0, picks);
        // Fire still held from before the cards were in doesn't pick: it must be released first
        game.Step(new InputState { Fire = true }, Dt);
        Assert.Equal(0, picks);
        game.Step(default, Dt);
        game.Step(new InputState { Fire = true }, Dt);
        Assert.Equal(1, picks);
    }

    [Fact]
    public void QueuedLevelUpsChainWithoutReplayingTheIntro()
    {
        var game = Started();
        var audio = new RecordingAudio();
        game.Audio = audio;
        game.AddXp(game.Config.Xp.ToNext(1) + game.Config.Xp.ToNext(2) + game.Config.Xp.ToNext(3));
        Assert.Equal(3, game.PendingLevelUps);
        for (var i = 0; i < 120 && !game.CardsReady; i++)
            game.Step(default, Dt);
        for (var pick = 0; pick < 2; pick++)
        {
            game.ChooseCard(0);
            Assert.Equal(LevelUpStage.Reveal, game.LevelUpStage); // straight to the next hand
            Assert.True(game.ChainedReveal);
            Assert.Equal(0f, game.SimTimeScale);
            var steps = 0;
            for (; steps < 120 && !game.CardsReady; steps++)
                game.Step(default, Dt);
            Assert.InRange(steps, 1, (int)(game.Config.Juice.LevelUp.ChainSeconds / Dt) + 2);
        }
        game.ChooseCard(0);
        Assert.Equal(LevelUpStage.Outro, game.LevelUpStage);
        Assert.Single(audio.Played, Sfx.LevelUpFanfare); // the fanfare once, the short arpeggio per chained hand
        Assert.Equal(2, audio.Played.Count(s => s == Sfx.LevelUp));
    }

    [Fact]
    public void LevelUpDuringTheOutroEasesDownFromTheCurrentSpeed()
    {
        var game = Started();
        game.AddXp(game.XpToNext);
        for (var i = 0; i < 120 && !game.CardsReady; i++)
            game.Step(default, Dt);
        game.ChooseCard(0);
        game.Step(default, Dt);
        game.Step(default, Dt);
        var partial = game.SimTimeScale;
        Assert.InRange(partial, 0.001f, 0.99f);
        game.AddXp(game.XpToNext);
        Assert.Equal(LevelUpStage.Intro, game.LevelUpStage);
        game.Step(default, Dt);
        Assert.True(game.SimTimeScale <= partial);
    }

    [Fact]
    public void RoundEndResetsTheTransition()
    {
        var game = Started();
        game.AddXp(game.XpToNext);
        game.Step(default, Dt);
        game.ReturnEarly();
        Assert.Equal(LevelUpStage.None, game.LevelUpStage);
        Assert.Equal(1f, game.SimTimeScale);
        game.StartRound(countdown: false);
        Assert.Equal(LevelUpStage.None, game.LevelUpStage);
        Assert.Equal(0f, game.HitStopRemaining);
    }

    // ---------------------------------------------------------------- screen shake

    [Fact]
    public void ShakeDecaysIsCappedAndOffIsZero()
    {
        var game = Started();
        var s = game.Config.Juice.Shake;
        game.AddShake(5f);
        Assert.Equal(1f, game.Trauma);
        var peak = 0f;
        for (var i = 0; i < 20; i++)
        {
            game.Step(default, Dt);
            peak = MathF.Max(peak, game.ShakeOffset.Length());
            Assert.True(MathF.Abs(game.ShakeOffset.X) <= s.MaxOffset && MathF.Abs(game.ShakeOffset.Y) <= s.MaxOffset);
        }
        Assert.True(peak > 0.3f);
        for (var i = 0; i < 120; i++)
            game.Step(default, Dt);
        Assert.Equal(0f, game.Trauma);
        Assert.Equal(Vector2.Zero, game.ShakeOffset);

        game.AddShake(1f);
        game.Step(default, Dt);
        game.Settings.ScreenShake = false;
        Assert.False(game.ScreenShake);
        Assert.Equal(Vector2.Zero, game.ShakeOffset);
    }

    [Fact]
    public void ScreenShakeSettingDefaultsOnAndPersists()
    {
        var config = Data();
        var game = new PocketSpaceGame(config, 1) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        game.LoadSave();
        Assert.True(game.ScreenShake);
        Assert.Null(game.Settings.ScreenShake);
        game.Settings.ScreenShake = false;
        Assert.True(game.Save());
        Assert.Contains("\"screenShake\": false", File.ReadAllText(Path.Combine(_dir, "save.json")));

        var relaunched = new PocketSpaceGame(config, 1) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        relaunched.LoadSave();
        Assert.False(relaunched.ScreenShake);
        relaunched.Settings.ScreenShake = true;
        Assert.True(relaunched.Save());
        var again = new PocketSpaceGame(config, 1) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        again.LoadSave();
        Assert.True(again.ScreenShake);
        Assert.Contains(SettingsRow.ScreenShake, Enum.GetValues<SettingsRow>());
    }

    [Fact]
    public void ShakeNeverChangesTheSimulation()
    {
        // Same seed and inputs, shake on vs off (and its trauma pumped): the sim must match exactly
        string Run(bool shake)
        {
            var game = new PocketSpaceGame(Data(), 21);
            game.Settings.ScreenShake = shake;
            game.StartRound(seed: 21, countdown: false);
            var pilot = new DemoPilot();
            var sb = new System.Text.StringBuilder();
            for (var tick = 0; tick < 60 * 40; tick++)
            {
                if (tick % 200 == 0)
                    game.AddXp(game.XpToNext);
                if (shake && tick % 37 == 0)
                    game.AddShake(0.5f);
                _ = game.ShakeOffset;
                game.Step(pilot.Read(game), Dt);
                if (game.Phase != GamePhase.Playing)
                    break;
                if (tick % 60 == 0)
                {
                    sb.Append($"{game.RoundTime:R} {game.Ship.Position} {game.Level} {game.AsteroidsBroken} {game.SimTimeScale:R};");
                    foreach (var a in game.Asteroids)
                        sb.Append(a.Position).Append(a.Hp);
                }
            }
            sb.Append(game.Phase).Append(string.Join(',', game.Cargo));
            return sb.ToString();
        }
        Assert.Equal(Run(shake: false), Run(shake: true));
    }

    // ---------------------------------------------------------------- warp + prewarm

    [Fact]
    public void WarpWhitesOutBeforeTheSectorAndClearsOnArrival()
    {
        var game = Started();
        game.ReturnEarly();
        Assert.Equal(0f, game.WhiteOut, 3);
        var peak = 0f;
        for (var i = 0; i < 600 && game.Phase == GamePhase.RoundEnd; i++)
        {
            game.Step(default, Dt);
            peak = MathF.Max(peak, game.WhiteOut);
        }
        Assert.True(peak > 0.7f);
        Assert.Equal(GamePhase.Summary, game.Phase);
        Assert.True(game.ArriveProgress >= 0f); // the white clears over the summary
        for (var i = 0; i < 60; i++)
            game.Step(default, Dt);
        Assert.Equal(-1f, game.ArriveProgress);
    }

    // ---------------------------------------------------------------- reduce flashes

    [Fact]
    public void ReduceFlashesSettingDefaultsOffAndPersists()
    {
        var config = Data();
        var game = new PocketSpaceGame(config, 1) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        game.LoadSave();
        Assert.False(game.ReduceFlashes);
        Assert.Null(game.Settings.ReduceFlashes);
        game.Settings.ReduceFlashes = true;
        Assert.True(game.Save());
        Assert.Contains("\"reduceFlashes\": true", File.ReadAllText(Path.Combine(_dir, "save.json")));

        var relaunched = new PocketSpaceGame(config, 1) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        relaunched.LoadSave();
        Assert.True(relaunched.ReduceFlashes);
        relaunched.Settings.ReduceFlashes = false;
        Assert.True(relaunched.Save());
        var again = new PocketSpaceGame(config, 1) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        again.LoadSave();
        Assert.False(again.ReduceFlashes);
        Assert.Contains(SettingsRow.ReduceFlashes, Enum.GetValues<SettingsRow>());
    }

    // Mean of the brightest channel over the whole canvas (0..255)
    private static double MeanBrightness(Canvas canvas) =>
        canvas.Pixels.Average(p => (double)Math.Max(p & 0xFF, Math.Max((p >> 8) & 0xFF, (p >> 16) & 0xFF)));

    [Fact]
    public void ReduceFlashesWarpsFadeToDarkInsteadOfWhite()
    {
        var game = Started();
        game.ReturnEarly();
        for (var i = 0; i < 600 && game.Phase == GamePhase.RoundEnd && game.WhiteOut < 0.8f; i++)
            game.Step(default, Dt);
        Assert.True(game.WhiteOut >= 0.8f);

        var white = new Canvas(480, 270);
        GameRenderer.Draw(game, white);
        game.Settings.ReduceFlashes = true;
        var dark = new Canvas(480, 270);
        GameRenderer.Draw(game, dark);
        Assert.True(MeanBrightness(white) > 180);
        Assert.True(MeanBrightness(dark) < 40);
    }

    [Fact]
    public void ReduceFlashesDimsHitFlashes()
    {
        var color = Canvas.ParseHex("#4080c0");
        Assert.Equal(GameRenderer.FlashColor, GameRenderer.HitFlash(color, reduce: false));
        Assert.NotEqual(GameRenderer.FlashColor, GameRenderer.HitFlash(color, reduce: true));

        // A rock flashing from a hit: white outlines with the setting off, none with it on
        var game = Started();
        Rock(game, AsteroidSize.Large, new Vector2(200, 120)).Flash = 1f;
        int WhitePixels()
        {
            var canvas = new Canvas(480, 270);
            GameRenderer.Draw(game, canvas);
            return canvas.Pixels.Count(p => (p & 0xFFFFFF) == (GameRenderer.FlashColor & 0xFFFFFF));
        }
        var off = WhitePixels();
        game.Settings.ReduceFlashes = true;
        Assert.True(WhitePixels() < off);
    }

    [Fact]
    public void ReduceFlashesNeverChangesTheSimulation()
    {
        string Run(bool reduce)
        {
            var game = new PocketSpaceGame(Data(), 23);
            game.Settings.ReduceFlashes = reduce;
            game.StartRound(seed: 23, countdown: false);
            var pilot = new DemoPilot();
            var canvas = new Canvas(480, 270);
            var sb = new System.Text.StringBuilder();
            for (var tick = 0; tick < 60 * 30; tick++)
            {
                if (tick % 200 == 0)
                    game.AddXp(game.XpToNext);
                game.Step(pilot.Read(game), Dt);
                if (tick % 10 == 0)
                    GameRenderer.Draw(game, canvas);
                if (game.Phase != GamePhase.Playing)
                    break;
                if (tick % 60 == 0)
                {
                    sb.Append($"{game.RoundTime:R} {game.Ship.Position} {game.Level} {game.AsteroidsBroken};");
                    foreach (var a in game.Asteroids)
                        sb.Append(a.Position).Append(a.Hp);
                }
            }
            sb.Append(game.Phase).Append(string.Join(',', game.Cargo));
            return sb.ToString();
        }
        Assert.Equal(Run(reduce: false), Run(reduce: true));
    }

    [Fact]
    public void PrewarmRunsEveryScreenWithoutTouchingDisk()
    {
        var frames = PocketSpaceGame.Prewarm(Data(), 480, 270);
        Assert.True(frames > 50);
    }
}
