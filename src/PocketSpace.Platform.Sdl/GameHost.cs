using System.Diagnostics;
using System.Numerics;
using PocketSpace.Game;
using PocketSpace.Game.Audio;
using PocketSpace.Platform.Rendering;

namespace PocketSpace.Platform;

/// <summary>How <see cref="GameHost.Run"/> runs: the desktop fills this from the command line, Android from the activity.</summary>
public sealed class GameHostOptions
{
    /// <summary>Loads data/*.json (from a folder on desktop, embedded resources on Android).</summary>
    public required Func<GameConfig> LoadConfig { get; init; }

    /// <summary>Where the tuning comes from, for the log.</summary>
    public string DataLabel { get; init; } = "data";

    /// <summary>
    /// Android: fullscreen (immersive) in any orientation, the Back button trapped (pause menu, quit on the title),
    /// pause + autosave + audio off in the background and the Vulkan surface rebuilt on resume.
    /// </summary>
    public bool Mobile { get; init; }

    /// <summary>Folder for save.json; null = SDL's pref path (app-private storage on Android).</summary>
    public string? SaveDir { get; init; }

    public bool ResetSave { get; init; }
    public bool ForcePlain { get; init; }
    public Action<BalanceLog>? RecordBalance { get; init; }
    public Action<BalanceLog>? RecordCheckpoint { get; init; }
    public bool God { get; init; }
    public bool PacingTest { get; init; }

    /// <summary>Testing: every round starts a few seconds before the Motherlode warning (boss.json spawnTime).</summary>
    public bool BossTest { get; init; }
    public DemoPilot? Demo { get; init; }
    public double TimeScale { get; init; } = 1.0;
    public double? QuitAfter { get; init; }
    public (int W, int H)? WindowPixels { get; init; }
    public (double At, int W, int H)? ResizeAt { get; init; }
    public CanvasCapture? Capture { get; init; }
    public bool ForceTouchUi { get; init; }

    /// <summary>Testing: these safe-area insets and rounded-corner radius (canvas px) instead of the window's, with the corners masked black.</summary>
    public (SafeInsets Insets, float Radius)? FakeSafeArea { get; init; }

    /// <summary>
    /// Makes the second screen for split mode (HUD and menus on it): a second SDL window on desktop, an Android
    /// Presentation on dual-screen handhelds. Null = no second screen.
    /// </summary>
    public Func<SdlWindow, ISecondScreen>? SecondScreen { get; init; }

    /// <summary>Testing: turns the SECOND SCREEN setting on at startup (e.g. for a demo run with a scratch save).</summary>
    public bool SecondScreenOn { get; init; }

    /// <summary>
    /// Testing: seeds the game and runs exactly one simulation step per rendered frame on a virtual clock, so
    /// runs (and their --capture frames) repeat exactly, e.g. to compare shader changes.
    /// </summary>
    public int? LockstepSeed { get; init; }

    /// <summary>Seed the next actual round, independent of hub activity and frame rate.</summary>
    public int? RoundSeed { get; init; }

    /// <summary>Seconds between [Perf] log lines (frame rate, CPU and GPU ms); 0 = only at exit.</summary>
    public double PerfLogSeconds { get; init; }

    /// <summary>The frame-rate cap until the player sets FRAME RATE (fps; <see cref="FrameRates.Max"/> = the display's rate).</summary>
    public int DefaultFrameRate { get; init; } = FrameRates.Max;
    public bool UseIPhoneFrameRates { get; init; }

    /// <summary>
    /// Polled about once a second: why the device wants to save power (e.g. "low power mode"), or null. While it
    /// says so, the frame rate is held to <see cref="FrameRates.PowerSaving"/> (never raised; the setting is
    /// untouched). Null = never (desktop, Android).
    /// </summary>
    public Func<string?>? PowerSaving { get; init; }

    /// <summary>
    /// Renders the window's surface at this fraction of its pixel size (0..1], which the OS compositor scales up to
    /// the screen, and returns true if the surface's size changed. GameHost asks for less than 1 only for the CRT
    /// frame, whose detail is tied to the canvas, not the screen (see <see cref="Resolution.SurfaceFraction"/>).
    /// Null = always the full pixel size (desktop, Android).
    /// </summary>
    public Func<SdlWindow, float, bool>? SetSurfaceScale { get; init; }

    /// <summary>Reconcile native view bounds before measuring the window. True if the drawable was resized.</summary>
    public Func<SdlWindow, bool>? SyncWindowLayout { get; init; }

    /// <summary>
    /// The radius of the screen's rounded corners in window coordinates (iOS points), or 0. The OS safe area leaves
    /// the corners out, so the insets grow until a box tucked into any corner clears the curve. Null = square corners.
    /// </summary>
    public Func<SdlWindow, float>? DisplayCornerRadius { get; init; }

    /// <summary>The device's haptics (iOS, Android); null = none, and Settings lists HAPTICS only while a gamepad (rumble) is connected.</summary>
    public IHaptics? Haptics { get; init; }

    /// <summary>
    /// Whether a gamepad (by SDL name) is the device's own controls (Android handhelds): its moments are felt on
    /// <see cref="Haptics"/>, not SDL rumble (see <see cref="HapticRouting"/>). Null = none are.
    /// </summary>
    public Func<string, bool>? IsBuiltInGamepad { get; init; }

    /// <summary>
    /// Blocks while the app is in the background until the OS has something for it or the time (s) is up, so the
    /// paused loop doesn't spin. Null = sleep 10 ms.
    /// </summary>
    public Action<double>? WaitInBackground { get; init; }
}

/// <summary>The SDL + Vulkan frame loop shared by the desktop and Android heads.</summary>
public static class GameHost
{
    private const double Step = FrameSchedule.Step;

