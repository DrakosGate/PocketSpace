using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.InteropServices;
using Android.Hardware.Display;
using Android.Runtime;
using Android.Views;
using Brutal.VulkanApi;
using Brutal.SdlApi;
using Brutal.VulkanApi.Android;
using PocketSpace.Platform;
using PocketSpace.Platform.Rendering;

namespace PocketSpace.AndroidApp;

/// <summary>
/// The second screen of a dual-screen handheld (e.g. the AYN Thor's lower screen): an Android <see cref="Presentation"/>
/// on the first presentation display, holding a full-screen <see cref="SurfaceView"/> whose ANativeWindow becomes a
/// second Vulkan surface (VK_KHR_android_surface) for <see cref="GameHost"/>.
/// </summary>
/// <remarks>
/// Threads: the display listener, the presentation and the surface callbacks run on the UI thread, the game on SDL's
/// thread. When the surface is destroyed the UI thread waits (bounded) until the game thread has dropped its swapchain
/// and VkSurface (<see cref="SurfaceReleased"/>), as Android requires before surfaceDestroyed returns. The game thread
/// drops it on its next frame, or at once when the app goes to the background (before SDL blocks for the pause). The
/// presentation window is not focusable, so the gamepad keeps talking to SDL's window.
/// </remarks>
public sealed class AndroidSecondScreen : Java.Lang.Object, DisplayManager.IDisplayListener, ISurfaceHolderCallback, ISecondScreen
{
    private const string Tag = "PocketSpace";

    private readonly Activity _activity;
    private readonly DisplayManager _displays;
    private readonly object _gate = new();
    private readonly ManualResetEventSlim _released = new(true);
    private readonly ConcurrentQueue<SecondScreenTouch> _touches = new();

    private volatile Display? _display;
    private Presentation? _presentation; // UI thread
    private SurfaceView? _view; // UI thread
    private bool _wantShown; // last request from the game thread
    private volatile bool _keepOn;

    // Guarded by _gate
    private NativeWindowSource? _surface;
    private bool _releasePending;
    private bool _inUse;
    private int _sizeVersion;

    public AndroidSecondScreen(Activity activity)
    {
        _activity = activity;
        _displays = (DisplayManager)activity.GetSystemService(Android.Content.Context.DisplayService)!;
        _display = FindDisplay();
        if (_display != null)
            Log($"[SecondScreen] display {_display.DisplayId} \"{_display.Name}\" available");
        activity.RunOnUiThread(() => _displays.RegisterDisplayListener(this, new Android.OS.Handler(Android.OS.Looper.MainLooper!)));
    }

    private static void Log(string line) => global::Android.Util.Log.Info(Tag, line);

    private Display? FindDisplay()
    {
        foreach (var d in _displays.GetDisplays(DisplayManager.DisplayCategoryPresentation) ?? [])
            if (d.DisplayId != Display.DefaultDisplay && d.IsValid)
                return d;
        return null;
    }

    // ---------------------------------------------------------------- ISecondScreen (game thread)

    public bool Available => _display != null;

    public IVulkanSurfaceSource? Surface
    {
        get
        {
            lock (_gate)
                return _releasePending ? null : _surface;
        }
    }

    public bool ReleaseRequested
    {
        get
        {
            lock (_gate)
                return _releasePending;
        }
    }

    public int SizeVersion
    {
        get
        {
            lock (_gate)
                return _sizeVersion;
        }
    }

    public bool CloseRequested => false;

    public bool BeginUse(IVulkanSurfaceSource surface)
    {
        lock (_gate)
        {
            if (_releasePending || surface != _surface)
                return false;
            _inUse = true;
            _released.Reset();
            return true;
        }
    }

    public void SurfaceReleased()
    {
        lock (_gate)
        {
            _inUse = false;
            _released.Set();
        }
    }

    public bool TryTakeTouch(out SecondScreenTouch touch) => _touches.TryDequeue(out touch);

    public bool ProcessEvent(in SdlEvent ev) => false; // SDL doesn't know this display

    public void SetShown(bool shown)
    {
        if (shown == _wantShown)
            return;
        _wantShown = shown;
        _activity.RunOnUiThread(Apply);
    }

    public void SetKeepScreenOn(bool on)
    {
        _keepOn = on;
        _activity.RunOnUiThread(() =>
        {
            if (_view != null)
                _view.KeepScreenOn = _keepOn;
        });
    }

    // ---------------------------------------------------------------- presentation (UI thread)

    private void Apply()
    {
        if (_wantShown && _presentation == null && _display is { } display)
            Show(display);
        else if (!_wantShown && _presentation != null)
            Dismiss();
    }

    private void Show(Display display)
    {
        try
        {
            var view = new SurfaceView(_activity) { KeepScreenOn = _keepOn };
            view.Holder!.AddCallback(this);
            view.Touch += OnTouch;
            var presentation = new Presentation(_activity, display);
            presentation.SetContentView(view);
            presentation.SetCancelable(false);
            presentation.Window!.AddFlags(WindowManagerFlags.NotFocusable | WindowManagerFlags.Fullscreen);
            presentation.DismissEvent += (_, _) =>
            {
                if (_presentation == presentation)
                {
                    _presentation = null;
                    _view = null;
                    Log("[SecondScreen] presentation dismissed");
                }
            };
            _presentation = presentation;
            _view = view;
            presentation.Show();
            Log($"[SecondScreen] presentation shown on display {display.DisplayId}");
        }
        catch (Exception e)
        {
            // e.g. WindowManager.InvalidDisplayException when the display went away meanwhile
            Log($"[SecondScreen] couldn't show the presentation: {e.Message}");
            _presentation = null;
            _view = null;
        }
    }

