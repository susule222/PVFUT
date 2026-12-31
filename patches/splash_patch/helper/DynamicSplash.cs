using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace PvfCode
{
    public sealed class DynamicSplashBgCanvas : FrameworkElement
    {
        private const int WaveCols = 30;
        private const int WaveRows = 14;
        private const int StarCount = 32;
        private const int PaletteSize = 18;

        private readonly Stopwatch _watch;
        private readonly Brush _bgBrush;
        private readonly Brush _auroraPurpleBrush;
        private readonly Brush _auroraPinkBrush;
        private readonly Brush _auroraCyanBrush;
        private readonly Brush _coreGlowBrush;
        private readonly Pen _gridPen;
        private readonly Pen _ringOuterPen;
        private readonly Pen _ringInnerPen;
        private readonly Pen _ringSweepPen;
        private readonly Brush _sheenBrush;
        private readonly Brush _trackBrush;
        private readonly Brush _cometBrush;
        private readonly Brush _cometHeadBrush;
        private readonly Pen _borderPen;
        private readonly Brush[] _waveDotBrushes;
        private readonly Brush[] _waveHaloBrushes;
        private readonly Pen[] _waveLinePens;
        private readonly Brush[] _starBrushes;

        private readonly double[] _starX;
        private readonly double[] _starY;
        private readonly double[] _starSpeed;
        private readonly double[] _starSize;
        private readonly double[] _starPhase;

        private readonly double[] _prevX;
        private readonly double[] _prevY;

        private bool _hooked;
        private bool _disposed;
        private double _lastTime;

        public DynamicSplashBgCanvas()
        {
            _watch = Stopwatch.StartNew();
            _prevX = new double[WaveCols];
            _prevY = new double[WaveCols];

            // Deep purple night gradient echoing original aesthetic
            LinearGradientBrush bg = new LinearGradientBrush();
            bg.StartPoint = new Point(0.0, 0.0);
            bg.EndPoint = new Point(1.0, 1.0);
            bg.GradientStops.Add(new GradientStop(Color.FromRgb(16, 7, 31), 0.0));
            bg.GradientStops.Add(new GradientStop(Color.FromRgb(30, 15, 58), 0.52));
            bg.GradientStops.Add(new GradientStop(Color.FromRgb(15, 20, 44), 1.0));
            bg.Freeze();
            _bgBrush = bg;

            _auroraPurpleBrush = CreateGlowBrush(Color.FromArgb(145, 168, 85, 247), Color.FromArgb(48, 126, 34, 206), Color.FromArgb(0, 126, 34, 206));
            _auroraPinkBrush = CreateGlowBrush(Color.FromArgb(115, 236, 72, 153), Color.FromArgb(32, 190, 24, 93), Color.FromArgb(0, 190, 24, 93));
            _auroraCyanBrush = CreateGlowBrush(Color.FromArgb(105, 56, 189, 248), Color.FromArgb(26, 14, 165, 233), Color.FromArgb(0, 14, 165, 233));
            _coreGlowBrush = CreateGlowBrush(Color.FromArgb(150, 192, 132, 252), Color.FromArgb(48, 56, 189, 248), Color.FromArgb(0, 56, 189, 248));

            _gridPen = CreateFrozenPen(Color.FromArgb(14, 216, 180, 254), 1.0, null);

            DoubleCollection outerDash = new DoubleCollection();
            outerDash.Add(6.0);
            outerDash.Add(4.0);
            outerDash.Add(2.0);
            outerDash.Add(4.0);
            _ringOuterPen = CreateFrozenPen(Color.FromArgb(105, 216, 180, 254), 1.2, outerDash);

            DoubleCollection innerDash = new DoubleCollection();
            innerDash.Add(2.5);
            innerDash.Add(4.0);
            _ringInnerPen = CreateFrozenPen(Color.FromArgb(115, 56, 189, 248), 1.1, innerDash);
            _ringSweepPen = CreateFrozenPen(Color.FromArgb(150, 244, 114, 182), 1.3, null);

            LinearGradientBrush sheen = new LinearGradientBrush();
            sheen.StartPoint = new Point(0.0, 0.0);
            sheen.EndPoint = new Point(1.0, 0.0);
            sheen.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.0));
            sheen.GradientStops.Add(new GradientStop(Color.FromArgb(24, 233, 213, 255), 0.5));
            sheen.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0));
            sheen.Freeze();
            _sheenBrush = sheen;

            SolidColorBrush tb = new SolidColorBrush(Color.FromArgb(110, 15, 10, 32));
            tb.Freeze();
            _trackBrush = tb;

            LinearGradientBrush comet = new LinearGradientBrush();
            comet.StartPoint = new Point(0.0, 0.5);
            comet.EndPoint = new Point(1.0, 0.5);
            comet.GradientStops.Add(new GradientStop(Color.FromArgb(0, 168, 85, 247), 0.0));
            comet.GradientStops.Add(new GradientStop(Color.FromArgb(215, 192, 132, 252), 0.45));
            comet.GradientStops.Add(new GradientStop(Color.FromArgb(240, 244, 114, 182), 0.78));
            comet.GradientStops.Add(new GradientStop(Color.FromArgb(255, 56, 189, 248), 1.0));
            comet.Freeze();
            _cometBrush = comet;

            RadialGradientBrush head = new RadialGradientBrush();
            head.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0.0));
            head.GradientStops.Add(new GradientStop(Color.FromArgb(170, 125, 211, 252), 0.45));
            head.GradientStops.Add(new GradientStop(Color.FromArgb(0, 125, 211, 252), 1.0));
            head.Freeze();
            _cometHeadBrush = head;

            LinearGradientBrush borderBrush = new LinearGradientBrush();
            borderBrush.StartPoint = new Point(0.0, 0.0);
            borderBrush.EndPoint = new Point(1.0, 1.0);
            borderBrush.GradientStops.Add(new GradientStop(Color.FromArgb(120, 192, 132, 252), 0.0));
            borderBrush.GradientStops.Add(new GradientStop(Color.FromArgb(90, 244, 114, 182), 0.5));
            borderBrush.GradientStops.Add(new GradientStop(Color.FromArgb(120, 56, 189, 248), 1.0));
            borderBrush.Freeze();
            Pen bp = new Pen(borderBrush, 1.0);
            bp.Freeze();
            _borderPen = bp;

            // Wave dot palette: Violet -> Neon Pink -> Electric Cyan
            _waveDotBrushes = new Brush[PaletteSize];
            _waveHaloBrushes = new Brush[PaletteSize];
            _waveLinePens = new Pen[PaletteSize];
            for (int i = 0; i < PaletteSize; i++)
            {
                double t = (double)i / (double)(PaletteSize - 1);
                Color c = SampleWaveGradient(t);
                SolidColorBrush db = new SolidColorBrush(c);
                db.Freeze();
                _waveDotBrushes[i] = db;

                SolidColorBrush hb = new SolidColorBrush(Color.FromArgb(42, c.R, c.G, c.B));
                hb.Freeze();
                _waveHaloBrushes[i] = hb;

                _waveLinePens[i] = CreateFrozenPen(Color.FromArgb(46, c.R, c.G, c.B), 0.85, null);
            }

            // Star palette
            _starBrushes = new Brush[4];
            Color[] starColors = new Color[]
            {
                Color.FromArgb(220, 233, 213, 255),
                Color.FromArgb(215, 249, 168, 212),
                Color.FromArgb(215, 186, 230, 253),
                Color.FromArgb(205, 255, 255, 255)
            };
            for (int i = 0; i < 4; i++)
            {
                SolidColorBrush sb = new SolidColorBrush(starColors[i]);
                sb.Freeze();
                _starBrushes[i] = sb;
            }

            _starX = new double[StarCount];
            _starY = new double[StarCount];
            _starSpeed = new double[StarCount];
            _starSize = new double[StarCount];
            _starPhase = new double[StarCount];
            Random rng = new Random(202701);
            for (int i = 0; i < StarCount; i++)
            {
                _starX[i] = rng.NextDouble();
                _starY[i] = rng.NextDouble();
                _starSpeed[i] = 0.024 + rng.NextDouble() * 0.055;
                _starSize[i] = 0.9 + rng.NextDouble() * 2.0;
                _starPhase[i] = rng.NextDouble() * Math.PI * 2.0;
            }

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            IsHitTestVisible = false;
            SnapsToDevicePixels = false;
        }

        private static Brush CreateGlowBrush(Color c0, Color c1, Color c2)
        {
            RadialGradientBrush r = new RadialGradientBrush();
            r.GradientStops.Add(new GradientStop(c0, 0.0));
            r.GradientStops.Add(new GradientStop(c1, 0.45));
            r.GradientStops.Add(new GradientStop(c2, 1.0));
            r.Freeze();
            return r;
        }

        private static Pen CreateFrozenPen(Color color, double thickness, DoubleCollection dashes)
        {
            SolidColorBrush b = new SolidColorBrush(color);
            b.Freeze();
            Pen p = new Pen(b, thickness);
            if (dashes != null)
            {
                DashStyle ds = new DashStyle(dashes, 0.0);
                ds.Freeze();
                p.DashStyle = ds;
            }
            p.Freeze();
            return p;
        }

        private static Color SampleWaveGradient(double t)
        {
            // Violet (192,132,252) -> Neon Pink (244,114,182) -> Cyan (103,232,249)
            if (t < 0.5)
            {
                return LerpColor(Color.FromRgb(192, 132, 252), Color.FromRgb(244, 114, 182), t * 2.0);
            }
            return LerpColor(Color.FromRgb(244, 114, 182), Color.FromRgb(103, 232, 249), (t - 0.5) * 2.0);
        }

        private static Color LerpColor(Color a, Color b, double u)
        {
            byte r = (byte)(a.R + (b.R - a.R) * u);
            byte g = (byte)(a.G + (b.G - a.G) * u);
            byte bl = (byte)(a.B + (b.B - a.B) * u);
            return Color.FromRgb(r, g, bl);
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (!_hooked && !_disposed)
            {
                CompositionTarget.Rendering += OnFrame;
                _hooked = true;
                InvalidateVisual();
            }
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            Detach();
        }

        public void OnWindowClosed(object sender, EventArgs e)
        {
            _disposed = true;
            Detach();
        }

        private void Detach()
        {
            if (_hooked)
            {
                try
                {
                    CompositionTarget.Rendering -= OnFrame;
                }
                catch (Exception)
                {
                }
                _hooked = false;
            }
        }

        private void OnFrame(object sender, EventArgs e)
        {
            if (_disposed)
            {
                return;
            }
            try
            {
                double t = _watch.Elapsed.TotalSeconds;
                if (t - _lastTime < 0.014)
                {
                    return;
                }
                _lastTime = t;
                InvalidateVisual();
            }
            catch (Exception)
            {
            }
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth > 1.0 ? ActualWidth : 600.0;
            double h = ActualHeight > 1.0 ? ActualHeight : 400.0;
            RenderAt(dc, w, h, _watch.Elapsed.TotalSeconds);
        }

        public void RenderAt(DrawingContext dc, double w, double h, double t)
        {
            try
            {
                // 1. Deep purple space background
                dc.DrawRectangle(_bgBrush, null, new Rect(0.0, 0.0, w, h));

                // 2. Orbiting aurora glows
                double p1x = w * (0.28 + 0.16 * Math.Cos(t * 0.45));
                double p1y = h * (0.34 + 0.12 * Math.Sin(t * 0.38));
                dc.DrawEllipse(_auroraPurpleBrush, null, new Point(p1x, p1y), 255.0, 185.0);

                double p2x = w * (0.76 + 0.12 * Math.Sin(t * 0.40));
                double p2y = h * (0.62 + 0.14 * Math.Cos(t * 0.34));
                dc.DrawEllipse(_auroraPinkBrush, null, new Point(p2x, p2y), 220.0, 155.0);

                double p3x = w * (0.82 + 0.08 * Math.Cos(t * 0.32 + 1.1));
                double p3y = h * (0.24 + 0.08 * Math.Sin(t * 0.29));
                dc.DrawEllipse(_auroraCyanBrush, null, new Point(p3x, p3y), 195.0, 135.0);

                // 3. Subtle cyber grid
                for (double gx = 0.0; gx < w; gx += 40.0)
                {
                    dc.DrawLine(_gridPen, new Point(gx, 0.0), new Point(gx, h));
                }
                for (double gy = 0.0; gy < h; gy += 40.0)
                {
                    dc.DrawLine(_gridPen, new Point(0.0, gy), new Point(w, gy));
                }

                // 4. Right-side holographic counter-rotating rings
                double cx = w * 0.80;
                double cy = h * 0.26;
                double pulse = 1.0 + 0.07 * Math.Sin(t * 3.1);
                dc.DrawEllipse(_coreGlowBrush, null, new Point(cx, cy), 42.0 * pulse, 42.0 * pulse);

                dc.PushTransform(new RotateTransform(t * 26.0, cx, cy));
                dc.DrawEllipse(null, _ringOuterPen, new Point(cx, cy), 68.0, 68.0);
                dc.DrawLine(_ringSweepPen, new Point(cx, cy), new Point(cx + 64.0, cy));
                dc.Pop();

                dc.PushTransform(new RotateTransform(-t * 40.0, cx, cy));
                dc.DrawEllipse(null, _ringInnerPen, new Point(cx, cy), 46.0, 46.0);
                dc.Pop();

                // 5. 3D perspective neon particle wave ribbon (sweeping upward on the right, echoing original)
                for (int r = 0; r < WaveRows; r++)
                {
                    double depth = (double)r / (double)(WaveRows - 1);
                    double alpha = 0.22 + 0.76 * depth;
                    double dotBase = 1.05 + 2.15 * depth;

                    dc.PushOpacity(alpha);
                    for (int c = 0; c < WaveCols; c++)
                    {
                        double u = (double)c / (double)(WaveCols - 1); // 0=left, 1=right
                        double nx = u - 0.5;
                        double x = w * 0.5 + nx * (w * (0.94 + 0.28 * depth));

                        // Upward sweep on the right side like original dot ribbon
                        double lift = Math.Pow(u, 2.6) * (165.0 * (1.0 - depth * 0.55));
                        double w1 = Math.Sin(nx * 7.8 + t * 2.0 + depth * 4.2);
                        double w2 = Math.Cos(nx * 4.4 - t * 1.4 + depth * 2.6);
                        double baseLine = h * 0.43 + depth * (h * 0.58) - lift;
                        double y = baseLine + (w1 * 21.0 + w2 * 11.0) * (0.45 + 0.58 * depth);

                        double ct = u * 0.75 + depth * 0.25 + 0.14 * Math.Sin(t * 0.9);
                        if (ct < 0.0) ct = 0.0;
                        if (ct > 1.0) ct = 1.0;
                        int pIdx = (int)(ct * (PaletteSize - 1));

                        if (c > 0)
                        {
                            dc.DrawLine(_waveLinePens[pIdx], new Point(_prevX[c - 1], _prevY[c - 1]), new Point(x, y));
                        }
                        _prevX[c] = x;
                        _prevY[c] = y;

                        double radius = dotBase * (0.85 + 0.28 * (w1 * 0.5 + 0.5));
                        if (depth > 0.55)
                        {
                            dc.DrawEllipse(_waveHaloBrushes[pIdx], null, new Point(x, y), radius * 2.1, radius * 2.1);
                        }
                        dc.DrawEllipse(_waveDotBrushes[pIdx], null, new Point(x, y), radius, radius);
                    }
                    dc.Pop();
                }

                // 6. Floating sparkle stars
                for (int i = 0; i < StarCount; i++)
                {
                    double sy = ((_starY[i] - t * _starSpeed[i]) % 1.0 + 1.0) % 1.0;
                    double sx = _starX[i] + 0.012 * Math.Sin(t * 1.15 + _starPhase[i]);
                    double op = 0.30 + 0.70 * (0.5 + 0.5 * Math.Sin(t * 2.8 + _starPhase[i]));
                    dc.PushOpacity(op);
                    dc.DrawEllipse(_starBrushes[i & 3], null, new Point(sx * w, sy * h), _starSize[i], _starSize[i]);
                    dc.Pop();
                }

                // 7. Diagonal glass sheen sweep
                double sweep = (t * 0.44) % 1.5;
                if (sweep < 1.0)
                {
                    double sx = -160.0 + sweep * (w + 320.0);
                    dc.PushTransform(new SkewTransform(-22.0, 0.0, sx, 0.0));
                    dc.DrawRectangle(_sheenBrush, null, new Rect(sx, -20.0, 110.0, h + 40.0));
                    dc.Pop();
                }

                // 8. Bottom glowing comet loading bar
                double barX = 0.0;
                double barY = h - 4.0;
                double barW = w;
                double barH = 4.0;
                dc.DrawRectangle(_trackBrush, null, new Rect(barX, barY, barW, barH));

                double prog = (t * 0.62) % 1.0;
                double cometW = barW * 0.36;
                double cometX = barX - cometW * 0.35 + prog * (barW + cometW * 0.35);
                dc.PushClip(new RectangleGeometry(new Rect(0.0, h - 10.0, w, 12.0)));
                dc.DrawRoundedRectangle(_cometBrush, null, new Rect(cometX, barY, cometW, barH), 2.0, 2.0);
                dc.DrawEllipse(_cometHeadBrush, null, new Point(cometX + cometW - 2.0, barY + barH * 0.5), 14.0, 6.0);
                dc.Pop();

                // 9. Subtle neon outer border
                dc.DrawRectangle(null, _borderPen, new Rect(0.5, 0.5, w - 1.0, h - 1.0));
            }
            catch (Exception)
            {
            }
        }
    }

    public static class DynamicSplashBgInstaller
    {
        public static void Attach(Window win)
        {
            if (win == null)
            {
                return;
            }
            try
            {
                Grid root = win.Content as Grid;
                if (root == null)
                {
                    return;
                }

                DynamicSplashBgCanvas canvas = new DynamicSplashBgCanvas();
                canvas.HorizontalAlignment = HorizontalAlignment.Stretch;
                canvas.VerticalAlignment = VerticalAlignment.Stretch;
                canvas.Width = 600.0;
                canvas.Height = 400.0;

                // Hide original static DXImage background(s)
                for (int i = root.Children.Count - 1; i >= 0; i--)
                {
                    UIElement child = root.Children[i];
                    if (child is FrameworkElement fe && !(child is StackPanel) && !(child is TextBlock))
                    {
                        child.Visibility = Visibility.Collapsed;
                    }
                    else if (child is StackPanel sp)
                    {
                        sp.Effect = new DropShadowEffect
                        {
                            Color = Color.FromRgb(10, 4, 24),
                            BlurRadius = 10.0,
                            ShadowDepth = 1.5,
                            Opacity = 0.85
                        };
                    }
                }

                root.Children.Insert(0, canvas);
                win.Closed += canvas.OnWindowClosed;
            }
            catch (Exception)
            {
            }
        }
    }
}
