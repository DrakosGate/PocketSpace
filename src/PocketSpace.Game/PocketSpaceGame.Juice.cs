using System.Numerics;
using PocketSpace.Game.Audio;

namespace PocketSpace.Game;

// Game feel (GDD 15 Phase 6b, data/juice.json): screen shake, hit-stop, the eased level-up transition and the warp
// transitions. Shake and the warp / pulse timers are presentation only and never touch the sim's RNG; hit-stop and
// the level-up time-scale change the sim's timing, deterministically.
public sealed partial class PocketSpaceGame
{
    private float _trauma;
    private float _shakePhase;
    private float _hitStop;
    private float _stageTime;
    private float _stageFrom = 1f;
    private bool _chainReveal;
    private float _pulseTime = -1f;
    private float _arriveTime = -1f;

    /// <summary>Screen shake is on (hub Settings, saved; on by default).</summary>
    public bool ScreenShake => Settings.ScreenShake ?? true;

    /// <summary>
    /// Reduce Flashes is on (hub Settings, saved; off by default): warps fade to dark instead of white, and hit
    /// flashes, strobes and shockwave glows are toned down. Presentation only.
    /// </summary>
    public bool ReduceFlashes => Settings.ReduceFlashes ?? false;

    /// <summary>With Reduce Flashes on: how far hit flashes go toward white, and the shockwave glow's strength.</summary>
    public const float ReducedFlash = 0.35f;

    /// <summary>Current shake trauma (0..1); decays over time. Tracked even with the setting off.</summary>
    public float Trauma => _trauma;

    /// <summary>
    /// How far to offset the whole presented canvas this frame, in canvas pixels (sub-pixel; the presenter shifts
    /// the image, nothing is redrawn). Zero when Screen Shake is off.
    /// </summary>
    public Vector2 ShakeOffset
    {
        get
        {
            if (!ScreenShake || _trauma <= 0f)
                return Vector2.Zero;
            var s = Config.Juice.Shake;
            var amp = MathF.Max(0f, s.MaxOffset) * _trauma * _trauma;
            var p = _shakePhase * MathF.Tau;
            // Two incommensurate sines per axis: a smooth, non-repeating wobble without any random numbers
            var x = MathF.Sin(p + 0.3f) * 0.65f + MathF.Sin(p * 2.37f + 1.9f) * 0.35f;
            var y = MathF.Sin(p * 1.13f + 2.1f) * 0.65f + MathF.Sin(p * 2.71f + 0.7f) * 0.35f;
            return new Vector2(x, y) * amp;
        }
    }

    /// <summary>Adds shake trauma (summed, capped at 1).</summary>
    public void AddShake(float trauma)
    {
        if (trauma > 0f)
            _trauma = MathF.Min(1f, _trauma + trauma);
    }

    /// <summary>Seconds of hit-stop still to run (the round is frozen while above zero).</summary>
    public float HitStopRemaining => _hitStop;

    /// <summary>Freezes the round for <paramref name="seconds"/>; overlapping requests add up to at most hitStop.max.</summary>
    public void HitStop(float seconds)
    {
        if (seconds <= 0f)
            return;
        _hitStop = MathF.Min(MathF.Max(0f, Config.Juice.HitStop.Max), _hitStop + seconds);
    }

    /// <summary>Where the level-up transition is.</summary>
    public LevelUpStage LevelUpStage { get; private set; }

    /// <summary>The cards are fully in and accept input.</summary>
    public bool CardsReady => _cards != null && LevelUpStage == LevelUpStage.Open;

    /// <summary>Multiplier on the round's simulation step (eases to 0 for the level-up cards and back to 1).</summary>
    public float SimTimeScale { get; private set; } = 1f;

    /// <summary>0..1 through the current level-up stage (1 while the cards are open, 0 with no level-up).</summary>
    public float LevelUpStageProgress =>
        LevelUpStage switch
        {
            LevelUpStage.Intro => Progress(_stageTime, Config.Juice.LevelUp.IntroSeconds),
            LevelUpStage.Reveal => Progress(_stageTime, RevealSeconds),
            LevelUpStage.Outro => Progress(_stageTime, Config.Juice.LevelUp.OutroSeconds),
            LevelUpStage.Open => 1f,
            _ => 0f,
        };

    /// <summary>The hand on screen slid in straight after a pick (queued level-ups), without the intro.</summary>
    public bool ChainedReveal => _chainReveal;

    /// <summary>0..1 through the level-up pulse leaving the ship, or -1 when none.</summary>
    public float LevelUpPulse => Timer(_pulseTime, Config.Juice.LevelUp.PulseSeconds);

    /// <summary>0..1 through a warp arrival (sector, summary or hub), or -1 when none.</summary>
    public float ArriveProgress => Timer(_arriveTime, Config.Juice.Warp.ArriveSeconds);

