using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace PvfCode
{
    public sealed class DynamicSplashCanvas : FrameworkElement
    {
        private const int WaveCols = 24;
        private const int WaveRows = 14;
        private const int StarCount = 30;
        private const int PaletteSize = 16;

        private readonly Stopwatch _watch;
        private readonly Brush _bgBrush;
        private readonly Brush _auroraPurpleBrush;
        private readonly Brush _auroraCyanBrush;
        private readonly Brush _auroraGoldBrush;
        private readonly Pen _gridPen;
        private readonly Pen _ringOuterPen;
        private readonly Pen _ringInnerPen;
        private readonly Pen _ringCrossPen;
        private readonly Pen _borderPen;
        private readonly Pen _cornerCyanPen;
        private readonly Pen _cornerGoldPen;
        private readonly Brush _trackBrush;
        private readonly Pen _trackBorderPen;
        private readonly Brush _cometBrush;
        private readonly Brush _cometHeadBrush;
        private readonly Brush _sheenBrush;
        private readonly Brush _radarBrush;
        private readonly Brush _coreGlowBrush;
        private readonly Brush[] _waveDotBrushes;
        private readonly Pen[] _waveLinePens;
        private readonly Brush[] _starBrushes;

        private readonly double[] _starX;
        private readonly double[] _starY;
        private readonly double[] _starSpeed;
        private readonly double[] _starSize;
        private readonly double[] _starPhase;

        private readonly string[] _statusMessages;
        private readonly double[] _prevX;
        private readonly double[] _prevY;

        private bool _hooked;
        private bool _disposed;
        private int _lastStatusIndex;
        private double _lastTime;

        private TextBlock _statusText;
        private LinearGradientBrush _titleBrush;
        private Ellipse _liveDot;

        public DynamicSplashCanvas()
        {
            _watch = Stopwatch.StartNew();
            _lastStatusIndex = -1;
            _prevX = new double[WaveCols];
            _prevY = new double[WaveCols];

            _statusMessages = new string[]
            {
                "正在初始化 PVFut_2027 核心引擎...",
                "正在加载 WPF 主题与语法高亮规则...",
                "正在准备本地 HTTP API 与模型索引服务...",
                "正在启动可视化工作台..."
            };

            // Deep space background gradient
            LinearGradientBrush bg = new LinearGradientBrush();
            bg.StartPoint = new Point(0.0, 0.0);
            bg.EndPoint = new Point(1.0, 1.0);
            bg.GradientStops.Add(new GradientStop(Color.FromRgb(7, 10, 22), 0.0));
            bg.GradientStops.Add(new GradientStop(Color.FromRgb(19, 13, 43), 0.52));
            bg.GradientStops.Add(new GradientStop(Color.FromRgb(9, 19, 38), 1.0));
            bg.Freeze();
            _bgBrush = bg;

            // Aurora radial glows
            _auroraPurpleBrush = CreateGlowBrush(Color.FromArgb(135, 139, 92, 246), Color.FromArgb(40, 124, 58, 237), Color.FromArgb(0, 124, 58, 237));
            _auroraCyanBrush = CreateGlowBrush(Color.FromArgb(120, 56, 189, 248), Color.FromArgb(30, 14, 165, 233), Color.FromArgb(0, 14, 165, 233));
            _auroraGoldBrush = CreateGlowBrush(Color.FromArgb(95, 245, 158, 11), Color.FromArgb(24, 217, 119, 6), Color.FromArgb(0, 217, 119, 6));
            _coreGlowBrush = CreateGlowBrush(Color.FromArgb(190, 56, 189, 248), Color.FromArgb(75, 139, 92, 246), Color.FromArgb(0, 139, 92, 246));

            // Radar sweep cone brush
            LinearGradientBrush radar = new LinearGradientBrush();
            radar.StartPoint = new Point(0.0, 0.5);
            radar.EndPoint = new Point(1.0, 0.5);
            radar.GradientStops.Add(new GradientStop(Color.FromArgb(0, 56, 189, 248), 0.0));
            radar.GradientStops.Add(new GradientStop(Color.FromArgb(120, 56, 189, 248), 0.8));
            radar.GradientStops.Add(new GradientStop(Color.FromArgb(200, 167, 243, 208), 1.0));
            radar.Freeze();
            _radarBrush = radar;

            // Subtle grid pen
            _gridPen = CreateFrozenPen(Color.FromArgb(16, 148, 163, 184), 1.0, null);

            // Tech rings
            DoubleCollection outerDash = new DoubleCollection();
            outerDash.Add(6.0);
            outerDash.Add(4.0);
            outerDash.Add(2.0);
            outerDash.Add(4.0);
            _ringOuterPen = CreateFrozenPen(Color.FromArgb(140, 56, 189, 248), 1.4, outerDash);

            DoubleCollection innerDash = new DoubleCollection();
            innerDash.Add(2.0);
            innerDash.Add(3.5);
            _ringInnerPen = CreateFrozenPen(Color.FromArgb(165, 192, 132, 252), 1.2, innerDash);

            _ringCrossPen = CreateFrozenPen(Color.FromArgb(65, 251, 191, 36), 1.0, null);

            // Frame border and corner brackets
            LinearGradientBrush borderBrush = new LinearGradientBrush();
            borderBrush.StartPoint = new Point(0.0, 0.0);
            borderBrush.EndPoint = new Point(1.0, 1.0);
            borderBrush.GradientStops.Add(new GradientStop(Color.FromArgb(150, 56, 189, 248), 0.0));
            borderBrush.GradientStops.Add(new GradientStop(Color.FromArgb(110, 139, 92, 246), 0.5));
            borderBrush.GradientStops.Add(new GradientStop(Color.FromArgb(150, 251, 191, 36), 1.0));
            borderBrush.Freeze();
            Pen bp = new Pen(borderBrush, 1.2);
            bp.Freeze();
            _borderPen = bp;

            _cornerCyanPen = CreateFrozenPen(Color.FromArgb(235, 56, 189, 248), 2.2, null);
            _cornerGoldPen = CreateFrozenPen(Color.FromArgb(235, 251, 191, 36), 2.2, null);

            // Diagonal glass sheen
            LinearGradientBrush sheen = new LinearGradientBrush();
            sheen.StartPoint = new Point(0.0, 0.0);
            sheen.EndPoint = new Point(1.0, 0.0);
            sheen.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.0));
            sheen.GradientStops.Add(new GradientStop(Color.FromArgb(26, 186, 230, 253), 0.5));
            sheen.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0));
            sheen.Freeze();
            _sheenBrush = sheen;

            // Progress bar track & comet
            SolidColorBrush tb = new SolidColorBrush(Color.FromArgb(140, 15, 23, 42));
            tb.Freeze();
            _trackBrush = tb;
            _trackBorderPen = CreateFrozenPen(Color.FromArgb(80, 148, 163, 184), 0.9, null);

            LinearGradientBrush comet = new LinearGradientBrush();
            comet.StartPoint = new Point(0.0, 0.5);
            comet.EndPoint = new Point(1.0, 0.5);
            comet.GradientStops.Add(new GradientStop(Color.FromArgb(0, 56, 189, 248), 0.0));
            comet.GradientStops.Add(new GradientStop(Color.FromArgb(220, 56, 189, 248), 0.45));
            comet.GradientStops.Add(new GradientStop(Color.FromArgb(245, 192, 132, 252), 0.78));
            comet.GradientStops.Add(new GradientStop(Color.FromArgb(255, 251, 191, 36), 1.0));
            comet.Freeze();
            _cometBrush = comet;

            RadialGradientBrush head = new RadialGradientBrush();
            head.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0.0));
            head.GradientStops.Add(new GradientStop(Color.FromArgb(180, 253, 224, 71), 0.45));
            head.GradientStops.Add(new GradientStop(Color.FromArgb(0, 253, 224, 71), 1.0));
            head.Freeze();
            _cometHeadBrush = head;

            // Wave dot palette: Cyan -> Purple -> Pink -> Gold
            _waveDotBrushes = new Brush[PaletteSize];
            _waveLinePens = new Pen[PaletteSize];
            for (int i = 0; i < PaletteSize; i++)
            {
                double t = (double)i / (double)(PaletteSize - 1);
                Color c = SampleNeonGradient(t);
                SolidColorBrush db = new SolidColorBrush(c);
                db.Freeze();
                _waveDotBrushes[i] = db;

                Color lc = Color.FromArgb(56, c.R, c.G, c.B);
                _waveLinePens[i] = CreateFrozenPen(lc, 0.9, null);
            }

            // Star palette
            _starBrushes = new Brush[4];
            Color[] starColors = new Color[]
            {
                Color.FromArgb(220, 186, 230, 253),
                Color.FromArgb(210, 216, 180, 254),
                Color.FromArgb(215, 254, 240, 138),
                Color.FromArgb(200, 248, 250, 252)
            };
            for (int i = 0; i < 4; i++)
            {
                SolidColorBrush sb = new SolidColorBrush(starColors[i]);
                sb.Freeze();
                _starBrushes[i] = sb;
            }

            // Deterministic floating star particles
            _starX = new double[StarCount];
            _starY = new double[StarCount];
            _starSpeed = new double[StarCount];
            _starSize = new double[StarCount];
            _starPhase = new double[StarCount];
            Random rng = new Random(2027);
            for (int i = 0; i < StarCount; i++)
            {
                _starX[i] = rng.NextDouble();
                _starY[i] = rng.NextDouble();
                _starSpeed[i] = 0.025 + rng.NextDouble() * 0.055;
                _starSize[i] = 1.0 + rng.NextDouble() * 2.1;
                _starPhase[i] = rng.NextDouble() * Math.PI * 2.0;
            }

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            IsHitTestVisible = false;
            SnapsToDevicePixels = false;
        }

        public void AttachHud(TextBlock statusText, LinearGradientBrush titleBrush, Ellipse liveDot)
        {
            _statusText = statusText;
            _titleBrush = titleBrush;
            _liveDot = liveDot;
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

        private static Color SampleNeonGradient(double t)
        {
            // Cyan (56,189,248) -> Purple (168,85,247) -> Pink (244,114,182) -> Gold (251,191,36)
            if (t < 0.35)
            {
                double u = t / 0.35;
                return LerpColor(Color.FromRgb(56, 189, 248), Color.FromRgb(168, 85, 247), u);
            }
            if (t < 0.72)
            {
                double u = (t - 0.35) / 0.37;
                return LerpColor(Color.FromRgb(168, 85, 247), Color.FromRgb(244, 114, 182), u);
            }
            double w = (t - 0.72) / 0.28;
            return LerpColor(Color.FromRgb(244, 114, 182), Color.FromRgb(251, 191, 36), w);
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
                // Cap update cadence gently if needed while keeping silky 60fps
                if (t - _lastTime < 0.014)
                {
                    return;
                }
                _lastTime = t;

                UpdateHud(t);
                InvalidateVisual();
            }
            catch (Exception)
            {
            }
        }

        private void UpdateHud(double t)
        {
            try
            {
                if (_titleBrush != null && !_titleBrush.IsFrozen)
                {
                    double shift = (t * 0.28) % 2.0;
                    _titleBrush.StartPoint = new Point(shift - 1.0, 0.2);
                    _titleBrush.EndPoint = new Point(shift, 0.8);
                }
                if (_liveDot != null)
                {
                    _liveDot.Opacity = 0.48 + 0.52 * (0.5 + 0.5 * Math.Sin(t * 4.2));
                }
                if (_statusText != null)
                {
                    int idx = ((int)(t / 1.45)) % _statusMessages.Length;
                    if (idx != _lastStatusIndex)
                    {
                        _lastStatusIndex = idx;
                        _statusText.Text = _statusMessages[idx];
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        protected override void OnRender(DrawingContext dc)
        {
            try
            {
                double w = ActualWidth > 1.0 ? ActualWidth : 640.0;
                double h = ActualHeight > 1.0 ? ActualHeight : 380.0;
                double t = _watch.Elapsed.TotalSeconds;

                // 1. Deep space gradient background
                dc.DrawRectangle(_bgBrush, null, new Rect(0.0, 0.0, w, h));

                // 2. Orbiting aurora glows
                double p1x = w * (0.24 + 0.14 * Math.Cos(t * 0.42));
                double p1y = h * (0.28 + 0.10 * Math.Sin(t * 0.36));
                dc.DrawEllipse(_auroraPurpleBrush, null, new Point(p1x, p1y), 250.0, 175.0);

                double p2x = w * (0.78 + 0.10 * Math.Sin(t * 0.38));
                double p2y = h * (0.36 + 0.12 * Math.Cos(t * 0.32));
                dc.DrawEllipse(_auroraCyanBrush, null, new Point(p2x, p2y), 230.0, 165.0);

                double p3x = w * (0.52 + 0.18 * Math.Cos(t * 0.25 + 1.2));
                double p3y = h * 0.88;
                dc.DrawEllipse(_auroraGoldBrush, null, new Point(p3x, p3y), 220.0, 110.0);

                // 3. Subtle cyber grid
                for (double gx = 0.0; gx < w; gx += 40.0)
                {
                    dc.DrawLine(_gridPen, new Point(gx, 0.0), new Point(gx, h));
                }
                for (double gy = 0.0; gy < h; gy += 40.0)
                {
                    dc.DrawLine(_gridPen, new Point(0.0, gy), new Point(w, gy));
                }

                // 4. Right-side holographic dual-ring core
                double cx = w * 0.80;
                double cy = h * 0.37;
                double pulse = 1.0 + 0.06 * Math.Sin(t * 3.0);
                dc.DrawEllipse(_coreGlowBrush, null, new Point(cx, cy), 46.0 * pulse, 46.0 * pulse);

                // Outer rotating ring
                dc.PushTransform(new RotateTransform(t * 28.0, cx, cy));
                dc.DrawEllipse(null, _ringOuterPen, new Point(cx, cy), 82.0, 82.0);
                // Radar sweep beam line
                dc.DrawLine(_radarBrush == null ? _ringCrossPen : _ringOuterPen, new Point(cx, cy), new Point(cx + 76.0, cy));
                dc.Pop();

                // Inner counter-rotating ring
                dc.PushTransform(new RotateTransform(-t * 42.0, cx, cy));
                dc.DrawEllipse(null, _ringInnerPen, new Point(cx, cy), 56.0, 56.0);
                dc.DrawLine(_ringCrossPen, new Point(cx - 20.0, cy), new Point(cx + 20.0, cy));
                dc.DrawLine(_ringCrossPen, new Point(cx, cy - 20.0), new Point(cx, cy + 20.0));
                dc.Pop();

                // 5. 3D perspective neon particle wave mesh
                double horizonY = h * 0.44;
                for (int r = 0; r < WaveRows; r++)
                {
                    double depth = (double)r / (double)(WaveRows - 1); // 0=far, 1=near
                    double z = 0.55 + depth * 2.15;
                    double alpha = 0.18 + 0.78 * depth;
                    double dotBase = 1.15 + 2.35 * depth;

                    dc.PushOpacity(alpha);
                    for (int c = 0; c < WaveCols; c++)
                    {
                        double nx = ((double)c / (double)(WaveCols - 1)) - 0.5;
                        double x = w * 0.5 + nx * (w * (0.62 + 0.62 * depth));
                        double wave1 = Math.Sin(nx * 7.5 + t * 1.9 + depth * 3.8);
                        double wave2 = Math.Cos(nx * 4.2 - t * 1.35 + depth * 2.9);
                        double y = horizonY + depth * (h * 0.49) + (wave1 * 18.0 + wave2 * 10.0) * (0.45 + 0.65 * depth);

                        double colorT = ((double)c / (double)(WaveCols - 1)) * 0.72 + depth * 0.28 + 0.12 * Math.Sin(t * 0.9);
                        if (colorT < 0.0) colorT = 0.0;
                        if (colorT > 1.0) colorT = 1.0;
                        int pIdx = (int)(colorT * (PaletteSize - 1));

                        if (c > 0)
                        {
                            dc.DrawLine(_waveLinePens[pIdx], new Point(_prevX[c - 1], _prevY[c - 1]), new Point(x, y));
                        }
                        _prevX[c] = x;
                        _prevY[c] = y;

                        double radius = dotBase * (0.85 + 0.25 * (wave1 * 0.5 + 0.5));
                        dc.DrawEllipse(_waveDotBrushes[pIdx], null, new Point(x, y), radius, radius);
                    }
                    dc.Pop();
                }

                // 6. Floating sparkle stars
                for (int i = 0; i < StarCount; i++)
                {
                    double sy = ((_starY[i] - t * _starSpeed[i]) % 1.0 + 1.0) % 1.0;
                    double sx = _starX[i] + 0.012 * Math.Sin(t * 1.1 + _starPhase[i]);
                    double op = 0.28 + 0.70 * (0.5 + 0.5 * Math.Sin(t * 2.7 + _starPhase[i]));
                    dc.PushOpacity(op);
                    dc.DrawEllipse(_starBrushes[i & 3], null, new Point(sx * w, sy * h), _starSize[i], _starSize[i]);
                    dc.Pop();
                }

                // 7. Diagonal glass sheen sweep every ~2.6s
                double sweep = (t * 0.42) % 1.45;
                if (sweep < 1.0)
                {
                    double sx = -180.0 + sweep * (w + 360.0);
                    dc.PushTransform(new SkewTransform(-22.0, 0.0, sx, 0.0));
                    dc.DrawRectangle(_sheenBrush, null, new Rect(sx, -20.0, 120.0, h + 40.0));
                    dc.Pop();
                }

                // 8. Bottom comet progress bar
                double barX = 32.0;
                double barY = h - 30.0;
                double barW = w - 64.0;
                double barH = 4.5;
                dc.DrawRoundedRectangle(_trackBrush, _trackBorderPen, new Rect(barX, barY, barW, barH), 2.5, 2.5);

                double prog = (t * 0.58) % 1.0;
                double cometW = barW * 0.34;
                double cometX = barX - cometW * 0.4 + prog * (barW + cometW * 0.4);
                dc.PushClip(new RectangleGeometry(new Rect(barX, barY - 6.0, barW, barH + 12.0)));
                dc.DrawRoundedRectangle(_cometBrush, null, new Rect(cometX, barY, cometW, barH), 2.5, 2.5);
                dc.DrawEllipse(_cometHeadBrush, null, new Point(cometX + cometW - 2.0, barY + barH * 0.5), 11.0, 6.5);
                dc.Pop();

                // 9. Outer neon border & corner tech brackets
                dc.DrawRectangle(null, _borderPen, new Rect(0.6, 0.6, w - 1.2, h - 1.2));
                double bl = 18.0;
                double m = 10.0;
                // Top-left
                dc.DrawLine(_cornerCyanPen, new Point(m, m), new Point(m + bl, m));
                dc.DrawLine(_cornerCyanPen, new Point(m, m), new Point(m, m + bl));
                // Top-right
                dc.DrawLine(_cornerGoldPen, new Point(w - m, m), new Point(w - m - bl, m));
                dc.DrawLine(_cornerGoldPen, new Point(w - m, m), new Point(w - m, m + bl));
                // Bottom-left
                dc.DrawLine(_cornerGoldPen, new Point(m, h - m), new Point(m + bl, h - m));
                dc.DrawLine(_cornerGoldPen, new Point(m, h - m), new Point(m, h - m - bl));
                // Bottom-right
                dc.DrawLine(_cornerCyanPen, new Point(w - m, h - m), new Point(w - m - bl, h - m));
                dc.DrawLine(_cornerCyanPen, new Point(w - m, h - m), new Point(w - m, h - m - bl));
            }
            catch (Exception)
            {
            }
        }
    }

    public static class DynamicSplashBuilder
    {
        public static void Build(Window win)
        {
            if (win == null)
            {
                return;
            }
            try
            {
                win.Width = 640.0;
                win.Height = 380.0;
                win.MinWidth = 640.0;
                win.MinHeight = 380.0;
                win.Background = new SolidColorBrush(Color.FromRgb(7, 10, 22));

                Grid root = new Grid();
                root.Width = 640.0;
                root.Height = 380.0;
                root.ClipToBounds = true;

                DynamicSplashCanvas canvas = new DynamicSplashCanvas();
                root.Children.Add(canvas);

                // Foreground layout grid
                Grid fg = new Grid();
                fg.Margin = new Thickness(32.0, 26.0, 32.0, 42.0);
                fg.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                fg.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.0, GridUnitType.Star) });
                fg.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                // Entrance fade + subtle upward slide
                TranslateTransform slide = new TranslateTransform(0.0, 14.0);
                fg.RenderTransform = slide;
                fg.Opacity = 0.0;

                // Row 0: Top status header
                DockPanel topRow = new DockPanel();
                topRow.LastChildFill = false;

                Border logoBox = new Border();
                logoBox.Width = 34.0;
                logoBox.Height = 34.0;
                logoBox.CornerRadius = new CornerRadius(9.0);
                LinearGradientBrush logoBg = new LinearGradientBrush();
                logoBg.StartPoint = new Point(0.0, 0.0);
                logoBg.EndPoint = new Point(1.0, 1.0);
                logoBg.GradientStops.Add(new GradientStop(Color.FromRgb(56, 189, 248), 0.0));
                logoBg.GradientStops.Add(new GradientStop(Color.FromRgb(124, 58, 237), 0.58));
                logoBg.GradientStops.Add(new GradientStop(Color.FromRgb(245, 158, 11), 1.0));
                logoBg.Freeze();
                logoBox.Background = logoBg;
                logoBox.Effect = new DropShadowEffect
                {
                    Color = Color.FromRgb(56, 189, 248),
                    BlurRadius = 14.0,
                    ShadowDepth = 0.0,
                    Opacity = 0.6
                };

                System.Windows.Shapes.Path logoIcon = new System.Windows.Shapes.Path();
                logoIcon.Data = Geometry.Parse("M12,3 L3,8 L12,13 L21,8 Z M3,12.5 L12,17.5 L21,12.5 M3,16.8 L12,21.8 L21,16.8");
                logoIcon.Stroke = Brushes.White;
                logoIcon.StrokeThickness = 1.9;
                logoIcon.StrokeStartLineCap = PenLineCap.Round;
                logoIcon.StrokeEndLineCap = PenLineCap.Round;
                logoIcon.StrokeLineJoin = PenLineJoin.Round;
                logoIcon.Width = 20.0;
                logoIcon.Height = 20.0;
                logoIcon.Stretch = Stretch.Uniform;
                logoBox.Child = logoIcon;
                DockPanel.SetDock(logoBox, Dock.Left);
                topRow.Children.Add(logoBox);

                StackPanel engineTag = new StackPanel();
                engineTag.Orientation = Orientation.Horizontal;
                engineTag.VerticalAlignment = VerticalAlignment.Center;
                engineTag.Margin = new Thickness(12.0, 0.0, 0.0, 0.0);

                Ellipse liveDot = new Ellipse();
                liveDot.Width = 7.0;
                liveDot.Height = 7.0;
                liveDot.Fill = new SolidColorBrush(Color.FromRgb(74, 222, 128));
                liveDot.VerticalAlignment = VerticalAlignment.Center;
                engineTag.Children.Add(liveDot);

                TextBlock engineText = new TextBlock();
                engineText.Text = "PVFUT ENGINE ACTIVE";
                engineText.Margin = new Thickness(7.0, 0.0, 0.0, 0.0);
                engineText.FontFamily = new FontFamily("Segoe UI, Microsoft YaHei");
                engineText.FontSize = 11.0;
                engineText.FontWeight = FontWeights.SemiBold;
                engineText.Foreground = new SolidColorBrush(Color.FromArgb(225, 186, 230, 253));
                engineTag.Children.Add(engineText);
                DockPanel.SetDock(engineTag, Dock.Left);
                topRow.Children.Add(engineTag);

                Border readyPill = new Border();
                readyPill.CornerRadius = new CornerRadius(999.0);
                readyPill.Padding = new Thickness(10.0, 3.0, 10.0, 3.0);
                readyPill.Background = new SolidColorBrush(Color.FromArgb(90, 15, 23, 42));
                readyPill.BorderBrush = new SolidColorBrush(Color.FromArgb(140, 74, 222, 128));
                readyPill.BorderThickness = new Thickness(1.0);
                readyPill.VerticalAlignment = VerticalAlignment.Center;
                TextBlock readyText = new TextBlock();
                readyText.Text = "115CN / 115US READY";
                readyText.FontFamily = new FontFamily("Segoe UI, Microsoft YaHei");
                readyText.FontSize = 10.5;
                readyText.FontWeight = FontWeights.Bold;
                readyText.Foreground = new SolidColorBrush(Color.FromRgb(134, 239, 172));
                readyPill.Child = readyText;
                DockPanel.SetDock(readyPill, Dock.Right);
                topRow.Children.Add(readyPill);

                Grid.SetRow(topRow, 0);
                fg.Children.Add(topRow);

                // Row 1: Center-left Hero branding
                StackPanel hero = new StackPanel();
                hero.VerticalAlignment = VerticalAlignment.Center;
                hero.Margin = new Thickness(0.0, 10.0, 0.0, 0.0);

                LinearGradientBrush titleBrush = new LinearGradientBrush();
                titleBrush.SpreadMethod = GradientSpreadMethod.Reflect;
                titleBrush.StartPoint = new Point(0.0, 0.2);
                titleBrush.EndPoint = new Point(1.0, 0.8);
                titleBrush.GradientStops.Add(new GradientStop(Color.FromRgb(125, 211, 252), 0.0));
                titleBrush.GradientStops.Add(new GradientStop(Color.FromRgb(233, 213, 255), 0.36));
                titleBrush.GradientStops.Add(new GradientStop(Color.FromRgb(255, 255, 255), 0.50));
                titleBrush.GradientStops.Add(new GradientStop(Color.FromRgb(253, 224, 71), 0.72));
                titleBrush.GradientStops.Add(new GradientStop(Color.FromRgb(125, 211, 252), 1.0));

                TextBlock title = new TextBlock();
                title.Text = "PvfUtility for - 2027";
                title.FontFamily = new FontFamily("Segoe UI, Microsoft YaHei");
                title.FontSize = 36.0;
                title.FontWeight = FontWeights.Bold;
                title.Foreground = titleBrush;
                title.Effect = new DropShadowEffect
                {
                    Color = Color.FromRgb(139, 92, 246),
                    BlurRadius = 18.0,
                    ShadowDepth = 0.0,
                    Opacity = 0.55
                };
                hero.Children.Add(title);

                // Version & metadata row
                StackPanel verRow = new StackPanel();
                verRow.Orientation = Orientation.Horizontal;
                verRow.Margin = new Thickness(2.0, 10.0, 0.0, 0.0);

                Border nameBadge = new Border();
                nameBadge.CornerRadius = new CornerRadius(5.0);
                nameBadge.Padding = new Thickness(8.0, 2.0, 8.0, 2.0);
                nameBadge.Background = new SolidColorBrush(Color.FromArgb(130, 56, 189, 248));
                nameBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(180, 125, 211, 252));
                nameBadge.BorderThickness = new Thickness(0.9);
                TextBlock nameText = new TextBlock();
                nameText.Text = "PVFut_2027";
                nameText.FontFamily = new FontFamily("Segoe UI, Microsoft YaHei");
                nameText.FontSize = 12.0;
                nameText.FontWeight = FontWeights.Bold;
                nameText.Foreground = Brushes.White;
                nameBadge.Child = nameText;
                verRow.Children.Add(nameBadge);

                TextBlock verLabel = new TextBlock();
                verLabel.Text = "Version：2026.12";
                verLabel.Margin = new Thickness(12.0, 0.0, 0.0, 0.0);
                verLabel.VerticalAlignment = VerticalAlignment.Center;
                verLabel.FontFamily = new FontFamily("Segoe UI, Microsoft YaHei");
                verLabel.FontSize = 15.0;
                verLabel.FontWeight = FontWeights.SemiBold;
                verLabel.Foreground = new SolidColorBrush(Color.FromRgb(253, 224, 71));
                verRow.Children.Add(verLabel);

                TextBlock sepText = new TextBlock();
                sepText.Text = "  ·  85 ~ 115CN / US · 人造神自适应";
                sepText.VerticalAlignment = VerticalAlignment.Center;
                sepText.FontFamily = new FontFamily("Microsoft YaHei, Segoe UI");
                sepText.FontSize = 12.5;
                sepText.Foreground = new SolidColorBrush(Color.FromArgb(200, 203, 213, 225));
                verRow.Children.Add(sepText);

                hero.Children.Add(verRow);

                // Feature glass chips
                StackPanel chips = new StackPanel();
                chips.Orientation = Orientation.Horizontal;
                chips.Margin = new Thickness(2.0, 16.0, 0.0, 0.0);
                chips.Children.Add(CreateChip("625万+ 极速懒加载", Color.FromRgb(125, 211, 252)));
                chips.Children.Add(CreateChip("可视化工作台", Color.FromRgb(216, 180, 254)));
                chips.Children.Add(CreateChip("8级品质着色", Color.FromRgb(253, 224, 71)));
                hero.Children.Add(chips);

                Grid.SetRow(hero, 1);
                fg.Children.Add(hero);

                // Row 2: Bottom dynamic loading status text
                DockPanel bottomRow = new DockPanel();
                bottomRow.Margin = new Thickness(2.0, 0.0, 2.0, 2.0);
                bottomRow.LastChildFill = false;

                TextBlock statusText = new TextBlock();
                statusText.Text = "正在初始化 PVFut_2027 核心引擎...";
                statusText.FontFamily = new FontFamily("Microsoft YaHei, Segoe UI");
                statusText.FontSize = 12.0;
                statusText.Foreground = new SolidColorBrush(Color.FromArgb(230, 226, 232, 240));
                DockPanel.SetDock(statusText, Dock.Left);
                bottomRow.Children.Add(statusText);

                TextBlock hintText = new TextBlock();
                hintText.Text = "GPU 60 FPS";
                hintText.FontFamily = new FontFamily("Consolas, Segoe UI");
                hintText.FontSize = 10.5;
                hintText.Foreground = new SolidColorBrush(Color.FromArgb(145, 148, 163, 184));
                DockPanel.SetDock(hintText, Dock.Right);
                bottomRow.Children.Add(hintText);

                Grid.SetRow(bottomRow, 2);
                fg.Children.Add(bottomRow);

                root.Children.Add(fg);
                canvas.AttachHud(statusText, titleBrush, liveDot);

                win.Content = root;
                win.Closed += canvas.OnWindowClosed;

                // Play smooth entrance animation
                DoubleAnimation fadeAnim = new DoubleAnimation(0.0, 1.0, new Duration(TimeSpan.FromMilliseconds(420.0)));
                fadeAnim.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
                fg.BeginAnimation(UIElement.OpacityProperty, fadeAnim);

                DoubleAnimation slideAnim = new DoubleAnimation(14.0, 0.0, new Duration(TimeSpan.FromMilliseconds(480.0)));
                slideAnim.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
                slide.BeginAnimation(TranslateTransform.YProperty, slideAnim);
            }
            catch (Exception)
            {
            }
        }

        private static Border CreateChip(string label, Color accent)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(6.0);
            b.Padding = new Thickness(9.0, 3.0, 9.0, 3.0);
            b.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
            b.Background = new SolidColorBrush(Color.FromArgb(100, 15, 23, 42));
            b.BorderBrush = new SolidColorBrush(Color.FromArgb(120, accent.R, accent.G, accent.B));
            b.BorderThickness = new Thickness(0.9);
            TextBlock tb = new TextBlock();
            tb.Text = label;
            tb.FontFamily = new FontFamily("Microsoft YaHei, Segoe UI");
            tb.FontSize = 11.0;
            tb.Foreground = new SolidColorBrush(Color.FromArgb(240, accent.R, accent.G, accent.B));
            b.Child = tb;
            return b;
        }
    }
}
