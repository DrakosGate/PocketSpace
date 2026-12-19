using System.Numerics;

namespace PocketSpace.Game.Tests;

[Collection(nameof(TextSizeCollection))]
public sealed class FramePacingTests
{
    private const double Step = FrameSchedule.Step;

    private static PocketSpaceGame Flight()
    {
        var g = new PocketSpaceGame(GameConfig.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "data")), 42)
            { ControlsHintEnabled = false };
        g.SetPlayfieldSize(286, 407);
        g.Upgrades["holdExchange"] = 1;
        g.StartRound(4242, false, "calm");
        for (int i = 0; i < 120 && g.ArriveProgress >= 0; i++)
            g.Step(default, (float)Step);
        Assert.True(g.ArriveProgress < 0);
        g.Ship.Invulnerable = 0;
        return g;
    }

    [Theory]
    [InlineData(10)]
    [InlineData(12)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(30)]
    [InlineData(40)]
    [InlineData(48)]
    [InlineData(60)]
    [InlineData(80)]
    [InlineData(120)]
    public void EveryCapWakesOnEveryInputTickWithoutExtraPresents(int cap)
    {
        var schedule = new FrameSchedule();
        int polls = 0, ticks = 0, frames = 0;
        double now = 0;
        while (now < 10 - 1e-8)
        {
            Assert.True(++polls < 2000);
            if (schedule.TakeFrame(now, cap))
                frames++;
            double tick = (ticks + 1) * Step;
            double delay = schedule.Delay(now, cap, tick);
            Assert.InRange(delay, 1e-9, Step + 1e-9);
            now += delay;
            if (now >= tick - 1e-9)
                ticks++;
        }
        Assert.Equal(600, ticks);
        Assert.Equal(cap * 10, frames);
    }

    [Fact]
    public void ThirtyFpsSharesItsWakeupsWithInputEvenWhenTheFirstDrawIsLate()
    {
        var schedule = new FrameSchedule();
        int frames = 0;
        for (int i = 0; i < 60; i++)
        {
            double now = i * Step + (i == 0 ? 0.004 : 0.0001);
            if (schedule.TakeFrame(now, 30))
                frames++;
            Assert.Equal((i + 1) * Step - now, schedule.Delay(now, 30, (i + 1) * Step), 8);
        }
        Assert.Equal(30, frames);
    }

    [Fact]
    public void MissedPresentsDoNotBurstAndRateChangesTakeEffectImmediately()
    {
        var schedule = new FrameSchedule();
        Assert.True(schedule.TakeFrame(0, 30));
        Assert.False(schedule.TakeFrame(Step, 30));
        Assert.True(schedule.TakeFrame(Step, 120));
        Assert.True(schedule.TakeFrame(2, 120));
        Assert.False(schedule.TakeFrame(2.001, 120));
        Assert.True(schedule.TakeFrame(2.002, 30));
        Assert.True(schedule.TakeFrame(2.003, FrameRates.Max));
        Assert.True(schedule.TakeFrame(2.004, FrameRates.Max));
        schedule.Reset();
        Assert.Equal(0, schedule.Delay(2.005, 30, 3));
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(80)]
    [InlineData(120)]
    public void RenderCadenceCannotChangeSeededFlightOrTraderClock(int cap)
    {
        var game = Flight();
        var reference = Flight();
        var canvas = new Canvas(game.Width, game.Height);
        var previous = new RenderHistory();
        var schedule = new FrameSchedule();
        // 240 subdivisions per second give exact 30, 60, 80 and 120 Hz presentation times.
        int presented = 0;
        for (int i = 0; i < 720; i++)
        {
            if (i % 4 == 0)
            {
                var input = new InputState { Thrust = 1, Turn = 0.4f, Fire = i > 20 };
                if (FrameSchedule.Interpolate(cap))
                    previous.Capture(game);
                game.Step(input, (float)Step);
                reference.Step(input, (float)Step);
            }
            if (schedule.TakeFrame(i / 240.0, cap))
            {
                GameRenderer.Draw(game, canvas, previous, FrameSchedule.Interpolate(cap) ? i % 4 / 4f : 1);
                presented++;
            }
        }
        Assert.Equal(3 * cap, presented);
        Assert.Equal(reference.CaptureRun(), game.CaptureRun());
        game.ReturnEarly();
        reference.ReturnEarly();
        Assert.Equal(reference.Bank.Hold.Traders.Seconds, game.Bank.Hold.Traders.Seconds);
        Assert.True(game.Bank.Hold.Traders.Seconds > 0);
    }

    [Fact]
    public void ShortTouchIsSeenOnceOnTheNextTickAtBothThirtyAndOneTwenty()
    {
        foreach (int cap in new[] { 30, 120 })
        {
            var g = Flight();
            var schedule = new FrameSchedule();
            var touch = new TouchInput { Flight = true };
            Assert.True(schedule.TakeFrame(0, cap));
            touch.FingerDown(1, new(g.Width - 50, 100), g.Width, g.InteractButton);
            touch.FingerUp(1);
            if (schedule.TakeFrame(Step / 2, cap))
                Assert.True(touch.Read().Fire); // an extra render cannot consume it
            Assert.Equal(cap == 120, schedule.TakeFrame(Step, cap));
            Assert.True(touch.Read().Fire);
            g.Step(touch.Read(), (float)Step);
            touch.ConsumeTap();
            Assert.NotEmpty(g.Bullets);
            Assert.False(touch.Read().Fire);
        }
    }

    [Theory]
    [InlineData(30, false)]
    [InlineData(60, false)]
    [InlineData(80, true)]
    [InlineData(120, true)]
    public void EvenTickDivisorsUseTheNewestPose(int cap, bool interpolate) =>
        Assert.Equal(interpolate, FrameSchedule.Interpolate(cap));

    [Fact]
    public void MidFrameRotatesThroughZeroAndMovesAcrossTheSeamWithoutChangingTheTick()
    {
        var g = Flight();
        var history = new RenderHistory();
        var canvas = new Canvas(g.Width, g.Height);
        var expected = new Canvas(g.Width, g.Height);
        g.Ship.Position = new(100, 110);
        g.Ship.Angle = MathF.Tau - 0.2f;
        g.Bullets.Clear();
        g.Bullets.Add(new Bullet { Position = new(g.Width - 3, 140) });
        history.Capture(g);
        g.Ship.Position = new(104, 110);
        g.Ship.Angle = 0.2f;
        var shot = g.Bullets[0];
        shot.Position = new(3, 140);
        g.Bullets[0] = shot;
        var snapshot = g.CaptureRun();
        GameRenderer.Draw(g, canvas, history, 0.5f);
        Assert.Equal(snapshot, g.CaptureRun());
        Assert.Equal(GameRenderer.BulletColor, canvas.Pixels[140 * g.Width]);
        g.Ship.Position = new(102, 110);
        g.Ship.Angle = 0;
        GameRenderer.Draw(g, expected);
        for (int y = 97; y < 125; y++)
            Assert.True(canvas.Pixels.AsSpan(y * g.Width + 84, 36).SequenceEqual(expected.Pixels.AsSpan(y * g.Width + 84, 36)));
    }

    [Fact]
    public void NewBulletsNeverInheritRemovedShotsAndPauseSnapsToTheCurrentTick()
    {
        var g = Flight();
        var previous = new RenderHistory();
        var canvas = new Canvas(g.Width, g.Height);
        g.Bullets.Add(new Bullet { Position = new(30, 110) });
        g.Bullets.Add(new Bullet { Position = new(100, 110) });
        previous.Capture(g);
        g.Bullets.RemoveAt(0);
        var remaining = g.Bullets[0];
        remaining.Position = new(104, 110);
        g.Bullets[0] = remaining;
        g.Bullets.Add(new Bullet { Position = new(80, 120) });
        GameRenderer.Draw(g, canvas, previous, 0.5f);
        Assert.Equal(GameRenderer.BulletColor, canvas.Pixels[110 * g.Width + 102]);
        Assert.Equal(GameRenderer.BulletColor, canvas.Pixels[120 * g.Width + 80]);
        g.Pause();
        GameRenderer.Draw(g, canvas, previous, 0.25f);
        var expected = new Canvas(g.Width, g.Height);
        GameRenderer.Draw(g, expected);
        Assert.True(expected.Pixels.AsSpan().SequenceEqual(canvas.Pixels));
    }
}
