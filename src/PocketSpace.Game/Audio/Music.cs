namespace PocketSpace.Game.Audio;

/// <summary>data/music.json: a tiny step sequencer song.</summary>
public sealed class MusicData
{
    public float Bpm { get; set; } = 70f;
    public int StepsPerBeat { get; set; } = 2;
    public int StepsPerPattern { get; set; } = 16;

    /// <summary>Round progress (0..1) at which channels on the "intense" layer join.</summary>
    public float IntenseAt { get; set; } = 0.5f;

    public float Volume { get; set; } = 1f;
    public MusicEcho Echo { get; set; } = new();
    public MusicCrush Crush { get; set; } = new();
    public List<MusicChannel> Channels { get; set; } = new();

    /// <summary>Pattern names in play order; the song loops.</summary>
    public List<string> Song { get; set; } = new();

    /// <summary>Pattern name -> channel name -> space-separated steps ("E2", "F#3!", "-" hold, "." release, "|" ignored). A missing channel holds.</summary>
    public Dictionary<string, Dictionary<string, string>> Patterns { get; set; } = new();
}

/// <summary>SNES-style echo: one delay line with feedback, low-passed in the loop.</summary>
public sealed class MusicEcho
{
    public float DelayMs { get; set; } = 240f;
    public float Feedback { get; set; } = 0.45f;
    public float Mix { get; set; } = 0.35f;
    public float Damping { get; set; } = 0.4f; // 0..0.95 low-pass in the feedback path
}

/// <summary>The music runs at <see cref="SampleRate"/> and is quantised to <see cref="Bits"/> for SNES crunch.</summary>
public sealed class MusicCrush
{
    public int SampleRate { get; set; } = 32000;
    public int Bits { get; set; } = 12;
    public float LowPassHz { get; set; } = 7000f;
}

public sealed class MusicChannel
{
    public string Name { get; set; } = "";
    public string Instrument { get; set; } = "choir";
    public float Volume { get; set; } = 0.5f;
    public float Pan { get; set; }

    /// <summary>"calm" (always), "round" (in a round) or "intense" (late in a round).</summary>
    public string Layer { get; set; } = "round";
}

/// <summary>
/// Plays <see cref="MusicData"/> through sample-like instruments (see <see cref="Instruments"/>), an SNES-style
/// echo, bit reduction and a gentle low-pass. Produces stereo at <see cref="Mixer.SampleRate"/>.
/// </summary>
public sealed class MusicPlayer
{
    private sealed class Note
    {
        public float Freq; // 0 = hold, -1 = release
        public float Velocity;
    }

    private sealed class Channel
    {
        public required MusicChannel Def;
        public required Instrument Inst;
        public required int Layer;
        public float LayerGain;
        public Note?[][] Steps = []; // [song position][step]
        public double Position;
        public float Rate;
        public float Env;
        public int Stage; // 0 off, 1 attack, 2 decay/sustain, 3 release
        public float Velocity;
        public float NoteTime;
    }

    private readonly Channel[] _channels;
    private readonly MusicData _data;
    private readonly int _rate;
    private readonly double _samplesPerStep;
    private readonly float[] _echoL;
    private readonly float[] _echoR;
    private readonly float _quant;
    private readonly float _outLowPass;
    private readonly int _patternCount;
    private int _echoIndex;
    private float _dampL, _dampR;
    private double _stepClock;
    private int _step = -1;
    private int _pattern;
    private double _resample = 1.0;
    private float _prevL, _prevR, _curL, _curR, _lpL, _lpR;

