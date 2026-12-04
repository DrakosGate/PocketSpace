namespace PocketSpace.Game;

/// <summary>juice.json: screen shake, hit-stop, the level-up transition, warp transitions and the pickup combo.</summary>
public sealed class JuiceConfig
{
    public ShakeConfig Shake { get; set; } = new();
    public HitStopConfig HitStop { get; set; } = new();
    public LevelUpTransitionConfig LevelUp { get; set; } = new();
    public WarpTransitionConfig Warp { get; set; } = new();
    public PickupComboConfig PickupCombo { get; set; } = new();
}

/// <summary>Trauma per event (0..1, summed and capped at 1); offset = maxOffset * trauma^2 canvas px.</summary>
public sealed class ShakeConfig
{
    public float MaxOffset { get; set; } = 2.5f;
    public float Decay { get; set; } = 2.2f;
    public float Frequency { get; set; } = 24f;
    public float LargeBreak { get; set; } = 0.4f;
    public float MediumBreak { get; set; }
    public float Volatile { get; set; } = 0.55f;
    public float ShipDeath { get; set; } = 0.85f;
    public float Swarm { get; set; } = 0.45f;
    public float LevelUp { get; set; } = 0.25f;
}

/// <summary>Seconds the round freezes; requests add up to at most <see cref="Max"/>.</summary>
public sealed class HitStopConfig
{
    public float LargeBreak { get; set; } = 0.045f;
    public float ShipDeath { get; set; } = 0.08f;
    public float Max { get; set; } = 0.09f;
}

public sealed class LevelUpTransitionConfig
{
    public float IntroSeconds { get; set; } = 0.35f;
    public float RevealSeconds { get; set; } = 0.3f;
    public float ChainSeconds { get; set; } = 0.18f;
    public float OutroSeconds { get; set; } = 0.2f;
    public float PulseSeconds { get; set; } = 0.55f;
    public float PulseRadius { get; set; } = 110f;
}

public sealed class WarpTransitionConfig
{
    public int Streaks { get; set; } = 28;
    public float WhiteOutSeconds { get; set; } = 0.4f;
    public float WhiteOut { get; set; } = 0.9f;
    public float ArriveSeconds { get; set; } = 0.7f;
}

public sealed class PickupComboConfig
{
    public float Window { get; set; } = 0.25f;

    /// <summary>Pickups closer together than this (s) share a step, so a magnet sweep climbs instead of jumping.</summary>
    public float MinSpacing { get; set; } = 0.035f;
    public float[] Steps { get; set; } = [0, 2, 4, 7, 9, 12, 14, 16];
}

/// <summary>Where the level-up transition is (see <see cref="PocketSpaceGame.LevelUpStage"/>).</summary>
public enum LevelUpStage
{
    /// <summary>No level-up: the sim runs at full speed.</summary>
    None,

    /// <summary>The sim eases down to a stop; pulse and fanfare. The hand is already rolled but hidden.</summary>
    Intro,

    /// <summary>The sim is stopped and the cards slide in; input is ignored.</summary>
    Reveal,

    /// <summary>The cards are in and can be picked.</summary>
    Open,

    /// <summary>A card was picked: the sim eases back up to full speed.</summary>
    Outro,
}
