using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NetPulse.Core.Models;
using NetPulse.Core.Utilities;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace NetPulse.App.Controls;

public sealed class SpeedChartControl : FrameworkElement
{
    public static readonly DependencyProperty SamplesProperty =
        DependencyProperty.Register(nameof(Samples), typeof(IReadOnlyList<SpeedSamplePoint>), typeof(SpeedChartControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UnitSystemProperty =
        DependencyProperty.Register(nameof(UnitSystem), typeof(UnitSystem), typeof(SpeedChartControl),
            new FrameworkPropertyMetadata(UnitSystem.Binary, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DownloadBrushProperty =
        DependencyProperty.Register(nameof(DownloadBrush), typeof(Brush), typeof(SpeedChartControl),
            new FrameworkPropertyMetadata(Brushes.DeepSkyBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UploadBrushProperty =
        DependencyProperty.Register(nameof(UploadBrush), typeof(Brush), typeof(SpeedChartControl),
            new FrameworkPropertyMetadata(Brushes.MediumPurple, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GridBrushProperty =
        DependencyProperty.Register(nameof(GridBrush), typeof(Brush), typeof(SpeedChartControl),
            new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LabelBrushProperty =
        DependencyProperty.Register(nameof(LabelBrush), typeof(Brush), typeof(SpeedChartControl),
            new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowAxesProperty =
        DependencyProperty.Register(nameof(ShowAxes), typeof(bool), typeof(SpeedChartControl),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<SpeedSamplePoint>? Samples
    {
        get => (IReadOnlyList<SpeedSamplePoint>?)GetValue(SamplesProperty);
        set => SetValue(SamplesProperty, value);
    }

    public UnitSystem UnitSystem
    {
        get => (UnitSystem)GetValue(UnitSystemProperty);
        set => SetValue(UnitSystemProperty, value);
    }

    public Brush DownloadBrush
    {
        get => (Brush)GetValue(DownloadBrushProperty);
        set => SetValue(DownloadBrushProperty, value);
    }

    public Brush UploadBrush
    {
        get => (Brush)GetValue(UploadBrushProperty);
        set => SetValue(UploadBrushProperty, value);
    }

    public Brush GridBrush
    {
        get => (Brush)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public Brush LabelBrush
    {
        get => (Brush)GetValue(LabelBrushProperty);
        set => SetValue(LabelBrushProperty, value);
    }

    public bool ShowAxes
    {
        get => (bool)GetValue(ShowAxesProperty);
        set => SetValue(ShowAxesProperty, value);
    }

    public void Refresh() => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 20 || h < 20) return;

        double leftPad = ShowAxes ? 58 : 4;
        double rightPad = 6;
        double topPad = 8;
        double bottomPad = ShowAxes ? 20 : 6;

        double plotW = Math.Max(10, w - leftPad - rightPad);
        double plotH = Math.Max(10, h - topPad - bottomPad);

        var samples = Samples;
        double maxVal = 1024; // minimum 1 KB/s scale
        if (samples is { Count: > 0 })
        {
            foreach (var s in samples)
            {
                if (s.DownloadBytesPerSec > maxVal) maxVal = s.DownloadBytesPerSec;
                if (s.UploadBytesPerSec > maxVal) maxVal = s.UploadBytesPerSec;
            }
            maxVal *= 1.15;
        }

        // Draw horizontal grid lines & Y-axis labels
        var gridPen = new Pen(GridBrush, 1);
        gridPen.Freeze();
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface(new FontFamily("Segoe UI Variable"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        int gridLines = ShowAxes ? 3 : 2;
        for (int i = 0; i <= gridLines; i++)
        {
            double frac = (double)i / gridLines;
            double y = topPad + plotH * (1.0 - frac);
            dc.DrawLine(gridPen, new Point(leftPad, y), new Point(leftPad + plotW, y));

            if (ShowAxes)
            {
                double val = maxVal * frac;
                var label = i == 0 ? "0" : SpeedFormatter.FormatSpeed(val, UnitSystem, compactUnit: false).FullText;
                var ft = new FormattedText(label, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, typeface, 10, LabelBrush, dpi);
                dc.DrawText(ft, new Point(Math.Max(0, leftPad - ft.Width - 6), y - ft.Height / 2));
            }
        }

        if (samples is null || samples.Count < 2)
        {
            if (ShowAxes)
            {
                var emptyText = new FormattedText("Collecting speed samples...", CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, typeface, 11, LabelBrush, dpi);
                dc.DrawText(emptyText, new Point(leftPad + (plotW - emptyText.Width) / 2, topPad + (plotH - emptyText.Height) / 2));
            }
            return;
        }

        // Draw Upload then Download so Download is crisp on top
        DrawSeries(dc, samples, s => s.UploadBytesPerSec, UploadBrush, leftPad, topPad, plotW, plotH, maxVal, strokeThickness: 1.5, fillAlpha: 28);
        DrawSeries(dc, samples, s => s.DownloadBytesPerSec, DownloadBrush, leftPad, topPad, plotW, plotH, maxVal, strokeThickness: 1.9, fillAlpha: 42);

        if (ShowAxes)
        {
            var startLbl = samples[0].Timestamp.ToString("HH:mm");
            var endLbl = samples[^1].Timestamp.ToString("HH:mm");
            var ftStart = new FormattedText(startLbl, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, typeface, 10, LabelBrush, dpi);
            var ftEnd = new FormattedText(endLbl, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, typeface, 10, LabelBrush, dpi);
            dc.DrawText(ftStart, new Point(leftPad, topPad + plotH + 4));
            dc.DrawText(ftEnd, new Point(leftPad + plotW - ftEnd.Width, topPad + plotH + 4));
        }
    }

    private static void DrawSeries(
        DrawingContext dc,
        IReadOnlyList<SpeedSamplePoint> samples,
        Func<SpeedSamplePoint, double> selector,
        Brush brush,
        double left,
        double top,
        double width,
        double height,
        double maxVal,
        double strokeThickness,
        byte fillAlpha)
    {
        var lineGeo = new StreamGeometry();
        var fillGeo = new StreamGeometry();

        using (var lineCtx = lineGeo.Open())
        using (var fillCtx = fillGeo.Open())
        {
            int count = samples.Count;
            for (int i = 0; i < count; i++)
            {
                double x = left + (width * i) / (count - 1);
                double val = Math.Clamp(selector(samples[i]), 0, maxVal);
                double y = top + height - (val / maxVal) * height;
                var pt = new Point(x, y);

                if (i == 0)
                {
                    lineCtx.BeginFigure(pt, isFilled: false, isClosed: false);
                    fillCtx.BeginFigure(new Point(x, top + height), isFilled: true, isClosed: true);
                    fillCtx.LineTo(pt, isStroked: false, isSmoothJoin: false);
                }
                else
                {
                    lineCtx.LineTo(pt, isStroked: true, isSmoothJoin: true);
                    fillCtx.LineTo(pt, isStroked: false, isSmoothJoin: true);
                }

                if (i == count - 1)
                {
                    fillCtx.LineTo(new Point(x, top + height), isStroked: false, isSmoothJoin: false);
                }
            }
        }

        lineGeo.Freeze();
        fillGeo.Freeze();

        if (brush is SolidColorBrush scb)
        {
            var fillColor = Color.FromArgb(fillAlpha, scb.Color.R, scb.Color.G, scb.Color.B);
            var fillBrush = new SolidColorBrush(fillColor);
            fillBrush.Freeze();
            dc.DrawGeometry(fillBrush, null, fillGeo);
        }

        var pen = new Pen(brush, strokeThickness) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, lineGeo);
    }
}