    /// <summary>0..1 white-out at the end of a warp (into a wormhole, or home at the round end).</summary>
    public float WhiteOut
    {
        get
        {
            var w = Config.Juice.Warp;
            float remaining;
            if (Departing)
                remaining = Config.Difficulty.Hub.DepartSeconds - _departTimer;
            else if (Phase == GamePhase.RoundEnd && LastResult?.Outcome != RoundOutcome.Died)
                remaining = Config.Difficulty.WarpOutSeconds - PhaseTime;
            else
                return 0f;
            var t = 1f - Math.Clamp(remaining / MathF.Max(0.01f, w.WhiteOutSeconds), 0f, 1f);
            return Math.Clamp(w.WhiteOut, 0f, 1f) * t * t;
        }
    }

    private float RevealSeconds => _chainReveal ? Config.Juice.LevelUp.ChainSeconds : Config.Juice.LevelUp.RevealSeconds;

    private static float Progress(float time, float duration) => duration <= 0f ? 1f : Math.Clamp(time / duration, 0f, 1f);

    private static float Timer(float time, float duration) => time < 0f || time >= duration ? -1f : time / duration;

    // Real-time presentation timers: run whenever the game isn't paused (not slowed by the level-up or hit-stop)
    private void UpdateJuice(float dt)
    {
        var s = Config.Juice.Shake;
        _trauma = MathF.Max(0f, _trauma - MathF.Max(0f, s.Decay) * dt);
        _shakePhase += dt * s.Frequency;
        if (_shakePhase > 1000f)
            _shakePhase -= 1000f;
        if (_pulseTime >= 0f)
            _pulseTime = _pulseTime + dt >= Config.Juice.LevelUp.PulseSeconds ? -1f : _pulseTime + dt;
        if (_arriveTime >= 0f)
            _arriveTime = _arriveTime + dt >= Config.Juice.Warp.ArriveSeconds ? -1f : _arriveTime + dt;
        Shockwaves.Update(dt);
    }

    /// <summary>Back to full speed with no transition (round start / end, hub, title).</summary>
    private void ResetTransitions()
    {
        LevelUpStage = LevelUpStage.None;
        SimTimeScale = 1f;
        _stageTime = 0f;
        _chainReveal = false;
        _hitStop = 0f;
        _pulseTime = -1f;
    }

    /// <summary>A warp arrival: the white clears and streaks fly outward; a shockwave leaves the ship.</summary>
    private void BeginArrival(Vector2 at, uint color)
    {
        _arriveTime = 0f;
        RaiseShockwave(at, ShockwaveSize.Large, color);
    }

    // First level-up of a sequence: ease the sim down, pulse from the ship, fanfare
    private void BeginLevelUpIntro()
    {
        _stageFrom = SimTimeScale;
        _stageTime = 0f;
        _chainReveal = false;
        LevelUpStage = LevelUpStage.Intro;
        _pulseTime = 0f;
        var color = Config.Xp.OrbColorValue;
        RaiseShockwave(Ship.Position, ShockwaveSize.Large, color);
        AddShake(Config.Juice.Shake.LevelUp);
        Audio.Play(Sfx.LevelUpFanfare);
        if (Config.Juice.LevelUp.IntroSeconds <= 0f)
            BeginReveal(chain: false);
    }

    private void BeginReveal(bool chain)
    {
        LevelUpStage = LevelUpStage.Reveal;
        _chainReveal = chain;
        _stageTime = 0f;
        SimTimeScale = 0f;
        _cardArmed = false;
        if (RevealSeconds <= 0f)
            LevelUpStage = LevelUpStage.Open;
    }

    private void BeginOutro()
    {
        _stageFrom = SimTimeScale;
        _stageTime = 0f;
        _chainReveal = false;
        LevelUpStage = LevelUpStage.Outro;
        if (Config.Juice.LevelUp.OutroSeconds <= 0f)
        {
            LevelUpStage = LevelUpStage.None;
            SimTimeScale = 1f;
        }
    }

    /// <summary>Advances the level-up transition in real time and sets <see cref="SimTimeScale"/>.</summary>
    private void UpdateLevelUpTransition(float dt)
    {
        var cfg = Config.Juice.LevelUp;
        switch (LevelUpStage)
        {
            case LevelUpStage.Intro:
            {
                _stageTime += dt;
                var t = Progress(_stageTime, cfg.IntroSeconds);
                // Brakes hard then settles: (1 - t)^2 reaches 0 with zero slope
                SimTimeScale = _stageFrom * (1f - t) * (1f - t);
                if (t >= 1f)
                    BeginReveal(chain: false);
                break;
            }
            case LevelUpStage.Reveal:
                _stageTime += dt;
                SimTimeScale = 0f;
                if (_stageTime >= RevealSeconds)
                    LevelUpStage = LevelUpStage.Open;
                break;
            case LevelUpStage.Open:
                SimTimeScale = 0f;
                break;
            case LevelUpStage.Outro:
            {
                _stageTime += dt;
                var t = Progress(_stageTime, cfg.OutroSeconds);
                SimTimeScale = _stageFrom + (1f - _stageFrom) * t * t * (3f - 2f * t);
                if (t >= 1f)
                {
                    LevelUpStage = LevelUpStage.None;
                    SimTimeScale = 1f;
                }
                break;
            }
            default:
                SimTimeScale = 1f;
                break;
        }
    }
}
