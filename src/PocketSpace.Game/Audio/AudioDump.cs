namespace PocketSpace.Game.Audio;

/// <summary>--dump-audio: writes every SFX and the music to WAV files for auditioning.</summary>
public static class AudioDump
{
    public static void Write(GameConfig config, string directory)
    {
        Directory.CreateDirectory(directory);
        var engine = new AudioEngine(config.Audio, config.Music);

        foreach (var sfx in Enum.GetValues<Sfx>())
            Save(Path.Combine(directory, $"sfx_{AudioEngine.SoundName(sfx)}.wav"), engine.Sound(sfx).Samples, 1);
        var thrust = new float[SfxBank.Thrust.Length * 3];
        for (var i = 0; i < thrust.Length; i++)
            thrust[i] = SfxBank.Thrust[i % SfxBank.Thrust.Length];
        Save(Path.Combine(directory, "sfx_thrustLoop.wav"), thrust, 1);

        // Music through the real mixer (volumes + limiter). The round take ramps intensity so the
        // intense layer joins halfway, as it does at 2:30 in a round.
        Save(Path.Combine(directory, "music_calm.wav"), RenderMusic(config, MusicMode.Calm, 60, _ => 0f), 2);
        Save(Path.Combine(directory, "music_round.wav"), RenderMusic(config, MusicMode.Round, 90, t => t / 90f), 2);
        Console.WriteLine($"[Audio] music loop is {new MusicPlayer(config.Music).LoopSeconds:F1} s; wrote {directory}");
    }

    private static float[] RenderMusic(GameConfig config, MusicMode mode, int seconds, Func<float, float> intensity)
    {
        var engine = new AudioEngine(config.Audio, config.Music) { MusicMuted = false };
        var output = new float[seconds * Mixer.SampleRate * 2];
        const int Chunk = 4800;
        for (var offset = 0; offset < output.Length; offset += Chunk * 2)
        {
            engine.SetMusic(mode, intensity(offset / 2f / Mixer.SampleRate));
            engine.Render(output.AsSpan(offset, Math.Min(Chunk * 2, output.Length - offset)));
        }
        return output;
    }

    private static void Save(string path, float[] samples, int channels)
    {
        Wav.Write(path, samples, channels);
        var sum = 0.0;
        foreach (var s in samples)
            sum += s * s;
        var rms = Math.Sqrt(sum / Math.Max(1, samples.Length));
        Console.WriteLine($"  {Path.GetFileName(path), -28} {samples.Length / channels / (float)Mixer.SampleRate, 6:F2} s  peak {Wav.Peak(samples):F3}  rms {rms:F3}");
    }
}
