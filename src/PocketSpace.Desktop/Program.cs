using System.Globalization;
using PocketSpace.Platform;
using PocketSpace.Game;
using PocketSpace.Game.Audio;

// Optional: --quit-after <seconds> exits automatically (used for smoke tests)
double? quitAfter = null;
var forcePlain = args.Contains("--plain");
var god = args.Contains("--god"); // invulnerable ship, so smoke runs reach late-round events
// --boss-test: rounds start just before the Motherlode warning; the demo pilot then always takes HIGH RISK
var bossTest = args.Contains("--boss-test");
// --demo: autopilot for smoke tests; --demo-flee also holds Interact in rounds to test the 5 s warp home
var demo = args.Contains("--demo") || args.Contains("--demo-flee")
    ? new DemoPilot { Flee = args.Contains("--demo-flee"), Shop = true, Wormhole = bossTest ? "hard" : null }
    : null;
string? balancePath = null;
int? roundSeed = null;
var seedIndex = Array.IndexOf(args, "--round-seed");
if (seedIndex >= 0)
{
    if (seedIndex + 1 >= args.Length || !int.TryParse(args[seedIndex + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var seed))
    {
        Console.Error.WriteLine("--round-seed expects an integer from 0 to 2147483647");
        return 1;
    }
    roundSeed = seed;
}
string? saveDir = null; // --save-dir <path>: where save.json lives (default: SDL_GetPrefPath)
var resetSave = args.Contains("--reset-save"); // deletes save.json and its backup first (testing)
var timeScale = 1.0; // --time-scale <x>: simulate x seconds per real second (testing full rounds quickly)
float? roundSeconds = null; // --round-seconds <s>: overrides difficulty.json roundSeconds (testing)
string? dumpAudio = null; // --dump-audio <dir>: writes every SFX and the music to WAV, then exits
(int W, int H)? windowPixels = null; // --window WxH: window size in pixels (tests canvas sizes / aspects)
(double At, int W, int H)? resizeAt = null; // --resize-at <s>:WxH: resizes the window mid-run (resize smoke test)
CanvasCapture? capture = null; // --capture <dir>: PNGs of the canvas on phase changes and every few seconds
var forceTouchUi = args.Contains("--touch-ui");
// --safe-area L,T,R,B,radius: pretend the screen has these insets and rounded corners (canvas px), masking the
// corners black, to check the layout against a phone's screen (e.g. 0,0,0,15,24 for an iPhone in portrait)
(SafeInsets Insets, float Radius)? fakeSafeArea = null; // shows the touch buttons without a touch screen
// Second-screen mode as a second window: offered when there are two displays, or always with --second-screen
var forceSecondScreen = args.Contains("--second-screen");
int? lockstepSeed = null; // --lockstep <seed>: seeded game, one sim step per frame on a virtual clock (repeatable runs)
var perfSeconds = 0.0; // --perf <seconds>: logs frame rate and CPU / GPU frame time every few seconds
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
            capture = new CanvasCapture(args[i + 1], maxFrames: 240);
            break;
        case "--safe-area":
            var v = args[i + 1].Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            fakeSafeArea = (new SafeInsets((int)v[0], (int)v[1], (int)v[2], (int)v[3]), v.Length > 4 ? v[4] : 0f);
            break;
        case "--perf":
            perfSeconds = double.Parse(args[i + 1], CultureInfo.InvariantCulture);
            break;
        case "--lockstep":
            lockstepSeed = int.Parse(args[i + 1], CultureInfo.InvariantCulture);
            break;
        case "--balance-log":
            balancePath = args[i + 1];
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
    {
        config.Difficulty.RoundSeconds = seconds;
        foreach (var sector in config.Difficulty.Wormholes)
            sector.Stages = 1; // --round-seconds overrides the whole round
    }
    return config;
}

if (dumpAudio != null)
{
    AudioDump.Write(LoadConfig(), dumpAudio);
    return 0;
}

// Explicit opt-in, local only. Label artificial rounds separately from player observations.
void RecordBalance(BalanceLog round)
{
    var source = demo != null ? "demo" : god || bossTest || roundSeconds != null || timeScale != 1 || lockstepSeed != null
        ? "test" : "player";
    try
    {
        var line = new BalanceRecord(source, round).ToJson();
        File.AppendAllText(balancePath!, line + Environment.NewLine);
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
    {
        Console.Error.WriteLine($"Could not write balance log: {e.Message}");
    }
}

return GameHost.Run(
    new GameHostOptions
    {
        LoadConfig = LoadConfig,
        RecordBalance = balancePath == null ? null : RecordBalance,
        DataLabel = dataDirectory,
        SaveDir = saveDir,
        ResetSave = resetSave,
        ForcePlain = forcePlain,
        God = god,
        BossTest = bossTest,
        Demo = demo,
        TimeScale = timeScale,
        QuitAfter = quitAfter,
        WindowPixels = windowPixels,
        ResizeAt = resizeAt,
        Capture = capture,
        ForceTouchUi = forceTouchUi,
        FakeSafeArea = fakeSafeArea,
        SecondScreen = window => new SdlSecondWindow(window, forceSecondScreen),
        LockstepSeed = lockstepSeed,
        RoundSeed = roundSeed,
        PerfLogSeconds = perfSeconds,
    }
);

