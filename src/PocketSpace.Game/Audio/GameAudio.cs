namespace PocketSpace.Game.Audio;

/// <summary>Every sound effect. All are synthesised at startup (see <see cref="SfxBank"/>).</summary>
public enum Sfx
{
    Laser,
    Spread,
    Seeker,
    Mine,
    Chain,
    Nova,
    Beam,
    DroneHit,
    ExplodeSmall,
    ExplodeMedium,
    ExplodeLarge,
    ShipExplode,
    LifeLost,
    Respawn,
    ShieldHit,
    OrePickup,
    XpPickup,
    LevelUp,
    CardMove,
    CardSelect,
    SwarmSiren,
    WarpOut,
    MenuMove,
    MenuConfirm,

    /// <summary>Workshop: an upgrade was bought.</summary>
    Purchase,

    /// <summary>Workshop: can't buy (locked, maxed or not enough ore).</summary>
    Denied,

    /// <summary>The level-up transition: a bright major brass stab with a rising sparkle (the arpeggio is for chained hands).</summary>
    LevelUpFanfare,

    /// <summary>Critical hit (Critical mod): a bright metallic ping.</summary>
    Crit,

    /// <summary>A comet is about to cross: a rising icy shimmer.</summary>
    CometWarning,

    /// <summary>The Motherlode is inbound: a slow, deep two-tone air-raid siren.</summary>
    BossSiren,

    /// <summary>The Motherlode enters: a low brass-and-taiko sting.</summary>
    BossArrive,

    /// <summary>Its core is exposed: a cracking clang with a hiss.</summary>
    BossExposed,

    /// <summary>Its core breaks: a huge rumbling boom under a rising major chord.</summary>
    BossDefeated,

    /// <summary>The ship flies on its last life: a soft, low two-beat heartbeat, once (after the respawn shimmer).</summary>
    LastLife,

    /// <summary>A Flak Cannon shell airbursts: a sharp crack over a short shrapnel hiss.</summary>
    Airburst,
}

public enum MusicMode
{
    /// <summary>Title / home / summary: drone and pads only.</summary>
    Calm,

    /// <summary>In a round: the full track; the intense layer joins at <see cref="MusicData.IntenseAt"/>.</summary>
    Round,
}

/// <summary>What the simulation calls to make noise. It never reads anything back, so the sim stays deterministic.</summary>
public interface IGameAudio
{
    /// <param name="pan">-1 (left) .. 1 (right).</param>
    /// <param name="pitchJitter">Random pitch variation, as a fraction (0.05 = +-5%).</param>
    void Play(Sfx sfx, float pan = 0f, float pitchJitter = 0f);

    /// <summary>Engine rumble level 0..1; the loop fades towards it.</summary>
    void SetThrust(float level);

    /// <summary>The Motherlode's drone level 0..1 (a second loop); fades towards it.</summary>
    void SetDrone(float level) { }

    /// <param name="intensity">Round progress 0..1.</param>
    void SetMusic(MusicMode mode, float intensity);
}

/// <summary>Silent audio for headless tests and when no engine is attached.</summary>
public sealed class NullGameAudio : IGameAudio
{
    public static readonly NullGameAudio Instance = new();

    public void Play(Sfx sfx, float pan = 0f, float pitchJitter = 0f) { }

    public void SetThrust(float level) { }

    public void SetMusic(MusicMode mode, float intensity) { }
}

/// <summary>
/// A playback device. The platform owns it and pulls interleaved float32 stereo at
/// <see cref="Mixer.SampleRate"/> from <see cref="AudioEngine.Render"/> (desktop: SDL; Android can do the same).
/// </summary>
public interface IAudioOutput : IDisposable
{
    bool IsOpen { get; }

    /// <summary>Stops / restarts the device (the app went to the background / came back).</summary>
    void SetPaused(bool paused);
}

/// <summary>No device: the game carries on silently.</summary>
public sealed class NullAudioOutput : IAudioOutput
{
    public bool IsOpen => false;

    public void SetPaused(bool paused) { }

    public void Dispose() { }
}

/// <summary>data/audio.json.</summary>
public sealed class AudioSettings
{
    public float Master { get; set; } = 0.8f;
    public float Music { get; set; } = 0.6f;
    public float Sfx { get; set; } = 0.8f;
    public bool MusicMuted { get; set; }

    /// <summary>Optional per-sound gain by name (e.g. "laser": 0.5), multiplied with the built-in level.</summary>
    public Dictionary<string, float> Sounds { get; set; } = new();
}
