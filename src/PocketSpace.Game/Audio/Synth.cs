namespace PocketSpace.Game.Audio;

public enum Wave
{
    Sine,
    Triangle,
    Saw,
    Square,

    /// <summary>sfxr-style noise: a new random value every half period, so pitch colours it.</summary>
    Noise,
}

/// <summary>One sfxr-style layer. A sound is one or more tones added together.</summary>
public sealed record Tone
{
    public Wave Wave { get; init; } = Wave.Square;
    public float Delay { get; init; } // seconds before this layer starts
    public float Freq { get; init; } = 440f;
    public float FreqEnd { get; init; } // 0 = no slide; otherwise exponential slide over the whole layer
    public float Duty { get; init; } = 0.5f;
    public float Attack { get; init; } = 0.005f;
    public float Sustain { get; init; } = 0.05f;
    public float Decay { get; init; } = 0.2f;
    public float Punch { get; init; } // extra level at the start of the sustain, fading out
    public float Vibrato { get; init; } // depth as a fraction of the frequency
    public float VibratoRate { get; init; }
    public float LowPass { get; init; } // Hz; 0 = off. Resonant state-variable filter
    public float LowPassEnd { get; init; } // 0 = no sweep
    public float Resonance { get; init; } // 0..0.9
    public float HighPass { get; init; } // Hz; 0 = off
    public float Volume { get; init; } = 1f;
    public float ArpTime { get; init; } // seconds; 0 = off. Multiplies the pitch by ArpMul from then on
    public float ArpMul { get; init; } = 1f;

    public float Length => Delay + Attack + Sustain + Decay;
}

/// <summary>Renders <see cref="Tone"/> layers into mono float buffers at <see cref="Mixer.SampleRate"/>.</summary>
public static class Synth
{
    public const int Rate = Mixer.SampleRate;

    public static float[] Render(int seed, float peak, params Tone[] layers)
    {
        var length = 0f;
        foreach (var t in layers)
            length = MathF.Max(length, t.Length);
        var buffer = new float[(int)(length * Rate) + 1];
        var rng = new Random(seed);
        foreach (var t in layers)
            Add(buffer, t, rng);
        Normalise(buffer, peak);
        return buffer;
    }

    public static void Normalise(float[] buffer, float peak)
    {
        var max = 0f;
        foreach (var s in buffer)
            max = MathF.Max(max, MathF.Abs(s));
        if (max > 0f)
            for (var i = 0; i < buffer.Length; i++)
                buffer[i] *= peak / max;
    }

    private static void Add(float[] buffer, Tone t, Random rng)
    {
        var start = (int)(t.Delay * Rate);
        var count = (int)((t.Attack + t.Sustain + t.Decay) * Rate);
        double phase = 0;
        var noise = 0f;
        var low = 0f;
        var band = 0f;
        var hpIn = 0f;
        var hpOut = 0f;
        var hpCoef = t.HighPass > 0f ? 1f / (1f + MathF.Tau * t.HighPass / Rate) : 0f;
        for (var i = 0; i < count && start + i < buffer.Length; i++)
        {
            var time = i / (float)Rate;
            var p = i / (float)count;

            var freq = t.FreqEnd > 0f ? t.Freq * MathF.Pow(t.FreqEnd / t.Freq, p) : t.Freq;
            if (t.Vibrato > 0f)
                freq *= 1f + t.Vibrato * MathF.Sin(MathF.Tau * t.VibratoRate * time);
            if (t.ArpTime > 0f && time >= t.ArpTime)
                freq *= t.ArpMul;
            var previous = phase;
            phase = (phase + freq / Rate) % 1.0;
            var ph = (float)phase;
            float s;
            switch (t.Wave)
            {
                case Wave.Sine:
                    s = MathF.Sin(MathF.Tau * ph);
                    break;
                case Wave.Triangle:
                    s = 1f - 4f * MathF.Abs(ph - 0.5f);
                    break;
                case Wave.Saw:
                    s = 2f * ph - 1f;
                    break;
                case Wave.Square:
                    s = ph < t.Duty ? 1f : -1f;
                    break;
                default:
                    if (phase < previous || (previous < 0.5 && phase >= 0.5))
                        noise = (float)(rng.NextDouble() * 2 - 1);
                    s = noise;
                    break;
            }

            if (t.LowPass > 0f)
            {
                var cutoff = t.LowPassEnd > 0f ? t.LowPass * MathF.Pow(t.LowPassEnd / t.LowPass, p) : t.LowPass;
                var f = 2f * MathF.Sin(MathF.PI * MathF.Min(cutoff, 7000f) / Rate);
                var damp = 2f - 2f * Math.Clamp(t.Resonance, 0f, 0.9f) + 0.05f;
                low += f * band;
                var high = s - low - damp * band;
                band += f * high;
                s = low;
            }
            if (hpCoef > 0f)
            {
                hpOut = hpCoef * (hpOut + s - hpIn);
                hpIn = s;
                s = hpOut;
            }

            float env;
            if (time < t.Attack)
                env = time / t.Attack;
            else if (time < t.Attack + t.Sustain)
                env = 1f + t.Punch * (1f - (time - t.Attack) / t.Sustain);
            else
            {
                var d = 1f - (time - t.Attack - t.Sustain) / t.Decay;
                env = d * d;
            }
            buffer[start + i] += s * env * t.Volume;
        }
    }

    /// <summary>Makes a seamless loop: the last <paramref name="fade"/> seconds are crossfaded into the start.</summary>
    public static float[] Loop(float[] source, float fade)
    {
        var n = (int)(fade * Rate);
        var length = source.Length - n;
        var loop = new float[length];
        Array.Copy(source, loop, length);
        for (var i = 0; i < n; i++)
        {
            var a = i / (float)n;
            loop[i] = source[i] * a + source[length + i] * (1f - a);
        }
        return loop;
    }
}
