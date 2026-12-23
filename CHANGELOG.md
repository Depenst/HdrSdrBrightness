# 更新日志 (Changelog)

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
