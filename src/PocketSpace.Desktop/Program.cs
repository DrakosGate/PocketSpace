using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using PocketSpace.Desktop.Platform;
using PocketSpace.Desktop.Rendering;
using PocketSpace.Game;
using PocketSpace.Game.Audio;

// Optional: --quit-after <seconds> exits automatically (used for smoke tests)
double? quitAfter = null;
var forcePlain = args.Contains("--plain");
var god = args.Contains("--god"); // invulnerable ship, so smoke runs reach late-round events
// --demo: autopilot for smoke tests; --demo-flee also holds Interact in rounds to test the 5 s warp home
var demo = args.Contains("--demo") || args.Contains("--demo-flee")
    ? new DemoPilot { Flee = args.Contains("--demo-flee"), Shop = true }
    : null;
string? saveDir = null; // --save-dir <path>: where save.json lives (default: SDL_GetPrefPath)
var resetSave = args.Contains("--reset-save"); // deletes save.json and its backup first (testing)
var timeScale = 1.0; // --time-scale <x>: simulate x seconds per real second (testing full rounds quickly)
float? roundSeconds = null; // --round-seconds <s>: overrides difficulty.json roundSeconds (testing)
string? dumpAudio = null; // --dump-audio <dir>: writes every SFX and the music to WAV, then exits
(int W, int H)? windowPixels = null; // --window WxH: window size in pixels (tests canvas sizes / aspects)
(double At, int W, int H)? resizeAt = null; // --resize-at <s>:WxH: resizes the window mid-run (resize smoke test)
CanvasCapture? capture = null; // --capture <dir>: PNGs of the canvas on phase changes and every few seconds
var forceTouchUi = args.Contains("--touch-ui"); // shows the touch buttons without a touch screen
static (int, int)? ParseSize(string text)
{
    var parts = text.ToLowerInvariant().Split('x');
    return parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h) && w > 0 && h > 0
        ? (w, h)
        : null;
}
for (var i = 0; i < args.Length - 1; i++)
    switch (args[i])
    {
        case "--quit-after":
            quitAfter = double.Parse(args[i + 1], CultureInfo.InvariantCulture);
            break;
        case "--time-scale":
            timeScale = Math.Clamp(double.Parse(args[i + 1], CultureInfo.InvariantCulture), 0.1, 20.0);
            break;
        case "--round-seconds":
            roundSeconds = float.Parse(args[i + 1], CultureInfo.InvariantCulture);
            break;
        case "--dump-audio":
            dumpAudio = args[i + 1];
            break;
        case "--window":
            windowPixels = ParseSize(args[i + 1]);
            if (windowPixels == null)
                Console.WriteLine($"[Display] --window expects WxH, e.g. 720x720 (got '{args[i + 1]}')");
            break;
        case "--resize-at":
            var at = args[i + 1].Split(':');
            if (at.Length == 2 && double.TryParse(at[0], CultureInfo.InvariantCulture, out var seconds) && ParseSize(at[1]) is { } size)
                resizeAt = (seconds, size.Item1, size.Item2);
            break;
        case "--capture":
            capture = new CanvasCapture(args[i + 1]);
            break;
        case "--save-dir":
            saveDir = args[i + 1];
            break;
    }

// Tuning: data/*.json next to the executable, or POCKETSPACE_DATA=<dir> (e.g. the repo's data/ to edit live)
var dataDirectory = Environment.GetEnvironmentVariable("POCKETSPACE_DATA") is { Length: > 0 } dataOverride
    ? dataOverride
    : Path.Combine(AppContext.BaseDirectory, "data");
GameConfig LoadConfig()
{
    var config = GameConfig.LoadDirectory(dataDirectory);
    if (roundSeconds is { } seconds)
        config.Difficulty.RoundSeconds = seconds;
    return config;
}

if (dumpAudio != null)
{
    AudioDump.Write(LoadConfig(), dumpAudio);
    return 0;
}

const double Step = 1.0 / 60.0; // fixed simulation rate
var maxStepsPerFrame = (int)Math.Ceiling(5 * timeScale);

VulkanLoaderLocator.ConfigureSdlHint();
Sdl.Init.Initialize(SdlInitFlags.Video | SdlInitFlags.Gamepad);
var window = Sdl.Video.CreateWindow(
    "Pocket Space",
    windowPixels?.W ?? PocketSpaceGame.BaseWidth * 3,
    windowPixels?.H ?? PocketSpaceGame.BaseHeight * 3,
    SdlWindowFlags.Vulkan | SdlWindowFlags.Resizable | SdlWindowFlags.HighPixelDensity
);
// --window / --resize-at sizes are in pixels; on HiDPI displays the window size is in points
void SetWindowPixels(int w, int h)
{
    var density = MathF.Max(1f, Sdl.Video.GetWindowPixelDensity(window));
    Sdl.Video.SetWindowSize(window, (int)MathF.Round(w / density), (int)MathF.Round(h / density));
}
if (windowPixels is { } requested)
    SetWindowPixels(requested.W, requested.H);

