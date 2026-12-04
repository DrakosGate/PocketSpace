namespace PocketSpace.Game.Audio;

/// <summary>
/// A "sample" (like an SNES BRR instrument): a short buffer recorded at <see cref="RootFreq"/>, looped from
/// <see cref="LoopStart"/> (or -1 for one-shots) and played back pitched, with an ADSR envelope.
/// </summary>
public sealed record Instrument(
    float[] Sample,
    float RootFreq,
    int LoopStart,
    float Attack,
    float Decay,
    float Sustain,
    float Release,
    float Vibrato = 0f,
    float VibratoRate = 0f,
    float VibratoDelay = 0f
);

/// <summary>Builds the music instruments. Loops hold a whole number of cycles of every oscillator, so they're seamless.</summary>
public static class Instruments
{
    private const int LoopLength = 32768;

    public static Dictionary<string, Instrument> Build(int rate)
    {
        float Root(int cycles) => cycles * (float)rate / LoopLength;
        return new Dictionary<string, Instrument>
        {
            // Low drone: two beating saws and a sub square, heavily low-passed
            ["drone"] = new(Drone(rate), Root(64), 0, 2.5f, 1f, 1f, 3f),
            // Choir pad "aah": three detuned saws through vowel formants (baked low so they sit right when pitched up)
            ["choir"] = new(Vowel(rate, 128, 0.55f), Root(128), 0, 0.6f, 1f, 0.85f, 1.5f, 0.004f, 4.5f, 0.4f),
            // Lead voice: the same vowel an octave up, more vibrato
            ["voice"] = new(Vowel(rate, 256, 0.55f), Root(256), 0, 0.25f, 0.8f, 0.8f, 1.2f, 0.009f, 5f, 0.3f),
            ["arp"] = new(Pulse(rate, 128), Root(128), 0, 0.003f, 0.35f, 0f, 0.2f),
            ["bell"] = new(Bell(rate, 440f), 440f, -1, 0.002f, 1f, 1f, 2f),
            ["taiko"] = new(Taiko(rate, 65.41f), 65.41f, -1, 0.001f, 1f, 1f, 1f),
            ["perc"] = new(Frame(rate, 261.63f), 261.63f, -1, 0.001f, 1f, 1f, 1f),
        };
    }

    private static float Saw(int i, int cycles) => 2f * ((float)((long)i * cycles % LoopLength) / LoopLength) - 1f;

    // Renders `make` for three loop lengths (so filters settle) and keeps the last one
    private static float[] Settle(Func<int, float> make)
    {
        var loop = new float[LoopLength];
        for (var i = 0; i < LoopLength * 3; i++)
        {
            var s = make(i);
            if (i >= LoopLength * 2)
                loop[i - LoopLength * 2] = s;
        }
        Synth.Normalise(loop, 0.9f);
        return loop;
    }

    private static float[] Drone(int rate)
    {
        var lp1 = 0f;
        var lp2 = 0f;
        var k = 1f - MathF.Exp(-MathF.Tau * 450f / rate);
        return Settle(i =>
        {
            var s = Saw(i, 64) + Saw(i, 65) + 0.6f * (Saw(i, 32) > 0f ? 1f : -1f);
            lp1 += (s - lp1) * k;
            lp2 += (lp1 - lp2) * k;
            return lp2;
        });
    }

    private static float[] Vowel(int rate, int cycles, float formantScale)
    {
        // "ah" formants (Hz, gain, bandwidth-ish damping)
        (float Freq, float Gain, float Damp)[] formants = [(800f, 1f, 0.15f), (1150f, 0.6f, 0.12f), (2900f, 0.25f, 0.1f)];
        var low = new float[formants.Length];
        var band = new float[formants.Length];
        var f = formants.Select(x => 2f * MathF.Sin(MathF.PI * x.Freq * formantScale / rate)).ToArray();
        return Settle(i =>
        {
            var source = (Saw(i, cycles - 1) + Saw(i, cycles) + Saw(i, cycles + 1)) / 3f;
            var output = source * 0.04f;
            for (var j = 0; j < formants.Length; j++)
            {
                low[j] += f[j] * band[j];
                var high = source - low[j] - formants[j].Damp * band[j];
                band[j] += f[j] * high;
                output += band[j] * formants[j].Gain * formants[j].Damp;
            }
            return output;
        });
    }

    private static float[] Pulse(int rate, int cycles)
    {
        var lp = 0f;
        var k = 1f - MathF.Exp(-MathF.Tau * 2500f / rate);
        return Settle(i =>
        {
            var phase = (float)((long)i * cycles % LoopLength) / LoopLength;
            lp += ((phase < 0.25f ? 1f : -1f) - lp) * k;
            return lp;
        });
    }

    // FM bell, glockenspiel-like
    private static float[] Bell(int rate, float freq)
    {
        var buffer = new float[rate * 5 / 2];
        for (var i = 0; i < buffer.Length; i++)
        {
            var t = i / (float)rate;
            var index = 2.2f * MathF.Exp(-t * 5f);
            var mod = MathF.Sin(MathF.Tau * freq * 3.5f * t) * index;
            buffer[i] = MathF.Sin(MathF.Tau * freq * t + mod) * MathF.Exp(-t * 1.8f) * MathF.Min(1f, t * 500f);
        }
        Synth.Normalise(buffer, 0.9f);
        return buffer;
    }

    // Deep drum: pitch-dropping sine body, an inharmonic overtone and a soft skin slap
    private static float[] Taiko(int rate, float freq)
    {
        var buffer = new float[rate * 3 / 2];
        var rng = new Random(7);
        var lp = 0f;
        double phase = 0, phase2 = 0;
        for (var i = 0; i < buffer.Length; i++)
        {
            var t = i / (float)rate;
            var f = freq * (1f + 1.2f * MathF.Exp(-t * 30f));
            phase += f / rate;
            phase2 += f * 1.58f / rate;
            lp += ((float)(rng.NextDouble() * 2 - 1) - lp) * 0.08f;
            var body = MathF.Sin(MathF.Tau * (float)(phase % 1.0)) * MathF.Exp(-t * 3.2f);
            var overtone = MathF.Sin(MathF.Tau * (float)(phase2 % 1.0)) * MathF.Exp(-t * 9f) * 0.35f;
            var slap = lp * MathF.Exp(-t * 45f) * 2f;
            buffer[i] = (body + overtone + slap) * MathF.Min(1f, t * 1000f);
        }
        Synth.Normalise(buffer, 0.9f);
        return buffer;
    }

    // Frame drum / rim: band-passed noise and a short tone
    private static float[] Frame(int rate, float freq)
    {
        var buffer = new float[rate * 2 / 5];
        var rng = new Random(11);
        float low = 0f, band = 0f;
        var f = 2f * MathF.Sin(MathF.PI * 1800f / rate);
        for (var i = 0; i < buffer.Length; i++)
        {
            var t = i / (float)rate;
            var noise = (float)(rng.NextDouble() * 2 - 1);
            low += f * band;
            band += f * (noise - low - 0.5f * band);
            var tone = MathF.Sin(MathF.Tau * freq * 0.75f * t * (1f - 0.2f * t)) * MathF.Exp(-t * 25f) * 0.6f;
            buffer[i] = (band * MathF.Exp(-t * 16f) + tone) * MathF.Min(1f, t * 1000f);
        }
        Synth.Normalise(buffer, 0.9f);
        return buffer;
    }
}
