using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using PocketSpace.Game.Audio;

namespace PocketSpace.Platform;

/// <summary>
/// SDL3 audio stream on the default playback device (float32, 48 kHz stereo). SDL calls back on its audio
/// thread when it needs data and we mix straight into the stream. If audio can't start, <see cref="Open"/>
/// returns a <see cref="NullAudioOutput"/> and the game runs silently.
/// </summary>
public sealed unsafe class SdlAudioOutput : IAudioOutput
{
    private readonly AudioEngine _engine;
    private readonly SdlAudioStream _stream;
    private GCHandle _self;
    private float[] _buffer = new float[4096];

    private SdlAudioOutput(AudioEngine engine, SdlAudioStream stream, GCHandle self)
    {
        _engine = engine;
        _stream = stream;
        _self = self;
    }

    public bool IsOpen => true;

    public void SetPaused(bool paused)
    {
        if (paused)
            Sdl.PInvoke.PauseAudioStreamDevice(_stream);
        else
            Sdl.PInvoke.ResumeAudioStreamDevice(_stream);
    }

    public static IAudioOutput Open(AudioEngine engine)
    {
        if (!Sdl.Init.InitSubSystem(SdlInitFlags.Audio))
        {
            HostLog.Write($"[Audio] unavailable ({Sdl.PInvoke.GetError()}); continuing silently");
            return new NullAudioOutput();
        }
        var spec = new SdlAudioSpec
        {
            format = SdlAudioFormat.F32,
            channels = 2,
            freq = Mixer.SampleRate,
        };
        var holder = new Holder();
        var self = GCHandle.Alloc(holder);
        var stream = Sdl.PInvoke.OpenAudioDeviceStream(
            Sdl.Constants.AudioDeviceDefaultPlayback,
            &spec,
            &Callback,
            (void*)GCHandle.ToIntPtr(self)
        );
        if (stream.IsNull())
        {
            HostLog.Write($"[Audio] no playback device ({Sdl.PInvoke.GetError()}); continuing silently");
            self.Free();
            Sdl.Init.QuitSubSystem(SdlInitFlags.Audio);
            return new NullAudioOutput();
        }
        var output = new SdlAudioOutput(engine, stream, self);
        holder.Output = output;
        Sdl.PInvoke.ResumeAudioStreamDevice(stream);
        HostLog.Write($"[Audio] {Sdl.PInvoke.GetCurrentAudioDriver()}, {Mixer.SampleRate} Hz stereo float32");
        return output;
    }

    // The callback can fire before the output object exists, so it goes through a holder
    private sealed class Holder
    {
        public volatile SdlAudioOutput? Output;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Callback(void* userdata, SdlAudioStream stream, int additional, int total)
    {
        try
        {
            if (additional <= 0 || GCHandle.FromIntPtr((nint)userdata).Target is not Holder { Output: { } output })
                return;
            var floats = additional / sizeof(float) & ~1; // whole stereo frames
            if (output._buffer.Length < floats)
                output._buffer = new float[floats];
            var span = output._buffer.AsSpan(0, floats);
            output._engine.Render(span);
            fixed (float* data = span)
                Sdl.PInvoke.PutAudioStreamData(stream, data, floats * sizeof(float));
        }
        catch (Exception e)
        {
            HostLog.Write($"[Audio] callback error: {e.Message}");
        }
    }

    public void Dispose()
    {
        // Destroying the device stream closes the device and stops the callback before returning
        Sdl.PInvoke.DestroyAudioStream(_stream);
        if (_self.IsAllocated)
            _self.Free();
        Sdl.Init.QuitSubSystem(SdlInitFlags.Audio);
    }
}