// Internal canvas size from the window's pixel size (GDD 14.4); re-chosen whenever the window resizes
Resolution CurrentResolution()
{
    Sdl.Video.GetWindowSizeInPixels(window, out var pw, out var ph);
    return Resolution.Choose(pw, ph);
}
var resolution = CurrentResolution();
var presenter = new VulkanPresenter(new SdlSurfaceSource(window), resolution.Width, resolution.Height);
Console.WriteLine(
    $"[Vulkan] {presenter.DeviceName}, {presenter.ColorFormat}, {presenter.Extent.Width}x{presenter.Extent.Height}"
        + (presenter.ValidationEnabled ? ", validation on" : "")
);

var game = new PocketSpaceGame(LoadConfig());

// save.json in the per-user app-data folder (GDD 13.5); settings in it override the data defaults
saveDir ??= PrefPath();
var saves = new SaveSystem(new FileSaveStorage(saveDir));
if (resetSave)
{
    saves.Reset();
    Console.WriteLine("[Save] --reset-save: deleted save.json and its backup");
}
game.Saves = saves;
game.LoadSave();
Console.WriteLine(
    $"[Save] {Path.Combine(saveDir, SaveSystem.FileName)}: "
        + (saves.LoadedVersion < 0 ? "new game" : $"loaded (file v{saves.LoadedVersion}{(saves.RecoveredFromBackup ? ", from backup" : "")})")
        + $", inventory [{string.Join(' ', game.Bank.Amounts)}], {game.Upgrades.All.Values.Sum()} upgrade levels"
);
var savesReported = 0;
void ReportSaveWarnings()
{
    for (; savesReported < saves.Warnings.Count; savesReported++)
        Console.WriteLine($"[Save] warning: {saves.Warnings[savesReported]}");
}
ReportSaveWarnings();

var audio = new AudioEngine(game.EffectiveAudio, game.Config.Music);
var audioOutput = SdlAudioOutput.Open(audio);
game.Audio = audio;
game.SettingsChanged += () => audio.SetVolumes(game.EffectiveAudio);
Console.WriteLine($"[Data] {dataDirectory} (F5 reloads)");
game.CrtActive = !forcePlain && (game.Settings.Crt ?? game.Config.Crt.Enabled);
Console.WriteLine($"[Display] {(game.CrtActive ? "CRT" : "plain")} (F2 toggles)");
game.Event += (e, _) =>
{
    if (e == GameEvent.CardPicked && game.LastPicked is { } card)
        Console.WriteLine($"[Cards] level {game.Level}: {card.Name} {card.Tag}".TrimEnd());
    else if (e == GameEvent.SwarmSpawned)
        Console.WriteLine($"[Swarm] {game.LastSwarmTypes.Count} rocks at {(int)game.RoundTime / 60}:{(int)game.RoundTime % 60:00}");
    else if (e == GameEvent.RoundStarted)
        Console.WriteLine($"[Round] {game.Bank.RoundsPlayed + 1} started");
    else if (e == GameEvent.RoundEnded && game.LastResult is { } r)
        Console.WriteLine(
            $"[Round] {r.Outcome} at {(int)r.Seconds / 60}:{(int)r.Seconds % 60:00}, level {r.Level}, {r.AsteroidsBroken} broken, "
                + $"hold [{string.Join(' ', r.Collected)}] banked [{string.Join(' ', r.Banked)}]"
        );
    else if (e == GameEvent.HomeEntered)
        Console.WriteLine($"[Home] inventory [{string.Join(' ', game.Bank.Amounts)}]");
    else if (e == GameEvent.UpgradeBought && game.LastBought is { } bought)
        Console.WriteLine(
            $"[Workshop] bought {bought.Name} level {game.Upgrades[bought.Id]}, inventory [{string.Join(' ', game.Bank.Amounts)}]"
        );
};
var canvas = new Canvas(resolution.Width, resolution.Height);
game.SetPlayfieldSize(canvas.Width, canvas.Height);
Console.WriteLine($"[Display] canvas {canvas.Width}x{canvas.Height} (x{resolution.Scale})");
var input = new SdlInput();

// SDL finger positions are normalised to the window; map them through the letterbox to canvas pixels
Vector2 ToCanvas(Vector2 normalised)
{
    var extent = presenter.Extent;
    var box = Letterbox.Fit(extent.Width, extent.Height, canvas.Width, canvas.Height);
    return box.ToCanvas(normalised * new Vector2(extent.Width, extent.Height), canvas.Width, canvas.Height);
}

var clock = Stopwatch.StartNew();
var previous = 0.0;
var accumulator = 0.0;

