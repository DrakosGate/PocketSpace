namespace PocketSpace.Game.Audio;

/// <summary>A rendered effect: samples plus its mix level and how many may overlap.</summary>
public sealed record SfxSound(float[] Samples, float Gain, int MaxInstances);

/// <summary>
/// Synthesises every <see cref="Sfx"/> once (deterministic seeds), sfxr-style: filtered saws, noise and
/// sine sweeps for a sci-fi palette. Tweak the numbers here; levels can also be trimmed in data/audio.json.
/// </summary>
public static class SfxBank
{
    public static float[] Thrust { get; } = BuildThrust();
    public static float[] Drone { get; } = BuildDrone();

    public static SfxSound[] Build()
    {
        var sounds = new SfxSound[Enum.GetValues<Sfx>().Length];
        void Set(Sfx id, float gain, int max, params Tone[] layers) =>
            sounds[(int)id] = new SfxSound(Synth.Render((int)id + 1, 0.9f, layers), gain, max);

        // Pulse blaster: short downward plasma zap with a noise spit
        Set(
            Sfx.Laser, 0.32f, 4,
            new Tone { Wave = Wave.Saw, Freq = 1500, FreqEnd = 260, Attack = 0.002f, Sustain = 0.02f, Decay = 0.09f, LowPass = 6000, LowPassEnd = 1200, Resonance = 0.5f, HighPass = 150 },
            new Tone { Wave = Wave.Sine, Freq = 2200, FreqEnd = 500, Attack = 0.001f, Sustain = 0.01f, Decay = 0.07f, Volume = 0.6f },
            new Tone { Wave = Wave.Noise, Freq = 9000, Attack = 0.001f, Sustain = 0.005f, Decay = 0.03f, Volume = 0.3f, HighPass = 2000 }
        );
        // Spread cannon: heavy plasma shotgun
        Set(
            Sfx.Spread, 0.45f, 3,
            new Tone { Wave = Wave.Noise, Freq = 4000, FreqEnd = 800, Attack = 0.002f, Sustain = 0.03f, Decay = 0.2f, LowPass = 3500, LowPassEnd = 500 },
            new Tone { Wave = Wave.Saw, Freq = 420, FreqEnd = 90, Attack = 0.002f, Sustain = 0.02f, Decay = 0.16f, LowPass = 2500, LowPassEnd = 300, Resonance = 0.6f, Volume = 0.8f }
        );
        // Seeker: rocket ignition whoosh, rising
        Set(
            Sfx.Seeker, 0.4f, 3,
            new Tone { Wave = Wave.Noise, Freq = 3000, FreqEnd = 7000, Attack = 0.02f, Sustain = 0.12f, Decay = 0.25f, LowPass = 600, LowPassEnd = 4500, Resonance = 0.7f },
            new Tone { Wave = Wave.Square, Freq = 160, FreqEnd = 420, Duty = 0.3f, Attack = 0.01f, Sustain = 0.08f, Decay = 0.12f, LowPass = 1200, Volume = 0.4f }
        );
        // Mine layer: low clunk then an arming beep
        Set(
            Sfx.Mine, 0.4f, 3,
            new Tone { Wave = Wave.Sine, Freq = 180, FreqEnd = 90, Attack = 0.002f, Sustain = 0.02f, Decay = 0.12f },
            new Tone { Wave = Wave.Square, Delay = 0.09f, Freq = 1320, Duty = 0.25f, Attack = 0.002f, Sustain = 0.04f, Decay = 0.05f, LowPass = 3000, Volume = 0.35f }
        );
        // Chain arc: crackling electric discharge
        Set(
            Sfx.Chain, 0.4f, 3,
            new Tone { Wave = Wave.Noise, Freq = 2600, Vibrato = 0.8f, VibratoRate = 47, Attack = 0.002f, Sustain = 0.08f, Decay = 0.15f, LowPass = 5000, HighPass = 400 },
            new Tone { Wave = Wave.Saw, Freq = 95, Vibrato = 0.3f, VibratoRate = 61, Attack = 0.002f, Sustain = 0.08f, Decay = 0.12f, LowPass = 2500, Resonance = 0.6f, Volume = 0.6f }
        );
        // Nova pulse: deep shockwave
        Set(
            Sfx.Nova, 0.55f, 2,
            new Tone { Wave = Wave.Sine, Freq = 140, FreqEnd = 35, Attack = 0.005f, Sustain = 0.08f, Decay = 0.5f, Punch = 0.5f },
            new Tone { Wave = Wave.Noise, Freq = 3000, FreqEnd = 400, Attack = 0.01f, Sustain = 0.05f, Decay = 0.5f, LowPass = 2500, LowPassEnd = 150, Volume = 0.6f },
            new Tone { Wave = Wave.Saw, Freq = 600, FreqEnd = 1800, Attack = 0.05f, Sustain = 0.05f, Decay = 0.3f, LowPass = 1500, Resonance = 0.8f, Volume = 0.2f }
        );
        // Flak airburst: a sharp, bright crack with a low punch and a short shrapnel hiss (lighter than a nova: it
        // repeats with every shell)
        Set(
            Sfx.Airburst, 0.3f, 3,
            new Tone { Wave = Wave.Noise, Freq = 6000, FreqEnd = 1500, Attack = 0.001f, Sustain = 0.01f, Decay = 0.12f, LowPass = 7000, LowPassEnd = 1800, HighPass = 300 },
            new Tone { Wave = Wave.Sine, Freq = 260, FreqEnd = 70, Attack = 0.001f, Sustain = 0.01f, Decay = 0.1f, Punch = 0.4f, Volume = 0.7f },
            new Tone { Wave = Wave.Noise, Delay = 0.02f, Freq = 9000, Attack = 0.002f, Sustain = 0.02f, Decay = 0.08f, HighPass = 3500, Volume = 0.3f }
        );
        // Beam laser: charging hum with an opening resonant filter
        Set(
            Sfx.Beam, 0.4f, 2,
            new Tone { Wave = Wave.Saw, Freq = 110, Vibrato = 0.02f, VibratoRate = 30, Attack = 0.03f, Sustain = 0.35f, Decay = 0.25f, LowPass = 300, LowPassEnd = 3500, Resonance = 0.75f },
            new Tone { Wave = Wave.Square, Freq = 220, Duty = 0.4f, Attack = 0.05f, Sustain = 0.3f, Decay = 0.25f, LowPass = 1800, Volume = 0.35f }
        );
        // Drone contact: small metallic tick
        Set(
            Sfx.DroneHit, 0.2f, 3,
            new Tone { Wave = Wave.Square, Freq = 1900, FreqEnd = 1500, Duty = 0.3f, Attack = 0.001f, Sustain = 0.01f, Decay = 0.04f, LowPass = 5000 }
        );

        // Asteroid breaks: noise crunch + sub thump, bigger = lower and longer
        Set(Sfx.ExplodeSmall, 0.45f, 4, Boom(0.32f, 1.0f));
        Set(Sfx.ExplodeMedium, 0.6f, 3, Boom(0.6f, 0.75f));
        Set(Sfx.ExplodeLarge, 0.8f, 2, Boom(1.1f, 0.55f));
        // Ship: big explosion with a descending growl
        Set(
            Sfx.ShipExplode, 0.9f, 1,
            [
                .. Boom(1.6f, 0.5f),
                new Tone { Wave = Wave.Saw, Freq = 220, FreqEnd = 30, Attack = 0.005f, Sustain = 0.2f, Decay = 1.2f, LowPass = 1800, LowPassEnd = 120, Resonance = 0.6f, Volume = 0.5f },
            ]
        );
        // Life lost: systems powering down
        Set(
            Sfx.LifeLost, 0.45f, 1,
            new Tone { Wave = Wave.Saw, Delay = 0.25f, Freq = 330, FreqEnd = 50, Attack = 0.02f, Sustain = 0.2f, Decay = 0.9f, LowPass = 2200, LowPassEnd = 250, Resonance = 0.5f },
            new Tone { Wave = Wave.Sine, Delay = 0.25f, Freq = 165, FreqEnd = 25, Attack = 0.02f, Sustain = 0.2f, Decay = 0.9f, Volume = 0.6f }
        );
        // Respawn: rising shimmer (materialise)
        Set(
            Sfx.Respawn, 0.4f, 1,
            new Tone { Wave = Wave.Sine, Freq = 220, FreqEnd = 880, Vibrato = 0.03f, VibratoRate = 18, Attack = 0.1f, Sustain = 0.3f, Decay = 0.25f },
            new Tone { Wave = Wave.Triangle, Freq = 330, FreqEnd = 1320, Attack = 0.1f, Sustain = 0.3f, Decay = 0.25f, Volume = 0.5f },
            new Tone { Wave = Wave.Noise, Freq = 8000, Attack = 0.3f, Sustain = 0.05f, Decay = 0.3f, HighPass = 3000, Volume = 0.15f }
        );
        // Phase shield absorbs a hit: metallic ring
        Set(
            Sfx.ShieldHit, 0.5f, 2,
            new Tone { Wave = Wave.Sine, Freq = 1180, FreqEnd = 980, Attack = 0.002f, Sustain = 0.03f, Decay = 0.4f },
            new Tone { Wave = Wave.Sine, Freq = 1770, FreqEnd = 1500, Attack = 0.002f, Sustain = 0.02f, Decay = 0.3f, Volume = 0.6f },
            new Tone { Wave = Wave.Noise, Freq = 6000, Attack = 0.001f, Sustain = 0.01f, Decay = 0.08f, HighPass = 1500, Volume = 0.4f }
        );

        // Pickups: soft glassy blips (the engine raises the pitch on rapid pickups)
        Set(
            Sfx.OrePickup, 0.25f, 3,
            new Tone { Wave = Wave.Sine, Freq = 1250, FreqEnd = 1500, Attack = 0.002f, Sustain = 0.015f, Decay = 0.06f },
            new Tone { Wave = Wave.Triangle, Freq = 2500, FreqEnd = 3000, Attack = 0.002f, Sustain = 0.01f, Decay = 0.04f, Volume = 0.3f }
        );
        Set(
            Sfx.XpPickup, 0.22f, 3,
            new Tone { Wave = Wave.Sine, Freq = 1760, FreqEnd = 2100, Attack = 0.002f, Sustain = 0.01f, Decay = 0.05f },
            new Tone { Wave = Wave.Square, Freq = 880, Duty = 0.25f, Attack = 0.002f, Sustain = 0.01f, Decay = 0.04f, LowPass = 3000, Volume = 0.2f }
        );
        // Level up: rising E minor (add 9) arpeggio
        float[] arp = [329.6f, 392f, 493.9f, 740f, 659.3f, 987.8f];
        var arpTones = new List<Tone>();
        for (var i = 0; i < arp.Length; i++)
        {
            arpTones.Add(new Tone { Wave = Wave.Square, Delay = i * 0.075f, Freq = arp[i], Duty = 0.25f, Attack = 0.004f, Sustain = 0.05f, Decay = 0.35f, LowPass = 2800, Volume = 0.5f });
            arpTones.Add(new Tone { Wave = Wave.Sine, Delay = i * 0.075f, Freq = arp[i] * 2.003f, Attack = 0.004f, Sustain = 0.05f, Decay = 0.45f, Volume = 0.3f });
        }
        Set(Sfx.LevelUp, 0.5f, 1, [.. arpTones]);

        // Level-up fanfare: a "ba-da-DAAH" pickup into a bright E major brass chord (a Picardy lift over the
        // E-Phrygian music), a sub thump on the downbeat, a rising sparkle run and a cymbal-like shimmer
        var fanfare = new List<Tone>
        {
            new() { Wave = Wave.Square, Freq = 493.9f, Duty = 0.3f, Attack = 0.003f, Sustain = 0.04f, Decay = 0.05f, LowPass = 3000, Volume = 0.45f },
            new() { Wave = Wave.Square, Delay = 0.085f, Freq = 493.9f, Duty = 0.3f, Attack = 0.003f, Sustain = 0.04f, Decay = 0.05f, LowPass = 3200, Volume = 0.45f },
            new() { Wave = Wave.Sine, Delay = 0.17f, Freq = 110f, FreqEnd = 45f, Attack = 0.002f, Sustain = 0.05f, Decay = 0.35f, Punch = 0.4f, Volume = 0.6f },
            new() { Wave = Wave.Noise, Delay = 0.17f, Freq = 9000f, Attack = 0.01f, Sustain = 0.1f, Decay = 0.7f, HighPass = 4000, Volume = 0.16f },
        };
        foreach (var (freq, vol) in new[] { (329.6f, 0.4f), (659.3f, 0.5f), (830.6f, 0.4f), (987.8f, 0.4f) })
        {
            // Brass: saws whose filter opens on the attack, with a slow vibrato on the sustain
            fanfare.Add(new Tone { Wave = Wave.Saw, Delay = 0.17f, Freq = freq, Vibrato = 0.006f, VibratoRate = 5.5f, Attack = 0.02f, Sustain = 0.38f, Decay = 0.45f, LowPass = 900, LowPassEnd = 4200, Resonance = 0.35f, Volume = vol });
        }
        float[] sparkle = [1318.5f, 1661.2f, 1975.5f, 2637f];
        for (var i = 0; i < sparkle.Length; i++)
            fanfare.Add(new Tone { Wave = Wave.Sine, Delay = 0.24f + i * 0.055f, Freq = sparkle[i], Attack = 0.002f, Sustain = 0.03f, Decay = 0.4f, Volume = 0.28f });
        Set(Sfx.LevelUpFanfare, 0.55f, 1, [.. fanfare]);

        // Critical hit: a bright two-partial metallic ping over a short snap
        Set(
            Sfx.Crit, 0.38f, 2,
            new Tone { Wave = Wave.Square, Freq = 2093f, Duty = 0.25f, Attack = 0.001f, Sustain = 0.015f, Decay = 0.12f, LowPass = 4500, Volume = 0.6f },
            new Tone { Wave = Wave.Sine, Freq = 3136f, Attack = 0.001f, Sustain = 0.02f, Decay = 0.18f, Volume = 0.7f },
            new Tone { Wave = Wave.Noise, Freq = 9000, Attack = 0.001f, Sustain = 0.004f, Decay = 0.02f, HighPass = 3000, Volume = 0.4f }
        );
        // Comet warning: an icy rising shimmer with a soft whoosh
        Set(
            Sfx.CometWarning, 0.42f, 1,
            new Tone { Wave = Wave.Sine, Freq = 880f, FreqEnd = 1760f, Vibrato = 0.02f, VibratoRate = 14, Attack = 0.05f, Sustain = 0.35f, Decay = 0.3f, Volume = 0.6f },
            new Tone { Wave = Wave.Triangle, Delay = 0.08f, Freq = 1318.5f, FreqEnd = 2637f, Attack = 0.05f, Sustain = 0.3f, Decay = 0.3f, Volume = 0.35f },
            new Tone { Wave = Wave.Noise, Freq = 5000, Attack = 0.15f, Sustain = 0.3f, Decay = 0.35f, LowPass = 1200, LowPassEnd = 4000, Resonance = 0.4f, Volume = 0.3f }
        );
        // Last life: a quiet lub-dub heartbeat, pitched high enough for phone speakers, after the respawn shimmer
        Set(
            Sfx.LastLife, 0.3f, 1,
            new Tone { Wave = Wave.Sine, Delay = 0.45f, Freq = 120f, FreqEnd = 80f, Attack = 0.005f, Sustain = 0.03f, Decay = 0.16f },
            new Tone { Wave = Wave.Triangle, Delay = 0.45f, Freq = 240f, FreqEnd = 160f, Attack = 0.005f, Sustain = 0.02f, Decay = 0.1f, LowPass = 900, Volume = 0.35f },
            new Tone { Wave = Wave.Sine, Delay = 0.68f, Freq = 105f, FreqEnd = 70f, Attack = 0.005f, Sustain = 0.03f, Decay = 0.22f, Volume = 0.75f },
            new Tone { Wave = Wave.Triangle, Delay = 0.68f, Freq = 210f, FreqEnd = 140f, Attack = 0.005f, Sustain = 0.02f, Decay = 0.12f, LowPass = 900, Volume = 0.25f }
        );

        // Cards and menus: crisp UI ticks and two-note confirms
        Set(Sfx.CardMove, 0.3f, 2, new Tone { Wave = Wave.Triangle, Freq = 1100, Attack = 0.001f, Sustain = 0.012f, Decay = 0.03f });
        Set(
            Sfx.CardSelect, 0.4f, 1,
            new Tone { Wave = Wave.Square, Freq = 659.3f, Duty = 0.3f, ArpTime = 0.06f, ArpMul = 1.5f, Attack = 0.003f, Sustain = 0.1f, Decay = 0.2f, LowPass = 3200 },
            new Tone { Wave = Wave.Sine, Freq = 1318.5f, ArpTime = 0.06f, ArpMul = 1.5f, Attack = 0.003f, Sustain = 0.1f, Decay = 0.25f, Volume = 0.4f }
        );
        Set(Sfx.MenuMove, 0.3f, 2, new Tone { Wave = Wave.Square, Freq = 784, Duty = 0.2f, Attack = 0.001f, Sustain = 0.015f, Decay = 0.03f, LowPass = 2400 });
        Set(
            Sfx.MenuConfirm, 0.4f, 1,
            new Tone { Wave = Wave.Saw, Freq = 392, ArpTime = 0.07f, ArpMul = 2f, Attack = 0.003f, Sustain = 0.12f, Decay = 0.25f, LowPass = 2500, Resonance = 0.4f },
            new Tone { Wave = Wave.Sine, Freq = 784, ArpTime = 0.07f, ArpMul = 1.5f, Attack = 0.003f, Sustain = 0.12f, Decay = 0.3f, Volume = 0.5f }
        );

        // Workshop: a bright rising three-note chime for a purchase, a low double buzz when it's refused
        Set(
            Sfx.Purchase, 0.45f, 1,
            new Tone { Wave = Wave.Square, Freq = 523.3f, Duty = 0.25f, ArpTime = 0.06f, ArpMul = 1.26f, Attack = 0.002f, Sustain = 0.16f, Decay = 0.25f, LowPass = 3600 },
            new Tone { Wave = Wave.Sine, Delay = 0.12f, Freq = 1568f, Attack = 0.002f, Sustain = 0.06f, Decay = 0.4f, Volume = 0.45f },
            new Tone { Wave = Wave.Noise, Freq = 7000, Attack = 0.001f, Sustain = 0.01f, Decay = 0.08f, HighPass = 3000, Volume = 0.2f }
        );
        Set(
            Sfx.Denied, 0.35f, 1,
            new Tone { Wave = Wave.Square, Freq = 130.8f, Duty = 0.4f, Attack = 0.002f, Sustain = 0.06f, Decay = 0.03f, LowPass = 1400 },
            new Tone { Wave = Wave.Square, Delay = 0.11f, Freq = 110f, Duty = 0.4f, Attack = 0.002f, Sustain = 0.08f, Decay = 0.05f, LowPass = 1200 }
        );

        // Swarm warning: two wails of a filtered klaxon
        Set(
            Sfx.SwarmSiren, 0.45f, 1,
            new Tone { Wave = Wave.Saw, Freq = 560, Vibrato = 0.22f, VibratoRate = 1.4f, Attack = 0.05f, Sustain = 1.2f, Decay = 0.3f, LowPass = 1800, Resonance = 0.5f },
            new Tone { Wave = Wave.Square, Freq = 280, Duty = 0.5f, Vibrato = 0.22f, VibratoRate = 1.4f, Attack = 0.05f, Sustain = 1.2f, Decay = 0.3f, LowPass = 900, Volume = 0.5f }
        );
        // Warp out: rising charge, then a rushing release
        Set(
            Sfx.WarpOut, 0.6f, 1,
            new Tone { Wave = Wave.Saw, Freq = 80, FreqEnd = 1600, Attack = 0.6f, Sustain = 0.3f, Decay = 0.4f, LowPass = 400, LowPassEnd = 6000, Resonance = 0.7f },
            new Tone { Wave = Wave.Noise, Delay = 0.7f, Freq = 9000, FreqEnd = 2000, Attack = 0.02f, Sustain = 0.1f, Decay = 0.8f, LowPass = 6000, LowPassEnd = 400, Volume = 0.7f },
            new Tone { Wave = Wave.Sine, Delay = 0.7f, Freq = 120, FreqEnd = 40, Attack = 0.01f, Sustain = 0.05f, Decay = 0.6f, Volume = 0.7f }
        );
        // Motherlode inbound: a slow, deep two-tone air-raid wail (lower and longer than the swarm klaxon)
        Set(
            Sfx.BossSiren, 0.5f, 1,
            new Tone { Wave = Wave.Saw, Freq = 220, FreqEnd = 330, Vibrato = 0.18f, VibratoRate = 0.8f, Attack = 0.25f, Sustain = 2.2f, Decay = 0.6f, LowPass = 1400, Resonance = 0.6f },
            new Tone { Wave = Wave.Square, Freq = 110, FreqEnd = 165, Duty = 0.45f, Vibrato = 0.18f, VibratoRate = 0.8f, Attack = 0.25f, Sustain = 2.2f, Decay = 0.6f, LowPass = 700, Volume = 0.55f },
            new Tone { Wave = Wave.Sine, Freq = 55, Attack = 0.4f, Sustain = 2.0f, Decay = 0.8f, Volume = 0.6f }
        );
        // Motherlode enters: a low brass stab over a taiko hit, a minor second above for menace
        Set(
            Sfx.BossArrive, 0.6f, 1,
            new Tone { Wave = Wave.Saw, Freq = 82.4f, Attack = 0.02f, Sustain = 0.5f, Decay = 1.2f, LowPass = 900, LowPassEnd = 250, Resonance = 0.5f },
            new Tone { Wave = Wave.Saw, Freq = 87.3f, Attack = 0.02f, Sustain = 0.5f, Decay = 1.2f, LowPass = 900, LowPassEnd = 250, Volume = 0.6f },
            new Tone { Wave = Wave.Sine, Freq = 70, FreqEnd = 38, Attack = 0.002f, Sustain = 0.05f, Decay = 0.7f, Punch = 0.5f, Volume = 0.9f },
            new Tone { Wave = Wave.Noise, Freq = 3000, FreqEnd = 400, Attack = 0.002f, Sustain = 0.02f, Decay = 0.3f, LowPass = 1500, Volume = 0.4f }
        );
        // Core exposed: a cracking metallic clang and a hiss
        Set(
            Sfx.BossExposed, 0.5f, 1,
            new Tone { Wave = Wave.Square, Freq = 392, FreqEnd = 196, Duty = 0.3f, Attack = 0.001f, Sustain = 0.05f, Decay = 0.5f, LowPass = 2600, Volume = 0.7f },
            new Tone { Wave = Wave.Sine, Freq = 1244, Attack = 0.001f, Sustain = 0.02f, Decay = 0.6f, Volume = 0.4f },
            new Tone { Wave = Wave.Noise, Delay = 0.05f, Freq = 8000, Attack = 0.05f, Sustain = 0.3f, Decay = 0.5f, HighPass = 2500, Volume = 0.35f }
        );
        // Motherlode destroyed: a long rumbling boom with a rising major chord over it
        var defeated = new List<Tone>(Boom(2.2f, 0.45f));
        float[] chord = [261.6f, 329.6f, 392f, 523.3f];
        for (var i = 0; i < chord.Length; i++)
            defeated.Add(new Tone { Wave = Wave.Square, Delay = 0.35f + i * 0.09f, Freq = chord[i], Duty = 0.3f, Attack = 0.01f, Sustain = 0.5f, Decay = 0.9f, LowPass = 3000, Volume = 0.3f });
        Set(Sfx.BossDefeated, 0.75f, 1, [.. defeated]);
        return sounds;
    }