    public MusicPlayer(MusicData data)
    {
        _data = data;
        _rate = Math.Clamp(data.Crush.SampleRate, 8000, Mixer.SampleRate);
        _samplesPerStep = _rate * 60.0 / Math.Max(1f, data.Bpm) / Math.Max(1, data.StepsPerBeat);
        var echoLength = Math.Max(1, (int)(data.Echo.DelayMs / 1000f * _rate));
        _echoL = new float[echoLength];
        _echoR = new float[echoLength];
        _quant = MathF.Pow(2f, Math.Clamp(data.Crush.Bits, 4, 24) - 1);
        _outLowPass = 1f - MathF.Exp(-MathF.Tau * data.Crush.LowPassHz / Mixer.SampleRate);
        _patternCount = data.Song.Count;
        var instruments = Instruments.Build(_rate);
        _channels = data
            .Channels.Select(c => new Channel
            {
                Def = c,
                Inst = instruments.TryGetValue(c.Instrument, out var inst)
                    ? inst
                    : throw new InvalidDataException($"music.json: channel '{c.Name}' uses unknown instrument '{c.Instrument}'."),
                Layer = c.Layer switch
                {
                    "calm" => 0,
                    "round" => 1,
                    "intense" => 2,
                    _ => throw new InvalidDataException($"music.json: channel '{c.Name}' has unknown layer '{c.Layer}'."),
                },
            })
            .ToArray();
        foreach (var ch in _channels)
        {
            ch.Steps = new Note?[_patternCount][];
            for (var p = 0; p < _patternCount; p++)
            {
                var name = data.Song[p];
                if (!data.Patterns.TryGetValue(name, out var pattern))
                    throw new InvalidDataException($"music.json: song uses unknown pattern '{name}'.");
                // A channel missing from a pattern just holds (no events)
                ch.Steps[p] = pattern.TryGetValue(ch.Def.Name, out var text)
                    ? Parse(text, data.StepsPerPattern, name, ch.Def.Name)
                    : new Note?[data.StepsPerPattern];
            }
        }
        Mode = MusicMode.Calm;
        foreach (var ch in _channels)
            ch.LayerGain = LayerTarget(ch);
    }

    public MusicMode Mode { get; set; }
    public float Intensity { get; set; }

    /// <summary>Song length in seconds.</summary>
    public double LoopSeconds => _patternCount * _data.StepsPerPattern * _samplesPerStep / _rate;

    /// <summary>Next stereo sample at <see cref="Mixer.SampleRate"/> (linear upsampling from the internal rate).</summary>
    public void Next(out float left, out float right)
    {
        _resample += (double)_rate / Mixer.SampleRate;
        while (_resample >= 1.0)
        {
            _resample -= 1.0;
            _prevL = _curL;
            _prevR = _curR;
            Tick(out _curL, out _curR);
        }
        var t = (float)_resample;
        _lpL += (_prevL + (_curL - _prevL) * t - _lpL) * _outLowPass;
        _lpR += (_prevR + (_curR - _prevR) * t - _lpR) * _outLowPass;
        left = _lpL * _data.Volume;
        right = _lpR * _data.Volume;
    }

    private float LayerTarget(Channel ch) =>
        ch.Layer == 0 ? 1f
        : Mode != MusicMode.Round ? 0f
        : ch.Layer == 1 ? 1f
        : Intensity >= _data.IntenseAt ? 1f
        : 0f;

    // One sample at the internal (SNES-like) rate
    private void Tick(out float left, out float right)
    {
        if (_patternCount == 0)
        {
            left = right = 0f;
            return;
        }
        if (--_stepClock <= 0)
        {
            _stepClock += _samplesPerStep;
            if (++_step >= _data.StepsPerPattern)
            {
                _step = 0;
                _pattern = (_pattern + 1) % _patternCount;
            }
            foreach (var ch in _channels)
                Trigger(ch, ch.Steps[_pattern][_step]);
        }

        var dt = 1f / _rate;
        var layerStep = dt / 2f; // layers fade over 2 s
        float l = 0f, r = 0f;
        foreach (var ch in _channels)
        {
            ch.LayerGain += Math.Clamp(LayerTarget(ch) - ch.LayerGain, -layerStep, layerStep);
            if (ch.Stage == 0)
                continue;
            var inst = ch.Inst;
            switch (ch.Stage)
            {
                case 1:
                    ch.Env += dt / inst.Attack;
                    if (ch.Env >= 1f)
                    {
                        ch.Env = 1f;
                        ch.Stage = 2;
                    }
                    break;
                case 2:
                    ch.Env += (inst.Sustain - ch.Env) * dt / inst.Decay;
                    break;
                default:
                    ch.Env -= ch.Env * dt / inst.Release;
                    if (ch.Env < 0.0005f)
                    {
                        ch.Stage = 0;
                        continue;
                    }
                    break;
            }
            ch.NoteTime += dt;

            var sample = inst.Sample;
            var index = (int)ch.Position;
            if (index + 1 >= sample.Length)
            {
                if (inst.LoopStart < 0)
                {
                    ch.Stage = 0;
                    continue;
                }
                ch.Position -= sample.Length - inst.LoopStart;
                index = (int)ch.Position;
            }
            var frac = (float)(ch.Position - index);
            var next = index + 1 < sample.Length ? sample[index + 1] : sample[inst.LoopStart < 0 ? index : inst.LoopStart];
            var s = sample[index] + (next - sample[index]) * frac;
            var vibrato = inst.Vibrato > 0f && ch.NoteTime > inst.VibratoDelay
                ? 1f + inst.Vibrato * MathF.Min(1f, (ch.NoteTime - inst.VibratoDelay) * 2f) * MathF.Sin(MathF.Tau * inst.VibratoRate * ch.NoteTime)
                : 1f;
            ch.Position += ch.Rate * vibrato;

            s *= ch.Env * ch.Velocity * ch.Def.Volume * ch.LayerGain;
            var pan = Math.Clamp(ch.Def.Pan, -1f, 1f);
            l += s * MathF.Min(1f, 1f - pan);
            r += s * MathF.Min(1f, 1f + pan);
        }

        // SNES echo: delayed signal (cross-fed for width), low-passed in the feedback loop
        var echo = _data.Echo;
        var dl = _echoL[_echoIndex];
        var dr = _echoR[_echoIndex];
        var damping = Math.Clamp(echo.Damping, 0f, 0.95f);
        _dampL += (dr - _dampL) * (1f - damping);
        _dampR += (dl - _dampR) * (1f - damping);
        var feedback = Math.Clamp(echo.Feedback, 0f, 0.9f);
        _echoL[_echoIndex] = l + _dampL * feedback;
        _echoR[_echoIndex] = r + _dampR * feedback;
        _echoIndex = (_echoIndex + 1) % _echoL.Length;
        l += dl * echo.Mix;
        r += dr * echo.Mix;

        // Bit reduction (12-bit-ish crunch)
        left = MathF.Round(Math.Clamp(l, -1f, 1f) * _quant) / _quant;
        right = MathF.Round(Math.Clamp(r, -1f, 1f) * _quant) / _quant;
    }

