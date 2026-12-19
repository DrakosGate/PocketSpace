using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal.SdlApi;
using Brutal.VulkanApi;
using PocketSpace.Game;
using PocketSpace.Platform;
using UIKit;

namespace PocketSpace.IOSApp;

/// <summary>
/// iOS entry point. SDL_RunApp hands the process to UIKit (UIApplicationMain with SDL's scene delegate) and calls
/// <see cref="SdlMain"/> once the app has launched; the shared <see cref="GameHost"/> loop then runs on the main
/// thread, pumping UIKit's run loop through SDL_PollEvent. Returning from it ends the app.
/// </summary>
/// <remarks>
/// Neither Brutal package supports iOS yet: tools/build-ios-natives.sh builds SDL3 (next to the assemblies, where
/// the binding's "SDL3" import finds it) and fetches MoltenVK (linked as a framework), and
/// <see cref="MoltenVkLoader"/> gives Brutal.Vulkan MoltenVK's vkGetInstanceProcAddr, since its loader search has
/// no iOS case and reports "platform not supported".
/// </remarks>
public static unsafe class Program
{
    public static int Main(string[] args)
    {
        HostLog.Sink = Console.WriteLine; // stdout: Xcode's console, `simctl launch --console` and the device log
        try
        {
            MoltenVkLoader.Install();
        }
        catch (Exception e)
        {
            HostLog.Write($"[Vulkan] {e}");
            return 1;
        }
        return SDL_RunApp(0, 0, &SdlMain, 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SdlMain(int argc, nint argv)
    {
        try
        {
            // The home indicator fades after a few seconds and a first swipe up only brings it back
            Sdl.PInvoke.SetHint(Sdl.Constants.HintIosHideHomeIndicator, "2");
            // SDL falls back to Playback when this is unset, which ignores the silent switch and stops the player's music
            Sdl.PInvoke.SetHint(Sdl.Constants.HintAudioCategory, "ambient");
            Sdl.PInvoke.SetHint(Sdl.Constants.HintVulkanLibrary, MoltenVkLoader.LibraryPath);
            var pacing = Environment.GetEnvironmentVariable("POCKETSPACE_PACING_TEST") == "1";
            var demo = pacing || Environment.GetEnvironmentVariable("POCKETSPACE_DEMO") == "1";
#if PLAYTEST_TELEMETRY
            var record = PlaytestLog.Create(demo);
#endif
            return GameHost.Run(
                new GameHostOptions
                {
                    LoadConfig = LoadEmbeddedConfig,
                    DataLabel = "embedded data/*.json",
                    Mobile = true,
                    PerfLogSeconds = 5,
                    // Keep a power-conscious default. Only rendering follows the selected cap.
                    DefaultFrameRate = 60,
                    UseIPhoneFrameRates = UIDevice.CurrentDevice.UserInterfaceIdiom == UIUserInterfaceIdiom.Phone,
                    PowerSaving = PowerSaving,
                    SetSurfaceScale = SetSurfaceScale,
                    SyncWindowLayout = UIKit.UIDevice.CurrentDevice.UserInterfaceIdiom == UIKit.UIUserInterfaceIdiom.Pad
                        ? SyncPadLayout : null,
                    DisplayCornerRadius = DisplayCornerRadius,
                    WaitInBackground = WaitInBackground,
                    Haptics = pacing ? null : new TapticHaptics(),
                    PacingTest = pacing,
                    God = pacing,
                    SaveDir = pacing ? Path.Combine(Path.GetTempPath(), "PocketSpacePacing")
                        : demo ? Path.Combine(Path.GetTempPath(), "PocketSpaceDemo") : null,
                    // Testing: SIMCTL_CHILD_POCKETSPACE_DEMO=1 / POCKETSPACE_DEMO=1 in the launch environment
                    Demo = demo ? new DemoPilot { Shop = true } : null,
#if PLAYTEST_TELEMETRY
                    // Exercise the same device writer with a bot, without touching the player's progress.
                    TimeScale = demo && !pacing ? 6 : 1,
                    RecordBalance = pacing ? null : record,
                    RecordCheckpoint = demo ? null : record,
#endif
                }
            );
        }
        catch (Exception e)
        {
            HostLog.Write($"[Fatal] {e}");
            return 1;
        }
    }

    // SDL 3.4's UIKit_ComputeViewFrame can flip an already oriented window using the
    // application-wide status bar orientation. The scene owns this window's geometry.
    // Correct the view itself so SDL's touch coordinates and Metal share the same bounds.
    private static bool SyncPadLayout(SdlWindow window)
    {
        var props = Sdl.Video.GetWindowProperties(window);
        var handle = (nint)Sdl.PInvoke.GetPointerProperty(props, Sdl.Constants.PropWindowUikitWindowPointer, null);
        if (handle == 0 || ObjCRuntime.Runtime.GetNSObject<UIKit.UIWindow>(handle) is not { } uiWindow ||
            uiWindow.RootViewController is not { ViewIfLoaded: { } view } controller ||
            uiWindow.WindowScene is not { } scene)
            return false;

        var frame = scene.CoordinateSpace.Bounds;
        bool flippedWindow = Transposed(uiWindow.Bounds, frame);
        if (!flippedWindow && !Transposed(view.Bounds, uiWindow.Bounds))
            return false;
        if (controller.GetTransitionCoordinator() != null || !view.Transform.IsIdentity)
            return false;

        if (flippedWindow)
            uiWindow.Frame = frame;
        view.Frame = uiWindow.Bounds;
        view.SetNeedsLayout();
        view.LayoutIfNeeded();
        HostLog.Write($"[Display] matched iPad view to {view.Bounds.Width}x{view.Bounds.Height} pt");
        return true;

        static bool Transposed(CoreGraphics.CGRect actual, CoreGraphics.CGRect target) =>
            target.Width > 0 && target.Height > 0 && target.Width != target.Height &&
            actual.Width == target.Height && actual.Height == target.Width;
    }

    /// <summary>
    /// Renders at <paramref name="fraction"/> of the screen's pixel density: SDL's Metal view sizes its drawable from
    /// its content scale (on every layout), so a lower scale gives MoltenVK a smaller surface and Core Animation
    /// scales it up to the screen. The window's pixel size (and so the canvas) stays the screen's.
    /// </summary>
    private static unsafe bool SetSurfaceScale(SdlWindow window, float fraction)
    {
        var props = Sdl.Video.GetWindowProperties(window);
        var handle = (nint)Sdl.PInvoke.GetPointerProperty(props, Sdl.Constants.PropWindowUikitWindowPointer, null);
        var tag = Sdl.PInvoke.GetNumberProperty(props, Sdl.Constants.PropWindowUikitMetalViewTagNumber, 0);
        if (handle == 0 || tag == 0 || ObjCRuntime.Runtime.GetNSObject<UIKit.UIWindow>(handle) is not { } uiWindow)
            return false;
        var view = uiWindow.ViewWithTag((nint)tag);
        if (view == null)
            return false;
        var scale = (nfloat)(uiWindow.Screen.NativeScale * fraction);
        if (Math.Abs(view.ContentScaleFactor - scale) < 0.0001)
            return false;
        view.ContentScaleFactor = scale;
        view.SetNeedsLayout();
        view.LayoutIfNeeded(); // SDL's layoutSubviews sets the drawable size from the new scale
        return true;
    }

    /// <summary>
    /// The screen's corner radius in points. UIKit has no public API for it; UIScreen's _displayCornerRadius is what
    /// the system uses. If that ever goes away, a device with a home indicator (bottom safe inset) has rounded
    /// corners, so assume a typical radius rather than none.
    /// </summary>
    private static unsafe float DisplayCornerRadius(SdlWindow window)
    {
        if (s_cornerRadius is { } known)
            return known;
        var screen = UIKit.UIScreen.MainScreen;
        float radius;
        try
        {
            radius = screen.ValueForKey(new Foundation.NSString("_displayCornerRadius")) is Foundation.NSNumber n ? n.FloatValue : 0f;
        }
        catch (Exception)
        {
            radius = 0f;
        }
        if (radius <= 0f)
        {
            var props = Sdl.Video.GetWindowProperties(window);
            var handle = (nint)Sdl.PInvoke.GetPointerProperty(props, Sdl.Constants.PropWindowUikitWindowPointer, null);
            var home = handle != 0 && ObjCRuntime.Runtime.GetNSObject<UIKit.UIWindow>(handle) is { } w && w.SafeAreaInsets.Bottom > 0;
            radius = home ? 44f : 0f;
        }
        HostLog.Write($"[Display] corner radius {radius:0.#} pt");
        s_cornerRadius = radius;
        return radius;
    }

    private static float? s_cornerRadius;

    /// <summary>
    /// Low Power Mode, or a thermal state of serious or critical (iOS is about to slow the phone down by itself,
    /// unevenly): 30 fps saves the battery and the heat. Null = neither.
    /// </summary>
    private static string? PowerSaving()
    {
        var info = Foundation.NSProcessInfo.ProcessInfo;
        if (info.LowPowerModeEnabled)
            return "low power mode";
        return info.ThermalState switch
        {
            Foundation.NSProcessInfoThermalState.Serious => "thermal state serious",
            Foundation.NSProcessInfoThermalState.Critical => "thermal state critical",
            _ => null,
        };
    }

    /// <summary>Sleeps in UIKit's run loop until it has something (e.g. coming back to the foreground) or the time is up.</summary>
    private static void WaitInBackground(double seconds) =>
        CoreFoundation.CFRunLoop.Current.RunInMode(CoreFoundation.CFRunLoop.ModeDefault, seconds, true);

    // data/*.json is embedded in this assembly (see the csproj)
    private static GameConfig LoadEmbeddedConfig()
    {
        var assembly = typeof(Program).Assembly;
        return GameConfig.Load(name =>
        {
            using var stream = assembly.GetManifestResourceStream("data/" + name);
            if (stream == null)
                return null;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        });
    }

    // Not in the Brutal.Sdl bindings (SDL_main.h is left out); in libSDL3.dylib next to the assemblies
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int SDL_RunApp(int argc, nint argv, delegate* unmanaged[Cdecl]<int, nint, int> main, nint reserved);
}

/// <summary>
/// The Taptic Engine through UIKit's feedback generators (main thread only, like the game loop). iOS skips them when
/// the player has turned System Haptics off.
/// </summary>
internal sealed class TapticHaptics : IHaptics
{
    private readonly UIKit.UISelectionFeedbackGenerator _tick = new();
    private readonly UIKit.UIImpactFeedbackGenerator _light = new(UIKit.UIImpactFeedbackStyle.Light);
    private readonly UIKit.UIImpactFeedbackGenerator _medium = new(UIKit.UIImpactFeedbackStyle.Medium);
    private readonly UIKit.UIImpactFeedbackGenerator _strong = new(UIKit.UIImpactFeedbackStyle.Heavy);

    public void Play(HapticStrength strength)
    {
        switch (strength)
        {
            case HapticStrength.Tick:
                _tick.SelectionChanged();
                _tick.Prepare(); // keeps the engine warm for the next one, so it isn't late
                break;
            case HapticStrength.Light:
                _light.ImpactOccurred();
                _light.Prepare();
                break;
            case HapticStrength.Medium:
                _medium.ImpactOccurred();
                _medium.Prepare();
                break;
            default:
                _strong.ImpactOccurred();
                _strong.Prepare();
                break;
        }
    }
}

/// <summary>
/// Points Brutal.Vulkan at MoltenVK. Brutal.Vulkan resolves every command through the vkGetInstanceProcAddr its
/// static constructor finds, and that search knows Windows, macOS, Linux and Android only. MoltenVK.framework is
/// the whole Vulkan implementation on iOS (no loader), so its export replaces the missing one, written into the two
/// private fields the constructor would have set. Remove this once Brutal.Vulkan looks for MoltenVK on iOS.
/// </summary>
internal static unsafe class MoltenVkLoader
{
    public static string LibraryPath =>
        Path.Combine(Foundation.NSBundle.MainBundle.BundlePath, "Frameworks", "MoltenVK.framework", "MoltenVK");

    // GlobalFunctionTable is internal, so the trimmer can't see the constructor Install calls by reflection
    [DynamicDependency(
        DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.NonPublicConstructors,
        "Brutal.VulkanApi.GlobalFunctionTable",
        "Brutal.Vulkan"
    )]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Kept by the DynamicDependency above")]
    public static void Install()
    {
        if (Vulkan.GetInstanceProcAddr.Invoke != null)
            return; // a Brutal.Vulkan that knows iOS: nothing to patch

        var library = NativeLibrary.Load(LibraryPath);
        var export = NativeLibrary.GetExport(library, "vkGetInstanceProcAddr");
        var getInstanceProcAddr = new VkGetInstanceProcAddr(
            (delegate* unmanaged[Cdecl]<nint, byte*, delegate* unmanaged[Cdecl]<void>>)export
        );

        const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Static;
        var vulkan = typeof(Vulkan);
        var procAddrField = vulkan.GetField("<GetInstanceProcAddr>k__BackingField", Private);
        var globalsField = vulkan.GetField("Globals", Private);
        if (procAddrField == null || globalsField == null)
            throw new MissingFieldException("Brutal.Vulkan's loader fields changed: update MoltenVkLoader.");
        // GlobalFunctionTable is internal: build it through its (VkGetInstanceProcAddr) constructor
        var globals = Activator.CreateInstance(
            globalsField.FieldType,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            [getInstanceProcAddr],
            null
        )!;
        procAddrField.SetValue(null, getInstanceProcAddr);
        globalsField.SetValue(null, globals);
        if (Vulkan.GetInstanceProcAddr.Invoke == null)
            throw new InvalidOperationException("Could not install MoltenVK's vkGetInstanceProcAddr in Brutal.Vulkan.");
        HostLog.Write($"[Vulkan] MoltenVK: {LibraryPath}");
    }
}
