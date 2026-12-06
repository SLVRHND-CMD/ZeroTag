using System.Windows;
using System.Windows.Media;

namespace ZeroTag.App.Controls;

/// <summary>
/// Lightweight circular radial progress indicator matching the crisp monochrome progress ring style.
/// </summary>
public sealed class CircularProgressRing : FrameworkElement
{
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress),
        typeof(double),
        typeof(CircularProgressRing),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness),
        typeof(double),
        typeof(CircularProgressRing),
        new FrameworkPropertyMetadata(2.2, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush),
        typeof(Brush),
        typeof(CircularProgressRing),
        new FrameworkPropertyMetadata(CreateFrozenBrush(0x32, 0x32, 0x36), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IndicatorBrushProperty = DependencyProperty.Register(
        nameof(IndicatorBrush),
        typeof(Brush),
        typeof(CircularProgressRing),
        new FrameworkPropertyMetadata(CreateFrozenBrush(0xF4, 0xF4, 0xF5), FrameworkPropertyMetadataOptions.AffectsRender));

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public Brush TrackBrush
    {
        get => (Brush)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public Brush IndicatorBrush
    {
        get => (Brush)GetValue(IndicatorBrushProperty);
        set => SetValue(IndicatorBrushProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 2)
        {
            return;
        }

        var thickness = Math.Max(1.0, StrokeThickness);
        var radius = (size - thickness) / 2.0;
        if (radius <= 0)
        {
            return;
        }

        var center = new Point(ActualWidth / 2.0, ActualHeight / 2.0);
        var trackPen = new Pen(TrackBrush, thickness);
        trackPen.Freeze();
        drawingContext.DrawEllipse(null, trackPen, center, radius, radius);

        var clamped = Math.Clamp(Progress, 0.0, 100.0);
        if (clamped <= 0.01)
        {
            return;
        }

        var indicatorPen = new Pen(IndicatorBrush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        indicatorPen.Freeze();

        if (clamped >= 99.9)
        {
            drawingContext.DrawEllipse(null, indicatorPen, center, radius, radius);
            return;
        }

        var startAngleRad = -Math.PI / 2.0;
        var sweepAngleRad = (clamped / 100.0) * 2.0 * Math.PI;
        var endAngleRad = startAngleRad + sweepAngleRad;

        var startPoint = new Point(
            center.X + radius * Math.Cos(startAngleRad),
            center.Y + radius * Math.Sin(startAngleRad));
        var endPoint = new Point(
            center.X + radius * Math.Cos(endAngleRad),
            center.Y + radius * Math.Sin(endAngleRad));

        var isLargeArc = clamped > 50.0;
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(startPoint, isFilled: false, isClosed: false);
            ctx.ArcTo(
                endPoint,
                new Size(radius, radius),
                rotationAngle: 0,
                isLargeArc: isLargeArc,
                SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: false);
        }
        geometry.Freeze();

        drawingContext.DrawGeometry(null, indicatorPen, geometry);
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
