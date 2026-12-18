using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;

namespace PocketSpace.Game.Tests;

/// <summary>The Motherlode boss (HIGH RISK only) and the Brutal logo splash.</summary>
public sealed class BossTests : IDisposable
{
    private const float Dt = 1 / 60f;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pocketspace-boss-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    private static GameConfig Config() => GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));

    private static object? Call(PocketSpaceGame game, string method, params object[] args) =>
        typeof(PocketSpaceGame).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance, args.Select(a => a.GetType()).ToArray())!
            .Invoke(game, args);

    private static void Damage(PocketSpaceGame game, Asteroid a, float damage) =>
        Call(game, "DamageAsteroid", a, damage, Vector2.Zero, a.Position, "test");

    /// <summary>A HIGH RISK round started a hair before the boss's spawn time; one step warns and spawns it.</summary>
    private static PocketSpaceGame WithBoss(int seed = 3)
    {
        var game = new PocketSpaceGame(Config(), seed);
        game.RoundStartTime = game.Config.Boss.SpawnTime - 0.001f;
        game.StartRound(countdown: false, sector: "hard");
        game.Ship.Invulnerable = 1e6f;
        game.Step(default, Dt);
        Assert.NotNull(game.Boss);
        return game;
    }

    // ---------------------------------------------------------------- spawning

    [Fact]
    public void OnlyHighRiskHasTheBossFlag()
    {
        var wormholes = Config().Difficulty.Wormholes;
        Assert.Equal(["hard"], wormholes.Where(w => w.Boss).Select(w => w.Id));
    }

    [Theory]
    [InlineData("calm", false)]
    [InlineData("standard", false)]
    [InlineData("hard", true)]
    public void TheBossWarnsAndSpawnsOnlyInHighRiskAtTheConfiguredTime(string sector, bool expected)
    {
        var game = new PocketSpaceGame(Config(), 9);
        var cfg = game.Config.Boss;
        game.RoundStartTime = cfg.SpawnTime - cfg.WarningSeconds - 1.5f;
        game.StartRound(countdown: false, sector: sector);
        var pilot = new DemoPilot(); // picks level-up cards so the clock keeps running
        float? warnedAt = null, spawnedAt = null;
        for (var i = 0; i < 60 * 60 && game.RoundTime < cfg.SpawnTime + 1f && game.Phase == GamePhase.Playing; i++)
        {
            game.Ship.Invulnerable = 1e6f;
            game.Step(pilot.Read(game), Dt);
            if (warnedAt == null && game.BossWarningActive)
                warnedAt = game.RoundTime;
            if (spawnedAt == null && game.Boss != null)
                spawnedAt = game.RoundTime;
        }
        Assert.True(game.RoundTime >= cfg.SpawnTime + 1f, "the round reached the spawn time");
        if (!expected)
        {
            Assert.Null(warnedAt);
            Assert.Null(spawnedAt);
            Assert.DoesNotContain(game.Asteroids, a => a.BossPart != BossPart.None);
            return;
        }
        Assert.InRange(warnedAt!.Value, cfg.SpawnTime - cfg.WarningSeconds, cfg.SpawnTime - cfg.WarningSeconds + 2 * Dt);
        Assert.InRange(spawnedAt!.Value, cfg.SpawnTime, cfg.SpawnTime + 2 * Dt);
        var boss = game.Boss!;
        Assert.Equal(cfg.Segments, boss.Segments.Count);
        Assert.Equal(cfg.Segments + 1, game.Asteroids.Count(a => a.BossPart != BossPart.None));
    }

    [Fact]
    public void TheBossIsSizedToTheCanvasEntersFromTheWarnedEdgeAndDriftsStraight()
    {
        var game = WithBoss();
        var boss = game.Boss!;
        var large = game.Config.Asteroids.Sizes.Large.Radius * 0.92f;
        Assert.True(boss.Radius > large * 2f, "huge");
        Assert.True(boss.Radius * 2f < Math.Min(game.Width, game.Height) * 0.5f, "fits the canvas");
        Assert.True(boss.Entering);
        // It starts just outside the warned entry point, heading in; its parts there can't hit or be hit
        Assert.True(Vector2.Distance(boss.Centre + boss.Velocity / boss.Velocity.Length() * (boss.Radius + 2f), game.BossEntry) < 1f);
        var velocity = boss.Velocity;
        Assert.Equal(game.Config.Boss.Speed, velocity.Length(), 3);
        for (var i = 0; i < 60 * 30; i++)
        {
            game.Ship.Invulnerable = 1e6f;
            game.Step(default, Dt);
            if (game.LevelUpOpen)
                break;
        }
        Assert.Equal(velocity, game.Boss!.Velocity); // straight, no steering
        Assert.False(game.Boss.Entering); // fully on screen by now; it wraps from here
        Assert.All(game.Boss.Segments, s => Assert.Equal(velocity, s.Velocity)); // one rigid body
    }

    [Fact]
    public void TheBossTakesBudgetWhileAliveSoFewerNormalRocksSpawn()
    {
        var game = WithBoss();
        var normal = game.Asteroids.Where(a => a.BossPart == BossPart.None)
            .Sum(a => game.Config.Asteroids.Sizes.Get(a.Size).Cost * a.Type.ThreatMul);
        Assert.Equal(normal + game.Config.Boss.BudgetCost, game.ThreatCurrent, 3);
    }

    // ---------------------------------------------------------------- segments and the core

    [Fact]
    public void TheCoreOnlyTakesDamageOnceEnoughSegmentsAreGone()
    {
        var game = WithBoss();
        var boss = game.Boss!;
        var cfg = game.Config.Boss;
        var core = boss.Core;
        var hp = core.Hp;
        Assert.True(game.BossShielded(core));
        Damage(game, core, 1000f);
        Assert.Equal(hp, core.Hp); // armoured
        Assert.Same(boss, game.Boss);

        for (var i = 0; i < cfg.CoreExposedAfter; i++)
        {
            Assert.False(boss.CoreExposed);
            var segment = boss.Segments[0];
            var type = segment.Type;
            var rocks = game.Asteroids.Count;
            var pickups = game.Pickups.Count(p => p.Kind == PickupKind.Ore && p.Resource == type.ResourceIndex);
            Damage(game, segment, 1000f);
            Assert.DoesNotContain(segment, game.Asteroids);
            Assert.DoesNotContain(segment, boss.Segments);
            // Breaks into normal rocks of its type (ore and XP drop as usual)
            Assert.Equal(rocks - 1 + cfg.SegmentChildren, game.Asteroids.Count);
            Assert.Equal(cfg.SegmentChildren, game.Asteroids.Count(a => a.Type == type && a.Size == cfg.ChildSize && a.BossPart == BossPart.None));
            Assert.True(game.Pickups.Count(p => p.Kind == PickupKind.Ore && p.Resource == type.ResourceIndex) > pickups);
            if (i < cfg.CoreExposedAfter - 1)
            {
                Damage(game, core, 1000f);
                Assert.Equal(hp, core.Hp);
            }
            game.Asteroids.RemoveAll(a => a.BossPart == BossPart.None && a.Type == type); // keep counting simple
        }
        Assert.True(boss.CoreExposed);
        Assert.False(game.BossShielded(core));
        Damage(game, core, 5f);
        Assert.Equal(hp - 5f, core.Hp);
        Assert.Same(boss, game.Boss);
    }

    [Fact]
    public void RammingTheBossKillsTheShipButDoesNotBreakIt()
    {
        var game = WithBoss();
        var segment = game.Boss!.Segments[0];
        var lives = game.Lives;
        game.Boss.Entering = false; // as if fully on screen
        game.Ship.Invulnerable = 0f;
        game.Ship.Position = segment.Position;
        Call(game, "Collide");
        Assert.Equal(lives - 1, game.Lives);
        Assert.Contains(segment, game.Asteroids);
        Assert.Contains(segment, game.Boss.Segments);
    }

    [Fact]
    public void CrackingTheCorePaysOutAndIsSavedInTheStats()
    {
        Directory.CreateDirectory(_dir);
        var game = WithBoss();
        game.Saves = new SaveSystem(new FileSaveStorage(_dir));
        var boss = game.Boss!;
        var cfg = game.Config.Boss;
        for (var i = 0; i < cfg.CoreExposedAfter; i++)
            Damage(game, boss.Segments[0], 1000f);
        var attached = boss.Segments.ToList();
        game.Pickups.Clear();
        var normalBefore = game.Asteroids.Where(a => a.BossPart == BossPart.None).ToList();

        Damage(game, boss.Core, 1e6f);
        Assert.Null(game.Boss);
        Assert.DoesNotContain(game.Asteroids, a => a.BossPart != BossPart.None);
        Assert.Equal(1, game.MotherlodesCrackedThisRound);

        // The rare bundle and the XP, exactly
        var ore = game.Pickups.Where(p => p.Kind == PickupKind.Ore).GroupBy(p => game.Config.Resources.Resources[p.Resource].Id)
            .ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(cfg.Reward, ore);
        Assert.Equal(cfg.RewardXp, game.Pickups.Where(p => p.Kind == PickupKind.Xp).Sum(p => p.Value));
        // The attached segments break off as ordinary large rocks, topped up to largeRocks
        var released = game.Asteroids.Except(normalBefore).ToList();
        Assert.Equal(Math.Max(cfg.LargeRocks, attached.Count), released.Count);
        Assert.All(released, r => Assert.Equal(AsteroidSize.Large, r.Size));
        Assert.All(attached, s => Assert.Contains(s, released));
        // Juice: shake and a hit-stop
        Assert.True(game.HitStopRemaining > 0f);

        // Counted when the round ends (like the ore), then saved and loaded back
        Call(game, "EndRound", RoundOutcome.ReturnedEarly);
        Assert.Equal(1, game.Bank.MotherlodesCracked);
        Assert.Equal(1, game.LastResult!.MotherlodesCracked);
        Assert.True(game.Save());
        var loaded = new PocketSpaceGame(Config(), 1) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        loaded.LoadSave();
        Assert.Equal(1, loaded.Bank.MotherlodesCracked);
    }

    [Fact]
    public void AnUnbeatenBossEndsWithTheRoundAndCountsNothing()
    {
        var game = WithBoss();
        Call(game, "EndRound", RoundOutcome.Survived);
        Assert.Equal(0, game.LastResult!.MotherlodesCracked);
        Assert.Equal(0, game.Bank.MotherlodesCracked);
    }

    [Fact]
    public void TheDemoPilotGoesForSegmentsNotTheArmouredCore()
    {
        var game = WithBoss();
        var boss = game.Boss!;
        game.Asteroids.RemoveAll(a => a.BossPart == BossPart.None);
        boss.Entering = false;
        // Ship straight below the core, pointing up at it, with the segments between them broken (one short of exposing
        // the core): the armoured core is now the nearest rock, but the pilot turns toward a remaining segment instead
        var below = boss.Core.Position + new Vector2(0, boss.Radius + 20f);
        foreach (var s in boss.Segments.OrderBy(s => Vector2.Distance(s.Position, below)).Take(game.Config.Boss.CoreExposedAfter - 1).ToList())
            Damage(game, s, 1000f);
        game.Asteroids.RemoveAll(a => a.BossPart == BossPart.None);
        Assert.True(game.BossShielded(boss.Core));
        game.Ship.Position = below;
        game.Ship.Angle = 0f;
        Assert.All(boss.Segments, s => Assert.True(Vector2.Distance(s.Position, below) > Vector2.Distance(boss.Core.Position, below)));
        var state = new DemoPilot().Read(game);
        Assert.True(MathF.Abs(state.Turn) > 0.2f, "turns toward a segment"); // the core dead ahead would give ~0
        Assert.True(state.Fire);
    }

    [Theory]
    [InlineData(360, 360)]
    [InlineData(270, 588)]
    [InlineData(480, 270)]
    public void TheWarningBannerMarkerAndHealthBarDrawOnEveryCanvas(int w, int h)
    {
        var game = new PocketSpaceGame(Config(), 4);
        game.SetPlayfieldSize(w, h);
        var cfg = game.Config.Boss;
        game.RoundStartTime = cfg.SpawnTime - cfg.WarningSeconds - 0.2f;
        game.StartRound(countdown: false, sector: "hard");
        var canvas = new Canvas(w, h);
        int Count(uint color, int y0, int y1)
        {
            var n = 0;
            for (var y = y0; y < y1; y++)
                for (var x = 0; x < w; x++)
                    n += canvas.Pixels[y * w + x] == color ? 1 : 0;
            return n;
        }
        var banner = 0;
        for (var i = 0; i < 60 && !game.LevelUpOpen; i++)
        {
            game.Ship.Invulnerable = 1e6f;
            game.Step(default, Dt);
            if (!game.BossWarningActive)
                continue;
            GameRenderer.Draw(game, canvas);
            banner = Math.Max(banner, Count(GameRenderer.WarningColor, 40, 51));
        }
        Assert.True(game.BossWarningActive);
        Assert.True(banner > 50, "MOTHERLODE INBOUND banner");
        Assert.True(PixelFont.Measure(cfg.Name + " INBOUND", 2) <= w, "the banner fits");

        // The bar: under the timer, inside the canvas, segment blocks in their rock colours
        game = WithBoss();
        game.SetPlayfieldSize(w, h);
        for (var i = 0; i < 150 && !game.LevelUpOpen; i++) // past the arrival white-out
        {
            game.Ship.Invulnerable = 1e6f;
            game.Step(default, Dt);
        }
        Assert.NotNull(game.Boss);
        GameRenderer.Draw(game, canvas);
        var (bx, by, bw) = BossRenderer.BarRect(game, canvas);
        Assert.True(bx >= 0 && bx + bw <= w);
        foreach (var t in cfg.SegmentTypeDefs)
            Assert.True(Count(t.ColorValue, by + 8, by + 11) > 0, $"a {t.Id} segment block");
    }

    // ---------------------------------------------------------------- splash

    [Fact]
    public void TheEmbeddedLogoIsTheOfficialFileUnaltered()
    {
        var bytes = SplashLogo.EmbeddedBytes();
        Assert.Equal("59768c2ab60fc835af29b1d686e5a76604e959fb4e84adf2bfb7fd26e7355d0c", Convert.ToHexStringLower(SHA256.HashData(bytes)));
        var logo = SplashLogo.LoadEmbedded();
        Assert.Equal((4096, 896), (logo.Width, logo.Height));
        // Pixels as decoded by Pillow
        (byte, byte, byte, byte) At(int x, int y)
        {
            var i = (y * logo.Width + x) * 4;
            return (logo.Rgba[i], logo.Rgba[i + 1], logo.Rgba[i + 2], logo.Rgba[i + 3]);
        }
        Assert.Equal(((byte)241, (byte)196, (byte)15, (byte)255), At(100, 100));
        Assert.Equal(((byte)255, (byte)255, (byte)255, (byte)255), At(2000, 450));
        Assert.Equal(((byte)255, (byte)255, (byte)255, (byte)0), At(400, 500));
        Assert.Equal(((byte)255, (byte)255, (byte)255, (byte)0), At(4095, 895));
    }

    [Theory]
    [InlineData(720, 720, 360, 79)]
    [InlineData(360, 360, 180, 39)]
    [InlineData(1920, 1080, 540, 118)]
    [InlineData(1080, 2400, 540, 118)]
    [InlineData(20000, 20000, 4096, 896)] // never upscaled
    public void TheLogoFitsHalfTheShorterSideKeepingItsAspect(int w, int h, int lw, int lh)
    {
        var logo = new SplashLogo(4096, 896, new byte[4096 * 896 * 4]);
        Assert.Equal((lw, lh), logo.FitSize(w, h));
    }

    [Fact]
    public void ScalingIsAnAreaAverageOnBlackAndExactAtTheSourceSize()
    {
        // 4x2: an opaque red pixel, a half-transparent white one, then transparent; a 2x1 downscale averages 2x2 blocks
        byte[] rgba =
        [
            255, 0, 0, 255, 255, 255, 255, 128, 0, 0, 0, 0, 10, 20, 30, 255,
            255, 0, 0, 255, 255, 255, 255, 128, 0, 0, 0, 0, 10, 20, 30, 255,
        ];
        var logo = new SplashLogo(4, 2, rgba);
        var same = logo.Scaled(4, 2);
        Assert.Equal(0xFF0000FFu, same[0]); // opaque red, 0xAABBGGRR
        Assert.Equal(0xFF808080u, same[1]); // white at 128/255 on black
        Assert.Equal(0xFF000000u, same[2]); // transparent -> black
        Assert.Equal(0xFF1E140Au, same[3]);
        var half = logo.Scaled(2, 1);
        Assert.Equal(0xFF4040C0u, half[0]); // (255 + 128) / 2 red, 128 / 2 green and blue
        Assert.Equal(0xFF0F0A05u, half[1]);
        Span<uint> faded = stackalloc uint[2];
        SplashLogo.Fade(half, faded, 0.5f);
        Assert.Equal(0xFF202060u, faded[0]);
        SplashLogo.Fade(half, faded, 0f);
        Assert.Equal(0xFF000000u, faded[0]);
    }

    [Fact]
    public void TheSplashFadesInHoldsAndFadesOutOverTwoSeconds()
    {
        var splash = new SplashSequence();
        Assert.Equal(0f, splash.Alpha);
        var t = 0f;
        var sawFull = false;
        while (!splash.Done && t < 10f)
        {
            splash.Update(Dt, pressed: false);
            t += Dt;
            sawFull |= splash.Alpha >= 1f;
            if (t < SplashSequence.FadeIn - Dt)
                Assert.InRange(splash.Alpha, 0f, 0.999f);
        }
        Assert.True(sawFull);
        Assert.InRange(t, SplashSequence.Duration - Dt, SplashSequence.Duration + 2 * Dt);
        Assert.False(splash.Skipped);
        Assert.Equal(0f, splash.Alpha, 3);
    }

    [Fact]
    public void TheSplashIgnoresPressesForTheFirstSecondThenSkips()
    {
        var splash = new SplashSequence();
        for (var t = 0f; t < 0.9f; t += Dt)
            splash.Update(Dt, pressed: true); // ignored: legible for at least a second
        Assert.False(splash.Skipped);
        Assert.False(splash.Done);
        while (splash.Time < SplashSequence.SkipAfter)
            splash.Update(Dt, pressed: false);
        splash.Update(Dt, pressed: true);
        Assert.True(splash.Skipped);
        var at = splash.Time;
        Assert.Equal(1f, splash.Alpha, 1); // fades out from full rather than cutting
        while (!splash.Done)
            splash.Update(Dt, pressed: false);
        Assert.InRange(splash.Time - at, SplashSequence.SkipFade - Dt, SplashSequence.SkipFade + Dt);
        Assert.True(splash.Time < SplashSequence.Duration);
    }

    [Fact]
    public void AStallHoldsTheSplashInsteadOfSkippingItsFades()
    {
        var splash = new SplashSequence();
        splash.Update(0.5f, false); // the fade-in still counts in capped steps
        Assert.Equal(SplashSequence.MaxStep, splash.Time, 4);
        while (splash.Alpha < 1f)
            splash.Update(Dt, false);
        splash.Update(5f, false); // the pre-warm blocking for 5 s
        Assert.False(splash.Done);
        Assert.Equal(1f, splash.Alpha);
    }
}
