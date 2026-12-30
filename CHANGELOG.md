# 更新日志 (Changelog)

## v1.6.0 (2026-12-30)

从根源上彻底解决 OSD 滑块动画“冻结 130–166 ms 后瞬移跳格”的帧率瓶颈：

- **定位两大实锤根因**：
  1. 原版 `_holdKeyTimer` 运行在 `DispatcherPriority.Input`（优先级高于 WPF `Render`），长按时直接饿死 WPF 渲染线程，导致录屏逐帧呈现 `24 → 31 (卡 133ms) → 42 (卡 133ms) → 47 (卡 166ms) → 55`。
  2. 实测当前双屏混合刷新率（`60 Hz + 240 Hz`）下 WPF `CompositionTarget.Rendering` 仅能输出 **`31.8 FPS`**（最大卡顿 **`129.3 ms`**）。
- **独立线程原生 Win32 + DIBSection `BitBlt` 120 FPS OSD 渲染器**（`BrightnessOsdWindow.cs`）：完全脱离 WPF 渲染管线，预渲染静态底图与太阳图标，每帧仅重绘进度条、圆点与 ClearType 数字并直接 `BitBlt` 到 Win11 原生 `DWMWCP_ROUND` 硬件圆角窗口；显示期间启用 `timeBeginPeriod(1)` 精准 `8 ms (120 FPS)` 驱动，隐藏时立即释放且 **0% CPU**；继续使用 `GetMonitorInfo(rcWork)` 物理像素确保精确居中靠下。
- **独立后台长按按键线程**（`Program.cs`）：将 `GetAsyncKeyState` 长按轮询移出 WPF 主线程，彻底消除 UI/渲染线程饥饿；悬浮窗关闭时完全零 WPF 调度开销。

## v1.5.1 (2026-12-30)

- **修复多屏/高 DPI（`3840×2160 @ 150%`）下 OSD 位置偏移左上角的问题**（`BrightnessOsdWindow.cs`）：改用 Win32 `GetMonitorInfo(rcWork)` + `GetWindowRect` 物理像素直算并仅在显示时定位一次，确保精确处于主屏正下方居中（实测 `centerX = 1920 / 3840`、`bottomGap = 84 px`）。
- **移除逐帧 `SetWindowPos` 位移与 `DwmExtendFrameIntoClientArea` 玻璃开销**（`BrightnessOsdWindow.cs`、`Program.cs`）：仅在短淡入/淡出期间更新 `LWA_ALPHA`，进度条滑动全程保持纯 GPU 零位移零遮罩渲染。

## v1.5.0 (2026-12-30)

彻底解决滑块与 OSD 动画在 `240 Hz` 高刷屏上软件渲染卡顿的底层瓶颈：

- **OSD 与悬浮窗全面切换至 Direct3D Tier 2 GPU 硬件加速**（`BrightnessOsdWindow.cs`、`Program.cs`）：移除强制 WPF 回退到 CPU 软件光栅化（`UpdateLayeredWindow`）的 `AllowsTransparency = true` 与 `DropShadowEffect`，改用 **Windows 11 原生 DWM 硬件圆角（`DWMWCP_ROUND`）+ 1px 硬件边框（`DWMWA_BORDER_COLOR`）+ 原生 DWM 阴影**。
- **零 CPU 拷贝的 GPU 淡入淡出与滑动**：OSD 使用 `WS_EX_LAYERED` + `SetLayeredWindowAttributes(LWA_ALPHA)` 统一透明合成与 `SetWindowPos` 像素级垂直滑入/滑出，配合 `CompositionTarget.Rendering` VSync 帧同步（隐藏时 `0% CPU`）。
- **移除圆角 `RectangleGeometry` 软裁剪遮罩**：进度条改用纯轴对齐矩形 + `TranslateTransform.X` 平移，杜绝每帧抗锯齿遮罩重绘，并启用 ClearType 清晰文字渲染。

## v1.4.0 (2026-12-30)

针对高刷显示器（实测 `240 Hz`）深度消除调光与 OSD 动画掉帧：

- **消除 `finalValue = 1` 高频提交导致的 `50.5 ms` 卡顿尖峰**（`DisplayApi.cs`）：实测 `15 ms (66 Hz)` 连续提交最大延迟达 **`50.50 ms`**（在 `240 Hz` 下相当于连续丢 12 帧），调整为 **`30 ms (~33 Hz)`** 稳态节流后平均延迟降至 **`1.86 ms`**（中位数 `0.69 ms`、最大 `7.75 ms`，尖峰降低 **6.5 倍**）；并新增 `Flush()`，松手或短按时**零等待立即提交**最终值。
- **VSync 帧同步 OSD 动画引擎**（`BrightnessOsdWindow.cs`）：改用 `CompositionTarget.Rendering` 驱动（仅在显示期间挂载，隐藏时 **0% CPU**），以帧率无关指数插值驱动进度条与圆点，原生适配 `60 / 120 / 240 Hz`。
- **零几何重绘与 Win11 滑入滑出动效**：进度条改用预裁剪 `Rectangle` + `TranslateTransform.X` 平移，消除圆角缩放重算与多余阴影层；新增向上滑入淡入（`110 ms`）与向下滑出淡出（`180 ms`）过渡，并在中途再次触发时平滑反转不闪烁。
- **降低主线程轮询开销**（`Program.cs`）：按键状态轮询由 `5 ms` 放宽至 `8 ms`，松手/拖完滑块自动触发 `Flush()`。

## v1.3.1 (2026-12-30)