    private void Dismiss()
    {
        var presentation = _presentation;
        _presentation = null;
        _view = null;
        try
        {
            presentation?.Dismiss(); // the surface's destroy callback runs (and waits for the game) in here
        }
        catch (Exception e)
        {
            Log($"[SecondScreen] dismiss failed: {e.Message}");
        }
    }

    private void OnTouch(object? sender, View.TouchEventArgs e)
    {
        e.Handled = true;
        if (sender is not View view || e.Event is not { } ev || view.Width <= 0 || view.Height <= 0)
            return;
        var size = new Vector2(view.Width, view.Height);
        var action = ev.ActionMasked;
        switch (action)
        {
            case MotionEventActions.Down:
            case MotionEventActions.PointerDown:
            {
                var i = ev.ActionIndex;
                _touches.Enqueue(new SecondScreenTouch(SecondScreenTouchKind.Down, (ulong)ev.GetPointerId(i), new Vector2(ev.GetX(i), ev.GetY(i)) / size));
                break;
            }
            case MotionEventActions.Move:
                for (var i = 0; i < ev.PointerCount; i++)
                    _touches.Enqueue(new SecondScreenTouch(SecondScreenTouchKind.Move, (ulong)ev.GetPointerId(i), new Vector2(ev.GetX(i), ev.GetY(i)) / size));
                break;
            case MotionEventActions.Up:
            case MotionEventActions.PointerUp:
                _touches.Enqueue(new SecondScreenTouch(SecondScreenTouchKind.Up, (ulong)ev.GetPointerId(ev.ActionIndex), default));
                break;
            case MotionEventActions.Cancel:
                for (var i = 0; i < ev.PointerCount; i++)
                    _touches.Enqueue(new SecondScreenTouch(SecondScreenTouchKind.Cancel, (ulong)ev.GetPointerId(i), default));
                break;
        }
    }

    // ---------------------------------------------------------------- display listener (UI thread)

    public void OnDisplayAdded(int displayId)
    {
        if (_display != null)
            return;
        _display = FindDisplay();
        if (_display != null)
        {
            Log($"[SecondScreen] display {_display.DisplayId} added");
            Apply();
        }
    }

    public void OnDisplayChanged(int displayId) { }

    public void OnDisplayRemoved(int displayId)
    {
        if (_display?.DisplayId != displayId)
            return;
        Log($"[SecondScreen] display {displayId} removed");
        Dismiss(); // the system cancels the presentation anyway; this makes the surface go now
        _display = FindDisplay();
    }

    // ---------------------------------------------------------------- surface callbacks (UI thread)

    public void SurfaceCreated(ISurfaceHolder holder)
    {
        var window = NativeWindowSource.From(holder.Surface!);
        if (window == null)
        {
            Log("[SecondScreen] no native window for the surface");
            return;
        }
        lock (_gate)
        {
            _surface = window;
            _releasePending = false;
        }
        Log($"[SecondScreen] surface created {window.PixelSize.Width}x{window.PixelSize.Height}");
    }

    public void SurfaceChanged(ISurfaceHolder holder, [GeneratedEnum] Android.Graphics.Format format, int width, int height)
    {
        lock (_gate)
            _sizeVersion++;
    }

    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
        NativeWindowSource? window;
        bool wait;
        lock (_gate)
        {
            window = _surface;
            _surface = null;
            _releasePending = true;
            wait = _inUse;
        }
        // The game thread drops its swapchain and VkSurface within a frame (or already did, going to the background)
        if (wait && !_released.Wait(TimeSpan.FromSeconds(2)))
            Log("[SecondScreen] the game didn't release the surface in time");
        lock (_gate)
            _releasePending = false;
        window?.Release();
        Log("[SecondScreen] surface destroyed");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _wantShown = false;
            _activity.RunOnUiThread(() =>
            {
                Dismiss();
                _displays.UnregisterDisplayListener(this);
            });
        }
        base.Dispose(disposing);
    }

    /// <summary>A Vulkan surface source on an ANativeWindow (one reference held until <see cref="Release"/>).</summary>
    private sealed unsafe class NativeWindowSource(nint window) : IVulkanSurfaceSource
    {
        private nint _window = window;

        [DllImport("android")]
        private static extern nint ANativeWindow_fromSurface(nint env, nint surface);

        [DllImport("android")]
        private static extern void ANativeWindow_release(nint window);

        [DllImport("android")]
        private static extern int ANativeWindow_getWidth(nint window);

        [DllImport("android")]
        private static extern int ANativeWindow_getHeight(nint window);

        public static NativeWindowSource? From(Android.Views.Surface surface)
        {
            var window = ANativeWindow_fromSurface(JNIEnv.Handle, surface.Handle);
            return window == 0 ? null : new NativeWindowSource(window);
        }

        public IEnumerable<string> InstanceExtensions => [VK.KHR_SURFACE_EXTENSION_NAME, VK.KHR_ANDROID_SURFACE_EXTENSION_NAME];

        public VkExtent2D PixelSize => _window == 0 ? default : new VkExtent2D(ANativeWindow_getWidth(_window), ANativeWindow_getHeight(_window));

        public VkSurfaceKHR CreateSurface(Instance instance)
        {
            if (_window == 0)
                throw new InvalidOperationException("The second screen's window is gone.");
            var info = new VkAndroidSurfaceCreateInfoKHR { Window = (void*)_window };
            instance.CreateAndroidSurfaceKHR(info, null, out var surface);
            return surface;
        }

        public void DestroySurface(Instance instance, VkSurfaceKHR surface) => instance.DestroySurfaceKHR(surface, null);

        public void Release()
        {
            if (_window != 0)
                ANativeWindow_release(_window);
            _window = 0;
        }
    }
}