    public static int Run(GameHostOptions options)
    {
        var maxStepsPerFrame = (int)Math.Ceiling(5 * options.TimeScale);

        VulkanLoaderLocator.ConfigureSdlHint();
        if (options.Mobile)
        {
            // Any orientation (the canvas adapts to the aspect); Back comes to us as AC_BACK instead of finishing
            Sdl.PInvoke.SetHint(Sdl.Constants.HintOrientations, "LandscapeLeft LandscapeRight Portrait PortraitUpsideDown");
            Sdl.PInvoke.SetHint(Sdl.Constants.HintAndroidTrapBackButton, "1");
        }
        Sdl.Init.Initialize(SdlInitFlags.Video | SdlInitFlags.Gamepad);
        var window = Sdl.Video.CreateWindow(
            "Pocket Space",
            options.WindowPixels?.W ?? PocketSpaceGame.BaseWidth * 3,
            options.WindowPixels?.H ?? PocketSpaceGame.BaseHeight * 3,
            SdlWindowFlags.Vulkan | SdlWindowFlags.Resizable | SdlWindowFlags.HighPixelDensity
                | (options.Mobile ? SdlWindowFlags.Fullscreen : 0)
        );
        // --window / --resize-at sizes are in pixels; on HiDPI displays the window size is in points
        void SetWindowPixels(int w, int h)
        {
            var density = MathF.Max(1f, Sdl.Video.GetWindowPixelDensity(window));
            Sdl.Video.SetWindowSize(window, (int)MathF.Round(w / density), (int)MathF.Round(h / density));
        }
        if (options.WindowPixels is { } requested)
            SetWindowPixels(requested.W, requested.H);

        // Internal canvas size from the window's pixel size (GDD 14.4) less the PLAY AREA margins; re-chosen whenever
        // the window resizes or the setting changes
        var playArea = PlayArea.Full;
        Resolution CurrentResolution(VulkanPresenter? activePresenter = null)
        {
            if (options.SyncWindowLayout?.Invoke(window) == true)
                activePresenter?.InvalidateSwapchain();
            Sdl.Video.GetWindowSizeInPixels(window, out var pw, out var ph);
            return Resolution.Choose(pw, ph, PlayMargins.For(playArea, pw, ph));
        }
        var resolution = CurrentResolution();
        var presenter = new VulkanPresenter(new SdlSurfaceSource(window), resolution.Width, resolution.Height);
        HostLog.Write(
            $"[Vulkan] {presenter.DeviceName}, {presenter.ColorFormat}, {presenter.Extent.Width}x{presenter.Extent.Height}"
                + (presenter.ValidationEnabled ? ", validation on" : "")
                + (presenter.GpuTimingSupported ? ", GPU timestamps" : ", no GPU timestamps (FPS counter shows CPU work)")
        );

        var game = new PocketSpaceGame(options.LoadConfig(), options.LockstepSeed ?? 0);
        game.RecordBalance = options.RecordBalance;
        game.RecordCheckpoint = options.RecordCheckpoint;
        game.NextRoundSeed = options.RoundSeed;
        if (options.BossTest)
        {
            var boss = game.Config.Boss;
            game.RoundStartTime = MathF.Max(0f, boss.SpawnTime - boss.WarningSeconds - 4f);
            HostLog.Write($"[Boss] test: rounds start at {(int)game.RoundStartTime / 60}:{(int)game.RoundStartTime % 60:00}");
        }

        // save.json in the per-user app-data folder (GDD 13.5); settings in it override the data defaults
        var saveDir = options.SaveDir ?? PrefPath();
        var saves = new SaveSystem(new FileSaveStorage(saveDir));
        if (options.ResetSave)
        {
            saves.Reset();
            HostLog.Write("[Save] reset: deleted save.json and its backup");
        }
        game.Saves = saves;
        game.LoadSave();
        if (options.SecondScreenOn)
            game.Settings.SecondScreen = true;
        var demo = options.Demo;
        if (demo != null)
            game.ControlsHintEnabled = false; // the demo pilot doesn't read hints
        else
            game.OfferSavedRun(); // a round the OS closed the app on: the title offers RESUME RUN / ABANDON RUN
        HostLog.Write(
            $"[Save] {Path.Combine(saveDir, SaveSystem.FileName)}: "
                + (saves.LoadedVersion < 0 ? "new game" : $"loaded (file v{saves.LoadedVersion}{(saves.RecoveredFromBackup ? ", from backup" : "")})")
                + $", inventory [{string.Join(' ', game.Bank.Amounts)}], {game.Upgrades.All.Values.Sum()} upgrade levels"
                + (game.RunOffered ? ", interrupted run offered" : "")
        );
        var savesReported = 0;
        void ReportSaveWarnings()
        {
            for (; savesReported < saves.Warnings.Count; savesReported++)
                HostLog.Write($"[Save] warning: {saves.Warnings[savesReported]}");
        }
        ReportSaveWarnings();

        var audio = new AudioEngine(game.EffectiveAudio, game.Config.Music) { PickupCombo = game.Config.Juice.PickupCombo };
        var audioOutput = SdlAudioOutput.Open(audio);
        game.Audio = audio;
        var inBackground = false;
        SdlInput? hapticInput = null; // created below
        var hapticClock = Stopwatch.StartNew();
        // One motor per moment (HapticRouting): touch play and built-in controls on the device's haptics, an external
        // pad on its rumble (or the device's haptics when it has none)
        HapticRoute Route() =>
            hapticInput is { } i
                ? HapticRouting.For(i.ActiveDevice, options.Haptics != null, i.Gamepad.ActiveBuiltIn, i.Gamepad.ActiveRumbles)
                : HapticRoute.None;
        // The device's haptics (iOS, Android): not on backgrounding's pause
        bool DeviceOn() => game.Haptics && !inBackground && Route() == HapticRoute.Device;
        if (options.Haptics is { } device)
        {
            var haptics = new HapticFeedback(device, DeviceOn, () => hapticClock.Elapsed.TotalSeconds);
            game.Audio = new HapticGameAudio(game.Audio, haptics);
            game.Event += (e, _) => haptics.Event(e);
        }
        // Gamepad rumble (every platform): the same moments while a gamepad is the device in use, never while paused
        var rumble = new GamepadRumble((low, high, ms) => hapticInput?.Gamepad.Rumble(low, high, ms), () => hapticClock.Elapsed.TotalSeconds);
        bool RumbleOn() => game.Haptics && !game.Paused && !inBackground && Route() == HapticRoute.Gamepad;
        var rumbleFeedback = new HapticFeedback(rumble, RumbleOn, () => hapticClock.Elapsed.TotalSeconds);
        game.Audio = new HapticGameAudio(game.Audio, rumbleFeedback);
        game.Event += (e, _) => rumbleFeedback.Event(e);
        game.SettingsChanged += () => audio.SetVolumes(game.EffectiveAudio);
        HostLog.Write($"[Data] {options.DataLabel}" + (options.Mobile ? "" : " (F5 reloads)"));
        game.CrtActive = !options.ForcePlain && (game.Settings.Crt ?? game.Config.Crt.Enabled);
        HostLog.Write($"[Display] {(game.CrtActive ? "CRT" : "plain")}" + (options.Mobile ? "" : " (F2 toggles)"));
        LogGameEvents(game);

        // The saved PLAY AREA from the start, so the canvas (and the pre-warm on it) is the size it will be
        playArea = game.PlayArea;
        presenter.PlayArea = playArea;
        if (CurrentResolution(presenter) is { Width: > 0, Height: > 0 } sized && sized != resolution)
        {
            resolution = sized;
            presenter.ResizeCanvas(resolution.Width, resolution.Height);
        }
        var canvas = new Canvas(resolution.Width, resolution.Height);
        game.SetPlayfieldSize(canvas.Width, canvas.Height);
        game.DefaultFrameRate = options.DefaultFrameRate;
        game.UseIPhoneFrameRates = options.UseIPhoneFrameRates;
        HostLog.Write($"[Display] canvas {canvas.Width}x{canvas.Height} (x{resolution.Scale})");
        PrewarmGpu(game, canvas, presenter); // black frames: the screen is black until the splash fades in anyway

        var initialDevice = HasGamepad() ? InputDevice.Gamepad : options.Mobile ? InputDevice.Touch : InputDevice.Keyboard;
        var input = new SdlInput(initialDevice, options.Mobile) { LogButtons = options.Mobile };
        hapticInput = input;
        input.Gamepad.IsBuiltIn = options.IsBuiltInGamepad;
        input.Gamepad.Bindings = game.PadBindings; // the settings' own object: rebinding in Settings applies at once
        void UseDevice(InputDevice active)
        {
            game.ActiveDevice = active;
            if (options.ForceTouchUi)
                game.TouchUi = true;
            HostLog.Write($"[Input] {active} ({(input.TouchMode ? "touch" : "controller")} mode)");
        }
        input.Modes.DeviceChanged += UseDevice;
        UseDevice(initialDevice);

        // Split mode's second screen (HUD and menus); shown while the SECOND SCREEN setting is on
        var second = options.SecondScreen is { } makeSecond ? new SecondScreenOutput(makeSecond(window), presenter) : null;
        var secondPresentsLogged = 0;
        var secondFramesLogged = 0;

        // SDL finger positions are normalised to the window; map them through the letterbox to canvas pixels
        Vector2 ToCanvas(Vector2 normalised)
        {
            var extent = presenter.Extent;
            var box = Letterbox.Fit(extent.Width, extent.Height, canvas.Width, canvas.Height, PlayMargins.For(playArea, extent.Width, extent.Height));
            return box.ToCanvas(normalised * new Vector2(extent.Width, extent.Height), canvas.Width, canvas.Height);
        }

        var previous = 0.0;
        var accumulator = 0.0;
        var perf = new PerfWindow();
        var lastGen0 = GC.CollectionCount(0);
        var perfFrames = 0;
        Stopwatch clock = null!;
        var surfaceScale = 1f; // what SetSurfaceScale last applied; NaN = apply again (a new surface)
        var schedule = new FrameSchedule();
        var history = new RenderHistory();
        var trial = options.PacingTest ? new PacingTrial() : null;
        double lastPresent = 0, pendingCpuMs = 0;
        void BackgroundWait()
        {
            if (options.WaitInBackground is { } wait)
                wait(0.5);
            else
                Thread.Sleep(10);
        }

        // Background: pause, autosave (hub / title / summary), silence audio and let go of the window's surface.
        // Foreground: a new surface on the new window, audio back, no catch-up for the time away.
        // Both forget every finger and pending tap, so a touch from before the gap can't fire, steer or tap.
        void Lifecycle(SdlEventType type)
        {
            if (type == SdlEventType.WillEnterBackground && !inBackground)
            {
                inBackground = true;
                rumble.Stop();
                options.Haptics?.Stop();
                game.Pause();
                input.ReleaseAll();
                game.SaveOnExit(); // also checkpoints an active playtest without banking cargo
                if (game.SaveRun())
                    HostLog.Write($"[Save] run snapshot written ({RunSnapshot.FileName}), in case the app is closed in the background");
                ReportSaveWarnings();
                audioOutput.SetPaused(true);
                second?.Drop(game, input, "background");
                presenter.ReleaseSurface();
                HostLog.Write($"[Lifecycle] background ({game.Phase}{(game.Paused ? ", paused" : "")})");
            }
            else if (type == SdlEventType.DidEnterForeground && inBackground)
            {
                inBackground = false;
                input.ReleaseAll();
                game.DiscardRun(); // play carries on: the run snapshot was only for a closed app
                ReportSaveWarnings();
                presenter.RecreateSurface();
                surfaceScale = float.NaN; // the new surface starts at full size
                pendingCpuMs = 0;
                audioOutput.SetPaused(false);
                accumulator = 0;
                previous = lastPresent = clock.Elapsed.TotalSeconds;
                schedule.Reset(previous);
                perf.Reset();
                HostLog.Write("[Lifecycle] foreground");
            }
        }
        s_lifecycle = Lifecycle;
        unsafe
        {
            Sdl.PInvoke.AddEventWatch(&LifecycleWatch, null);
        }

        clock = Stopwatch.StartNew(); // (the lifecycle handler reads it)
        // The Brutal logo splash (BRUTAL License 2.2) before anything else; the sim pre-warm runs while it holds
        if (!RunSplash(presenter, options, input, () => PrewarmSim(game, canvas), ev =>
            {
                if (second?.ProcessEvent(ev) == true)
                    return;
                if (ev.type == SdlEventType.WindowPixelSizeChanged)
                    presenter.InvalidateSwapchain();
                else if (ev.type is SdlEventType.WillEnterBackground or SdlEventType.DidEnterForeground)
                    Lifecycle(ev.type);
                input.ProcessEvent(ev, ToCanvas, null, canvas.Width);
            }, () => inBackground, BackgroundWait))
            input.ConsumeOneShots();

        clock.Restart();
        previous = 0;
        accumulator = 0;
        var resizeAt = options.ResizeAt;
        bool? screenKeptOn = null;
        string? powerSaving = null;
        var powerCheckedAt = double.NegativeInfinity;

        if (trial != null)
            game.StartRound(seed: 4242, countdown: false);
        while (!input.QuitRequested)
        {
            // Power saving (iOS Low Power Mode, a hot phone): checked once a second, cheap enough to poll
            if (options.PowerSaving is { } checkPower && !inBackground && clock.Elapsed.TotalSeconds - powerCheckedAt >= 1.0)
            {
                powerCheckedAt = clock.Elapsed.TotalSeconds;
                var reason = checkPower();
                if (reason != powerSaving)
                    HostLog.Write(reason != null
                        ? $"[Power] {reason}: frame rate held to {FrameRates.PowerSaving} fps"
                        : "[Power] normal: frame rate back to the setting");
                powerSaving = reason;
            }
            // Don't sleep through an input tick even when drawing only ten or thirty frames a second.
            // SDL pumps on the platform thread. Poll ahead of each step and on extra render frames.
            bool lockstep = options.LockstepSeed != null;
            int cap = FrameRates.Effective(trial?.Target ?? game.FrameRate, powerSaving != null);
            bool interpolate = !lockstep && FrameSchedule.Interpolate(cap);
            if (!lockstep && !inBackground)
            {
                double tick = previous + (Step - accumulator) / options.TimeScale;
                double delay = schedule.Delay(clock.Elapsed.TotalSeconds, cap, tick);
                if (delay > 0)
                    Sdl.PInvoke.DelayNS((ulong)(delay * 1e9));
            }
            var now = lockstep ? previous + Step / options.TimeScale : clock.Elapsed.TotalSeconds;
            var render = lockstep || schedule.TakeFrame(now, cap);
            accumulator += Math.Min(now - previous, 0.25) * options.TimeScale;
            previous = now;
            if (options.QuitAfter is { } limit && now >= limit)
                break;
            if (resizeAt is { } resize && now >= resize.At)
            {
                resizeAt = null;
                SetWindowPixels(resize.W, resize.H);
                HostLog.Write($"[Display] resizing window to {resize.W}x{resize.H}");
            }

            // Touch steers and fires only while the ship is flying; in menus it taps and drags
            input.Touch.Flight = game.FlightControls;
            input.Touch.WarpPrompt = game.WarpPrompt;
            input.Touch.SecondWarpPrompt = game.SecondWarpPrompt;
            input.Touch.PauseButton = game.PauseButtonAvailable ? game.PauseButton : default;
            input.Touch.StickRadius = TouchInput.RadiusFor(game.StickSize);
            input.Touch.AutoFire = game.AutoFire;

            // On Android SDL blocks in here while the activity is paused, so the background / foreground events
            // arrive around the gap
            while (Sdl.Events.PollEvent(out var ev))
            {
                if (options.Mobile && (uint)ev.type is >= 0x100 and < 0x300 && Environment.GetEnvironmentVariable("POCKETSPACE_LOG_EVENTS") == "1")
                    HostLog.Write($"[Event] {ev.type}");
                if (second?.ProcessEvent(ev) == true)
                    continue; // the second window's own events (resize, close, clicks)
                switch (ev.type)
                {
                    case SdlEventType.WindowPixelSizeChanged:
                        presenter.InvalidateSwapchain();
                        break;
                    case SdlEventType.WillEnterBackground:
                    case SdlEventType.DidEnterForeground:
                        Lifecycle(ev.type); // in case a build of SDL queues them as well
                        break;
                }
                input.ProcessEvent(ev, ToCanvas, game.FlightButtonsAvailable ? game.InteractButton : null, canvas.Width,
                    game.FlightButtonsAvailable ? game.AutoFireButton : null, game.BrakeButtonAvailable ? game.BrakeButton : null);
            }

            // Window resized or rotated, or PLAY AREA changed: pick the canvas size again and rebuild the canvas-sized GPU resources
            playArea = game.PlayArea;
            presenter.PlayArea = playArea;
            var wanted = CurrentResolution(presenter);
            if (wanted.Width > 0 && wanted.Height > 0 && (wanted.Width != canvas.Width || wanted.Height != canvas.Height))
            {
                canvas = new Canvas(wanted.Width, wanted.Height);
                game.SetPlayfieldSize(canvas.Width, canvas.Height);
                presenter.ResizeCanvas(canvas.Width, canvas.Height);
                HostLog.Write($"[Display] canvas {canvas.Width}x{canvas.Height} (x{wanted.Scale})");
            }
            var safe = options.FakeSafeArea is { } fake
                ? fake.Insets.ClearCorners(fake.Radius)
                : SafeArea(window, canvas, presenter, options.DisplayCornerRadius?.Invoke(window) ?? 0f, playArea);
            if (safe != game.Safe)
                HostLog.Write($"[Display] safe area insets (canvas px) L{safe.Left} T{safe.Top} R{safe.Right} B{safe.Bottom}");
            game.Safe = safe;

            if (input.ReloadRequested)
            {
                input.ReloadRequested = false;
                try
                {
                    game.ApplyConfig(options.LoadConfig());
                    audio.Apply(game.EffectiveAudio, game.Config.Music);
                    audio.PickupCombo = game.Config.Juice.PickupCombo;
                    if (game.Settings.Crt == null && !options.ForcePlain)
                        game.CrtActive = game.Config.Crt.Enabled;
                    HostLog.Write("[Data] Reloaded");
                }
                catch (Exception e)
                {
                    HostLog.Write($"[Data] Reload failed, keeping previous tuning: {e.Message}");
                }
            }

            if (input.ToggleCrtRequested)
            {
                input.ToggleCrtRequested = false;
                game.ToggleCrt(); // saved as a setting
                HostLog.Write($"[Display] {(game.CrtActive ? "CRT" : "plain")}");
            }

            if (input.ToggleMusicRequested)
            {
                input.ToggleMusicRequested = false;
                game.ToggleMusicMute(); // saved as a setting
                HostLog.Write($"[Audio] music {(audio.MusicMuted ? "muted" : "on")}");
            }

            if (input.ToggleDebugRequested)
            {
                input.ToggleDebugRequested = false;
                game.ShowDebug = !game.ShowDebug;
            }

            // Esc / Back pause in a round or the hub (via InputState.Pause); on the title they quit
            if (input.EscapePressed)
            {
                input.EscapePressed = false;
                if (game.Phase == GamePhase.Title)
                    break;
            }

            // The controller in use dropped out mid-round or in the hub: pause rather than let the ship drift
            if (input.PadLost)
            {
                input.PadLost = false;
                game.Pause();
                HostLog.Write($"[Input] controller lost ({game.Phase}{(game.Paused ? ", paused" : "")})");
            }

            if (inBackground)
            {
                BackgroundWait();
                continue;
            }

            // The CRT frame at the pixel density its content needs (the compositor scales it to the screen)
            if (options.SetSurfaceScale is { } setScale)
            {
                Sdl.Video.GetWindowSizeInPixels(window, out var pw, out var ph);
                var wantScale = wanted.SurfaceFraction(game.CrtActive, pw, ph);
                if (wantScale != surfaceScale && pw > 0 && ph > 0)
                {
                    surfaceScale = wantScale;
                    if (setScale(window, wantScale))
                        presenter.InvalidateSwapchain();
                    HostLog.Write($"[Display] surface at {wantScale:F3} of {pw}x{ph} ({(game.CrtActive ? "CRT" : "plain")})");
                }
            }

            if (second != null)
            {
                second.Update(game, input, now);
                second.ProcessTouches(input);
            }
            // Follow the actual driving pad across hotplug, independently of the player's button labels.
            game.HapticsAvailable = options.Haptics != null || input.Gamepad.Connected;
            rumbleFeedback.UiEnabled = !input.Gamepad.ActiveSwitchPro;
            if (!DeviceOn())
                options.Haptics?.Stop(); // a pulse playing stops when play moves to another motor
            var state = input.Read();
            var steps = 0;
            var simFrom = clock.Elapsed.TotalSeconds;
            while (accumulator >= Step && steps++ < maxStepsPerFrame)
            {
                if (demo != null)
                    state = demo.Read(game);
                if (options.God)
                    game.Ship.Invulnerable = 0.5f;
                if (interpolate && accumulator < 2 * Step)
                    history.Capture(game);
                game.Step(state, (float)Step);
                accumulator -= Step;
                // Taps and latched presses are one-shot: only the first step of the frame sees them
                state.Tap = false;
                state.DragY = 0f;
                input.ConsumeOneShots();
                input.Touch.Flight = game.FlightControls;
                state = demo == null ? input.Read() : state;
            }
            if (steps > maxStepsPerFrame)
            {
                accumulator = 0; // fell too far behind; drop the backlog
                schedule.Reset(now);
            }

            // The Workshop opens without pausing. Stop any flight rumble on the frame a silent panel opens.
            rumble.Update(RumbleOn() && (rumbleFeedback.UiEnabled || game.Panel == HubPanel.None));

            // Keep the screen on while a round runs; let it sleep in menus, the hub and the pause menu
            var keepOn = game.Phase is GamePhase.Countdown or GamePhase.Playing && !game.Paused;
            if (screenKeptOn != keepOn)
            {
                screenKeptOn = keepOn;
                if (keepOn)
                    Sdl.Video.DisableScreenSaver();
                else
                    Sdl.Video.EnableScreenSaver();
                second?.SetKeepScreenOn(keepOn);
            }

            trial?.Poll(simFrom, Math.Min(steps, maxStepsPerFrame));
            var drawFrom = clock.Elapsed.TotalSeconds;
            if (!render)
            {
                pendingCpuMs += (drawFrom - now) * 1000;
                continue;
            }
            double frameSeconds = now - lastPresent;
            lastPresent = now;
            GameRenderer.Draw(game, canvas, history, interpolate ? (float)(accumulator / Step) : 1f);
            if (input.TouchMode)
                input.Touch.DrawOverlay(canvas);
            GameRenderer.DrawFps(game, canvas);
            if (options.FakeSafeArea is { Radius: > 0f } corners)
                MaskCorners(canvas, corners.Radius);
            var shot = options.Capture?.Update(game, canvas, now);
            if (shot != null && game.CrtActive)
                presenter.RequestOutputCapture(Path.ChangeExtension(shot, null) + "_out.png"); // the CRT frame, as shown
            ReportSaveWarnings();
            game.Shockwaves.Glow = game.ReduceFlashes ? PocketSpaceGame.ReducedFlash : 1f;
            if (!presenter.Present(canvas.Pixels, game.CrtActive ? game.Config.Crt : null, game.Shockwaves, game.ShakeOffset))
            {
                Thread.Sleep(10);
                continue;
            }
            // The frame's CPU work (events, sim, draw, upload, recording, submit) without the fence / acquire /
            // present waits; the FPS counter shows it or the GPU time, whichever bounds the frame
            var mainBlockedMs = presenter.LastBlockedMs;
            second?.Render(game, shot); // the UI canvas; presented only when it changed
            var cpuMs = (clock.Elapsed.TotalSeconds - now) * 1000.0 - mainBlockedMs - (second?.LastBlockedMs ?? 0);
            cpuMs += pendingCpuMs;
            pendingCpuMs = 0;
            if (trial?.Present(clock.Elapsed.TotalSeconds, cpuMs, cap) == true)
            {
                if (trial.Finished)
                    break;
                demo = new DemoPilot();
                game.StartRound(seed: 4242, countdown: false);
                history = new RenderHistory();
            }
            game.Fps.Tick(frameSeconds, Math.Max(cpuMs, presenter.LastGpuMs ?? 0));
            // A long frame: say where its time went (only with perf logging; formatting allocates, but only here)
            var gen0 = GC.CollectionCount(0);
            var iterationMs = (clock.Elapsed.TotalSeconds - now) * 1000.0;
            if (options.PerfLogSeconds > 0 && iterationMs > 25 && perfFrames > 0 && options.LockstepSeed == null)
                HostLog.Write(
                    $"[Spike] frame {iterationMs:F1} ms: sim {(drawFrom - simFrom) * 1000:F1} ms ({steps} steps), "
                        + $"draw+present cpu {cpuMs - (drawFrom - simFrom) * 1000:F1} ms, blocked {mainBlockedMs + (second?.LastBlockedMs ?? 0):F1} ms, "
                        + $"gpu {presenter.LastGpuMs ?? 0:F1} ms, gc {(gen0 != lastGen0 ? "yes" : "no")}, {game.Phase}{(game.Paused ? " paused" : "")}"
                    + (second?.LastBlockedMs > 0 && second.Presenter is { } sp2
                        ? $", 2nd screen acquire {sp2.LastBlockedSplit.Acquire:F1} / present {sp2.LastBlockedSplit.Present:F1} ms"
                        : "")
                );
            lastGen0 = gen0;
            perfFrames++;
            if (perf.Add(now, frameSeconds, cpuMs, presenter, game.CrtActive, options.PerfLogSeconds) is { } line)
            {
                if (second?.Presenter is { } sp)
                {
                    // Second screen: how many of its frames needed presenting, and their GPU time
                    var (gpuMs, gpuSamples) = sp.GpuTotals(game.CrtActive);
                    line += $" | 2nd screen: {second.Presents - secondPresentsLogged}/{second.Frames - secondFramesLogged} frames presented"
                        + (gpuSamples > 0 ? $", gpu {gpuMs / gpuSamples:F2} ms avg" : "");
                }
                secondPresentsLogged = second?.Presents ?? 0;
                secondFramesLogged = second?.Frames ?? 0;
                HostLog.Write(line);
            }
        }

        rumble.Stop();
        // Out of a round this saves hub Iron and settings; quitting mid-round banks nothing (cargo only banks at round end)
        game.SaveOnExit();
        ReportSaveWarnings();

        HostLog.Write(
            "[Loadout] "
                + string.Join(", ", game.Loadout.Weapons.Select(w => $"{w.Def.Name} L{w.Level}"))
                + " | "
                + string.Join(", ", game.Loadout.Passives.Select(p => $"{p.Def.Name} L{p.Level}"))
        );
        foreach (var crt in new[] { true, false })
            if (presenter.AverageGpuMs(crt) is { } ms)
                HostLog.Write($"[GPU] {(crt ? "CRT" : "plain")} frame: {ms:F3} ms avg");

        s_lifecycle = null;
        unsafe
        {
            Sdl.PInvoke.RemoveEventWatch(&LifecycleWatch, null);
        }
        Sdl.Video.EnableScreenSaver();
        audioOutput.Dispose();
        input.Dispose();
        second?.Dispose(); // before the presenter whose device it shares
        presenter.Dispose();
        window.Dispose();
        Sdl.Init.Quit();

        if (presenter.ValidationEnabled)
            HostLog.Write($"[Vulkan] validation messages: {VulkanPresenter.ValidationMessageCount}");
        return 0;
    }