- **长按调节改为两档恒定速度（弃用变速曲线）**（`Program.cs`）：短按精确 `±1%`；按住 `260 ms` 后维持第一版恒定速度 **`25 ms / 步`（`40%/s`）**；识别到持续长按（`>= 900 ms`）后切换至加速档 **`15 ms / 步`（`~66%/s`）**，全程保持 `1%` 步进精度、松手即停。

## v1.3.0 (2026-12-30)

- **OSD 滑块与进度条零延迟直驱渲染**（`BrightnessOsdWindow.cs`）：移除每步重置的 `DoubleAnimation` 追赶动画、预缓存 `"0"–"100"` 字符串、开启 `UseLayoutRounding` / `SnapsToDevicePixels` / `TextFormattingMode.Display`，并以单一稳态计时器替代反复 `Stop/Start`，确保连续调节时圆点与进度条 1:1 紧贴亮度变化。
- **全面精细化到 `1%` 步进**：移除 `5%` 大步长，全局热键、悬浮窗滑块 `LargeChange` 与滚轮微调全部统一为精确的 `±1%`（`4 nits`）。
- **新增原生级长按连续调节交互**（`Program.cs`）：为亮度热键启用 `MOD_NOREPEAT` 消除系统重复按键抖动，并搭配轻量的 `GetAsyncKeyState` 按住状态检测（单点精确 `1%`，长按 `260 ms` 后按 `25 ms`/步丝滑连调 ≈ `40%/s`，松手即停，无需安装底层键盘钩子）。

## v1.2.0 (2026-12-30)

大幅提升亮度调节的跟手度与连贯性，彻底消除「按完快捷键要等一会才变亮/变暗」的延迟：

- **修复 `finalValue = 0` 导致的视觉延迟**：Windows 11 24H2 下 `DisplayConfigSetDeviceInfo(0xFFFFFFEE, finalValue = 0)` 会被合成器视为暂态延后，原版叠加 `180 ms` 防抖定时器会导致连按热键或拖动滑块期间画面几乎不动、停手后才突然跳变。现已改为**立即提交 `finalValue = 1`**（实测单次仅约 `2.1 ms`）。
- **新增后台最新值合并工作线程**（`AsyncBrightnessController`）：UI 线程与热键处理 `< 0.1 ms` 返回，单次按键零等待立即生效；连续拖动滑块或长按热键时自动合并中间值并按 `~60 Hz`（`16 ms` 间隔）平滑节流，防止 GPU/DWM 命令队列堆积卡顿。
- **OSD 指示器零重排优化**：移除 WPF 透明窗口上触发软件着色器模糊的 `DropShadowEffect`，改为轻量双层圆角阴影边框；进度条由 `Width` 动画改为 GPU 友好的 `ScaleTransform.ScaleX` + `TranslateTransform.X`，消除逐帧 Measure/Arrange 布局抖动并缓存窗口定位。
- **减少多余同步与 IPC 开销**：托盘 Tooltip 改为防抖更新（避免连按热键时反复触发 `Shell_NotifyIconW` 跨进程调用），悬浮窗隐藏时跳过不可见控件刷新，并监听 `SystemEvents.DisplaySettingsChanged` 自动响应显示器插拔与 HDR 开关切换。

## v1.1.0 (2026-12-23)

- **新增 Win11 风格底部居中亮度 OSD 指示器**（`BrightnessOsdWindow.cs`）：类似 Windows 笔记本调节屏幕亮度时在屏幕中下方显示的亮度条（矢量太阳图标 + 冰蓝进度条与圆点 + 数值百分比）。
- 支持 `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT`：**不抢占游戏/编辑器焦点、不出现在 Alt+Tab、鼠标点击可穿透**。
- 接入平滑淡入（`95ms`）/ 停留（`1.5s`）/ 淡出（`260ms`）与进度条缓动动画；连续按 `Ctrl + Page Up / Page Down` 自动续期不闪烁。
- 当未开启 HDR 时按下亮度热键，OSD 会温和提示 `请先开启 HDR (Win+Alt+B)`。
- 快捷键调节前自动防抖同步系统最新亮度（间隔 > `600ms` 时读取一次），防止在系统设置里手动改动后热键基准过期。
- 托盘右键预设菜单切换亮度时也会同步弹出 OSD 指示器。

## v1.0.0 (2026-12-22)

首个正式发布版本：

- 实现基于 Windows CCD API (`DisplayConfigGetDeviceInfo` / `DisplayConfigSetDeviceInfo`) 的 HDR 模式下 SDR 内容亮度读取与写入（`80–480 nits`）。
- 支持拖动实时预览 (`finalValue = 0`) + 松手/防抖持久化提交 (`finalValue = 1`)。
- 实现 Windows 11 Fluent 深色风格悬浮滑块窗口，支持失焦自动收起与图钉置顶常驻两种模式。
- 内置 5 档快捷预设（`0%` / `25%` / `50%` / `75%` / `100%`）、鼠标滚轮微调（`±2%`）及托盘右键快捷菜单。
- 支持全局热键：`Ctrl + Page Up`（`+5%`）、`Ctrl + Page Down`（`-5%`）、`Ctrl + Alt + B`（呼出/隐藏），并在热键被占用时于状态栏给出精确提示。
- 新增 `--startup` / `--tray` 静默托盘启动模式及 `--get` / `--set <0-100>` 命令行接口。
- 制作并内嵌 `16×16 ~ 256×256` 多分辨率应用图标 `app.ico`，提供图标生成器源码 `tools/GenerateIcon.cs`。
- 提供 `scripts/install-shortcuts.ps1` 与 `scripts/uninstall-shortcuts.ps1` 一键配置/移除桌面快捷方式与开机自启动。
