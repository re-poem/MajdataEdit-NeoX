using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using Cimai;
using MajdataEdit_NeoX.Extensions;
using MajdataEdit_NeoX.Models.Fumen;
using MajdataEdit_NeoX.Models.Track;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Input;

namespace MajdataEdit_NeoX.Controls;

internal partial class SimaiVisualizerControl : Control
{
    // Shared Skia resources — created once, reused for the lifetime of the process.
    private static readonly SKTypeface Typeface = SKTypeface.FromFamilyName(
        OperatingSystem.IsWindows() ? "Consolas" :
        OperatingSystem.IsMacOS() ? "Menlo" : "monospace",
        SKFontStyle.Bold);
    private static readonly SKFont TextFont = new(Typeface, 12);
    private static readonly SKPaint Paint = new();
    private static readonly SKPaint HanabiPaint = new()
    {
        Style = SKPaintStyle.Fill,
        Shader = SKShader.CreateLinearGradient(
            new SKPoint(0, 0),
            new SKPoint(1, 0),
            [new SKColor(255, 0, 0, 100), new SKColor(255, 0, 0, 0)],
            SKShaderTileMode.Clamp),
    };
    private static readonly SKPath CursorPath = CreateCursorPath();
    private static SKPath CreateCursorPath()
    {
        var p = new SKPathBuilder();

        p.MoveTo(-5, 0);
        p.LineTo(5, 0);
        p.LineTo(0, 8f);
        p.Close();

        return p.Detach();
    }

    private static readonly SKPath StarPath = CreateStarPath();
    private static SKPath CreateStarPath()
    {
        using var p = new SKPathBuilder();

        const float r = 4;
        const float r2 = r * 0.8660254f;
        const float r3 = r * 0.5f;

        p.MoveTo(0, -r);
        p.LineTo(0, r);

        p.MoveTo(-r2, -r3);
        p.LineTo(r2, r3);

        p.MoveTo(-r2, r3);
        p.LineTo(r2, -r3);

        return p.Detach();
    }



    private readonly AnimationState _animationState = new();
    private int _animationFramePending;
    private double _dragStartX;
    private double _dragStartTime;



    [GeneratedDirectProperty(DefaultBindingMode = BindingMode.OneWay)]
    public partial double Time { get; set; }

    [GeneratedDirectProperty(DefaultBindingMode = BindingMode.OneWay)]
    public partial double CaretTime { get; set; }

    [GeneratedDirectProperty(DefaultBindingMode = BindingMode.TwoWay)]
    public partial float ZoomLevel { get; set; }

    [GeneratedDirectProperty(DefaultBindingMode = BindingMode.OneWay)]
    public partial TrackInfo? TrackInfo { get; set; }

    [GeneratedDirectProperty(DefaultBindingMode = BindingMode.OneWay)]
    public partial SimaiChart? Chart { get; set; }

    [GeneratedDirectProperty(DefaultBindingMode = BindingMode.OneWay)]
    public partial List<Signature>? Signatures { get; set; }

    [GeneratedDirectProperty(DefaultBindingMode = BindingMode.OneWay)]
    public partial float Offset { get; set; }

    [GeneratedDirectProperty(DefaultBindingMode = BindingMode.OneWay)]
    public partial bool IsAnimated { get; set; }

    [GeneratedDirectProperty(DefaultBindingMode = BindingMode.OneWay)]
    public partial ICommand? Seek { get; set; }

    [GeneratedDirectProperty(DefaultBindingMode = BindingMode.OneWay)]
    public partial bool SnapBeat { get; set; }

    public SimaiVisualizerControl()
    {
        ClipToBounds = true;

        AffectsRender<SimaiVisualizerControl>(TimeProperty, TrackInfoProperty, ZoomLevelProperty,
            ChartProperty, SignaturesProperty, OffsetProperty, CaretTimeProperty, IsAnimatedProperty);
    }

    private sealed class AnimationState
    {
        public double Time;
        public double Zoom;
    }

