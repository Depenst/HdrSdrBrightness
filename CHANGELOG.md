# 更新日志 (Changelog)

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
