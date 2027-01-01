using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace MajdataEdit_NeoX.Models.Track;

internal static class CutExport
{
    internal readonly record struct CutInterval(double Start, double End);
    private readonly record struct CutLayout(double Padding, IReadOnlyList<CutInterval> Kept);

    public static void Export(string source, string folder, bool video, double duration, double firstBeat,
        double bpm, int beats, int beatUnit, int emptyBars, IReadOnlyList<(double Time, string Name)> markers,
        CancellationToken token)
    {
        var cuts = new List<CutInterval>();
        for (var i = 0; i < markers.Count; i++)
        {
            if (markers[i].Name != "I") continue;
            var end = markers.Skip(i + 1).First(x => x.Name == "O");
            cuts.Add(new CutInterval(markers[i].Time, end.Time));
        }
        var layout = CalculateCut(duration, firstBeat, bpm, beats, beatUnit, emptyBars, cuts);
        ExportCut(source, folder, video, layout, token);
    }

    /// <summary>E 之前不允许删除；不足的空小节通过头部补齐。</summary>
    private static CutLayout CalculateCut(double length, double firstBeat, double bpm, int numerator,
        int denominator, int emptyBars, IReadOnlyList<CutInterval> removed)
    {
        if (!double.IsFinite(length) || !double.IsFinite(firstBeat) || !double.IsFinite(bpm) ||
            length <= 0 || firstBeat < 0 || firstBeat >= length || bpm <= 0 ||
            numerator <= 0 || denominator <= 0 || emptyBars < 0)
            throw new ArgumentException("Invalid cut parameters.");
        var lead = emptyBars * numerator * 60.0 / bpm * 4 / denominator;
        var start = Math.Max(0, firstBeat - lead);
        var padding = Math.Max(0, lead - firstBeat);
        var kept = new List<CutInterval>();
        var cursor = start;
        foreach (var cut in removed.OrderBy(x => x.Start))
        {
            if (!double.IsFinite(cut.Start) || !double.IsFinite(cut.End) ||
                cut.Start < firstBeat || cut.Start < cursor || cut.End <= cut.Start || cut.End > length)
                throw new ArgumentException("Invalid or overlapping cut intervals.");
            if (cut.Start > cursor) kept.Add(new CutInterval(cursor, cut.Start));
            cursor = cut.End;
        }
        if (cursor < length) kept.Add(new CutInterval(cursor, length));
        if (kept.Count == 0) throw new ArgumentException("No media remains after cutting.");
        return new CutLayout(padding, kept);
    }

    private static void ExportCut(string input, string folder, bool video, CutLayout layout,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(folder);
        if (string.Equals(Path.GetFullPath(input), Path.Combine(Path.GetFullPath(folder), "track.mp3"), StringComparison.OrdinalIgnoreCase) ||
            (video && string.Equals(Path.GetFullPath(input), Path.Combine(Path.GetFullPath(folder), "pv.mp4"), StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("The source file cannot be overwritten by the export.");
        var audioTemp = Path.Combine(folder, $".track-{Guid.NewGuid():N}.mp3");
        var videoTemp = Path.Combine(folder, $".pv-{Guid.NewGuid():N}.mp4");
        try
        {
            FFmpegCutTranscoder.Run(input, audioTemp, false, layout.Kept, layout.Padding, cancellationToken);
            if (video) FFmpegCutTranscoder.Run(input, videoTemp, true, layout.Kept, layout.Padding, cancellationToken);
            if (video) File.Move(videoTemp, Path.Combine(folder, "pv.mp4"), true);
            File.Move(audioTemp, Path.Combine(folder, "track.mp3"), true);
        }
        finally
        {
            if (File.Exists(audioTemp)) File.Delete(audioTemp);
            if (File.Exists(videoTemp)) File.Delete(videoTemp);
        }
    }
}
