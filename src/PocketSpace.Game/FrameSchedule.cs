namespace PocketSpace.Game;

/// <summary>Times in real seconds. A render cap may skip presents, never an input or simulation tick.</summary>
public sealed class FrameSchedule
{
    public const double Step = 1.0 / 60;
    private int _cap = -1;
    private double _origin, _next;

    public void Reset(double now = 0)
    {
        _origin = now;
        _cap = -1;
    }

    // Exact divisors already land on ticks. Use that fresh pose immediately, saving both work and a tick of delay.
    public static bool Interpolate(int cap) => cap == FrameRates.Max || 60 % cap != 0;

    // Wake on the earlier deadline. MAX is paced by the swapchain.
    public double Delay(double now, int cap, double nextTick) =>
        _cap != cap || cap <= 0 ? 0 : Math.Max(0, Math.Min(_next, nextTick) - now);

    public bool TakeFrame(double now, int cap)
    {
        bool changed = cap != _cap;
        _cap = cap;
        if (cap <= 0)
            return true;
        if (!changed && now + 1e-9 < _next)
            return false;
        double interval = 1.0 / cap;
        // Anchor deadlines to the simulation epoch, even after slow startup, a stall or a cap change.
        // At 30 and 60 Hz this coalesces every draw with an input tick.
        if (changed || now - _next >= interval)
            _next = _origin + Math.Round((now - _origin) * cap) * interval;
        _next += interval;
        return true;
    }
}
