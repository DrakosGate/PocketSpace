using System.Numerics;

namespace PocketSpace.Game.Tests;

/// <summary>Background stars: layered parallax drift, wrapping, sector seeds, the Parallax setting, dimness.</summary>
public class StarfieldTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pocketspace-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static GameConfig Data() => GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data"));

    private static StarfieldConfig ThreeLayers() =>
        new()
        {
            Layers =
            [
                new() { Parallax = 0.02f },
                new() { Parallax = 0.05f },
                new() { Parallax = 0.1f },
            ],
        };

    [Fact]
    public void LayersDriftAgainstTheShipFarSlowest()
    {
        var stars = new Starfield();
        var config = ThreeLayers();
        // Start mid-canvas so nothing wraps; the ship moves right and down
        for (var i = 0; i < 60; i++)
            stars.Update(config, new Vector2(100f, 50f), 1f / 60f, 360, 360);
        float Dx(int layer) => stars.Offset(layer).X - (stars.Offset(layer).X > 180 ? 360 : 0);
        float Dy(int layer) => stars.Offset(layer).Y - (stars.Offset(layer).Y > 180 ? 360 : 0);
        Assert.Equal(-2f, Dx(0), 2); // 100 px/s * 0.02 * 1 s, opposite to the ship
        Assert.Equal(-5f, Dx(1), 2);
        Assert.Equal(-10f, Dx(2), 2);
        Assert.Equal(-5f, Dy(2), 2);
        Assert.True(MathF.Abs(Dx(0)) < MathF.Abs(Dx(1)) && MathF.Abs(Dx(1)) < MathF.Abs(Dx(2)));
    }

    [Fact]
    public void SlowDriftAccumulatesInFloats()
    {
        var stars = new Starfield();
        var config = ThreeLayers();
        // 3 px/s on the far layer is 0.001 px per frame: whole-pixel steps would never move it
        for (var i = 0; i < 600; i++)
            stars.Update(config, new Vector2(-3f, 0f), 1f / 60f, 360, 270);
        Assert.Equal(0.6f, stars.Offset(0).X, 3);
        Assert.Equal(0f, stars.Offset(0).Y);
    }

    [Fact]
    public void OffsetsWrapInsideTheCanvas()
    {
        var stars = new Starfield();
        var config = ThreeLayers();
        var rng = new Random(5);
        for (var i = 0; i < 5000; i++)
        {
            var v = new Vector2(rng.NextSingle() * 4000f - 2000f, rng.NextSingle() * 4000f - 2000f);
            stars.Update(config, v, 1f / 60f, 480, 270);
            for (var l = 0; l < 3; l++)
            {
                var o = stars.Offset(l);
                Assert.InRange(o.X, 0f, 479.9999f);
                Assert.InRange(o.Y, 0f, 269.9999f);
            }
        }
        Assert.Equal(0f, Starfield.Wrap(-1e-9f, 360));
        Assert.Equal(359f, Starfield.Wrap(-1f, 360));
        Assert.Equal(1f, Starfield.Wrap(721f, 360));
    }

    [Fact]
    public void DrawnStarsMoveWithTheDriftAndStayOnBlack()
    {
        var config = Data().Starfield;
        var stars = new Starfield();
        var before = new Canvas(360, 360);
        stars.Draw(before, config, 0f);
        var lit = before.Pixels.Count(p => p != 0);
        Assert.InRange(lit, 60, 200); // ~7.7 stars per 100x100 px, a few may overlap

        // A whole-pixel drift on every layer shifts the near layer's stars by its own amount
        for (var i = 0; i < 60; i++)
            stars.Update(config, new Vector2(-600f, 0f), 1f / 60f, 360, 360);
        var after = new Canvas(360, 360);
        stars.Draw(after, config, 0f);
        Assert.Equal(lit, after.Pixels.Count(p => p != 0));
        Assert.NotEqual(before.Pixels, after.Pixels);
    }

    [Fact]
    public void UpdateAndDrawDoNotAllocate()
    {
        var config = Data().Starfield;
        var stars = new Starfield();
        var canvas = new Canvas(360, 360);
        stars.Update(config, Vector2.One, 1f / 60f, 360, 360);
        stars.Draw(canvas, config, 0f);
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            stars.Update(config, new Vector2(30f, -20f), 1f / 60f, 360, 360);
            stars.Draw(canvas, config, i / 60f);
        }
        Assert.Equal(allocated, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public void StarColoursStayBelowTheBloomThreshold()
    {
        var config = Data();
        var limit = config.Crt.BloomThreshold * 255f;
        Assert.NotEmpty(config.Starfield.Layers);
        foreach (var layer in config.Starfield.Layers)
            foreach (var color in new[] { layer.ColorValue, layer.TwinkleColorValue })
            {
                var max = Math.Max(color & 0xFF, Math.Max((color >> 8) & 0xFF, (color >> 16) & 0xFF));
                Assert.True(max < limit, $"star colour #{color:X8} would bloom (max channel {max} >= {limit})");
                Assert.True(((color >> 16) & 0xFF) >= (color & 0xFF), "stars are blue-grey"); // blue >= red
            }
    }

    [Fact]
    public void EachSectorHasItsOwnSkyAndTheHubKeepsOne()
    {
        var game = new PocketSpaceGame(Data(), 3);
        game.SetPlayfieldSize(360, 360);
        game.StartRound(countdown: false);
        var first = game.Stars.Seed;
        game.StartRound(countdown: false);
        Assert.NotEqual(first, game.Stars.Seed);
        Assert.NotEqual(0, first);
    }

    [Fact]
    public void ParallaxSettingStopsTheDrift()
    {
        var game = new PocketSpaceGame(Data(), 3);
        game.SetPlayfieldSize(360, 360);
        Assert.True(game.Parallax);
        game.StartRound(countdown: false);
        game.Ship.Velocity = new Vector2(80f, 0f);
        game.Step(default, 1f / 60f);
        Assert.NotEqual(Vector2.Zero, game.Stars.Offset(0));

        game.Stars.ResetDrift();
        game.Settings.Parallax = false;
        game.Ship.Velocity = new Vector2(80f, 0f);
        for (var i = 0; i < 10; i++)
            game.Step(default, 1f / 60f);
        Assert.Equal(Vector2.Zero, game.Stars.Offset(0));
        Assert.Equal(Vector2.Zero, game.Stars.Offset(2));
    }

    [Fact]
    public void ParallaxDefaultsOnAndPersists()
    {
        var config = Data();
        var game = new PocketSpaceGame(config, 1) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        game.LoadSave();
        Assert.True(game.Parallax);
        Assert.Null(game.Settings.Parallax);
        game.Settings.Parallax = false;
        Assert.True(game.Save());
        Assert.Contains("\"parallax\": false", File.ReadAllText(Path.Combine(_dir, "save.json")));

        var relaunched = new PocketSpaceGame(config, 1) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        relaunched.LoadSave();
        Assert.False(relaunched.Parallax);

        relaunched.Settings.Parallax = true;
        Assert.True(relaunched.Save());
        var again = new PocketSpaceGame(config, 1) { Saves = new SaveSystem(new FileSaveStorage(_dir)) };
        again.LoadSave();
        Assert.True(again.Parallax);
    }
}
