using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace HdrSdrBrightness
{
    /// <summary>
    /// Windows 11 Fluent-style bottom-center OSD brightness indicator.
    /// Non-activating, click-through, topmost, with smooth fade-in / hold / fade-out.
    /// </summary>
    public class BrightnessOsdWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private const double CardWidth = 248.0;
        private const double CardHeight = 48.0;
        private const double ShadowMargin = 16.0;
        private const double BarTrackHeight = 4.0;
        private const double ThumbSize = 10.0;
        private const double BottomOffset = 46.0;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        private readonly Border _cardBorder;
        private readonly Canvas _iconCanvas;
        private readonly Grid _barContainer;
        private readonly Border _barFill;
        private readonly Ellipse _barThumb;
        private readonly TranslateTransform _thumbTransform;
        private readonly TextBlock _valueText;
        private readonly TextBlock _hdrOffText;
        private readonly DispatcherTimer _holdTimer;

        private bool _isFadingOut;
        private int _currentPercent;
        private int _fadeVersion;
        private bool _hasShownOnce;

        public BrightnessOsdWindow()
        {
            Title = "HDR-SDR Brightness OSD";
            Width = CardWidth + ShadowMargin * 2;
            Height = CardHeight + ShadowMargin * 2;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            IsHitTestVisible = false;
            Topmost = true;
            Opacity = 0.0;

            var root = new Grid();

            _cardBorder = new Border
            {
                Width = CardWidth,
                Height = CardHeight,
                Margin = new Thickness(ShadowMargin),
                CornerRadius = new CornerRadius(12),
                Background = BrushFromHex("#EC20222A"),
                BorderBrush = BrushFromHex("#3FFFFFFF"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 0, 14, 0),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 18,
                    ShadowDepth = 4,
                    Opacity = 0.45
                }
            };

            var contentGrid = new Grid { VerticalAlignment = VerticalAlignment.Center };
            contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Left: crisp vector sun icon (scales cleanly on any DPI)
            _iconCanvas = BuildSunIcon(20);
            _iconCanvas.Margin = new Thickness(0, 0, 13, 0);
            _iconCanvas.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_iconCanvas, 0);
            contentGrid.Children.Add(_iconCanvas);

            // Middle: sleek horizontal bar + active fill + small indicator dot
            _barContainer = new Grid
            {
                Height = ThumbSize + 4,
                VerticalAlignment = VerticalAlignment.Center,
                ClipToBounds = false
            };

            var rail = new Border
            {
                Height = BarTrackHeight,
                CornerRadius = new CornerRadius(BarTrackHeight / 2.0),
                Background = BrushFromHex("#45FFFFFF"),
                VerticalAlignment = VerticalAlignment.Center
            };
            _barContainer.Children.Add(rail);

            _barFill = new Border
            {
                Height = BarTrackHeight,
                Width = 0,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(BarTrackHeight / 2.0),
                Background = BrushFromHex("#60CDFF")
            };
            _barContainer.Children.Add(_barFill);

            _thumbTransform = new TranslateTransform(-ThumbSize / 2.0, 0);
            _barThumb = new Ellipse
            {
                Width = ThumbSize,
                Height = ThumbSize,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Fill = BrushFromHex("#60CDFF"),
                Stroke = BrushFromHex("#FFFFFF"),
                StrokeThickness = 1.5,
                RenderTransform = _thumbTransform
            };
            _barContainer.Children.Add(_barThumb);

            _barContainer.SizeChanged += delegate { UpdateBarGeometry(_currentPercent, false); };

            Grid.SetColumn(_barContainer, 1);
            contentGrid.Children.Add(_barContainer);

            // Right: numeric value (0..100) with fixed width to avoid jitter
            _valueText = new TextBlock
            {
                Text = "0",
                Width = 34,
                Margin = new Thickness(11, 0, 0, 0),
                FontSize = 14.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushFromHex("#F5F7FA"),
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_valueText, 2);
            contentGrid.Children.Add(_valueText);

            // Optional dimmed text when HDR is off
            _hdrOffText = new TextBlock
            {
                Text = "请先开启 HDR (Win+Alt+B)",
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                Foreground = BrushFromHex("#FFA07A"),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            Grid.SetColumn(_hdrOffText, 1);
            Grid.SetColumnSpan(_hdrOffText, 2);
            contentGrid.Children.Add(_hdrOffText);

            _cardBorder.Child = contentGrid;
            root.Children.Add(_cardBorder);
            Content = root;

            _holdTimer = new DispatcherTimer();
            _holdTimer.Interval = TimeSpan.FromMilliseconds(1500);
            _holdTimer.Tick += OnHoldTimerTick;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var hwnd = new WindowInteropHelper(this).Handle;
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        }

        public void ShowLevel(int percent)
        {
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;
            _currentPercent = percent;

            _barContainer.Visibility = Visibility.Visible;
            _valueText.Visibility = Visibility.Visible;
            _hdrOffText.Visibility = Visibility.Collapsed;
            _iconCanvas.Opacity = 1.0;

            _valueText.Text = percent.ToString();

            bool animateBar = IsVisible && _hasShownOnce;
            PresentOsd();
            UpdateBarGeometry(percent, animateBar);
            _hasShownOnce = true;
        }

        public void ShowHdrOffHint()
        {
            _barContainer.Visibility = Visibility.Collapsed;
            _valueText.Visibility = Visibility.Collapsed;
            _hdrOffText.Visibility = Visibility.Visible;
            _iconCanvas.Opacity = 0.5;
            PresentOsd();
        }

        private void PresentOsd()
        {
            _fadeVersion++;
            _isFadingOut = false;
            _holdTimer.Stop();

            PositionBottomCenter();

            if (!IsVisible)
            {
                BeginAnimation(OpacityProperty, null);
                Opacity = 0.0;
                Show();
                var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(95))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                BeginAnimation(OpacityProperty, fadeIn);
            }
            else if (Opacity < 0.99)
            {
                double currentOpacity = Opacity;
                var fadeBack = new DoubleAnimation(currentOpacity, 1.0, TimeSpan.FromMilliseconds(60))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                BeginAnimation(OpacityProperty, fadeBack);
            }

            _holdTimer.Start();
        }

        private void OnHoldTimerTick(object sender, EventArgs e)
        {
            _holdTimer.Stop();
            _isFadingOut = true;
            int version = ++_fadeVersion;

            var fadeOut = new DoubleAnimation(Opacity, 0.0, TimeSpan.FromMilliseconds(260))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            fadeOut.Completed += delegate
            {
                if (_isFadingOut && version == _fadeVersion)
                {
                    _isFadingOut = false;
                    Hide();
                }
            };
            BeginAnimation(OpacityProperty, fadeOut);
        }

        private void UpdateBarGeometry(int percent, bool animate)
        {
            double trackWidth = _barContainer.ActualWidth;
            if (trackWidth <= 1) return;

            double targetX = trackWidth * (percent / 100.0);
            double clampedThumbX = targetX - ThumbSize / 2.0;
            if (clampedThumbX < 0) clampedThumbX = 0;
            if (clampedThumbX > trackWidth - ThumbSize) clampedThumbX = trackWidth - ThumbSize;

            if (animate)
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                var dur = TimeSpan.FromMilliseconds(75);
                _barFill.BeginAnimation(WidthProperty, new DoubleAnimation(_barFill.ActualWidth, targetX, dur) { EasingFunction = ease });
                _thumbTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(_thumbTransform.X, clampedThumbX, dur) { EasingFunction = ease });
            }
            else
            {
                _barFill.BeginAnimation(WidthProperty, null);
                _thumbTransform.BeginAnimation(TranslateTransform.XProperty, null);
                _barFill.Width = targetX;
                _thumbTransform.X = clampedThumbX;
            }
        }

        private void PositionBottomCenter()
        {
            Rect workArea = SystemParameters.WorkArea;
            Left = workArea.Left + (workArea.Width - Width) / 2.0;
            Top = workArea.Bottom - Height - BottomOffset;
        }

        public void CloseOsd()
        {
            _holdTimer.Stop();
            try { Close(); } catch { }
        }

        private static Canvas BuildSunIcon(double size)
        {
            var canvas = new Canvas { Width = size, Height = size };
            double cx = size / 2.0;
            double cy = size / 2.0;

            var rayBrush = BrushFromHex("#FFD166");
            double innerR = size * 0.30;
            double outerR = size * 0.45;
            for (int i = 0; i < 8; i++)
            {
                double angle = i * Math.PI / 4.0;
                var line = new Line
                {
                    X1 = cx + Math.Cos(angle) * innerR,
                    Y1 = cy + Math.Sin(angle) * innerR,
                    X2 = cx + Math.Cos(angle) * outerR,
                    Y2 = cy + Math.Sin(angle) * outerR,
                    Stroke = rayBrush,
                    StrokeThickness = 1.7,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                };
                canvas.Children.Add(line);
            }

            double coreR = size * 0.19;
            var core = new Ellipse
            {
                Width = coreR * 2.0,
                Height = coreR * 2.0,
                Fill = BrushFromHex("#60CDFF")
            };
            Canvas.SetLeft(core, cx - coreR);
            Canvas.SetTop(core, cy - coreR);
            canvas.Children.Add(core);

            return canvas;
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            brush.Freeze();
            return brush;
        }
    }
}