    // The Motherlode's drone: a low detuned saw pair with a slow filter swell, looped (1.5 s)
    private static float[] BuildDrone()
    {
        var raw = Synth.Render(
            77, 0.7f,
            new Tone { Wave = Wave.Saw, Freq = 41.2f, Attack = 0.01f, Sustain = 1.9f, Decay = 0.001f, LowPass = 220, Resonance = 0.5f },
            new Tone { Wave = Wave.Saw, Freq = 41.6f, Attack = 0.01f, Sustain = 1.9f, Decay = 0.001f, LowPass = 300, Volume = 0.8f },
            new Tone { Wave = Wave.Sine, Freq = 82.4f, Vibrato = 0.01f, VibratoRate = 0.7f, Attack = 0.01f, Sustain = 1.9f, Decay = 0.001f, Volume = 0.5f }
        );
        var body = raw.AsSpan(Synth.Rate / 20, Synth.Rate * 3 / 2).ToArray();
        return Synth.Loop(body, 0.3f);
    }

    // Explosion: crunchy noise whose grain and filter fall, plus a sub thump
    private static Tone[] Boom(float length, float brightness) =>
    [
        new Tone { Wave = Wave.Noise, Freq = 5000 * brightness, FreqEnd = 600 * brightness, Attack = 0.002f, Sustain = length * 0.1f, Decay = length * 0.9f, Punch = 0.6f, LowPass = 4500 * brightness, LowPassEnd = 200 },
        new Tone { Wave = Wave.Sine, Freq = 110 * brightness + 30, FreqEnd = 32, Attack = 0.002f, Sustain = length * 0.08f, Decay = length * 0.6f, Volume = 0.9f },
    ];

    // Engine rumble: low filtered noise, crossfaded into a seamless 1 s loop
    private static float[] BuildThrust()
    {
        var raw = Synth.Render(
            99, 0.9f,
            new Tone { Wave = Wave.Noise, Freq = 2400, Attack = 0.01f, Sustain = 1.3f, Decay = 0.001f, LowPass = 260, Resonance = 0.3f },
            new Tone { Wave = Wave.Noise, Freq = 6000, Attack = 0.01f, Sustain = 1.3f, Decay = 0.001f, LowPass = 900, HighPass = 400, Volume = 0.25f }
        );
        // Drop the attack/decay edges, then loop
        var body = raw.AsSpan(Synth.Rate / 50, Synth.Rate * 6 / 5).ToArray();
        return Synth.Loop(body, 0.2f);
    }
}