    // First-use costs (save serializer, card rolls, hub / card / summary drawing, the shockwave pipeline variant) are
    // paid at startup instead of as hitches on the first hub entry and the first level-up. GPU: black frames through
    // both CRT variants (with and without waves, shaken) and the plain blit. The one wave is 1 px wide in the corner
    // (under the rounded tube edge), so nothing shows.
    private static void PrewarmGpu(PocketSpaceGame game, Canvas canvas, VulkanPresenter presenter)
    {
        var clock = Stopwatch.StartNew();
        var waves = new ShockwaveBuffer();
        waves.Add(Vector2.Zero, 0.01f, 1f, 1000f);
        waves.Update(500f);
        Array.Clear(canvas.Pixels);
        presenter.Present(canvas.Pixels, game.Config.Crt, waves, new Vector2(0.5f, 0.5f));
        presenter.Present(canvas.Pixels, game.Config.Crt, null);
        presenter.Present(canvas.Pixels, null, null, new Vector2(1f, 1f));
        HostLog.Write($"[Perf] pre-warm: GPU variants {clock.Elapsed.TotalMilliseconds:F0} ms");
    }

    private static void PrewarmSim(PocketSpaceGame game, Canvas canvas)
    {
        var clock = Stopwatch.StartNew();
        var frames = PocketSpaceGame.Prewarm(game.Config, canvas.Width, canvas.Height);
        HostLog.Write($"[Perf] pre-warm: {frames} frames drawn in {clock.Elapsed.TotalMilliseconds:F0} ms");
    }

