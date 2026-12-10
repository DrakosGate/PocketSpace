namespace PocketSpace.Game.Audio;

/// <summary>
/// 16-voice sample mixer with a looping thrust voice, a music source, master/music/sfx volume and a
/// peak limiter. Output is interleaved float32 stereo at 48 kHz. Thread-safe: the game thread calls
/// <see cref="Play"/> while the device thread calls <see cref="Render"/>.
/// </summary>
public sealed class Mixer
{
    public const int SampleRate = 48000;
    public const int VoiceCount = 16;
    private const float LimitThreshold = 0.8f;

    private struct Voice
    {
        public float[]? Data;
        public double Position;
        public float Rate;
        public float Left;
        public float Right;
        public int Id;
        public long Started;
    }

    private readonly object _lock = new();
    private readonly Voice[] _voices = new Voice[VoiceCount];
    private long _playCount;
    private float[]? _loop;
    private double _loopPosition;
    private float _loopLevel;
    private float _loopTarget;
    private float[]? _drone;
    private double _dronePosition;
    private float _droneLevel;
    private float _droneTarget;
    private float _limitGain = 1f;
    private float _musicFade = 1f;

    public float Master { get; set; } = 1f;
    public float MusicVolume { get; set; } = 1f;
    public float SfxVolume { get; set; } = 1f;
    public bool MusicMuted { get; set; }

    /// <summary>Produces music at <see cref="SampleRate"/> (called on the device thread under the mixer lock).</summary>
    public MusicPlayer? Music { get; set; }

    /// <summary>Lock for anything shared with the device thread (e.g. music state changes).</summary>
    public object Sync => _lock;

    /// <summary>Total samples rendered (the audio clock).</summary>
    public long Frames { get; private set; }

    public int ActiveVoices
    {
        get
        {
            lock (_lock)
                return _voices.Count(v => v.Data != null);
        }
    }

    /// <summary>
    /// Starts a one-shot. If <paramref name="maxInstances"/> of this id are playing, the oldest of them is
    /// replaced; if all voices are busy, the oldest voice is stolen.
    /// </summary>
    public void Play(int id, float[] data, float gain, float pan, float rate, int maxInstances)
    {
        pan = Math.Clamp(pan, -1f, 1f);
        lock (_lock)
        {
            int free = -1, oldestSame = -1, oldest = 0, same = 0;
            for (var i = 0; i < VoiceCount; i++)
            {
                ref var v = ref _voices[i];
                if (v.Data == null)
                {
                    if (free < 0)
                        free = i;
                    continue;
                }
                if (v.Started < _voices[oldest].Started || _voices[oldest].Data == null)
                    oldest = i;
                if (v.Id == id)
                {
                    same++;
                    if (oldestSame < 0 || v.Started < _voices[oldestSame].Started)
                        oldestSame = i;
                }
            }
            var slot = same >= maxInstances && oldestSame >= 0 ? oldestSame : free >= 0 ? free : oldest;
            _voices[slot] = new Voice
            {
                Data = data,
                Rate = rate,
                Left = gain * MathF.Min(1f, 1f - pan),
                Right = gain * MathF.Min(1f, 1f + pan),
                Id = id,
                Started = ++_playCount,
            };
        }
    }

    /// <summary>Sets the looping voice (thrust rumble) and the level it fades towards.</summary>
    public void SetLoop(float[] data, float level)
    {
        lock (_lock)
        {
            _loop = data;
            _loopTarget = Math.Clamp(level, 0f, 1f);
        }
    }

    /// <summary>Sets the second looping voice (the Motherlode drone) and the level it fades towards (slowly).</summary>
    public void SetDrone(float[] data, float level)
    {
        lock (_lock)
        {
            _drone = data;
            _droneTarget = Math.Clamp(level, 0f, 1f);
        }
    }

    public void Render(Span<float> stereo)
    {
        lock (_lock)
        {
            var loopStep = 1f / (0.08f * SampleRate); // ~80 ms fade
            var musicStep = 1f / (0.3f * SampleRate);
            for (var f = 0; f + 1 < stereo.Length; f += 2)
            {
                float l = 0f, r = 0f;
                for (var i = 0; i < VoiceCount; i++)
                {
                    ref var v = ref _voices[i];
                    if (v.Data == null)
                        continue;
                    var index = (int)v.Position;
                    if (index + 1 >= v.Data.Length)
                    {
                        v.Data = null;
                        continue;
                    }
                    var frac = (float)(v.Position - index);
                    var s = v.Data[index] + (v.Data[index + 1] - v.Data[index]) * frac;
                    l += s * v.Left;
                    r += s * v.Right;
                    v.Position += v.Rate;
                }

                if (_loop != null && (_loopLevel > 0f || _loopTarget > 0f))
                {
                    _loopLevel += Math.Clamp(_loopTarget - _loopLevel, -loopStep, loopStep);
                    var s = _loop[(int)_loopPosition] * _loopLevel * 0.5f;
                    _loopPosition = (_loopPosition + 1) % _loop.Length;
                    l += s;
                    r += s;
                }

                if (_drone != null && (_droneLevel > 0f || _droneTarget > 0f))
                {
                    _droneLevel += Math.Clamp(_droneTarget - _droneLevel, -musicStep, musicStep); // ~0.3 s fade
                    var s = _drone[(int)_dronePosition] * _droneLevel * 0.5f;
                    _dronePosition = (_dronePosition + 1) % _drone.Length;
                    l += s;
                    r += s;
                }

                l *= SfxVolume;
                r *= SfxVolume;

                _musicFade += Math.Clamp((MusicMuted ? 0f : 1f) - _musicFade, -musicStep, musicStep);
                if (Music != null && _musicFade > 0f)
                {
                    Music.Next(out var ml, out var mr);
                    var g = MusicVolume * _musicFade;
                    l += ml * g;
                    r += mr * g;
                }

                l *= Master;
                r *= Master;

                // Peak limiter: instant attack, ~200 ms release, so the output never exceeds the threshold
                var peak = MathF.Max(MathF.Abs(l), MathF.Abs(r));
                var target = peak > LimitThreshold ? LimitThreshold / peak : 1f;
                _limitGain = target < _limitGain ? target : _limitGain + (target - _limitGain) * 0.0001f;
                stereo[f] = l * _limitGain;
                stereo[f + 1] = r * _limitGain;
            }
            Frames += stereo.Length / 2;
        }
    }
}
