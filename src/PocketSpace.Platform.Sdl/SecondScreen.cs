using System.Collections.Concurrent;
using System.Numerics;
using PocketSpace.Platform.Rendering;

namespace PocketSpace.Platform;

/// <summary>A touch on the second screen, normalised to its surface (0..1).</summary>
public readonly record struct SecondScreenTouch(SecondScreenTouchKind Kind, ulong Finger, Vector2 Position);

public enum SecondScreenTouchKind
{
    Down,
    Move,
    Up,
    Cancel,
}

/// <summary>
/// A second display for split mode (HUD and menus on it, the playfield on the main screen): a second SDL window on
/// desktop, an Android <c>Presentation</c> on a dual-screen handheld. <see cref="GameHost"/> polls it once per frame on
/// the game thread and owns the presenter it creates on <see cref="Surface"/>.
/// </summary>
public interface ISecondScreen : IDisposable
{
    /// <summary>A second display exists (Settings lists SECOND SCREEN only then).</summary>
    bool Available { get; }

    /// <summary>Shows or hides the second screen (cheap to call every frame; only changes act).</summary>
    void SetShown(bool shown);

    /// <summary>
    /// The surface to present to while shown and ready, else null. A different object means a new surface (the host
    /// drops its presenter and makes a new one).
    /// </summary>
    IVulkanSurfaceSource? Surface { get; }

    /// <summary>The surface is going away: the host must dispose its presenter and call <see cref="SurfaceReleased"/>.</summary>
    bool ReleaseRequested { get; }

    /// <summary>The host is about to build a presenter on <paramref name="surface"/>; false if it is no longer current.</summary>
    bool BeginUse(IVulkanSurfaceSource surface);

    /// <summary>The host no longer presents to the surface (its presenter is disposed).</summary>
    void SurfaceReleased();

    /// <summary>Bumped when the surface's size changes (the host rebuilds the swapchain and maybe the canvas).</summary>
    int SizeVersion { get; }

    /// <summary>Keep the display awake (during rounds, like the main screen).</summary>
    void SetKeepScreenOn(bool on);

    /// <summary>Touches since the last call (Android; desktop clicks arrive as SDL events instead).</summary>
    bool TryTakeTouch(out SecondScreenTouch touch);

    /// <summary>The user closed it (desktop window); the host turns the setting off.</summary>
    bool CloseRequested { get; }

    /// <summary>Handles an SDL event if it belongs to the second screen (desktop window events); true if consumed.</summary>
    bool ProcessEvent(in SdlEvent ev);
}

/// <summary>
/// Desktop second screen: a resizable SDL window, 1240x1080 pixels by default (the AYN Thor's lower screen), on the
/// second display if there is one, else beside the main window. Mouse clicks and touches in it become second-screen
/// touches; closing it turns the setting off.
/// </summary>
public sealed class SdlSecondWindow(SdlWindow main, bool forceAvailable) : ISecondScreen
{
    public const int DefaultWidth = 1240;
    public const int DefaultHeight = 1080;

    private SdlWindow? _window;
    private uint _windowId;
    private SdlSurfaceSource? _surface;
    private readonly ConcurrentQueue<SecondScreenTouch> _touches = new();
    private bool _mouseDown;

    public bool Available => forceAvailable || DisplayCount() >= 2;

    public IVulkanSurfaceSource? Surface => _surface;
    public bool ReleaseRequested => false;
    public int SizeVersion { get; private set; }
    public bool CloseRequested { get; private set; }

    public bool BeginUse(IVulkanSurfaceSource surface) => surface == _surface;

    public void SurfaceReleased() { }

    public void SetKeepScreenOn(bool on) { } // the main window's screensaver setting covers every display

    public bool TryTakeTouch(out SecondScreenTouch touch) => _touches.TryDequeue(out touch);

