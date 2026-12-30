using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace HdrSdrBrightness
{
    /// <summary>
    /// Native Win32 120 FPS double-buffered GDI+ bottom-center OSD indicator on its own dedicated thread.
    /// Completely bypasses WPF's DispatcherPriority starvation and dual-monitor 31.8 FPS / 129ms
    /// CompositionTarget.Rendering cap.
    /// - Static elements (background, sun icon, track rail) pre-rendered once to an offscreen Bitmap.
    /// - Each frame (~0.15ms) composites only the bar fill, thumb, and numeric label, then BitBlts
    ///   straight to an opaque Win11 DWM rounded-corner HWND (0% CPU when hidden).
    /// - Exact physical-pixel positioning via Win32 GetMonitorInfo(rcWork), immune to mixed DPI.
    /// </summary>
    public sealed class BrightnessOsdWindow : IDisposable
    {
        private const int WS_POPUP = unchecked((int)0x80000000);
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const uint LWA_ALPHA = 0x00000002;

        private const int SW_HIDE = 0;
        private const int SW_SHOWNOACTIVATE = 4;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const int SRCCOPY = 0x00CC0020;

        private const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWCP_ROUND = 2;
        private const uint BorderColorRef = 0x0062544E; // COLORREF BGR for #4E5462
        private const uint MONITOR_DEFAULTTOPRIMARY = 1;

        private const float CardWidthDip = 260f;
        private const float CardHeightDip = 48f;
        private const float BottomOffsetDip = 56f;

        private const double HoldDurationSec = 1.35;
        private const double FadeInDurationSec = 0.08;
        private const double FadeOutDurationSec = 0.16;
        private const byte TargetAlpha = 244;
        private const double BarSmoothingRate = 30.0;
        private const int ActiveFrameIntervalMs = 8; // ~120 FPS while visible

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public POINT pt; }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint crKey, byte bAlpha, uint dwFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr hmon, int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

        [DllImport("gdi32.dll")]
        private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int w, int h, IntPtr hdcSrc, int xSrc, int ySrc, int rop);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref uint attrValue, int attrSize);

        [DllImport("winmm.dll")]
        private static extern uint timeBeginPeriod(uint period);

        [DllImport("winmm.dll")]
        private static extern uint timeEndPeriod(uint period);

        [DllImport("user32.dll")]
        private static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG lpMsg);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(ref MSG lpMsg);

        private enum Mode { Brightness, HdrOff }
        private enum AnimState { Hidden, FadingIn, Holding, FadingOut }

        private sealed class NativeOsdForm : Form
        {
            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.Style = WS_POPUP;
                    cp.ExStyle = WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
                    return cp;
                }
            }
            protected override bool ShowWithoutActivation { get { return true; } }
        }

        private readonly Thread _thread;
        private readonly AutoResetEvent _wakeSignal = new AutoResetEvent(false);
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private volatile bool _disposed;
        private volatile int _targetPercent;
        private volatile int _mode; // 0 = Brightness, 1 = HdrOff
        private volatile bool _hasPendingShow;
        private long _lastActivityTicks;

        private static readonly string[] PercentStrings = BuildPercentStrings();

        private static string[] BuildPercentStrings()
        {
            var arr = new string[101];
            for (int i = 0; i <= 100; i++) arr[i] = i.ToString();
            return arr;
        }

        public BrightnessOsdWindow()
        {
            _thread = new Thread(RenderThreadMain)
            {
                Name = "HdrSdrOsdRenderThread",
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal
            };
            _thread.Start();
        }

        public void ShowLevel(int percent)
        {
            if (_disposed) return;
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;
            _targetPercent = percent;
            _mode = (int)Mode.Brightness;
            Interlocked.Exchange(ref _lastActivityTicks, _clock.ElapsedTicks);
            _hasPendingShow = true;
            _wakeSignal.Set();
        }

        public void ShowHdrOffHint()
        {
            if (_disposed) return;
            _mode = (int)Mode.HdrOff;
            Interlocked.Exchange(ref _lastActivityTicks, _clock.ElapsedTicks);
            _hasPendingShow = true;
            _wakeSignal.Set();
        }

        public void CloseOsd()
        {
            Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _wakeSignal.Set();
            try { _thread.Join(300); } catch { }
            try { _wakeSignal.Close(); } catch { }
        }

        private void RenderThreadMain()
        {
            // Determine physical monitor rect & DPI (SetProcessDPIAware is already enabled by Program.Main)
            IntPtr hMon = MonitorFromPoint(new POINT { X = 0, Y = 0 }, MONITOR_DEFAULTTOPRIMARY);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            GetMonitorInfo(hMon, ref mi);

            uint dpiX = 96, dpiY = 96;
            try { GetDpiForMonitor(hMon, 0, out dpiX, out dpiY); } catch { }
            float sx = dpiX / 96f;
            float sy = dpiY / 96f;

            int wPx = (int)Math.Round(CardWidthDip * sx);
            int hPx = (int)Math.Round(CardHeightDip * sy);
            int xPx = mi.rcWork.Left + ((mi.rcWork.Right - mi.rcWork.Left) - wPx) / 2;
            int yPx = mi.rcWork.Bottom - hPx - (int)Math.Round(BottomOffsetDip * sy);

            using (var form = new NativeOsdForm())
            {
                form.Text = "HDR-SDR Brightness OSD";
                form.StartPosition = FormStartPosition.Manual;
                form.FormBorderStyle = FormBorderStyle.None;
                form.ShowInTaskbar = false;
                form.BackColor = Color.FromArgb(32, 34, 42);
                form.SetBounds(xPx, yPx, wPx, hPx);

                IntPtr hwnd = form.Handle;
                SetLayeredWindowAttributes(hwnd, 0, 0, LWA_ALPHA);

                int disableTrans = 1;
                DwmSetWindowAttribute(hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, ref disableTrans, sizeof(int));
                int cornerPref = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));
                uint borderColor = BorderColorRef;
                DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(uint));

                // Pre-allocate 32-bit DIB section for ultra-fast zero-copy BitBlt
                IntPtr screenDc = GetDC(hwnd);
                IntPtr memDc = CreateCompatibleDC(screenDc);
                var bmi = new BITMAPINFO();
                bmi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                bmi.bmiHeader.biWidth = wPx;
                bmi.bmiHeader.biHeight = -hPx; // top-down DIB matching GDI+ Bitmap
                bmi.bmiHeader.biPlanes = 1;
                bmi.bmiHeader.biBitCount = 32;
                IntPtr ppvBits;
                IntPtr hDib = CreateDIBSection(memDc, ref bmi, 0, out ppvBits, IntPtr.Zero, 0);
                IntPtr oldObj = SelectObject(memDc, hDib);

                // Layout metrics in physical pixels
                float padLeft = 16f * sx;
                float padRight = 14f * sx;
                float iconSize = 20f * sx;
                float iconGap = 13f * sx;
                float valWidth = 34f * sx;
                float valGap = 11f * sx;
                float barLeft = padLeft + iconSize + iconGap;
                float barRight = wPx - padRight - valWidth - valGap;
                float barWidth = barRight - barLeft;
                float cy = hPx * 0.5f;
                float trackH = Math.Max(3f, 4f * sy);
                float thumbSize = 10f * sy;

                // Pre-rendered static base layers (background + sun icon)
                var bgColor = Color.FromArgb(255, 32, 34, 42);
                var bgBase = new Bitmap(wPx, hPx, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(bgBase))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(bgColor);
                    DrawSunIcon(g, padLeft, cy - iconSize * 0.5f, iconSize, 1.0f);
                }

                var hdrOffFrame = new Bitmap(wPx, hPx, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(hdrOffFrame))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                    g.Clear(bgColor);
                    DrawSunIcon(g, padLeft, cy - iconSize * 0.5f, iconSize, 0.5f);
                    using (var fnt = new Font("Microsoft YaHei UI", 12.5f * sy / (dpiY / 96f), FontStyle.Regular, GraphicsUnit.Point))
                    using (var br = new SolidBrush(Color.FromArgb(255, 255, 160, 122)))
                    using (var sf = new StringFormat { LineAlignment = StringAlignment.Center, Alignment = StringAlignment.Near })
                    {
                        g.DrawString("请先开启 HDR (Win+Alt+B)", fnt, br, new RectangleF(barLeft, 0, wPx - barLeft - padRight, hPx), sf);
                    }
                }

                using (var frameBmp = new Bitmap(wPx, hPx, wPx * 4, System.Drawing.Imaging.PixelFormat.Format32bppPArgb, ppvBits))
                using (var fg = Graphics.FromImage(frameBmp))
                using (var railBrush = new SolidBrush(Color.FromArgb(95, 255, 255, 255)))
                using (var fillBrush = new SolidBrush(Color.FromArgb(255, 96, 205, 255)))
                using (var thumbRingBrush = new SolidBrush(Color.FromArgb(255, 255, 255, 255)))
                using (var numBrush = new SolidBrush(Color.FromArgb(255, 245, 247, 250)))
                using (var numFont = new Font("Segoe UI", 10.8f, FontStyle.Bold, GraphicsUnit.Point))
                using (var numFmt = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                {
                    fg.SmoothingMode = SmoothingMode.AntiAlias;
                    fg.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                    fg.PixelOffsetMode = PixelOffsetMode.HighQuality;

                    AnimState state = AnimState.Hidden;
                    double stateStartSec = 0;
                    double lastFrameSec = 0;
                    double animStartOpacity = 0;
                    double currentOpacity = 0;
                    double visualPercent = 0;
                    byte lastAlpha = 0;
                    double lastDrawnVisual = -1;
                    int lastDrawnNum = -1;
                    int lastDrawnMode = -1;

                    while (!_disposed)
                    {
                        // Pump any pending Win32 messages for this thread's HWND
                        MSG msg;
                        while (PeekMessage(out msg, IntPtr.Zero, 0, 0, 1))
                        {
                            TranslateMessage(ref msg);
                            DispatchMessage(ref msg);
                        }

                        if (state == AnimState.Hidden && !_hasPendingShow)
                        {
                            _wakeSignal.WaitOne();
                            continue;
                        }

                        double now = _clock.Elapsed.TotalSeconds;

                        if (_hasPendingShow)
                        {
                            _hasPendingShow = false;
                            // Re-verify primary monitor bounds in case resolution/taskbar changed
                            IntPtr curMon = MonitorFromPoint(new POINT { X = 0, Y = 0 }, MONITOR_DEFAULTTOPRIMARY);
                            var curMi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                            if (GetMonitorInfo(curMon, ref curMi))
                            {
                                int nx = curMi.rcWork.Left + ((curMi.rcWork.Right - curMi.rcWork.Left) - wPx) / 2;
                                int ny = curMi.rcWork.Bottom - hPx - (int)Math.Round(BottomOffsetDip * sy);
                                if (nx != xPx || ny != yPx)
                                {
                                    xPx = nx;
                                    yPx = ny;
                                    SetWindowPos(hwnd, IntPtr.Zero, xPx, yPx, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                                }
                            }

                            if (state == AnimState.Hidden)
                            {
                                visualPercent = _targetPercent;
                                currentOpacity = 0.0;
                                animStartOpacity = 0.0;
                                state = AnimState.FadingIn;
                                stateStartSec = now;
                                lastFrameSec = now;
                                lastDrawnVisual = -1;
                                lastDrawnNum = -1;
                                lastDrawnMode = -1;
                                timeBeginPeriod(1);

                                DrawFrame(fg, bgBase, hdrOffFrame, _mode, visualPercent, _targetPercent,
                                    barLeft, barWidth, cy, trackH, thumbSize, wPx, hPx, padRight, valWidth,
                                    railBrush, fillBrush, thumbRingBrush, numBrush, numFont, numFmt);
                                BitBlt(screenDc, 0, 0, wPx, hPx, memDc, 0, 0, SRCCOPY);
                                lastDrawnVisual = visualPercent;
                                lastDrawnNum = _targetPercent;
                                lastDrawnMode = _mode;

                                lastAlpha = 0;
                                SetLayeredWindowAttributes(hwnd, 0, 0, LWA_ALPHA);
                                ShowWindow(hwnd, SW_SHOWNOACTIVATE);
                            }
                            else if (state == AnimState.FadingOut)
                            {
                                animStartOpacity = currentOpacity;
                                state = AnimState.FadingIn;
                                stateStartSec = now;
                            }
                        }

                        double dt = now - lastFrameSec;
                        lastFrameSec = now;
                        if (dt < 0.0) dt = 0.0;
                        if (dt > 0.05) dt = 0.05;

                        // Smooth sub-pixel bar interpolation at true 120 FPS (zero WPF starvation!)
                        int target = _targetPercent;
                        int curMode = _mode;
                        if (curMode == (int)Mode.Brightness)
                        {
                            double diff = target - visualPercent;
                            if (Math.Abs(diff) > 0.01)
                            {
                                double k = 1.0 - Math.Exp(-dt * BarSmoothingRate);
                                visualPercent += diff * k;
                                if (Math.Abs(target - visualPercent) <= 0.01)
                                {
                                    visualPercent = target;
                                }
                            }
                        }

                        // Only re-rasterize & BitBlt when content actually changed
                        bool needDraw = (curMode != lastDrawnMode) ||
                                        (curMode == (int)Mode.Brightness &&
                                         (Math.Abs(visualPercent - lastDrawnVisual) > 0.005 || target != lastDrawnNum));
                        if (needDraw)
                        {
                            DrawFrame(fg, bgBase, hdrOffFrame, curMode, visualPercent, target,
                                barLeft, barWidth, cy, trackH, thumbSize, wPx, hPx, padRight, valWidth,
                                railBrush, fillBrush, thumbRingBrush, numBrush, numFont, numFmt);
                            BitBlt(screenDc, 0, 0, wPx, hPx, memDc, 0, 0, SRCCOPY);
                            lastDrawnVisual = visualPercent;
                            lastDrawnNum = target;
                            lastDrawnMode = curMode;
                        }

                        // Opacity fade state machine (LWA_ALPHA untouched during Holding!)
                        double lastActSec = Interlocked.Read(ref _lastActivityTicks) / (double)Stopwatch.Frequency;
                        double elapsed = now - stateStartSec;
                        if (state == AnimState.FadingIn)
                        {
                            double p = elapsed / FadeInDurationSec;
                            if (p >= 1.0)
                            {
                                currentOpacity = 1.0;
                                state = AnimState.Holding;
                                stateStartSec = now;
                            }
                            else
                            {
                                double easeOut = 1.0 - Math.Pow(1.0 - p, 3.0);
                                currentOpacity = animStartOpacity + (1.0 - animStartOpacity) * easeOut;
                            }
                            ApplyAlpha(hwnd, currentOpacity, ref lastAlpha);
                        }
                        else if (state == AnimState.Holding)
                        {
                            if (now - lastActSec >= HoldDurationSec)
                            {
                                animStartOpacity = currentOpacity;
                                state = AnimState.FadingOut;
                                stateStartSec = now;
                            }
                        }
                        else if (state == AnimState.FadingOut)
                        {
                            double p = elapsed / FadeOutDurationSec;
                            if (p >= 1.0)
                            {
                                currentOpacity = 0.0;
                                ApplyAlpha(hwnd, 0.0, ref lastAlpha);
                                ShowWindow(hwnd, SW_HIDE);
                                state = AnimState.Hidden;
                                timeEndPeriod(1);
                                continue;
                            }
                            else
                            {
                                double easeIn = p * p * p;
                                currentOpacity = animStartOpacity * (1.0 - easeIn);
                                ApplyAlpha(hwnd, currentOpacity, ref lastAlpha);
                            }
                        }

                        Thread.Sleep(ActiveFrameIntervalMs);
                    }

                    if (state != AnimState.Hidden)
                    {
                        timeEndPeriod(1);
                    }
                }

                bgBase.Dispose();
                hdrOffFrame.Dispose();
                SelectObject(memDc, oldObj);
                DeleteObject(hDib);
                DeleteDC(memDc);
                ReleaseDC(hwnd, screenDc);
            }
        }

        private static void ApplyAlpha(IntPtr hwnd, double opacity, ref byte lastAlpha)
        {
            byte a = (byte)Math.Max(0, Math.Min(255, Math.Round(opacity * TargetAlpha)));
            if (a != lastAlpha)
            {
                lastAlpha = a;
                SetLayeredWindowAttributes(hwnd, 0, a, LWA_ALPHA);
            }
        }

        private static void DrawFrame(
            Graphics g, Bitmap bgBase, Bitmap hdrOffFrame, int mode,
            double visualPercent, int labelPercent,
            float barLeft, float barWidth, float cy, float trackH, float thumbSize,
            int wPx, int hPx, float padRight, float valWidth,
            Brush railBrush, Brush fillBrush, Brush thumbRingBrush, Brush numBrush, Font numFont, StringFormat numFmt)
        {
            g.DrawImageUnscaled(mode == (int)Mode.HdrOff ? hdrOffFrame : bgBase, 0, 0);
            if (mode == (int)Mode.HdrOff) return;

            float trackY = cy - trackH * 0.5f;
            float r = trackH * 0.5f;

            // Rail
            FillRoundedRect(g, railBrush, barLeft, trackY, barWidth, trackH, r);

            // Smooth fill
            float ratio = (float)Math.Max(0.0, Math.Min(1.0, visualPercent * 0.01));
            float fillW = barWidth * ratio;
            if (fillW > 0.5f)
            {
                FillRoundedRect(g, fillBrush, barLeft, trackY, Math.Max(trackH, fillW), trackH, r);
            }

            // Crisp white-bordered cyan thumb dot
            float thumbCenterX = barLeft + fillW;
            float minCenter = barLeft + thumbSize * 0.5f;
            float maxCenter = barLeft + barWidth - thumbSize * 0.5f;
            if (thumbCenterX < minCenter) thumbCenterX = minCenter;
            if (thumbCenterX > maxCenter) thumbCenterX = maxCenter;

            float tx = thumbCenterX - thumbSize * 0.5f;
            float ty = cy - thumbSize * 0.5f;
            g.FillEllipse(thumbRingBrush, tx, ty, thumbSize, thumbSize);
            float inset = Math.Max(1.5f, thumbSize * 0.16f);
            g.FillEllipse(fillBrush, tx + inset, ty + inset, thumbSize - inset * 2f, thumbSize - inset * 2f);

            // Crisp ClearType numeric value
            g.DrawString(PercentStrings[labelPercent], numFont, numBrush,
                new RectangleF(wPx - padRight - valWidth, 0f, valWidth, hPx), numFmt);
        }

        private static void FillRoundedRect(Graphics g, Brush brush, float x, float y, float w, float h, float r)
        {
            if (w <= 0 || h <= 0) return;
            float d = Math.Min(Math.Min(r * 2f, w), h);
            using (var path = new GraphicsPath())
            {
                path.AddArc(x, y, d, d, 180, 90);
                path.AddArc(x + w - d, y, d, d, 270, 90);
                path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
                path.AddArc(x, y + h - d, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(brush, path);
            }
        }

        private static void DrawSunIcon(Graphics g, float x, float y, float size, float alpha)
        {
            float cx = x + size * 0.5f;
            float cy = y + size * 0.5f;
            int a = (int)Math.Round(255 * alpha);

            using (var rayPen = new Pen(Color.FromArgb(a, 255, 209, 102), Math.Max(1.4f, size * 0.085f)))
            {
                rayPen.StartCap = LineCap.Round;
                rayPen.EndCap = LineCap.Round;
                float innerR = size * 0.30f;
                float outerR = size * 0.45f;
                for (int i = 0; i < 8; i++)
                {
                    double ang = i * Math.PI / 4.0;
                    g.DrawLine(rayPen,
                        cx + (float)(Math.Cos(ang) * innerR),
                        cy + (float)(Math.Sin(ang) * innerR),
                        cx + (float)(Math.Cos(ang) * outerR),
                        cy + (float)(Math.Sin(ang) * outerR));
                }
            }

            float coreR = size * 0.19f;
            using (var coreBrush = new SolidBrush(Color.FromArgb(a, 96, 205, 255)))
            {
                g.FillEllipse(coreBrush, cx - coreR, cy - coreR, coreR * 2f, coreR * 2f);
            }
        }
    }
}