    /// <summary>
    /// The startup splash: only the official Brutal logo (embedded, unaltered except for scaling), centred on black at
    /// output resolution, drawn by <see cref="VulkanPresenter.PresentSplash"/> outside the canvas and the CRT. Fades in,
    /// holds, fades out (~2 s); any key, button, click or tap skips it after 1 s. <paramref name="whileShown"/> runs
    /// once the logo is fully visible (the last presented frame stays on screen meanwhile). Returns true if the window
    /// was closed during it.
    /// </summary>
    private static bool RunSplash(
        VulkanPresenter presenter, GameHostOptions options, SdlInput input, Action whileShown, Action<SdlEvent> onEvent,
        Func<bool> inBackground, Action backgroundWait)
    {
        var clock = Stopwatch.StartNew();
        SplashLogo logo;
        try
        {
            logo = SplashLogo.LoadEmbedded();
        }
        catch (Exception e)
        {
            HostLog.Write($"[Splash] logo failed to load: {e.Message}");
            whileShown();
            return false;
        }
        var decodeMs = clock.Elapsed.TotalMilliseconds;
        var splash = new SplashSequence();
        uint[] scaled = [];
        uint[] frame = [];
        (int W, int H) size = default;
        var ranWhileShown = false;
        var captured = false;
        var previous = clock.Elapsed.TotalSeconds;
        while (!splash.Done)
        {
            var pressed = false;
            while (Sdl.Events.PollEvent(out var ev))
            {
                if ((ev.type == SdlEventType.KeyDown && ev.key.repeat == 0) || ev.type is SdlEventType.GamepadButtonDown
                    or SdlEventType.FingerDown or SdlEventType.MouseButtonDown)
                    pressed = true;
                onEvent(ev);
            }
            if (input.QuitRequested)
            {
                presenter.ReleaseSplash();
                return true;
            }
            var now = clock.Elapsed.TotalSeconds;
            if (inBackground())
            {
                previous = now;
                backgroundWait();
                continue;
            }
            splash.Update((float)(now - previous), pressed);
            previous = now;

            // Re-fit when the output changes (resize / rotation); the scale is exact, so the blit is 1:1
            var extent = presenter.Extent;
            var fit = logo.FitSize(extent.Width, extent.Height);
            if (fit != size)
            {
                size = fit;
                scaled = logo.Scaled(fit.W, fit.H);
                frame = new uint[scaled.Length];
                HostLog.Write($"[Splash] Brutal logo {logo.Width}x{logo.Height} -> {fit.W}x{fit.H} on {extent.Width}x{extent.Height}");
            }
            SplashLogo.Fade(scaled, frame, splash.Alpha);
            var capture = options.Capture != null && !captured && splash.Alpha >= 1f;
            if (capture)
            {
                // The expected image (the exact-size downscale) beside the presented frame, for a pixel comparison
                var dir = options.Capture!.Folder;
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, "splash_logo_expected.png"), CanvasCapture.EncodePng(fit.W, fit.H, scaled));
                presenter.RequestOutputCapture(Path.Combine(dir, "splash_out.png"));
                captured = true;
            }
            if (!presenter.PresentSplash(frame, fit.W, fit.H))
                Thread.Sleep(10);
            if (!ranWhileShown && splash.Alpha >= 1f)
            {
                ranWhileShown = true;
                whileShown(); // blocking; the logo stays up and the fade-out starts after it
            }
        }
        if (!ranWhileShown)
            whileShown();
        presenter.ReleaseSplash();
        HostLog.Write($"[Splash] {clock.Elapsed.TotalSeconds:F2} s{(splash.Skipped ? " (skipped)" : "")}, logo decode {decodeMs:F0} ms");
        return false;
    }

    // The app lifecycle events reach SDL event watchers (synchronously, on this thread inside PollEvent, before SDL
    // blocks for the pause) but not the event queue, so they're handled here
    private static Action<SdlEventType>? s_lifecycle;

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static unsafe byte LifecycleWatch(void* userdata, SdlEvent* ev)
    {
        try
        {
            if (ev->type is SdlEventType.WillEnterBackground or SdlEventType.DidEnterForeground)
                s_lifecycle?.Invoke(ev->type);
        }
        catch (Exception e)
        {
            HostLog.Write($"[Lifecycle] error: {e}");
        }
        return 1;
    }

    private static unsafe bool HasGamepad()
    {
        var count = 0;
        var ids = Sdl.PInvoke.GetGamepads(&count);
        if (ids != null)
            Sdl.PInvoke.Free(ids);
        return count > 0;
    }

    private static readonly uint Black = Canvas.ParseHex("#000000");

    // Testing (--safe-area): blacks out what a screen with corners rounded at radius (canvas px) wouldn't show
    private static void MaskCorners(Canvas canvas, float radius)
    {
        var r = (int)MathF.Ceiling(radius);
        for (var y = 0; y < r && y < canvas.Height; y++)
        {
            var dy = r - y - 0.5f;
            var cut = (int)MathF.Round(r - MathF.Sqrt(MathF.Max(0f, radius * radius - dy * dy)));
            if (cut <= 0)
                continue;
            canvas.FillRect(0, y, cut, 1, Black);
            canvas.FillRect(canvas.Width - cut, y, cut, 1, Black);
            canvas.FillRect(0, canvas.Height - 1 - y, cut, 1, Black);
            canvas.FillRect(canvas.Width - cut, canvas.Height - 1 - y, cut, 1, Black);
        }
    }

    // SDL's safe area (window coordinates) as insets in canvas pixels, through the letterbox, grown to clear rounded
    // screen corners of cornerRadius (window coordinates)
    // (an edge PLAY AREA keeps clear of the screen's edge is away from the corners, so only its cutout counts)
    private static unsafe SafeInsets SafeArea(SdlWindow window, Canvas canvas, VulkanPresenter presenter, float cornerRadius, PlayArea playArea)
    {
        SdlRect rect;
        if (!Sdl.Video.GetWindowSafeArea(window, &rect))
            return SafeInsets.None;
        Sdl.Video.GetWindowSize(window, out var ww, out var wh);
        if (ww <= 0 || wh <= 0 || rect.w <= 0 || rect.h <= 0)
            return SafeInsets.None;
        var extent = presenter.Extent;
        var margins = PlayMargins.For(playArea, extent.Width, extent.Height);
        var box = Letterbox.Fit(extent.Width, extent.Height, canvas.Width, canvas.Height, margins);
        var scale = new Vector2(extent.Width / (float)ww, extent.Height / (float)wh);
        var topLeft = box.ToCanvas(new Vector2(rect.x, rect.y) * scale, canvas.Width, canvas.Height);
        var bottomRight = box.ToCanvas(new Vector2(rect.x + rect.w, rect.y + rect.h) * scale, canvas.Width, canvas.Height);
        var origin = box.ToCanvas(Vector2.Zero, canvas.Width, canvas.Height);
        var radius = box.ToCanvas(new Vector2(cornerRadius, 0f) * scale, canvas.Width, canvas.Height).X - origin.X;
        var cutouts = new SafeInsets(
            Math.Max(0, (int)MathF.Ceiling(topLeft.X)),
            Math.Max(0, (int)MathF.Ceiling(topLeft.Y)),
            Math.Max(0, (int)MathF.Ceiling(canvas.Width - bottomRight.X)),
            Math.Max(0, (int)MathF.Ceiling(canvas.Height - bottomRight.Y))
        );
        var cleared = cutouts.ClearCorners(radius);
        return new SafeInsets(
            margins.Left > 0f ? cutouts.Left : cleared.Left,
            margins.Top > 0f ? cutouts.Top : cleared.Top,
            margins.Right > 0f ? cutouts.Right : cleared.Right,
            margins.Bottom > 0f ? cutouts.Bottom : cleared.Bottom
        );
    }

    private static void LogGameEvents(PocketSpaceGame game) =>
        game.Event += (e, _) =>
        {
            if (e == GameEvent.CardPicked && game.LastPicked is { } card)
                HostLog.Write($"[Cards] level {game.Level}: {card.Name} {card.Tag}".TrimEnd());
            else if (e == GameEvent.SwarmSpawned)
                HostLog.Write($"[Swarm] {game.LastSwarmTypes.Count} rocks at {(int)game.RoundTime / 60}:{(int)game.RoundTime % 60:00}");
            else if (e == GameEvent.RoundStarted)
                HostLog.Write($"[Round] {game.Bank.RoundsPlayed + 1} started, sector {game.Sector.Label}");
            else if (e == GameEvent.RoundEnded && game.LastResult is { } r)
                HostLog.Write(
                    $"[Round] {r.Outcome} at {(int)r.Seconds / 60}:{(int)r.Seconds % 60:00}, level {r.Level}, {r.AsteroidsBroken} broken, "
                        + $"hold [{string.Join(' ', r.Collected)}] banked [{string.Join(' ', r.Banked)}]"
                );
            else if (e is GameEvent.BossWarning or GameEvent.BossSpawned or GameEvent.BossCoreExposed or GameEvent.BossDefeated)
                HostLog.Write($"[Boss] {e} at {(int)game.RoundTime / 60}:{(int)game.RoundTime % 60:00}");
            else if (e == GameEvent.HomeEntered)
                HostLog.Write($"[Home] inventory [{string.Join(' ', game.Bank.Amounts)}]");
            else if (e == GameEvent.UpgradeBought && game.LastBought is { } bought)
                HostLog.Write(
                    $"[Workshop] bought {bought.Name} level {game.Upgrades[bought.Id]}, inventory [{string.Join(' ', game.Bank.Amounts)}]"
                );
        };

    // SDL_GetPrefPath: the per-user app-data folder (~/Library/Application Support/PocketSpace/ on macOS,
    // the app's private files folder on Android)
    private static unsafe string PrefPath()
    {
        var path = Sdl.PInvoke.GetPrefPath("", "PocketSpace");
        if (path == null)
            return Path.Combine(AppContext.BaseDirectory, "save");
        var text = System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)path) ?? "";
        Sdl.PInvoke.Free(path);
        return text;
    }

    /// <summary>Frame timing over a log window: frame rate, frame ms (avg / worst), CPU ms and GPU ms.</summary>
    private sealed class PerfWindow
    {
        private double _start = -1;
        private int _frames;
        private double _frameTotal;
        private double _frameWorst;
        private double _cpuTotal;
        private (double Ms, int Samples) _gpuStart;
        private int _gc0, _gc1, _gc2;
        private long _allocStart;

        public void Reset() => _start = -1;

        public string? Add(double now, double frameSeconds, double cpuMs, VulkanPresenter presenter, bool crt, double interval)
        {
            if (interval <= 0)
                return null;
            if (_start < 0)
            {
                _start = now;
                _frames = 0;
                _frameTotal = _frameWorst = _cpuTotal = 0;
                _gpuStart = presenter.GpuTotals(crt);
                _gc0 = GC.CollectionCount(0);
                _gc1 = GC.CollectionCount(1);
                _gc2 = GC.CollectionCount(2);
                _allocStart = GC.GetTotalAllocatedBytes();
                return null;
            }
            _frames++;
            _frameTotal += frameSeconds;
            _frameWorst = Math.Max(_frameWorst, frameSeconds);
            _cpuTotal += cpuMs;
            if (now - _start < interval)
                return null;
            var gpu = presenter.GpuTotals(crt);
            var gpuSamples = gpu.Samples - _gpuStart.Samples;
            var gpuText = gpuSamples > 0 ? $"{(gpu.TotalMs - _gpuStart.Ms) / gpuSamples:F2}" : "n/a";
            var line =
                $"[Perf] {_frames / _frameTotal:F1} fps, frame {_frameTotal * 1000 / _frames:F2} ms avg / {_frameWorst * 1000:F1} worst, "
                + $"cpu {_cpuTotal / _frames:F2} ms, gpu {gpuText} ms ({(crt ? "CRT" : "plain")}), "
                + $"gc {GC.CollectionCount(0) - _gc0}/{GC.CollectionCount(1) - _gc1}/{GC.CollectionCount(2) - _gc2}, "
                + $"alloc {(GC.GetTotalAllocatedBytes() - _allocStart) / 1024.0 / _frames:F1} KB/frame";
            if (presenter.TakeCrtSplit() is { } split && crt)
                line += $" [gpu {split}]";
            _start = -1;
            return line;
        }
    }
}
