using System.Reflection;
using Android.Content.PM;
using Org.Libsdl.App;
using PocketSpace.Game;
using PocketSpace.Platform;

namespace PocketSpace.AndroidApp;

/// <summary>
/// SDL's activity, which owns the window, input and lifecycle, running the shared <see cref="GameHost"/> loop on
/// the thread SDL starts for <see cref="Main"/>. Returning from Main finishes the activity.
/// </summary>
/// <remarks>
/// Test-only intent extras (adb shell am start -n com.pocketspace.game/.MainActivity ...):
/// <c>--ez scratch true</c> keeps save.json in files/scratch instead of the real save, <c>--ez reset true</c>
/// deletes that save first, <c>--ez demo true</c> runs the autopilot (<c>god</c> makes the ship invulnerable), <c>--ez validation true</c> enables the
/// Vulkan validation layer (when the APK carries it), <c>--ez plain true</c> starts without the CRT filter, <c>--ez second true</c>
/// (with <c>scratch</c>) turns SECOND SCREEN on. <c>--ez scratch true --ez pacing true</c>
/// runs the timed frame pacing trial in its own save directory, writes pacing.log in the
/// app's external files directory when available and exits.
/// </remarks>
[Activity(
    Name = "com.pocketspace.game.MainActivity",
    Label = "Pocket Space",
    Icon = "@mipmap/ic_launcher",
    RoundIcon = "@mipmap/ic_launcher",
    MainLauncher = true,
    Exported = true,
    Theme = "@android:style/Theme.NoTitleBar.Fullscreen",
    // SDL keeps one app per process, so a second launch comes back to this one
    LaunchMode = LaunchMode.SingleInstance,
    AlwaysRetainTaskState = true,
    // Any orientation: the canvas follows the window's aspect
    ScreenOrientation = ScreenOrientation.FullSensor,
    // SDL handles these itself rather than having the activity recreated
    ConfigurationChanges = ConfigChanges.LayoutDirection
        | ConfigChanges.Locale
        | ConfigChanges.Orientation
        | ConfigChanges.UiMode
        | ConfigChanges.ScreenLayout
        | ConfigChanges.ScreenSize
        | ConfigChanges.SmallestScreenSize
        | ConfigChanges.Keyboard
        | ConfigChanges.KeyboardHidden
        | ConfigChanges.Navigation
)]
public sealed class MainActivity : SDLActivity
{
    private const string Tag = "PocketSpace";

    protected override string[] GetLibraries() => ["SDL3"];

    protected override void Main()
    {
        static void Log(string line) => global::Android.Util.Log.Info(Tag, line);
        HostLog.Sink = Log;
        try
        {
            var intent = Intent;
            bool Extra(string name) => intent?.GetBooleanExtra(name, false) ?? false;
            if (Extra("events"))
                Environment.SetEnvironmentVariable("POCKETSPACE_LOG_EVENTS", "1");
            if (Extra("gputime"))
                Environment.SetEnvironmentVariable("POCKETSPACE_GPU_TIMING", "1");
            if (Extra("validation"))
                Environment.SetEnvironmentVariable("POCKETSPACE_VK_VALIDATION", "1");
            var scratch = Extra("scratch");
            var pacing = scratch && Extra("pacing");
            // Some handhelds filter info messages before they reach logcat. Only export trial metrics.
            using var report = pacing && GetExternalFilesDir(null) is { } dir
                ? new StreamWriter(Path.Combine(dir.AbsolutePath, "pacing.log")) : null;
            if (report != null)
                HostLog.Sink = line =>
                {
                    Log(line);
                    if (line.StartsWith("[Pacing]") || line.StartsWith("[Perf]") || line.StartsWith("[Display]") ||
                        line.StartsWith("[SecondScreen]") || line.StartsWith("[Vulkan]") || line.StartsWith("[Round]") ||
                        line.StartsWith("[Input]") || line.StartsWith("[Spike]") || line.StartsWith("[GPU]"))
                        report.WriteLine(line);
                    if (line.StartsWith("[Pacing]") || line.StartsWith("[Round]"))
                        report.Flush();
                };
            var saveDir = scratch ? Path.Combine(FilesDir!.AbsolutePath, pacing ? "pacing" : "scratch") : null;
            var secondScreen = new AndroidSecondScreen(this); // dual-screen handhelds (split mode); GameHost disposes it
            GameHost.Run(
                new GameHostOptions
                {
                    LoadConfig = LoadEmbeddedConfig,
                    DataLabel = "embedded data/*.json",
                    Mobile = true,
                    SaveDir = saveDir,
                    ResetSave = scratch && Extra("reset"),
                    Demo = pacing || Extra("demo") ? new DemoPilot { Shop = true } : null,
                    PacingTest = pacing,
                    ForcePlain = Extra("plain"),
                    God = pacing || Extra("god"),
                    PerfLogSeconds = 5,
                    SecondScreen = _ => secondScreen,
                    SecondScreenOn = scratch && Extra("second"),
                    Haptics = pacing ? null : AndroidHaptics.Create(this),
                    IsBuiltInGamepad = AndroidHaptics.IsBuiltInGamepad,
                }
            );
        }
        catch (Exception e)
        {
            global::Android.Util.Log.Error(Tag, e.ToString());
            ShowFailure(e);
        }
        finally
        {
            HostLog.Sink = Log;
        }
    }

    // data/*.json is embedded in this assembly (see the csproj)
    private static GameConfig LoadEmbeddedConfig()
    {
        var assembly = typeof(MainActivity).Assembly;
        return GameConfig.Load(name =>
        {
            using var stream = assembly.GetManifestResourceStream("data/" + name);
            if (stream == null)
                return null;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        });
    }

    // Otherwise a failure only reaches logcat and the activity just closes; waits until it's dismissed
    private void ShowFailure(Exception error)
    {
        using var dismissed = new ManualResetEventSlim();
        RunOnUiThread(() =>
        {
            if (IsFinishing || IsDestroyed)
            {
                dismissed.Set();
                return;
            }
            new AlertDialog.Builder(this)
                .SetTitle("Pocket Space stopped")!
                .SetMessage($"{error.GetType().Name}: {error.Message}")!
                .SetCancelable(false)!
                .SetPositiveButton("Close", (_, _) => dismissed.Set())!
                .Show();
        });
        dismissed.Wait();
    }
}