    private void RequestNextAnimationFrame()
    {
        if (Interlocked.Exchange(ref _animationFramePending, 1) != 0)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            Volatile.Write(ref _animationFramePending, 0);
            InvalidateVisual();
        }, DispatcherPriority.Background);
    }

    public override void Render(DrawingContext context)
    {
        if (TrackInfo is null) return;

        context.Custom(new CustomDrawOp(new Rect(0, 0, Bounds.Width, Bounds.Height),
            TrackInfo, Time, ZoomLevel, Chart, Signatures ?? [], Offset, CaretTime,
            IsAnimated, _animationState, RequestNextAnimationFrame));
    }
    private sealed class CustomDrawOp(Rect bounds,
        TrackInfo trackInfo, double time, float zoomLevel,
        SimaiChart? chart, List<Signature> signatures,
        float offset, double caretTime, bool isAnimated,
        AnimationState animationState, Action requestNextFrame) : ICustomDrawOperation
    {
        // Note colors
        private static readonly SKColor WaveformColor = new(52, 190, 132, 230);
        private static readonly SKColor BpmLineColor = SKColors.Yellow;
        private static readonly SKColor TimingTickColor = SKColors.White;
        private static readonly SKColor TapColor = SKColors.LightPink;
        private static readonly SKColor TouchColor = SKColors.DeepSkyBlue;
        private static readonly SKColor StarColor = SKColors.DeepSkyBlue;
        private static readonly SKColor SlideColor = SKColors.SkyBlue;
        private static readonly SKColor BreakColor = SKColors.OrangeRed;
        private static readonly SKColor EachColor = SKColors.Gold;
        private static readonly SKColor MineColor = new(0x4F, 0x4F, 0x4F);
        private static readonly SKColor MineBreakColor = new(0x83, 0x83, 0x83);
        private static readonly SKColor MineSlideColor = new(0x4F, 0x4F, 0x4F);
        private static readonly SKColor CaretColor = new(200, 0, 0, 200);
        private static readonly SKColor GhostCursorColor = SKColors.Orange;

        private static readonly float[] DashIntervals = [4, 4];
        private static readonly SKPathEffect DashEffect = SKPathEffect.CreateDash(DashIntervals, 0);

        // TouchHold layer colors
        private static readonly SKColor TouchHoldLayer1 = new(0x00, 0xA5, 0xF7);
        private static readonly SKColor TouchHoldLayer2 = new(0x16, 0xAC, 0x6E);
        private static readonly SKColor TouchHoldLayer3 = new(0xF6, 0xEB, 0x00);
        private static readonly SKColor TouchHoldLayer4 = new(0xF7, 0x46, 0x01);
        private static readonly SKColor[] TouchHoldMineColors = [MineBreakColor, MineColor, MineBreakColor, MineColor];
        private static readonly SKColor[] TouchHoldNormalColors = [TouchHoldLayer1, TouchHoldLayer2, TouchHoldLayer3, TouchHoldLayer4];


        private ReadOnlySpan<SimaiTiming> Timings =>
            chart is null || chart.IsDisposed ? default : chart.Timings;


        public Rect Bounds { get; } = bounds;

        public void Dispose() { }
        public bool HitTest(Point p) => true;
        public bool Equals(ICustomDrawOperation? other) => false;

        private static int LowerBound(List<double> values, double target)
        {
            var low = 0;
            var high = values.Count;
            while (low < high)
            {
                var middle = low + ((high - low) >> 1);
                if (values[middle] < target)
                    low = middle + 1;
                else
                    high = middle;
            }
            return low;
        }

        private static int LowerBound(ReadOnlySpan<SimaiTiming> timings, double target)
        {
            var low = 0;
            var high = timings.Length;
            while (low < high)
            {
                var middle = low + ((high - low) >> 1);
                if (timings[middle].Time < target)
                    low = middle + 1;
                else
                    high = middle;
            }
            return low;
        }

        public void Render(ImmediateDrawingContext context)
        {
            if (trackInfo is null) return;

            var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature is null)
            {
                Debug.WriteLine("SkiaSharp lease feature not available. Cannot render waveform.");
                return;
            }

            using var lease = leaseFeature.Lease();
            var canvas = lease.SkCanvas;

            Paint.Reset();
            Paint.Style = SKPaintStyle.Fill;
            Paint.Color = WaveformColor;
            canvas.Save();

            var width = Bounds.Width;
            var height = Bounds.Height;

            // Smooth animation interpolation.
            if (isAnimated)
            {
                animationState.Time += 0.2 * (time - animationState.Time);
                animationState.Zoom += 0.2 * (zoomLevel - animationState.Zoom);
            }
            else
            {
                animationState.Time = time;
                animationState.Zoom = zoomLevel;
            }

            if (isAnimated &&
                (Math.Abs(time - animationState.Time) > 0.005 ||
                 Math.Abs(zoomLevel - animationState.Zoom) > 0.005))
                requestNextFrame();

            ReadOnlySpan<short> waveLevels;
            if (animationState.Zoom > 3) waveLevels = trackInfo.GetWaveThumbnail(2);
            else if (animationState.Zoom > 2) waveLevels = trackInfo.GetWaveThumbnail(1);
            else waveLevels = trackInfo.GetWaveThumbnail(0);

            var songLength = trackInfo.Length;
            var currentTime = animationState.Time;
            if (waveLevels.IsEmpty || songLength <= 0 || width <= 0)
            {
                canvas.Restore();
                return;
            }
            var step = songLength / waveLevels.Length;
            var deltatime = animationState.Zoom;

            // Draw waveform.
            var startIndex = (int)((currentTime - deltatime) / step);
            var stopIndex = (int)((currentTime + deltatime) / step);
            var visibleCount = Math.Max(1, stopIndex - startIndex);
            var linewidth = (float)(width / visibleCount);
            var virtualStartIndex = (double)startIndex;

            // Group samples per screen column; rendering thousands of overlapping lines stalls the UI.
            var columns = (int)Math.Ceiling(width);
            for (var column = 0; column < columns; column++)
            {
                var from = Math.Max(0, startIndex + (int)(column * visibleCount / width));
                var to = Math.Min(waveLevels.Length, startIndex + (int)Math.Ceiling((column + 1) * visibleCount / width));
                if (from >= to) continue;
                short peak = 0;
                for (var i = from; i < to; i++)
                    if (waveLevels[i] > peak) peak = waveLevels[i];

                var x = column + 0.5f;
                var amplitude = Math.Min(height / 2f, peak / 32768f * height / 2f);
                if (amplitude < 0.1f) amplitude = 0.1f; // Avoid disappearing lines.

                canvas.DrawLine(
                    (float)x,
                    (float)(height / 2f - amplitude),
                    (float)x,
                    (float)(height / 2f + amplitude),
                    Paint);
            }

            Paint.IsAntialias = true;

            if (chart is null || Timings.IsEmpty)
            {
                canvas.Restore();
                return;
            }

            // Recompute BPM changes and beats from scratch each frame.
            var bpmChangeTimes = new List<double>(32);
            var bpmChangeValues = new List<float>(32);
            var lastBpm = -1f;
            foreach (var timing in Timings)
            {
                if (timing.Bpm != lastBpm)
                {
                    bpmChangeTimes.Add(timing.Time + offset);
                    bpmChangeValues.Add(timing.Bpm);
                    lastBpm = timing.Bpm;
                }
            }
            bpmChangeTimes.Add(trackInfo.Length);

            var strongBeats = new List<double>(64);
            var weakBeats = new List<double>(128);
            var timeBeats = bpmChangeTimes.Count > 0 ? bpmChangeTimes[0] : 0;
            var signatureNum = 4;
            var signatureDeno = 4;
            var currentBeat = 1;
            for (var i = 1; i < bpmChangeTimes.Count; i++)
            {
                while (timeBeats < bpmChangeTimes[i] - 0.05)
                {
                    for (var s = signatures.Count - 1; s >= 0; s--)
                    {
                        // timeBeats 是含 offset 的音频时间，拍号时间也得跟着偏
                        if (timeBeats > signatures[s].Time + offset - 0.05)
                        {
                            signatureNum = signatures[s].Numerator;
                            signatureDeno = signatures[s].Denominator;
                            break;
                        }
                    }

                    if (currentBeat > signatureNum) currentBeat = 1;
                    var timePerBeat = 60.0 / bpmChangeValues[i - 1] * 4 / signatureDeno;

                    if (currentBeat == 1)
                        strongBeats.Add(timeBeats);
                    else
                        weakBeats.Add(timeBeats);

                    currentBeat++;
                    timeBeats += timePerBeat;
                }
                timeBeats = bpmChangeTimes[i];
                currentBeat = 1;
            }

            Paint.Color = BpmLineColor;
            Paint.StrokeWidth = 1;

            var visibleStartTime = currentTime - deltatime;
            var visibleEndTime = currentTime + deltatime;
            var firstBpmIndex = Math.Max(0, LowerBound(bpmChangeTimes, visibleStartTime) - 1);
            for (var i = firstBpmIndex; i < bpmChangeValues.Count; i++)
            {
                var t = bpmChangeTimes[i];
                if (t > visibleEndTime) break;
                var x = (float)((t / step - virtualStartIndex) * linewidth);
                canvas.DrawText(bpmChangeValues[i].ToString(), x + 3f, 10, SKTextAlign.Left, TextFont, Paint);
            }

            foreach (var beatTime in strongBeats)
            {
                if (beatTime < visibleStartTime) continue;
                if (beatTime > visibleEndTime) break;
                var x = (float)((beatTime / step - virtualStartIndex) * linewidth);
                canvas.DrawLine(x, 0, x, (float)height, Paint);
            }

            foreach (var beatTime in weakBeats)
            {
                if (beatTime < visibleStartTime) continue;
                if (beatTime > visibleEndTime) break;
                var x = (float)((beatTime / step - virtualStartIndex) * linewidth);
                canvas.DrawLine(x, 0, x, 10, Paint);
            }

            // Caret line.
            Paint.Color = CaretColor;
            Paint.StrokeWidth = 2;
            canvas.DrawLine((float)width / 2, 15, (float)width / 2, (float)height - 15, Paint);

            Paint.Style = SKPaintStyle.Stroke;

            // Draw timing white lines + notes.
            var firstNoteIndex = LowerBound(Timings, visibleStartTime - offset - 10.0);
            for (var noteIndex = firstNoteIndex; noteIndex < Timings.Length; noteIndex++)
            {
                var timing = Timings[noteIndex];
                var t = timing.Time + offset;
                if (t > visibleEndTime) break;
                var notes = chart.Notes.Slice((int)timing.NotesFirst, (int)timing.NotesCount);

                Paint.Color = TimingTickColor;
                var xTick = (float)((t / step - virtualStartIndex) * linewidth);
                canvas.DrawLine(xTick, (float)height - 10, xTick, (float)height, Paint);

                var x = (float)((t / step - virtualStartIndex) * linewidth);
                var separate = (height - 30f) / 8f;

                foreach (var note in notes)
                {
                    if (note.CanBeFolded) continue;

                    var y = (float)(note.StartPos.GetPosNum() * separate + 10f);

                    if (note.IsHanabi)
                    {
                        var xDeltaHanabi = (float)(1f / step) * linewidth; // Hanabi is 1s due to frame analyze.
                        var rectF = new SKRect(x, 0, x + xDeltaHanabi, (float)height);
                        if (note.Type == SimaiNoteType.TOUCHHOLD)
                            rectF.Left += (float)(note.Duration / step) * linewidth;

                        canvas.Save();
                        canvas.Translate(rectF.Left, rectF.Top);
                        canvas.Scale(Math.Max(rectF.Width, 0.0001f), 1);
                        canvas.DrawRect(new SKRect(0, 0, 1, rectF.Height), HanabiPaint);
                        canvas.Restore();
                    }

                    switch (note.Type)
                    {
                        case SimaiNoteType.TAP:
                            Paint.Color = note.IsMine ? (note.IsBreak ? MineBreakColor : MineColor) :
                                          note.IsBreak ? BreakColor :
                                          note.IsEach ? EachColor :
                                          note.IsStar ? StarColor :
                                          TapColor;
                            if (note.IsStar)
                            {
                                Paint.StrokeWidth = 2;
                                var matrix = SKMatrix.CreateTranslation(x, y);
                                using var transformed = new SKPath();
                                StarPath.Transform(matrix, transformed);
                                canvas.DrawPath(transformed, Paint);
                            }
                            else
                            {
                                Paint.StrokeWidth = 2;
                                canvas.DrawOval(x, y, 3.5f, 3.5f, Paint);
                            }
                            break;

                        case SimaiNoteType.TOUCH:
                            Paint.StrokeWidth = 2;
                            Paint.Color = note.IsMine ? (note.IsBreak ? MineBreakColor : MineColor) :
                                          note.IsEach ? EachColor : TouchColor;
                            canvas.DrawRect(x - 2.5f, y - 2.5f, 7, 7, Paint);
                            break;

                        case SimaiNoteType.HOLD:
                            Paint.StrokeWidth = 3.5f;
                            Paint.Color = note.IsMine ? (note.IsBreak ? MineBreakColor : MineColor) :
                                          note.IsBreak ? BreakColor :
                                          note.IsEach ? EachColor :
                                          TapColor;
                            var xRight = (float)(x + (note.Duration / step) * linewidth);
                            if (float.IsInfinity(xRight)) xRight = ushort.MaxValue;
                            if (xRight - x < 1f) xRight = x + 5;
                            canvas.DrawLine(x, y, xRight, y, Paint);
                            break;

                        case SimaiNoteType.TOUCHHOLD:
                            Paint.StrokeWidth = 3.5f;
                            var xDelta = (float)(note.Duration / step) * linewidth / 4f;
                            if (float.IsInfinity(xDelta)) xDelta = ushort.MaxValue;
                            if (xDelta < 1f) xDelta = 1;
                            var touchHoldColors = note.IsMine ? TouchHoldMineColors : TouchHoldNormalColors;
                            for (var j = 0; j < 4; j++)
                            {
                                Paint.Color = touchHoldColors[j];
                                canvas.DrawLine(x, y, x + xDelta * (4 - j), y, Paint);
                            }
                            break;

                        case SimaiNoteType.SLIDE:
                            Paint.StrokeWidth = 3.5f;
                            Paint.Color = note.IsMine ? MineSlideColor :
                                          note.IsBreak ? BreakColor :
                                          note.IsEach ? EachColor :
                                          SlideColor;
                            Paint.PathEffect = DashEffect;
                            var xSlide = (float)((timing.Time + note.SlideShootDelay + offset) / step - virtualStartIndex) * linewidth;
                            var xSlideRight = (float)(note.Duration / step) * linewidth + xSlide;
                            if (float.IsInfinity(xSlideRight)) xSlideRight = ushort.MaxValue;
                            if (float.IsInfinity(xSlide)) xSlide = ushort.MaxValue;
                            canvas.DrawLine(xSlide, y, xSlideRight, y, Paint);
                            Paint.PathEffect = null;
                            break;
                    }
                }
            }

            // Ghost cursor.
            if (caretTime - currentTime <= deltatime)
            {
                Paint.Color = GhostCursorColor;
                Paint.Style = SKPaintStyle.Fill;
                var x2 = (float)(caretTime / step - virtualStartIndex) * linewidth;
                canvas.Save();
                canvas.Translate(x2, 0);
                canvas.DrawPath(CursorPath, Paint);
                canvas.Restore();
            }

            canvas.Restore();
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        _dragStartX = e.GetPosition(this).X;
        _dragStartTime = Time;
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        if (e.Properties.IsLeftButtonPressed && TrackInfo is not null)
        {
            var deltaX = e.GetPosition(this).X - _dragStartX;
            var visibleTimeRange = ZoomLevel * 2.0;
            var dragScale = visibleTimeRange / Bounds.Width;
            var time = _dragStartTime - deltaX * dragScale;
            Seek?.Execute(ClampAndSnap(time));
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            var zoom = ZoomLevel + -0.3f * (float)e.Delta.Y * ZoomLevel;
            ZoomLevel = Math.Clamp(zoom, 0.45f, (float)(TrackInfo?.Length ?? 300.0));
        }
        else
        {
            if (SnapBeat && e.Delta.Y != 0 && TryGetBeatGrid(Time, out var origin, out var duration))
            {
                // From an already-snapped position, fractional wheel deltas must still cross a beat.
                var beatIndex = Math.Round((Time - origin) / duration);
                var steps = Math.Max(1, Math.Round(Math.Abs(e.Delta.Y), MidpointRounding.AwayFromZero));
                Seek?.Execute(ClampAndSnap(origin +
                    (beatIndex - Math.Sign(e.Delta.Y) * steps) * duration));
            }
            else
                Seek?.Execute(ClampAndSnap(Time - e.Delta.Y));
        }
    }

    private double ClampAndSnap(double time)
    {
        var length = TrackInfo?.Length ?? 0;
        time = Math.Clamp(time, 0, length);
        if (SnapBeat && TryGetBeatGrid(time, out var origin, out var duration))
            time = Math.Clamp(origin + Math.Round((time - origin) / duration) * duration, 0, length);
        return time;
    }

    protected virtual bool TryGetBeatGrid(double time, out double origin, out double duration)
    {
        origin = duration = 0;
        if (Chart is null || Chart.IsDisposed || Chart.Timings.IsEmpty) return false;

        var bpm = 0f;
        foreach (var timing in Chart.Timings)
        {
            if (timing.Time + Offset > time && bpm > 0) break;
            if (timing.Bpm > 0 && timing.Bpm != bpm)
            {
                bpm = timing.Bpm;
                origin = timing.Time + Offset;
            }
        }
        if (bpm <= 0) return false;

        var denominator = 4;
        if (Signatures is { } signatures)
            foreach (var signature in signatures)
            {
                if (signature.Time + Offset > time) break;
                if (signature.Denominator > 0) denominator = signature.Denominator;
            }
        duration = 60.0 / bpm * 4 / denominator;
        return double.IsFinite(duration) && duration > 0;
    }
}
