namespace PocketSpace.Game.Audio;

/// <summary>
/// The game's audio: synthesised SFX, the music sequencer and the <see cref="Mixer"/>. A platform
/// <see cref="IAudioOutput"/> pulls samples from <see cref="Render"/>. Jitter uses its own RNG, so the
/// simulation's random streams are untouched.
/// </summary>
public sealed class AudioEngine : IGameAudio
{
    private const float PickupWindow = 0.25f; // seconds between pickups that still count as a streak

    private readonly SfxSound[] _sounds = SfxBank.Build();
    private readonly float[] _soundGain;
    private readonly Random _rng = new();
    private int _pickupStreak;
    private long _lastPickup = long.MinValue / 2;
    private AudioSettings _settings = new();

    public AudioEngine(AudioSettings settings, MusicData music)
    {
        _soundGain = new float[_sounds.Length];
        Apply(settings, music);
    }

    public Mixer Mixer { get; } = new();

    public bool MusicMuted
    {
        get => Mixer.MusicMuted;
        set => Mixer.MusicMuted = value;
    }

    /// <summary>Applies volumes and (re)loads the song. Safe to call while playing (F5).</summary>
    public void Apply(AudioSettings settings, MusicData music)
    {
        var player = new MusicPlayer(music); // build outside the lock: it renders instruments
        lock (Mixer.Sync)
        {
            if (Mixer.Music is { } old)
            {
                player.Mode = old.Mode;
                player.Intensity = old.Intensity;
            }
            Mixer.Music = player;
            if (settings.MusicMuted != _settings.MusicMuted)
                Mixer.MusicMuted = settings.MusicMuted; // a reload only overrides M if the file changed
            _settings = settings;
            Mixer.Master = Math.Clamp(settings.Master, 0f, 1f);
            Mixer.MusicVolume = Math.Clamp(settings.Music, 0f, 1f);
            Mixer.SfxVolume = Math.Clamp(settings.Sfx, 0f, 1f);
            for (var i = 0; i < _sounds.Length; i++)
                _soundGain[i] = _sounds[i].Gain * (settings.Sounds.TryGetValue(SoundName((Sfx)i), out var g) ? g : 1f);
        }
    }

    /// <summary>Applies volumes and the music mute only (settings screen, M key); the song keeps playing.</summary>
    public void SetVolumes(AudioSettings settings)
    {
        lock (Mixer.Sync)
        {
            _settings = settings;
            Mixer.MusicMuted = settings.MusicMuted;
            Mixer.Master = Math.Clamp(settings.Master, 0f, 1f);
            Mixer.MusicVolume = Math.Clamp(settings.Music, 0f, 1f);
            Mixer.SfxVolume = Math.Clamp(settings.Sfx, 0f, 1f);
        }
    }

    /// <summary>"ExplodeSmall" -> "explodeSmall" (the key used in audio.json "sounds").</summary>
    public static string SoundName(Sfx sfx)
    {
        var name = sfx.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    public SfxSound Sound(Sfx sfx) => _sounds[(int)sfx];

    public void Play(Sfx sfx, float pan = 0f, float pitchJitter = 0f)
    {
        var sound = _sounds[(int)sfx];
        var rate = 1f + (float)(_rng.NextDouble() * 2 - 1) * pitchJitter;
        if (sfx is Sfx.OrePickup or Sfx.XpPickup)
        {
            // Rapid pickups climb a semitone each (up to an octave)
            var now = Mixer.Frames;
            _pickupStreak = now - _lastPickup < PickupWindow * Mixer.SampleRate ? Math.Min(_pickupStreak + 1, 12) : 0;
            _lastPickup = now;
            rate *= MathF.Pow(2f, _pickupStreak / 12f);
        }
        Mixer.Play((int)sfx, sound.Samples, _soundGain[(int)sfx], pan * 0.7f, rate, sound.MaxInstances);
    }

    public void SetThrust(float level) => Mixer.SetLoop(SfxBank.Thrust, level);

    public void SetMusic(MusicMode mode, float intensity)
    {
        lock (Mixer.Sync)
            if (Mixer.Music is { } music)
            {
                music.Mode = mode;
                music.Intensity = intensity;
            }
    }

    /// <summary>Fills interleaved stereo float32 at <see cref="Mixer.SampleRate"/>.</summary>
    public void Render(Span<float> stereo) => Mixer.Render(stereo);
}

/// <summary>Writes 16-bit PCM WAV files (for --dump-audio).</summary>
public static class Wav
{
    public static void Write(string path, ReadOnlySpan<float> samples, int channels, int rate = Mixer.SampleRate)
    {
        using var w = new BinaryWriter(File.Create(path));
        var bytes = samples.Length * 2;
        w.Write("RIFF"u8);
        w.Write(36 + bytes);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)channels);
        w.Write(rate);
        w.Write(rate * channels * 2);
        w.Write((short)(channels * 2));
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(bytes);
        foreach (var s in samples)
            w.Write((short)Math.Clamp(MathF.Round(s * 32767f), -32768f, 32767f));
    }

    public static float Peak(ReadOnlySpan<float> samples)
    {
        var peak = 0f;
        foreach (var s in samples)
            peak = MathF.Max(peak, MathF.Abs(s));
        return peak;
    }
}
