namespace PocketSpace.Platform;

/// <summary>Opt-in, real-time on-device demo. Measures host intervals, not panel scanout or touch-to-photon time.</summary>
internal sealed class PacingTrial
{
    // Compare an explicit high cap with swapchain pacing on Android. 80 Hz is an iPhone mode.
    private static readonly int[] Targets = OperatingSystem.IsAndroid()
        ? [30, 60, 120, PocketSpace.Game.FrameRates.Max]
        : [30, 60, 80, 120];
    public int Target => Targets[_index];
    public bool Finished => _index == Targets.Length;
    private int _index, _frames, _polls, _ticks;
    private double _start, _previousFrame, _previousPoll, _cpu;
    private readonly double[] _intervals = new double[2048], _gaps = new double[4096];

    public void Poll(double now, int steps)
    {
        if (_previousPoll > 0 && _polls < _gaps.Length)
            _gaps[_polls++] = 1000 * (now - _previousPoll);
        _previousPoll = now;
        _ticks += steps;
    }

    public bool Present(double now, double cpuMs, int effective)
    {
        if (_start == 0)
            _start = now;
        if (now - _start < 2) // warm up the pipeline and let refresh adapt to this cap
        {
            _previousFrame = now;
            _frames = _polls = _ticks = 0;
            return false;
        }
        if (_frames < _intervals.Length)
            _intervals[_frames++] = 1000 * (now - _previousFrame);
        _previousFrame = now;
        _cpu += cpuMs;
        if (now - _start < 12)
            return false;
        double seconds = 0;
        for (int i = 0; i < _frames; i++)
            seconds += _intervals[i] / 1000;
        Array.Sort(_intervals, 0, _frames);
        Array.Sort(_gaps, 0, _polls);
        HostLog.Write($"[Pacing] target={Target} effective={effective} seconds={seconds:F3} frames={_frames} fps={_frames / seconds:F2} "
            + $"frame_ms_p50={_intervals[_frames / 2]:F2} p95={_intervals[_frames * 95 / 100]:F2} p99={_intervals[_frames * 99 / 100]:F2} "
            + $"ticks_s={_ticks / seconds:F2} polls_s={_polls / seconds:F2} poll_gap_ms_p95={_gaps[_polls * 95 / 100]:F2} cpu_ms_s={_cpu / seconds:F1}");
        _frames = _polls = _ticks = 0;
        _start = _previousFrame = _previousPoll = _cpu = 0;
        _index++;
        return true;
    }
}
