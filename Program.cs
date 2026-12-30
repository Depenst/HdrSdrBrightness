using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace HdrSdrBrightness
{
    public class SliderFlyoutWindow : Window
    {
        private const int WM_HOTKEY = 0x0312;
        private const int HOTKEY_ID_TOGGLE = 9001;
        private const int HOTKEY_ID_UP = 9002;
        private const int HOTKEY_ID_DOWN = 9003;
        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_NOREPEAT = 0x4000;
        private const uint VK_CONTROL = 0x11;
        private const uint VK_B = 0x42;
        private const uint VK_PRIOR = 0x21; // Page Up
        private const uint VK_NEXT = 0x22;  // Page Down

        private const int HotkeyStepPercent = 1;
        private const int HoldDelayMs = 260;          // Same crisp hold start as v1.3.0
        private const int HoldBoostDelayMs = 900;     // Recognize sustained long press and kick into boost
        private const int HoldNormalIntervalMs = 25;  // Exact v1.3.0 constant speed (40%/s)
        private const int HoldBoostIntervalMs = 15;   // Fast long-press constant speed (~66%/s)

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref uint attrValue, int attrSize);

        [StructLayout(LayoutKind.Sequential)]
        private struct DWM_MARGINS { public int cxLeftWidth, cxRightWidth, cyTopHeight, cyBottomHeight; }

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref DWM_MARGINS margins);

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private StackPanel _monitorsPanel;
        private TextBlock _statusText;
        private Button _pinButton;
        private bool _isPinned;
        private bool _hasMovedManually;
        private bool _isUpdatingUi;
        private bool _isUserDragging;
        private List<MonitorSdrInfo> _monitors = new List<MonitorSdrInfo>();
        private Dictionary<string, MonitorRowControls> _rowMap = new Dictionary<string, MonitorRowControls>();
        private DispatcherTimer _tooltipTimer;
        private DispatcherTimer _syncTimer;
        private Thread _holdKeyThread;
        private readonly AutoResetEvent _holdKeySignal = new AutoResetEvent(false);
        private volatile bool _holdThreadExit;
        private volatile bool _flyoutVisibleVolatile;
        private volatile int _heldDirection; // +1 for PageUp, -1 for PageDown, 0 when idle
        private volatile int _heldKeyVk;
        private int _holdStartTick;
        private AsyncBrightnessController _brightnessWorker;
        private System.Windows.Forms.NotifyIcon _notifyIcon;
        private System.Drawing.Icon _trayIcon;
        private HwndSource _hwndSource;
        private bool _hotkeysRegistered;
        private bool _isInitialized;
        private bool _monitorsDirty;
        private BrightnessOsdWindow _osdWindow;
        private DateTime _lastSyncUtc = DateTime.MinValue;

        private class MonitorRowControls
        {
            public MonitorSdrInfo Info;
            public TextBlock NameText;
            public Border BadgeBorder;
            public TextBlock BadgeText;
            public TextBlock ValueText;
            public TextBlock NitsText;
            public Slider Slider;
            public WrapPanel PresetsPanel;
        }

        public SliderFlyoutWindow()
        {
            Title = "HDR → SDR 亮度调节器";
            Width = 360;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = false; // Full Direct3D Tier 2 GPU acceleration
            Background = BrushFromHex("#1E2026");
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            BuildWindowStyleResources();
            BuildLayout();
            InitTimers();
            InitTrayIcon();

            Loaded += OnWindowLoaded;
            Deactivated += OnWindowDeactivated;
            IsVisibleChanged += delegate { _flyoutVisibleVolatile = IsVisible; };
            PreviewMouseWheel += OnWindowMouseWheel;
            PreviewKeyDown += OnWindowKeyDown;
            AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler(OnThumbDragStarted));
            AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(OnThumbDragCompleted));
        }

        private void BuildWindowStyleResources()
        {
            const string sliderStyleXaml = @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
       TargetType='{x:Type Slider}'>
    <Setter Property='Height' Value='28'/>
    <Setter Property='VerticalAlignment' Value='Center'/>
    <Setter Property='IsMoveToPointEnabled' Value='True'/>
    <Setter Property='Template'>
        <Setter.Value>
            <ControlTemplate TargetType='{x:Type Slider}'>
                <Grid VerticalAlignment='Center'>
                    <Border Height='6' CornerRadius='3' Background='#353942' VerticalAlignment='Center'/>
                    <Track x:Name='PART_Track'>
                        <Track.DecreaseRepeatButton>
                            <RepeatButton Command='Slider.DecreaseLarge'>
                                <RepeatButton.Template>
                                    <ControlTemplate TargetType='{x:Type RepeatButton}'>
                                        <Border Height='6' CornerRadius='3,0,0,3' Background='#60CDFF'/>
                                    </ControlTemplate>
                                </RepeatButton.Template>
                            </RepeatButton>
                        </Track.DecreaseRepeatButton>
                        <Track.IncreaseRepeatButton>
                            <RepeatButton Command='Slider.IncreaseLarge'>
                                <RepeatButton.Template>
                                    <ControlTemplate TargetType='{x:Type RepeatButton}'>
                                        <Border Background='Transparent' Height='18'/>
                                    </ControlTemplate>
                                </RepeatButton.Template>
                            </RepeatButton>
                        </Track.IncreaseRepeatButton>
                        <Track.Thumb>
                            <Thumb Cursor='Hand'>
                                <Thumb.Template>
                                    <ControlTemplate TargetType='{x:Type Thumb}'>
                                        <Grid Width='20' Height='20'>
                                            <Ellipse Fill='#2D313A' Stroke='#555B68' StrokeThickness='1'/>
                                            <Ellipse x:Name='InnerDot' Width='11' Height='11' Fill='#60CDFF'
                                                     HorizontalAlignment='Center' VerticalAlignment='Center'/>
                                        </Grid>
                                        <ControlTemplate.Triggers>
                                            <Trigger Property='IsMouseOver' Value='True'>
                                                <Setter TargetName='InnerDot' Property='Width' Value='13'/>
                                                <Setter TargetName='InnerDot' Property='Height' Value='13'/>
                                            </Trigger>
                                            <Trigger Property='IsDragging' Value='True'>
                                                <Setter TargetName='InnerDot' Property='Width' Value='10'/>
                                                <Setter TargetName='InnerDot' Property='Height' Value='10'/>
                                            </Trigger>
                                        </ControlTemplate.Triggers>
                                    </ControlTemplate>
                                </Thumb.Template>
                            </Thumb>
                        </Track.Thumb>
                    </Track>
                </Grid>
            </ControlTemplate>
        </Setter.Value>
    </Setter>
</Style>";
            var sliderStyle = (Style)XamlReader.Parse(sliderStyleXaml);
            Resources.Add(typeof(Slider), sliderStyle);
        }

        private void BuildLayout()
        {
            var card = new Border();
            card.Background = BrushFromHex("#1E2026");
            card.Padding = new Thickness(16, 14, 16, 14);
            card.MouseLeftButtonDown += OnCardMouseDown;

            var mainStack = new StackPanel();

            // Header bar
            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var sunIcon = new TextBlock
            {
                Text = "☀",
                FontSize = 16,
                Foreground = BrushFromHex("#FFD166"),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var titleText = new TextBlock
            {
                Text = "HDR 模式 · SDR 内容亮度",
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushFromHex("#F3F5F8"),
                VerticalAlignment = VerticalAlignment.Center
            };
            titleStack.Children.Add(sunIcon);
            titleStack.Children.Add(titleText);
            Grid.SetColumn(titleStack, 0);
            headerGrid.Children.Add(titleStack);

            var actionsStack = new StackPanel { Orientation = Orientation.Horizontal };
            var refreshBtn = CreateIconButton("↻", "刷新显示器状态");
            refreshBtn.Click += delegate { RefreshMonitors(true); };

            _pinButton = CreateIconButton("📌", "切换窗口置顶常驻（当前：失焦自动收起）");
            _pinButton.Opacity = 0.55;
            _pinButton.Click += OnTogglePinClick;

            var hideBtn = CreateIconButton("✕", "隐藏到系统托盘（右键托盘图标可彻底退出）");
            hideBtn.Click += delegate { Hide(); };

            actionsStack.Children.Add(refreshBtn);
            actionsStack.Children.Add(_pinButton);
            actionsStack.Children.Add(hideBtn);
            Grid.SetColumn(actionsStack, 1);
            headerGrid.Children.Add(actionsStack);

            mainStack.Children.Add(headerGrid);

            var divider = new Border
            {
                Height = 1,
                Background = BrushFromHex("#2D323D"),
                Margin = new Thickness(0, 10, 0, 10)
            };
            mainStack.Children.Add(divider);

            // Monitors container
            _monitorsPanel = new StackPanel();
            mainStack.Children.Add(_monitorsPanel);

            // Footer hint bar
            _statusText = new TextBlock
            {
                Text = "滚轮微调 · 快捷键 Ctrl+PgUp/PgDn (1% / 长按连调) · Ctrl+Alt+B 呼出",
                FontSize = 11,
                Foreground = BrushFromHex("#8A92A3"),
                Margin = new Thickness(0, 6, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
            mainStack.Children.Add(_statusText);

            card.Child = mainStack;
            Content = card;
        }

        private Button CreateIconButton(string symbol, string tooltip)
        {
            var btn = new Button
            {
                Content = symbol,
                ToolTip = tooltip,
                Width = 26,
                Height = 26,
                Margin = new Thickness(3, 0, 0, 0),
                Cursor = Cursors.Hand,
                Foreground = BrushFromHex("#DCE1EC"),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontSize = 12
            };

            var tpl = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border), "bd");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            border.SetValue(Border.BackgroundProperty, BrushFromHex("#00FFFFFF"));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            tpl.VisualTree = border;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, BrushFromHex("#22FFFFFF"), "bd"));
            tpl.Triggers.Add(hoverTrigger);

            btn.Template = tpl;
            return btn;
        }

        private Button CreatePresetPill(string label, int percent, MonitorSdrInfo monitor)
        {
            var btn = new Button
            {
                Content = label,
                Tag = percent,
                Margin = new Thickness(0, 0, 6, 0),
                Padding = new Thickness(9, 3, 9, 3),
                Cursor = Cursors.Hand,
                Foreground = BrushFromHex("#CFD6E4"),
                FontSize = 11.5
            };

            var tpl = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border), "pillBd");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            border.SetValue(Border.BackgroundProperty, BrushFromHex("#2A2F3A"));
            border.SetValue(Border.BorderBrushProperty, BrushFromHex("#3A4150"));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            border.SetValue(Border.PaddingProperty, new Thickness(9, 3, 9, 3));

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            tpl.VisualTree = border;

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, BrushFromHex("#3A4252"), "pillBd"));
            hover.Setters.Add(new Setter(Border.BorderBrushProperty, BrushFromHex("#60CDFF"), "pillBd"));
            tpl.Triggers.Add(hover);

            btn.Template = tpl;
            btn.Click += delegate
            {
                ApplyBrightness(monitor, percent, true);
            };
            return btn;
        }

        private void InitTimers()
        {
            _brightnessWorker = new AsyncBrightnessController(delegate(int err)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _statusText.Text = string.Format("设置失败 (错误码 {0})，请确认显示器已开启 HDR", err);
                }));
            });

            _tooltipTimer = new DispatcherTimer();
            _tooltipTimer.Interval = TimeSpan.FromMilliseconds(260);
            _tooltipTimer.Tick += delegate
            {
                _tooltipTimer.Stop();
                UpdateTrayTooltip();
            };

            _holdKeyThread = new Thread(HoldKeyWorkerLoop)
            {
                Name = "HdrSdrHoldKeyThread",
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal
            };
            _holdKeyThread.Start();

            _syncTimer = new DispatcherTimer();
            _syncTimer.Interval = TimeSpan.FromMilliseconds(1500);
            _syncTimer.Tick += delegate
            {
                if (IsVisible && !_isUserDragging)
                {
                    long lastEnq = _brightnessWorker != null ? _brightnessWorker.LastEnqueueTimestampUtcTicks : 0;
                    if (lastEnq == 0 || (DateTime.UtcNow.Ticks - lastEnq) > TimeSpan.FromMilliseconds(400).Ticks)
                    {
                        RefreshMonitors(false);
                    }
                }
            };
            _syncTimer.Start();

            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            _monitorsDirty = true;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (IsVisible)
                {
                    RefreshMonitors(true);
                }
            }));
        }

        private void ScheduleTrayTooltipUpdate()
        {
            if (_tooltipTimer == null) return;
            _tooltipTimer.Stop();
            _tooltipTimer.Start();
        }

        private void InitTrayIcon()
        {
            _trayIcon = BuildSunTrayIcon();
            _notifyIcon = new System.Windows.Forms.NotifyIcon();
            _notifyIcon.Icon = _trayIcon;
            _notifyIcon.Visible = true;
            _notifyIcon.Text = "HDR → SDR 亮度调节器";

            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("打开亮度滑块 (Ctrl+Alt+B)", null, delegate { Dispatcher.Invoke(new Action(ShowAndFocusFlyout)); });
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

            int[] quickPresets = new int[] { 0, 25, 50, 75, 100 };
            for (int i = 0; i < quickPresets.Length; i++)
            {
                int pct = quickPresets[i];
                string itemText = string.Format("设为 {0}% ({1} nits)", pct, DisplayApi.PercentToNits(pct));
                menu.Items.Add(itemText, null, delegate
                {
                    Dispatcher.Invoke(new Action(delegate { SetAllHdrMonitorsPercent(pct); }));
                });
            }

            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("打开系统 HDR 设置", null, delegate
            {
                try { System.Diagnostics.Process.Start("ms-settings:display-advancedgraphics"); } catch { }
            });
            menu.Items.Add("退出", null, delegate
            {
                Dispatcher.Invoke(new Action(ExitApplication));
            });

            _notifyIcon.ContextMenuStrip = menu;
            _osdWindow = new BrightnessOsdWindow();
            _notifyIcon.MouseClick += delegate(object s, System.Windows.Forms.MouseEventArgs e)
            {
                if (e.Button == System.Windows.Forms.MouseButtons.Left)
                {
                    Dispatcher.Invoke(new Action(ToggleFlyout));
                }
            };
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private static System.Drawing.Icon BuildSunTrayIcon()
        {
            using (var bmp = new System.Drawing.Bitmap(32, 32))
            {
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.Clear(System.Drawing.Color.Transparent);

                    var accentColor = System.Drawing.Color.FromArgb(255, 96, 205, 255);
                    var sunColor = System.Drawing.Color.FromArgb(255, 255, 209, 102);

                    using (var pen = new System.Drawing.Pen(sunColor, 2.4f))
                    {
                        pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                        pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                        for (int i = 0; i < 8; i++)
                        {
                            double angle = i * Math.PI / 4.0;
                            float x1 = 16f + (float)(Math.Cos(angle) * 10.0);
                            float y1 = 16f + (float)(Math.Sin(angle) * 10.0);
                            float x2 = 16f + (float)(Math.Cos(angle) * 13.8);
                            float y2 = 16f + (float)(Math.Sin(angle) * 13.8);
                            g.DrawLine(pen, x1, y1, x2, y2);
                        }
                    }

                    using (var brush = new System.Drawing.SolidBrush(accentColor))
                    {
                        g.FillEllipse(brush, 9.5f, 9.5f, 13f, 13f);
                    }
                }
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    return (System.Drawing.Icon)System.Drawing.Icon.FromHandle(hIcon).Clone();
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        public void EnsureInitialized()
        {
            if (_isInitialized) return;
            _isInitialized = true;

            var helper = new WindowInteropHelper(this);
            IntPtr hwnd = helper.EnsureHandle();

            // Native Win11 GPU rounded corners + subtle 1px border
            int cornerPref = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, 33, ref cornerPref, sizeof(int));
            uint borderColor = 0x004B3F3A; // COLORREF BGR for #3A3F4B
            DwmSetWindowAttribute(hwnd, 34, ref borderColor, sizeof(uint));

            _hwndSource = HwndSource.FromHwnd(hwnd);
            if (_hwndSource != null)
            {
                _hwndSource.AddHook(WndProc);
                bool hk1 = RegisterHotKey(hwnd, HOTKEY_ID_TOGGLE, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_B);
                bool hk2 = RegisterHotKey(hwnd, HOTKEY_ID_UP, MOD_CONTROL | MOD_NOREPEAT, VK_PRIOR);
                bool hk3 = RegisterHotKey(hwnd, HOTKEY_ID_DOWN, MOD_CONTROL | MOD_NOREPEAT, VK_NEXT);
                _hotkeysRegistered = hk1 && hk2 && hk3;
                if (!_hotkeysRegistered)
                {
                    var failed = new List<string>();
                    if (!hk1) failed.Add("Ctrl+Alt+B");
                    if (!hk2) failed.Add("Ctrl+PgUp");
                    if (!hk3) failed.Add("Ctrl+PgDn");
                    _statusText.Text = "热键被占用: " + string.Join(", ", failed.ToArray()) + " · 左键托盘可呼出";
                }
            }

            RefreshMonitors(true);
            PositionNearTray();
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            EnsureInitialized();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (id == HOTKEY_ID_TOGGLE)
                {
                    ToggleFlyout();
                    handled = true;
                }
                else if (id == HOTKEY_ID_UP)
                {
                    StartOrTapHotkeyStep(HotkeyStepPercent, (int)VK_PRIOR);
                    handled = true;
                }
                else if (id == HOTKEY_ID_DOWN)
                {
                    StartOrTapHotkeyStep(-HotkeyStepPercent, (int)VK_NEXT);
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }

        private void StartOrTapHotkeyStep(int deltaPercent, int keyVk)
        {
            // Immediate 1% step on physical press
            StepAllHdrMonitors(deltaPercent, true);

            // Hand off hold-repeat to dedicated background thread (never starves UI/render thread!)
            _holdStartTick = Environment.TickCount;
            _heldKeyVk = keyVk;
            _heldDirection = deltaPercent;
            _holdKeySignal.Set();
        }

        private void HoldKeyWorkerLoop()
        {
            while (!_holdThreadExit)
            {
                if (_heldDirection == 0)
                {
                    _holdKeySignal.WaitOne();
                    if (_holdThreadExit) break;
                }

                int lastStepTick = _holdStartTick;
                bool repeating = false;
                while (!_holdThreadExit && _heldDirection != 0)
                {
                    bool ctrlDown = (GetAsyncKeyState((int)VK_CONTROL) & 0x8000) != 0;
                    int vk = _heldKeyVk;
                    bool keyDown = vk != 0 && (GetAsyncKeyState(vk) & 0x8000) != 0;
                    if (!ctrlDown || !keyDown)
                    {
                        _heldDirection = 0;
                        _heldKeyVk = 0;
                        if (_brightnessWorker != null) _brightnessWorker.Flush();
                        break;
                    }

                    int now = Environment.TickCount;
                    int heldMs = unchecked(now - _holdStartTick);
                    if (!repeating)
                    {
                        if (heldMs < HoldDelayMs)
                        {
                            Thread.Sleep(5);
                            continue;
                        }
                        repeating = true;
                    }

                    int intervalMs = (heldMs >= HoldBoostDelayMs) ? HoldBoostIntervalMs : HoldNormalIntervalMs;
                    if (unchecked(now - lastStepTick) >= intervalMs)
                    {
                        lastStepTick = now;
                        int dir = _heldDirection;
                        if (dir != 0)
                        {
                            StepAllHdrMonitorsFromBackground(dir);
                        }
                    }

                    Thread.Sleep(4);
                }
            }
        }

        private void StepAllHdrMonitorsFromBackground(int deltaPercent)
        {
            var list = _monitors;
            if (list == null || list.Count == 0) return;

            int? lastPercent = null;
            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                if (m.HdrEnabled)
                {
                    int target = m.SliderPercent + deltaPercent;
                    if (target < 0) target = 0;
                    if (target > 100) target = 100;
                    if (_brightnessWorker != null)
                    {
                        _brightnessWorker.Enqueue(m, target);
                    }
                    lastPercent = target;
                    _lastSyncUtc = DateTime.UtcNow;
                }
            }

            if (_osdWindow != null)
            {
                if (lastPercent.HasValue)
                {
                    _osdWindow.ShowLevel(lastPercent.Value);
                }
                else
                {
                    _osdWindow.ShowHdrOffHint();
                }
            }

            // Only notify WPF Dispatcher if flyout card is actually visible
            if (lastPercent.HasValue && _flyoutVisibleVolatile)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(delegate
                {
                    if (!IsVisible) return;
                    for (int i = 0; i < _monitors.Count; i++)
                    {
                        var m = _monitors[i];
                        if (!m.HdrEnabled) continue;
                        MonitorRowControls row;
                        if (_rowMap.TryGetValue(m.Key, out row))
                        {
                            _isUpdatingUi = true;
                            row.Slider.Value = m.SliderPercent;
                            row.ValueText.Text = string.Format("{0}%", m.SliderPercent);
                            row.NitsText.Text = string.Format("{0} nits", DisplayApi.PercentToNits(m.SliderPercent));
                            _isUpdatingUi = false;
                        }
                    }
                    ScheduleTrayTooltipUpdate();
                }));
            }
        }

        public void ShowAndFocusFlyout()
        {
            RefreshMonitors(false);
            if (!IsVisible)
            {
                Show();
            }
            if (!_hasMovedManually)
            {
                UpdateLayout();
                PositionNearTray();
            }
            Activate();
        }

        private void ToggleFlyout()
        {
            if (IsVisible)
            {
                Hide();
            }
            else
            {
                ShowAndFocusFlyout();
            }
        }

        private void PositionNearTray()
        {
            Rect workArea = SystemParameters.WorkArea;
            double actualH = ActualHeight > 20 ? ActualHeight : 210;
            Left = workArea.Right - Width - 8;
            Top = workArea.Bottom - actualH - 8;
        }

        private void RefreshMonitors(bool forceRebuild)
        {
            var latest = DisplayApi.GetMonitors();
            bool structureChanged = forceRebuild || (latest.Count != _monitors.Count);
            if (!structureChanged)
            {
                for (int i = 0; i < latest.Count; i++)
                {
                    if (latest[i].Key != _monitors[i].Key || latest[i].HdrEnabled != _monitors[i].HdrEnabled)
                    {
                        structureChanged = true;
                        break;
                    }
                }
            }

            _monitors = latest;
            _monitorsDirty = false;
            _lastSyncUtc = DateTime.UtcNow;

            if (structureChanged)
            {
                RebuildMonitorRows();
            }
            else
            {
                _isUpdatingUi = true;
                for (int i = 0; i < _monitors.Count; i++)
                {
                    var m = _monitors[i];
                    MonitorRowControls row;
                    if (_rowMap.TryGetValue(m.Key, out row))
                    {
                        row.Info = m;
                        int pct = m.SliderPercent;
                        row.Slider.Value = pct;
                        row.ValueText.Text = string.Format("{0}%", pct);
                        row.NitsText.Text = string.Format("{0} nits", m.Nits);
                    }
                }
                _isUpdatingUi = false;
            }

            UpdateTrayTooltip();
        }

        private void RebuildMonitorRows()
        {
            _isUpdatingUi = true;
            _monitorsPanel.Children.Clear();
            _rowMap.Clear();

            if (_monitors.Count == 0)
            {
                _monitorsPanel.Children.Add(new TextBlock
                {
                    Text = "未检测到活动显示器。",
                    Foreground = BrushFromHex("#D8DEE9"),
                    Margin = new Thickness(0, 8, 0, 8)
                });
                _isUpdatingUi = false;
                return;
            }

            for (int i = 0; i < _monitors.Count; i++)
            {
                var m = _monitors[i];
                var block = new Border
                {
                    Background = BrushFromHex("#18FFFFFF"),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(12, 10, 12, 10),
                    Margin = new Thickness(0, 0, 0, 8)
                };

                var stack = new StackPanel();

                // Top info row: monitor name + HDR badge + percent & nits
                var topGrid = new Grid();
                topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var leftInfo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var nameText = new TextBlock
                {
                    Text = m.FriendlyName,
                    FontSize = 13,
                    FontWeight = FontWeights.Medium,
                    Foreground = BrushFromHex("#FFFFFF"),
                    VerticalAlignment = VerticalAlignment.Center
                };

                var badgeBorder = new Border
                {
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 1.5, 6, 1.5),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Background = m.HdrEnabled ? BrushFromHex("#2460CDFF") : BrushFromHex("#28FF8C69"),
                    BorderBrush = m.HdrEnabled ? BrushFromHex("#6660CDFF") : BrushFromHex("#66FF8C69"),
                    BorderThickness = new Thickness(1)
                };
                var badgeText = new TextBlock
                {
                    Text = m.HdrEnabled ? "HDR 开启" : (m.HdrSupported ? "HDR 未开启" : "不支持 HDR"),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = m.HdrEnabled ? BrushFromHex("#60CDFF") : BrushFromHex("#FFA07A")
                };
                badgeBorder.Child = badgeText;

                leftInfo.Children.Add(nameText);
                leftInfo.Children.Add(badgeBorder);
                Grid.SetColumn(leftInfo, 0);
                topGrid.Children.Add(leftInfo);

                var rightInfo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
                var valText = new TextBlock
                {
                    Text = string.Format("{0}%", m.SliderPercent),
                    FontSize = 18,
                    FontWeight = FontWeights.Bold,
                    Foreground = BrushFromHex("#60CDFF"),
                    VerticalAlignment = VerticalAlignment.Bottom
                };
                var nitsText = new TextBlock
                {
                    Text = string.Format("{0} nits", m.Nits),
                    FontSize = 11.5,
                    Foreground = BrushFromHex("#9BA3B4"),
                    Margin = new Thickness(6, 0, 0, 2),
                    VerticalAlignment = VerticalAlignment.Bottom
                };
                rightInfo.Children.Add(valText);
                rightInfo.Children.Add(nitsText);
                Grid.SetColumn(rightInfo, 1);
                topGrid.Children.Add(rightInfo);

                stack.Children.Add(topGrid);

                // Slider
                var slider = new Slider
                {
                    Minimum = 0,
                    Maximum = 100,
                    SmallChange = 1,
                    LargeChange = 1,
                    TickFrequency = 1,
                    IsSnapToTickEnabled = true,
                    Value = m.SliderPercent,
                    IsEnabled = m.HdrEnabled,
                    Margin = new Thickness(0, 8, 0, 8)
                };

                string monitorKey = m.Key;
                slider.ValueChanged += delegate(object s, RoutedPropertyChangedEventArgs<double> e)
                {
                    if (_isUpdatingUi) return;
                    MonitorRowControls ctrl;
                    if (_rowMap.TryGetValue(monitorKey, out ctrl))
                    {
                        int newPct = (int)Math.Round(e.NewValue);
                        ApplyBrightness(ctrl.Info, newPct, false);
                    }
                };
                stack.Children.Add(slider);

                // Quick preset buttons
                var presets = new WrapPanel { IsEnabled = m.HdrEnabled };
                presets.Children.Add(CreatePresetPill("夜间 0%", 0, m));
                presets.Children.Add(CreatePresetPill("25%", 25, m));
                presets.Children.Add(CreatePresetPill("日常 50%", 50, m));
                presets.Children.Add(CreatePresetPill("75%", 75, m));
                presets.Children.Add(CreatePresetPill("最亮 100%", 100, m));
                stack.Children.Add(presets);

                if (!m.HdrEnabled)
                {
                    var tip = new TextBlock
                    {
                        Text = "提示：请先按 Win + Alt + B 开启系统 HDR 后即可调节 SDR 内容亮度。",
                        FontSize = 11,
                        Foreground = BrushFromHex("#FFA07A"),
                        Margin = new Thickness(0, 6, 0, 0),
                        TextWrapping = TextWrapping.Wrap
                    };
                    stack.Children.Add(tip);
                }

                block.Child = stack;
                _monitorsPanel.Children.Add(block);

                var rowCtrl = new MonitorRowControls
                {
                    Info = m,
                    NameText = nameText,
                    BadgeBorder = badgeBorder,
                    BadgeText = badgeText,
                    ValueText = valText,
                    NitsText = nitsText,
                    Slider = slider,
                    PresetsPanel = presets
                };
                _rowMap[m.Key] = rowCtrl;
            }

            _isUpdatingUi = false;
        }

        private void ApplyBrightness(MonitorSdrInfo monitor, int percent, bool updateSliderControl)
        {
            if (monitor == null || !monitor.HdrEnabled) return;
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;

            // Instant off-thread commit (finalValue=1 with ~60Hz coalescing for zero-lag response)
            if (_brightnessWorker != null)
            {
                _brightnessWorker.Enqueue(monitor, percent);
            }
            else
            {
                DisplayApi.SetMonitorPercent(monitor, percent, true);
            }

            if (IsVisible)
            {
                MonitorRowControls row;
                if (_rowMap.TryGetValue(monitor.Key, out row))
                {
                    _isUpdatingUi = true;
                    if (updateSliderControl)
                    {
                        row.Slider.Value = percent;
                    }
                    row.ValueText.Text = string.Format("{0}%", percent);
                    row.NitsText.Text = string.Format("{0} nits", DisplayApi.PercentToNits(percent));
                    _isUpdatingUi = false;
                }
            }

            ScheduleTrayTooltipUpdate();
        }

        private void SetAllHdrMonitorsPercent(int percent)
        {
            if (_monitors.Count == 0 || _monitorsDirty)
            {
                RefreshMonitors(false);
            }
            bool anyHdr = false;
            for (int i = 0; i < _monitors.Count; i++)
            {
                if (_monitors[i].HdrEnabled)
                {
                    ApplyBrightness(_monitors[i], percent, true);
                    anyHdr = true;
                }
            }
            if (_osdWindow != null)
            {
                if (anyHdr)
                {
                    _osdWindow.ShowLevel(percent);
                }
                else
                {
                    _osdWindow.ShowHdrOffHint();
                }
            }
        }

        private void StepAllHdrMonitors(int deltaPercent, bool showOsd)
        {
            StepAllHdrMonitors(deltaPercent, showOsd, false);
        }

        private void StepAllHdrMonitors(int deltaPercent, bool showOsd, bool isContinuousHold)
        {
            if (!isContinuousHold && (_monitors.Count == 0 || _monitorsDirty || (showOsd && (DateTime.UtcNow - _lastSyncUtc).TotalMilliseconds > 2500)))
            {
                RefreshMonitors(false);
            }
            int? lastPercent = null;
            for (int i = 0; i < _monitors.Count; i++)
            {
                var m = _monitors[i];
                if (m.HdrEnabled)
                {
                    int target = m.SliderPercent + deltaPercent;
                    if (target < 0) target = 0;
                    if (target > 100) target = 100;
                    ApplyBrightness(m, target, true);
                    lastPercent = target;
                    _lastSyncUtc = DateTime.UtcNow;
                }
            }
            if (showOsd && _osdWindow != null)
            {
                if (lastPercent.HasValue)
                {
                    _osdWindow.ShowLevel(lastPercent.Value);
                }
                else
                {
                    _osdWindow.ShowHdrOffHint();
                }
            }
        }

        private void UpdateTrayTooltip()
        {
            if (_notifyIcon == null) return;
            for (int i = 0; i < _monitors.Count; i++)
            {
                if (_monitors[i].HdrEnabled)
                {
                    string txt = string.Format("SDR 亮度: {0}% ({1} nits) - {2}",
                        _monitors[i].SliderPercent, _monitors[i].Nits, _monitors[i].FriendlyName);
                    if (txt.Length > 63) txt = txt.Substring(0, 63);
                    _notifyIcon.Text = txt;
                    return;
                }
            }
            _notifyIcon.Text = "HDR → SDR 亮度调节器 (HDR 未开启)";
        }

        private void OnThumbDragStarted(object sender, DragStartedEventArgs e)
        {
            _isUserDragging = true;
        }

        private void OnThumbDragCompleted(object sender, DragCompletedEventArgs e)
        {
            _isUserDragging = false;
            if (_brightnessWorker != null) _brightnessWorker.Flush();
            ScheduleTrayTooltipUpdate();
        }

        private void OnCardMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left && !(e.OriginalSource is Thumb) && !(e.OriginalSource is RepeatButton))
            {
                try
                {
                    double oldLeft = Left;
                    double oldTop = Top;
                    DragMove();
                    if (Math.Abs(Left - oldLeft) > 2 || Math.Abs(Top - oldTop) > 2)
                    {
                        _hasMovedManually = true;
                    }
                }
                catch { }
            }
        }

        private void OnTogglePinClick(object sender, RoutedEventArgs e)
        {
            _isPinned = !_isPinned;
            _pinButton.Opacity = _isPinned ? 1.0 : 0.55;
            _pinButton.ToolTip = _isPinned
                ? "已置顶常驻桌面（点击取消置顶）"
                : "切换窗口置顶常驻（当前：失焦自动收起）";
        }

        private void OnWindowDeactivated(object sender, EventArgs e)
        {
            if (!_isPinned && !_isUserDragging)
            {
                Hide();
            }
        }

        private void OnWindowMouseWheel(object sender, MouseWheelEventArgs e)
        {
            int step = e.Delta > 0 ? 1 : -1;
            StepAllHdrMonitors(step, false);
            e.Handled = true;
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && !_isPinned)
            {
                Hide();
                e.Handled = true;
            }
        }

        private void ExitApplication()
        {
            try
            {
                if (_hwndSource != null)
                {
                    UnregisterHotKey(_hwndSource.Handle, HOTKEY_ID_TOGGLE);
                    UnregisterHotKey(_hwndSource.Handle, HOTKEY_ID_UP);
                    UnregisterHotKey(_hwndSource.Handle, HOTKEY_ID_DOWN);
                }
            }
            catch { }

            try { Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged; } catch { }

            _holdThreadExit = true;
            _holdKeySignal.Set();
            if (_holdKeyThread != null)
            {
                try { _holdKeyThread.Join(200); } catch { }
            }
            try { _holdKeySignal.Close(); } catch { }
            if (_brightnessWorker != null)
            {
                _brightnessWorker.Dispose();
                _brightnessWorker = null;
            }
            if (_osdWindow != null)
            {
                _osdWindow.CloseOsd();
                _osdWindow = null;
            }
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
                _notifyIcon = null;
            }
            Application.Current.Shutdown();
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            brush.Freeze();
            return brush;
        }
    }

    public static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        private static EventWaitHandle _showExistingEvent;

        [STAThread]
        public static int Main(string[] args)
        {
            bool startHidden = false;
            // Optional CLI mode: HdrSdrBrightness.exe --get | --set <0-100> | --startup
            if (args != null && args.Length > 0)
            {
                string first = args[0].ToLowerInvariant();
                if (first == "--startup" || first == "--tray" || first == "--hidden")
                {
                    startHidden = true;
                }
                else
                {
                    return RunCli(args);
                }
            }

            try { SetProcessDPIAware(); } catch { }

            bool createdNew;
            _showExistingEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\HdrSdrBrightness_ShowFlyoutEvent", out createdNew);
            if (!createdNew)
            {
                // Signal already running tray instance to pop up its flyout (unless started silently at boot)
                if (!startHidden)
                {
                    _showExistingEvent.Set();
                }
                return 0;
            }

            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var win = new SliderFlyoutWindow();

            // Background listener to summon window when user double-clicks the .exe again
            ThreadPool.RegisterWaitForSingleObject(
                _showExistingEvent,
                delegate { app.Dispatcher.BeginInvoke(new Action(win.ShowAndFocusFlyout)); },
                null,
                -1,
                false);

            if (startHidden)
            {
                // Create HWND and register global hotkeys quietly in system tray
                win.EnsureInitialized();
            }
            else
            {
                win.Show();
            }

            app.Run();
            return 0;
        }

        private static int RunCli(string[] args)
        {
            try { AttachConsole(-1); } catch { }
            string cmd = args[0].ToLowerInvariant();
            var monitors = DisplayApi.GetMonitors();
            if (cmd == "--get" || cmd == "-g")
            {
                for (int i = 0; i < monitors.Count; i++)
                {
                    var m = monitors[i];
                    Console.WriteLine(string.Format("[{0}] {1} | HDR={2} | SDR={3}% ({4} nits, raw={5})",
                        i, m.FriendlyName, m.HdrEnabled ? "ON" : "OFF", m.SliderPercent, m.Nits, m.RawSdrWhiteLevel));
                }
                return 0;
            }

            if ((cmd == "--set" || cmd == "-s") && args.Length >= 2)
            {
                int pct;
                if (!int.TryParse(args[1], out pct) || pct < 0 || pct > 100)
                {
                    Console.Error.WriteLine("请输入 0 到 100 之间的百分比数值，例如: HdrSdrBrightness.exe --set 50");
                    return 1;
                }

                int updated = 0;
                for (int i = 0; i < monitors.Count; i++)
                {
                    if (monitors[i].HdrEnabled)
                    {
                        int err = DisplayApi.SetMonitorPercent(monitors[i], pct, true);
                        if (err == 0) updated++;
                    }
                }
                Console.WriteLine(string.Format("已将 {0} 台 HDR 显示器的 SDR 亮度更新为 {1}% ({2} nits)",
                    updated, pct, DisplayApi.PercentToNits(pct)));
                return updated > 0 ? 0 : 2;
            }

            Console.WriteLine("用法:");
            Console.WriteLine("  HdrSdrBrightness.exe            启动悬浮滑块与系统托盘应用");
            Console.WriteLine("  HdrSdrBrightness.exe --get      查看当前显示器 HDR 与 SDR 亮度");
            Console.WriteLine("  HdrSdrBrightness.exe --set 50   命令行直接设置 SDR 亮度百分比 (0-100)");
            return 0;
        }
    }
}
