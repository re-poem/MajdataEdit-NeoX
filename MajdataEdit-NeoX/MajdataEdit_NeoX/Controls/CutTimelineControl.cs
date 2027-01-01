using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using System;
using System.Collections.Generic;

namespace MajdataEdit_NeoX.Controls;

internal sealed class CutTimelineControl : SimaiVisualizerControl
{
    public static readonly StyledProperty<double> OriginProperty =
        AvaloniaProperty.Register<CutTimelineControl, double>(nameof(Origin));
    public static readonly StyledProperty<double> BeatDurationProperty =
        AvaloniaProperty.Register<CutTimelineControl, double>(nameof(BeatDuration));
    public static readonly StyledProperty<int> BeatsPerBarProperty =
        AvaloniaProperty.Register<CutTimelineControl, int>(nameof(BeatsPerBar));
    public static readonly StyledProperty<IReadOnlyList<(double Time, string Name)>> MarkersProperty =
        AvaloniaProperty.Register<CutTimelineControl, IReadOnlyList<(double Time, string Name)>>(nameof(Markers), []);

    public double Origin { get => GetValue(OriginProperty); set => SetValue(OriginProperty, value); }
    public double BeatDuration { get => GetValue(BeatDurationProperty); set => SetValue(BeatDurationProperty, value); }
    public int BeatsPerBar { get => GetValue(BeatsPerBarProperty); set => SetValue(BeatsPerBarProperty, value); }
    public IReadOnlyList<(double Time, string Name)> Markers { get => GetValue(MarkersProperty); set => SetValue(MarkersProperty, value); }

    static CutTimelineControl()
    {
        AffectsRender<CutTimelineControl>(OriginProperty, BeatDurationProperty, BeatsPerBarProperty, MarkersProperty);
    }

    protected override bool TryGetBeatGrid(double time, out double origin, out double duration)
    {
        origin = Origin;
        duration = BeatDuration;
        return double.IsFinite(duration) && duration > 0;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (TrackInfo is { Length: > 0 } && ZoomLevel > 0 && Bounds.Width > 0)
            context.Custom(new CutDrawOp(new Rect(Bounds.Size), Time, ZoomLevel,
                TrackInfo.Length, Origin, BeatDuration, BeatsPerBar, Markers));
    }

    private sealed class CutDrawOp(Rect bounds, double time, double zoom, double duration,
        double origin, double beatDuration, int beatsPerBar,
        IReadOnlyList<(double Time, string Name)> markers) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public void Dispose() { }
        public bool HitTest(Point p) => bounds.Contains(p);
        public bool Equals(ICustomDrawOperation? other) => false;

        public void Render(ImmediateDrawingContext context)
        {
            var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (feature is null) return;
            using var lease = feature.Lease();
            var canvas = lease.SkCanvas;
            using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
            using var font = new SKFont(SKTypeface.Default, 12);
            var left = time - zoom;
            var right = time + zoom;
            var width = (float)bounds.Width;
            var height = (float)bounds.Height;
            float X(double value) => (float)((value - left) / (2 * zoom) * width);

            canvas.Save();
            if (beatDuration > 0 && beatsPerBar > 0)
            {
                var first = Math.Max(0, (long)Math.Ceiling((left - origin) / beatDuration));
                var last = Math.Min((long)Math.Floor((right - origin) / beatDuration),
                    (long)Math.Floor((duration - origin) / beatDuration));
                paint.Color = SKColors.Yellow;
                for (var beat = first; beat <= last; beat++)
                {
                    var x = X(origin + beat * beatDuration);
                    canvas.DrawLine(x, 0, x, beat % beatsPerBar == 0 ? height : 12, paint);
                }
            }
            paint.Color = new SKColor(200, 0, 0, 200);
            paint.StrokeWidth = 2;
            canvas.DrawLine(width / 2, 0, width / 2, height, paint);
            paint.Color = SKColors.Orange;
            paint.StrokeWidth = 1;
            foreach (var (markerTime, name) in markers)
            {
                if (markerTime < left || markerTime > right) continue;
                var x = X(markerTime);
                canvas.DrawLine(x, 0, x, height, paint);
                paint.Style = SKPaintStyle.Fill;
                canvas.DrawText(name, x + 3, 14, SKTextAlign.Left, font, paint);
                paint.Style = SKPaintStyle.Stroke;
            }
            canvas.Restore();
        }
    }
}