    public unsafe void SetShown(bool shown)
    {
        if (shown == (_window != null))
            return;
        if (!shown)
        {
            Close();
            return;
        }
        CloseRequested = false;
        var window = Sdl.Video.CreateWindow(
            "Pocket Space - second screen", DefaultWidth / 2, DefaultHeight / 2,
            SdlWindowFlags.Vulkan | SdlWindowFlags.Resizable | SdlWindowFlags.HighPixelDensity
        );
        // Points -> pixels: 1240x1080 pixels on HiDPI (x2) and standard displays alike
        var density = MathF.Max(1f, Sdl.Video.GetWindowPixelDensity(window));
        Sdl.Video.SetWindowSize(window, (int)MathF.Round(DefaultWidth / density), (int)MathF.Round(DefaultHeight / density));
        Place(window);
        _window = window;
        _windowId = Sdl.Video.GetWindowID(window);
        _surface = new SdlSurfaceSource(window);
        Sdl.Video.RaiseWindow(main); // keep the keyboard on the game window
        HostLog.Write("[SecondScreen] window opened");
    }

    // On the second display when there is one, else just right of the main window
    private unsafe void Place(SdlWindow window)
    {
        var count = 0;
        var displays = Sdl.PInvoke.GetDisplays(&count);
        try
        {
            SdlRect bounds;
            if (count >= 2 && Sdl.Video.GetDisplayBounds(displays[1], &bounds))
            {
                Sdl.Video.SetWindowPosition(window, bounds.x + 40, bounds.y + 40);
                return;
            }
        }
        finally
        {
            if (displays != null)
                Sdl.PInvoke.Free(displays);
        }
        Sdl.Video.GetWindowPosition(main, out var x, out var y);
        Sdl.Video.GetWindowSize(main, out var w, out _);
        Sdl.Video.SetWindowPosition(window, x + w + 8, y);
    }

    private void Close()
    {
        if (_window == null)
            return;
        _surface = null;
        _window?.Dispose();
        _window = null;
        _windowId = 0;
        _mouseDown = false;
        HostLog.Write("[SecondScreen] window closed");
    }

    public bool ProcessEvent(in SdlEvent ev)
    {
        if (_window is not { } window)
            return false;
        switch (ev.type)
        {
            case SdlEventType.WindowCloseRequested when ev.window.windowID == _windowId:
                CloseRequested = true;
                return true;
            case SdlEventType.WindowPixelSizeChanged when ev.window.windowID == _windowId:
                SizeVersion++;
                return true;
            case SdlEventType.MouseButtonDown when ev.button.windowID == _windowId:
                _mouseDown = true;
                _touches.Enqueue(new SecondScreenTouch(SecondScreenTouchKind.Down, ulong.MaxValue, Normalised(window, ev.button.x, ev.button.y)));
                return true;
            case SdlEventType.MouseMotion when ev.motion.windowID == _windowId && _mouseDown:
                _touches.Enqueue(new SecondScreenTouch(SecondScreenTouchKind.Move, ulong.MaxValue, Normalised(window, ev.motion.x, ev.motion.y)));
                return true;
            case SdlEventType.MouseButtonUp when _mouseDown:
                _mouseDown = false;
                _touches.Enqueue(new SecondScreenTouch(SecondScreenTouchKind.Up, ulong.MaxValue, default));
                return ev.button.windowID == _windowId;
        }
        // Anything else addressed to this window (focus, moves) is not the game's business
        return ev.type is >= SdlEventType.WindowShown and <= SdlEventType.WindowHdrStateChanged && ev.window.windowID == _windowId;
    }

    private static Vector2 Normalised(SdlWindow window, float x, float y)
    {
        Sdl.Video.GetWindowSize(window, out var w, out var h);
        return new Vector2(x / Math.Max(1, w), y / Math.Max(1, h));
    }

    private static unsafe int DisplayCount()
    {
        var count = 0;
        var displays = Sdl.PInvoke.GetDisplays(&count);
        if (displays != null)
            Sdl.PInvoke.Free(displays);
        return count;
    }

    public void Dispose() => Close();
}
