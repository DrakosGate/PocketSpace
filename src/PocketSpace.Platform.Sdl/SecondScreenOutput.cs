using System.Diagnostics;
using System.Numerics;
using PocketSpace.Game;
using PocketSpace.Platform.Rendering;

namespace PocketSpace.Platform;

/// <summary>
/// The host side of split mode: shows the <see cref="ISecondScreen"/> while the setting is on, builds a second
/// <see cref="VulkanPresenter"/> (sharing the main one's device) on its surface, draws the UI canvas each frame and
/// presents it only when its pixels changed. Any failure or a vanished display falls back to single-screen.
/// </summary>
internal sealed class SecondScreenOutput(ISecondScreen screen, VulkanPresenter main) : IDisposable
{
    private const ulong FingerTag = 1UL << 62; // second-screen finger ids never collide with the main screen's

    private IVulkanSurfaceSource? _source;
    private int _sizeVersion;
    private uint[] _last = [];
    private bool _dirty = true;
    private bool _lastCrt;
    private double _retryAt;
    private bool _keepOn;

    public VulkanPresenter? Presenter { get; private set; }
    public Canvas? Canvas { get; private set; }

    /// <summary>Frames presented on the second screen (the rest were unchanged and skipped).</summary>
    public int Presents { get; private set; }

    /// <summary>Frames drawn while split (presented or skipped).</summary>
    public int Frames { get; private set; }

    /// <summary>Time the last <see cref="Render"/> spent blocked on the second swapchain (0 when it skipped).</summary>
    public double LastBlockedMs { get; private set; }

    public bool ProcessEvent(in SdlEvent ev) => screen.ProcessEvent(ev);

    /// <summary>Once per frame, outside the background: availability, show / hide, surface changes and split mode.</summary>
    public void Update(PocketSpaceGame game, SdlInput input, double now)
    {
        game.SecondScreenAvailable = screen.Available;
        if (screen.CloseRequested && game.SecondScreenEnabled)
        {
            HostLog.Write("[SecondScreen] window closed by the user: setting off");
            game.DisableSecondScreen();
        }
        var want = game.WantsSecondScreen;
        // Drop the presenter before hiding: on desktop hiding destroys the window under the surface
        if (Presenter != null && (!want || screen.ReleaseRequested || screen.Surface != _source))
            Drop(game, input, !want ? "off" : "surface changed");
        else if (Presenter == null && screen.ReleaseRequested)
            screen.SurfaceReleased();
        screen.SetShown(want);

        if (want && Presenter == null && screen.Surface is { } surface && !screen.ReleaseRequested && now >= _retryAt
            && screen.BeginUse(surface))
            Create(surface, now);

        if (Presenter != null && Canvas != null && screen.SizeVersion != _sizeVersion)
        {
            _sizeVersion = screen.SizeVersion;
            Presenter.InvalidateSwapchain();
            var size = _source!.PixelSize;
            var wanted = Resolution.Choose(size.Width, size.Height);
            if (size.Width > 0 && size.Height > 0 && (wanted.Width != Canvas.Width || wanted.Height != Canvas.Height))
            {
                Canvas = new Canvas(wanted.Width, wanted.Height);
                Presenter.ResizeCanvas(Canvas.Width, Canvas.Height);
                HostLog.Write($"[SecondScreen] canvas {Canvas.Width}x{Canvas.Height} (x{wanted.Scale})");
            }
            _dirty = true;
        }
        SetSplit(game, input, Presenter != null && Canvas != null ? (Canvas.Width, Canvas.Height) : null);
    }

