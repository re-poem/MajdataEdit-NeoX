using Miniaudio;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataEdit_NeoX.Models.Track;

/// <summary>FFmpeg 解码 PCM，miniaudio 仅输出；时间均为原文件秒数。</summary>
internal sealed class CutAudioPreview : IDisposable
{
    private const int Rate = 44100;
    private readonly short[] _samples;
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly Stopwatch _clock = new();
    private IntPtr _device;
    private GCHandle _self;
    private double _start;
    private double _position;
    private long _frame;
    private double _beatOrigin;
    private double _beatSeconds;
    private int _beatsPerBar;
    private double _songVolume;
    private double _clickVolume;

    public CutAudioPreview(string path) => _samples = FFmpegAudio.ReadPcm(path, Rate);
    public TrackInfo CreateTrackInfo() => new(_samples, Rate, 2.5f);
    public double Duration => _samples.Length / (double)Rate;
    public double Position => IsPlaying ? Math.Min(Duration, _start + _clock.Elapsed.TotalSeconds) : _position;
    public bool IsPlaying => _device != IntPtr.Zero && _clock.IsRunning && PositionFromClock() < Duration;
    public bool NeedsCleanup => _device != IntPtr.Zero;

    private double PositionFromClock() => _start + _clock.Elapsed.TotalSeconds;

    public async Task PlayAsync(double from, double beatOrigin, double beatSeconds, int beatsPerBar,
        double songVolume, double clickVolume)
    {
        await StopAsync();
        await _lifecycle.WaitAsync();
        try
        {
            _position = _start = Math.Clamp(from, 0, Duration);
            if (_start >= Duration) return;
            _frame = (long)(_start * Rate);
            _beatOrigin = beatOrigin;
            _beatSeconds = beatSeconds;
            _beatsPerBar = beatsPerBar;
            _songVolume = songVolume;
            _clickVolume = clickVolume;

            StartDevice();
        }
        finally { _lifecycle.Release(); }
    }

    private unsafe void StartDevice()
    {
        var device = (ma_device*)NativeMemory.AllocZeroed((nuint)sizeof(ma_device));
        if (device == null) throw new OutOfMemoryException();
        _self = GCHandle.Alloc(this);
        var config = ma.device_config_init(ma_device_type.ma_device_type_playback);
        config.playback.format = ma_format.ma_format_s16;
        config.playback.channels = 1;
        config.sampleRate = Rate;
        config.dataCallback = &OnAudio;
        config.pUserData = (void*)GCHandle.ToIntPtr(_self);
        var initialized = false;
        try
        {
            Check(ma.device_init(null, &config, device));
            initialized = true;
            _device = (IntPtr)device;
            Check(ma.device_start(device));
            _clock.Restart();
        }
        catch
        {
            _device = IntPtr.Zero;
            if (initialized) ma.device_uninit(device);
            NativeMemory.Free(device);
            _self.Free();
            throw;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void OnAudio(ma_device* device, void* output, void* input, uint frameCount)
    {
        var owner = (CutAudioPreview)GCHandle.FromIntPtr((IntPtr)device->pUserData).Target!;
        var samples = (short*)output;
        for (var i = 0u; i < frameCount; i++)
        {
            var frame = owner._frame++;
            var value = frame < owner._samples.Length ? owner._samples[frame] * owner._songVolume : 0;
            var time = frame / (double)Rate;
            if (frame < owner._samples.Length && owner._beatSeconds > 0 && owner._beatsPerBar > 0 && time >= owner._beatOrigin)
            {
                var beatIndex = (long)Math.Floor((time - owner._beatOrigin) / owner._beatSeconds + 1e-9);
                var phase = time - (owner._beatOrigin + beatIndex * owner._beatSeconds);
                if (phase >= 0 && phase < 0.025)
                    value += Math.Sin(2 * Math.PI * (beatIndex % owner._beatsPerBar == 0 ? 1200 : 800) * phase) *
                             Math.Exp(-phase * 125) * 14000 * owner._clickVolume;
            }
            samples[i] = (short)Math.Clamp(value, short.MinValue, short.MaxValue);
        }
    }

    public async Task StopAsync()
    {
        await _lifecycle.WaitAsync();
        try
        {
            if (_device == IntPtr.Zero) return;
            _position = Position;
            _clock.Stop();
            var device = _device;
            // Stopping can wait for the audio thread; do not block the UI thread.
            await Task.Run(() => StopDevice(device));
        }
        finally { _lifecycle.Release(); }
    }

    private unsafe void StopDevice(IntPtr pointer)
    {
        var device = (ma_device*)pointer;
        try { Check(ma.device_stop(device)); }
        finally
        {
            ma.device_uninit(device);
            _device = IntPtr.Zero;
            NativeMemory.Free(device);
            _self.Free();
        }
    }

    public void Dispose() => StopAsync().GetAwaiter().GetResult();

    private static void Check(ma_result result)
    {
        if (result != ma_result.MA_SUCCESS) throw new InvalidOperationException($"miniaudio: {result}");
    }
}