while (!input.QuitRequested)
{
    var now = clock.Elapsed.TotalSeconds;
    accumulator += Math.Min(now - previous, 0.25) * timeScale;
    previous = now;
    if (quitAfter is { } limit && now >= limit)
        break;
    if (resizeAt is { } resize && now >= resize.At)
    {
        resizeAt = null;
        SetWindowPixels(resize.W, resize.H);
        Console.WriteLine($"[Display] resizing window to {resize.W}x{resize.H}");
    }

    while (Sdl.Events.PollEvent(out var ev))
    {
        if (ev.type == SdlEventType.WindowPixelSizeChanged)
            presenter.InvalidateSwapchain();
        input.ProcessEvent(ev, ToCanvas, game.InteractButtonVisible ? game.InteractButton : null, canvas.Width);
    }

    // Window resized: pick the canvas size again and rebuild the canvas-sized GPU resources
    var wanted = CurrentResolution();
    if (wanted.Width > 0 && wanted.Height > 0 && (wanted.Width != canvas.Width || wanted.Height != canvas.Height))
    {
        canvas = new Canvas(wanted.Width, wanted.Height);
        game.SetPlayfieldSize(canvas.Width, canvas.Height);
        presenter.ResizeCanvas(canvas.Width, canvas.Height);
        Console.WriteLine($"[Display] canvas {canvas.Width}x{canvas.Height} (x{wanted.Scale})");
    }

    if (input.ReloadRequested)
    {
        input.ReloadRequested = false;
        try
        {
            game.ApplyConfig(LoadConfig());
            audio.Apply(game.EffectiveAudio, game.Config.Music);
            if (game.Settings.Crt == null && !forcePlain)
                game.CrtActive = game.Config.Crt.Enabled;
            Console.WriteLine("[Data] Reloaded");
        }
        catch (Exception e)
        {
            Console.WriteLine($"[Data] Reload failed, keeping previous tuning: {e.Message}");
        }
    }

    if (input.ToggleCrtRequested)
    {
        input.ToggleCrtRequested = false;
        game.ToggleCrt(); // saved as a setting
        Console.WriteLine($"[Display] {(game.CrtActive ? "CRT" : "plain")}");
    }

    if (input.ToggleMusicRequested)
    {
        input.ToggleMusicRequested = false;
        game.ToggleMusicMute(); // saved as a setting
        Console.WriteLine($"[Audio] music {(audio.MusicMuted ? "muted" : "on")}");
    }

    if (input.ToggleDebugRequested)
    {
        input.ToggleDebugRequested = false;
        game.ShowDebug = !game.ShowDebug;
    }

    // Esc pauses in a round or the hub (via InputState.Pause); on the title it quits
    if (input.EscapePressed)
    {
        input.EscapePressed = false;
        if (game.Phase == GamePhase.Title)
            break;
    }

    game.TouchUi = input.Touch.Used || forceTouchUi;
    game.ActiveDevice = input.ActiveDevice;
    var state = input.Read();
    var steps = 0;
    while (accumulator >= Step && steps++ < maxStepsPerFrame)
    {
        if (demo != null)
            state = demo.Read(game);
        if (god)
            game.Ship.Invulnerable = 0.5f;
        game.Step(state, (float)Step);
        accumulator -= Step;
        // Taps are one-shot: only the first step of the frame sees them
        state.Tap = false;
        input.Touch.ConsumeTap();
    }
    if (steps > maxStepsPerFrame)
        accumulator = 0; // fell too far behind; drop the backlog

    GameRenderer.Draw(game, canvas);
    input.Touch.DrawOverlay(canvas);
    if (capture?.Update(game, canvas, now) is { } shot && game.CrtActive)
        presenter.RequestOutputCapture(Path.ChangeExtension(shot, null) + "_out.png"); // the CRT frame, as shown
    ReportSaveWarnings();
    if (!presenter.Present(canvas.Pixels, game.CrtActive ? game.Config.Crt : null, game.Shockwaves))
        Thread.Sleep(10);
}

// Out of a round this saves hub Iron and settings; quitting mid-round banks nothing (cargo only banks at round end)
game.SaveOnExit();
ReportSaveWarnings();

Console.WriteLine(
    "[Loadout] "
        + string.Join(", ", game.Loadout.Weapons.Select(w => $"{w.Def.Name} L{w.Level}"))
        + " | "
        + string.Join(", ", game.Loadout.Passives.Select(p => $"{p.Def.Name} L{p.Level}"))
);
foreach (var crt in new[] { true, false })
    if (presenter.AverageGpuMs(crt) is { } ms)
        Console.WriteLine($"[GPU] {(crt ? "CRT" : "plain")} frame: {ms:F3} ms avg");

audioOutput.Dispose();
input.Dispose();
presenter.Dispose();
window.Dispose();
Sdl.Init.Quit();

if (presenter.ValidationEnabled)
    Console.WriteLine($"[Vulkan] validation messages: {VulkanPresenter.ValidationMessageCount}");
return 0;

// SDL_GetPrefPath: the per-user app-data folder (e.g. ~/Library/Application Support/PocketSpace/ on macOS)
static unsafe string PrefPath()
{
    var path = Sdl.PInvoke.GetPrefPath("", "PocketSpace");
    if (path == null)
        return Path.Combine(AppContext.BaseDirectory, "save");
    var text = System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)path) ?? "";
    Sdl.PInvoke.Free(path);
    return text;
}
