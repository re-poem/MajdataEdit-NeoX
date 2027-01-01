using System;
using System.Collections.Generic;

namespace MajdataEdit_NeoX.Models.Track;

internal sealed class WaveformPeaks(float gain = 1)
{
    public const int FramesPerPeak = 10;
    private readonly List<short> _peaks = [];
    private int _maximum;
    private int _groupFrames;
    public long TotalFrames { get; private set; }

    public void Append(ReadOnlySpan<short> samples)
    {
        foreach (var sample in samples)
        {
            var magnitude = (int)Math.Min(Math.Abs((int)sample) * gain, short.MaxValue);
            _maximum = Math.Max(_maximum, magnitude);
            TotalFrames++;
            if (++_groupFrames != FramesPerPeak) continue;
            _peaks.Add((short)_maximum);
            _maximum = 0;
            _groupFrames = 0;
        }
    }

    public short[] ToArray()
    {
        if (_groupFrames == 0) return [.. _peaks];
        var result = new short[_peaks.Count + 1];
        _peaks.CopyTo(result);
        result[^1] = (short)_maximum;
        return result;
    }
}