    private void Create(IVulkanSurfaceSource surface, double now)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            var size = surface.PixelSize;
            var resolution = Resolution.Choose(size.Width, size.Height);
            Canvas = new Canvas(resolution.Width, resolution.Height);
            Presenter = new VulkanPresenter(surface, Canvas.Width, Canvas.Height, main);
            _source = surface;
            _sizeVersion = screen.SizeVersion;
            _dirty = true;
            screen.SetKeepScreenOn(_keepOn);
            HostLog.Write(
                $"[SecondScreen] on: {Presenter.Extent.Width}x{Presenter.Extent.Height}, canvas {Canvas.Width}x{Canvas.Height} "
                    + $"(x{resolution.Scale}), {clock.Elapsed.TotalMilliseconds:F0} ms"
            );
        }
        catch (Exception e)
        {
            HostLog.Write($"[SecondScreen] couldn't start, staying single-screen: {e.Message}");
            Presenter?.Dispose();
            Presenter = null;
            Canvas = null;
            _source = null;
            screen.SurfaceReleased();
            _retryAt = now + 2.0;
        }
    }

    /// <summary>Disposes the second presenter (background, surface lost, setting off) and returns to single-screen.</summary>
    public void Drop(PocketSpaceGame game, SdlInput input, string why)
    {
        if (Presenter != null)
        {
            Presenter.Dispose();
            Presenter = null;
            HostLog.Write($"[SecondScreen] off ({why})");
        }
        Canvas = null;
        _source = null;
        screen.SurfaceReleased();
        SetSplit(game, input, null);
    }

    private static void SetSplit(PocketSpaceGame game, SdlInput input, (int, int)? ui)
    {
        if (!game.SetSplitScreen(ui))
            return;
        input.Touch.SplitUi = ui != null;
        input.Touch.ReleaseAll(); // fingers down on the old layout mean nothing on the new one
    }

    /// <summary>Second-screen touches, mapped through its letterbox to UI canvas pixels.</summary>
    public void ProcessTouches(SdlInput input)
    {
        while (screen.TryTakeTouch(out var touch))
        {
            if (Presenter == null || Canvas == null)
                continue;
            var extent = Presenter.Extent;
            var box = Letterbox.Fit(extent.Width, extent.Height, Canvas.Width, Canvas.Height);
            var pos = box.ToCanvas(touch.Position * new Vector2(extent.Width, extent.Height), Canvas.Width, Canvas.Height);
            var mouse = touch.Finger == ulong.MaxValue;
            input.SecondScreenTouch(touch.Kind, mouse ? touch.Finger : touch.Finger | FingerTag, pos, mouse);
        }
    }

    public void SetKeepScreenOn(bool on)
    {
        _keepOn = on;
        screen.SetKeepScreenOn(on);
    }

    /// <summary>Draws the UI canvas and presents it if it changed (or the output needs a fresh frame).</summary>
    /// <param name="shot">The main canvas' --capture shot this frame, if any: the UI canvas (and its CRT output) is saved beside it.</param>
    public void Render(PocketSpaceGame game, string? shot)
    {
        LastBlockedMs = 0;
        if (Presenter == null || Canvas == null)
            return;
        SecondScreenRenderer.Draw(game, Canvas);
        Frames++;
        if (game.CrtActive != _lastCrt)
        {
            _lastCrt = game.CrtActive;
            _dirty = true;
        }
        if (shot != null)
        {
            var path = Path.ChangeExtension(shot, null) + "_ui.png";
            File.WriteAllBytes(path, CanvasCapture.EncodePng(Canvas));
            if (game.CrtActive)
                Presenter.RequestOutputCapture(Path.ChangeExtension(path, null) + "_out.png");
            _dirty = true;
        }
        var pixels = Canvas.Pixels;
        if (!_dirty && _last.Length == pixels.Length && pixels.AsSpan().SequenceEqual(_last))
            return; // unchanged: the screen keeps showing the last frame
        if (!Presenter.Present(pixels, game.CrtActive ? game.Config.Crt : null))
            return; // nothing presented (swapchain being rebuilt): try again next frame
        LastBlockedMs = Presenter.LastBlockedMs;
        if (_last.Length != pixels.Length)
            _last = new uint[pixels.Length];
        pixels.CopyTo(_last, 0);
        _dirty = false;
        Presents++;
    }

    public void Dispose()
    {
        Presenter?.Dispose();
        Presenter = null;
        screen.SurfaceReleased();
        screen.Dispose();
    }
}