    private void Trigger(Channel ch, Note? note)
    {
        if (note == null)
            return;
        if (note.Freq < 0f)
        {
            // One-shot (unlooped) instruments ring out; looped ones release
            if (ch.Stage != 0 && ch.Inst.LoopStart >= 0)
                ch.Stage = 3;
            return;
        }
        ch.Rate = note.Freq / ch.Inst.RootFreq;
        ch.Velocity = note.Velocity;
        // Restart one-shots; a looped voice that is still sounding just changes pitch (no click)
        if (ch.Stage == 0 || ch.Inst.LoopStart != 0)
            ch.Position = 0;
        ch.NoteTime = 0f;
        // Legato for held pads: keep the current level so retriggering doesn't click
        if (ch.Stage == 0)
            ch.Env = 0f;
        ch.Stage = 1;
    }

    private static Note?[] Parse(string text, int steps, string pattern, string channel)
    {
        var tokens = text.Split((char[])[' ', '\t', '\n', '|'], StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length != steps)
            throw new InvalidDataException($"music.json: pattern '{pattern}' channel '{channel}' has {tokens.Length} steps, expected {steps}.");
        var notes = new Note?[steps];
        for (var i = 0; i < steps; i++)
        {
            var token = tokens[i];
            if (token == "-")
                continue;
            if (token == ".")
            {
                notes[i] = new Note { Freq = -1f };
                continue;
            }
            var accent = token.EndsWith('!');
            notes[i] = new Note
            {
                Freq = NoteFrequency(accent ? token[..^1] : token)
                    ?? throw new InvalidDataException($"music.json: pattern '{pattern}' channel '{channel}' has bad note '{token}'."),
                Velocity = accent ? 1f : 0.75f,
            };
        }
        return notes;
    }

    /// <summary>"A4" = 440 Hz; sharps "#", flats "b".</summary>
    public static float? NoteFrequency(string name)
    {
        if (name.Length < 2)
            return null;
        int? semitone = char.ToUpperInvariant(name[0]) switch
        {
            'C' => 0,
            'D' => 2,
            'E' => 4,
            'F' => 5,
            'G' => 7,
            'A' => 9,
            'B' => 11,
            _ => null,
        };
        if (semitone is not { } note)
            return null;
        var rest = name[1..];
        if (rest.StartsWith('#'))
        {
            note++;
            rest = rest[1..];
        }
        else if (rest.StartsWith('b'))
        {
            note--;
            rest = rest[1..];
        }
        if (!int.TryParse(rest, out var octave))
            return null;
        var midi = 12 * (octave + 1) + note;
        return 440f * MathF.Pow(2f, (midi - 69) / 12f);
    }
}
