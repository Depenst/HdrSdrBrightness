# HDR → SDR 亮度调节器 (`HdrSdrBrightness`)

[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-0078D4?logo=windows)](#环境要求)
[![Runtime](https://img.shields.io/badge/Dependency-Zero%20(.NET%20Framework%204.x)-2EA44F)](#快速开始)
[![License](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

一个专为 **Windows 10 / 11 开启 HDR 后快速调节 SDR 内容亮度（SDR White Level）** 打造的轻量级悬浮滑块与系统托盘工具。

无需反复打开「设置 → 系统 → 屏幕 → HDR」，也无需安装沉重的 Electron / 第三方运行时——单文件仅 **~92 KB**，零外部依赖，开箱即用，并与 Windows 系统设置滑块 **1:1 双向实时同步**。

---

## 功能亮点

- **原生双向同步**：基于 Windows CCD 显示配置 API（`QueryDisplayConfig` / `DisplayConfigGetDeviceInfo` / `DisplayConfigSetDeviceInfo`），无需管理员权限即可实时读取与调节每台 HDR 显示器的 SDR 内容亮度。
- **即时跟手调光引擎**：内置独立后台合并工作线程（`AsyncBrightnessController`），单次调节与松手立即以 `finalValue = 1` 提交给 DWM（中位数 `0.69 ms`），连续按住热键或拖动滑块时自动执行最新值合并并以 `~33 Hz`（`30 ms`）稳态节流，消除高刷屏上的 `50 ms` 提交卡顿尖峰。
- **多种快捷操作方式**：
  - **右下角悬浮滑块**：左键点击系统托盘图标即可弹出/隐藏，默认失焦自动收起（类似系统音量弹窗）。
  - **桌面常驻置顶**：点击卡片右上角 `📌` 图钉按钮可固定置顶在桌面任意位置，按住空白处自由拖拽。
  - **鼠标滚轮微调**：悬停在滑块窗口上滚动滚轮，按 `±1%` 精细微调。
  - **一键预设档位**：内置 `夜间 0%`、`25%`、`日常 50%`、`75%`、`最亮 100%` 五档快捷按钮（托盘右键菜单同步提供）。
  - **全局快捷键**：
    - `Ctrl + Page Up`：SDR 亮度 `+1%`（按住 `260 ms` 后恒定 `40%/s`，持续长按 `900 ms` 后自动加速至 `~66%/s`，松手即停）
    - `Ctrl + Page Down`：SDR 亮度 `-1%`（按住 `260 ms` 后恒定 `40%/s`，持续长按 `900 ms` 后自动加速至 `~66%/s`，松手即停）
    - `Ctrl + Alt + B`：呼出 / 隐藏亮度悬浮窗
- **Win11 风格亮度 OSD 指示器**：通过快捷键或托盘预设调节亮度时，在屏幕**水平居中靠下**位置显示独立线程驱动的原生 Win32 + GDI+ 双缓冲亮度条（`120 FPS` `BitBlt`，脱离 WPF 渲染限制，隐藏时 **0% CPU**），配备矢量太阳图标、平滑进度条与圆点、ClearType 数值与原生 DWM 圆角，**不抢焦点、鼠标可穿透**，1.35 秒无操作平滑淡出；若当前未开启 HDR，会温和提示先按 `Win+Alt+B` 开启 HDR。
- **多显示器支持**：自动枚举所有活动显示器并显示 friendly name 与 HDR 状态徽章，支持同时控制多台 HDR 显示器。
- **静默开机自启**：支持 `--startup` / `--tray` 参数，开机后直接静默驻留系统托盘并立即注册全局热键，不弹窗打扰桌面。
- **命令行接口（CLI）**：方便结合 AutoHotkey、Stream Deck、批处理脚本或快捷指令实现自动化调节。

---

## 快捷键与参数速查

### 全局快捷键

| 快捷键 | 功能 |
| :--- | :--- |
| `Ctrl + Page Up` | 所有 HDR 显示器的 SDR 亮度 `+1%`（长按连续丝滑调节，松手即停） |
| `Ctrl + Page Down` | 所有 HDR 显示器的 SDR 亮度 `-1%`（长按连续丝滑调节，松手即停） |
| `Ctrl + Alt + B` | 呼出 / 隐藏亮度滑块悬浮窗 |
| 窗口内滚轮上 / 下 | SDR 亮度 `±1%` 精细微调 |
| `Esc` | 未置顶时隐藏悬浮窗 |

> 若某组热键被其他软件占用，窗口底部状态栏会明确提示被占用的组合键；左键点击系统托盘图标仍可随时呼出控制面板。

### 命令行与启动参数

```powershell
# 正常启动（弹出悬浮窗并驻留系统托盘；若已在运行则唤醒已有实例）
.\HdrSdrBrightness.exe

# 静默启动到系统托盘（推荐用于开机自启动）
.\HdrSdrBrightness.exe --startup

# 查询当前所有活动显示器的 HDR 状态与 SDR 亮度
.\HdrSdrBrightness.exe --get

# 直接设置所有 HDR 显示器的 SDR 亮度百分比（0–100）
.\HdrSdrBrightness.exe --set 50
```

`--get` 输出示例：

```text
[0] Pro 27UD-10 | HDR=ON | SDR=54% (296 nits, raw=3700)
```

---

## 环境要求

- **操作系统**：Windows 10（1809+）或 Windows 11（已实测 Windows 11 24H2 / Build 26100）
- **显示器**：已连接支持 HDR 的显示器，并在系统中开启 HDR（快捷开关：`Win + Alt + B`）
- **运行环境**：Windows 自带 `.NET Framework 4.x`（无需额外安装任何运行时）
- **权限要求**：普通用户权限即可，无需管理员提权

---

## 快速开始

### 方式一：直接下载发布包（推荐）

1. 前往本仓库 **Releases** 页面，下载最新的 `HdrSdrBrightness-v1.6.0-win-x64.zip`。
2. 解压到一个固定目录（例如 `C:\Tools\HdrSdrBrightness\`，避免之后移动位置导致快捷方式失效）。
3. 双击 `HdrSdrBrightness.exe` 即可运行。
4. （可选）右键运行 `scripts\install-shortcuts.ps1`（或在 PowerShell 中执行）可一键创建**桌面快捷方式**与**开机静默自启动**：
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\scripts\install-shortcuts.ps1
   ```
   如需卸载快捷方式与自启动：
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\scripts\uninstall-shortcuts.ps1
   ```

### 方式二：从源码编译

无需安装 Visual Studio 或 .NET SDK——只需使用 Windows 系统自带的 C# 编译器 `csc.exe`：

```bat
build.bat
```

编译成功后会在当前目录生成内嵌高清图标的 `HdrSdrBrightness.exe`。

如需重新生成多分辨率图标 `app.ico`，可运行：

```bat
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /out:GenerateIcon.exe /r:System.Drawing.dll tools\GenerateIcon.cs
GenerateIcon.exe app.ico
del GenerateIcon.exe
```

---

## 技术原理

| 项目 | 说明 |
| :--- | :--- |
| **读取 SDR 白电平** | 公开 API `DisplayConfigGetDeviceInfo`，类型 `DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL (11)` |
| **读取 HDR 状态** | 公开 API `DisplayConfigGetDeviceInfo`，类型 `DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO (9)` |
| **写入 SDR 白电平** | 内部 CCD API `DisplayConfigSetDeviceInfo`，类型 `0xFFFFFFEE`（`DISPLAYCONFIG_DEVICE_INFO_SET_SDR_WHITE_LEVEL`） |
| **数值映射** | 滑块 `0% ~ 100%` 线性对应 `SDRWhiteLevel = 1000 ~ 6000`（步进 `50`），即物理亮度 **`80 ~ 480 nits`**（每 `1%` = `4 nits`） |
| **提交标志** | 统一在后台合并工作线程立即提交 `finalValue = 1`（实测单次约 `2.1 ms`，~60 Hz 节流避免 DWM 队列堆积）；`finalValue = 0` 在 Windows 11 24H2 上可能延后应用导致视觉延迟 |

公式：

```text
raw = 1000 + percent × 50
nits = raw × 80 ÷ 1000 = 80 + percent × 4
```

> **兼容性说明**：`0xFFFFFFEE` 属于微软未公开（Undocumented）的内部 CCD 消息类型（知名开源工具 Twinkle Tray、Monitorian 亦使用相同机制）。目前在 Windows 10 及 Windows 11 24H2 上均实测稳定可用，但未来大版本 Windows 更新理论上存在接口调整的可能。

---

## 项目结构

```text
HdrSdrBrightness/
├── DisplayApi.cs                # Windows CCD 显示配置 API 封装与后台最新值合并工作线程
├── BrightnessOsdWindow.cs       # 独立线程原生 Win32 120 FPS 双缓冲 OSD 指示器（BitBlt、不抢焦点、点击穿透）
├── Program.cs                   # WPF Fluent 悬浮窗 UI、托盘图标、全局热键与 CLI 入口
├── app.ico                      # 多分辨率应用图标（16/24/32/48/64/128/256 px）
├── build.bat                    # 零依赖一键编译脚本（调用系统内置 csc.exe）
├── tools/
│   └── GenerateIcon.cs          # 可复现的多分辨率 ICO 图标生成器源码
├── scripts/
│   ├── install-shortcuts.ps1    # 一键创建桌面快捷方式与开机静默自启动
│   └── uninstall-shortcuts.ps1  # 一键移除桌面快捷方式与开机自启动
├── LICENSE                      # MIT 开源许可证
├── CHANGELOG.md                 # 版本更新日志
└── README.md                    # 项目说明文档
```

---

## 常见问题（FAQ）

**Q：拖动滑块没反应 / 显示「HDR 未开启」？**
请先按 `Win + Alt + B` 或在 Windows「设置 → 系统 → 屏幕」中开启 HDR。若在非 HDR 模式下，系统不会应用 SDR White Level。

**Q：为什么和系统音量/亮度滑块不一样，不用管理员权限？**
该工具直接通过用户态 Win32 CCD API 与当前交互桌面会话通信，因此无需管理员权限即可生效。

**Q：按 `Ctrl + Page Up / Page Down` 没反应？**
1. 检查系统托盘确认程序正在运行。
2. 呼出悬浮窗查看底部状态栏是否提示热键被其他应用占用。
3. 若当前前台为以**管理员权限**运行的全屏游戏或软件，受 Windows UIPI 安全机制限制，普通权限程序可能无法捕获其焦点下的部分热键。

**Q：如何完全退出程序？**
点击系统托盘图标右键 → 选择「**退出**」。

**Q：如何取消开机自启动？**
运行 `scripts\uninstall-shortcuts.ps1`，或手动删除以下文件：
`%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\HDR-SDR 亮度调节器.lnk`

---

## English Summary

**HdrSdrBrightness** is a lightweight, zero-dependency Windows 10/11 system tray & floating slider utility for adjusting the **HDR → SDR content brightness** slider (SDR white level, `80–480 nits`) quickly and smoothly.

- **Single ~92 KB binary** built with built-in `.NET Framework 4.x` (`build.bat`, no Visual Studio required).
- **1:1 sync with Windows Settings** via CCD API (`DisplayConfigGetDeviceInfo` / `DisplayConfigSetDeviceInfo` `0xFFFFFFEE`), off-thread coalescing worker committing `finalValue = 1` immediately (~2.1 ms per call, ~60 Hz pacing) for instant feedback.
- **Global hotkeys**: `Ctrl + Page Up` (`+1%`), `Ctrl + Page Down` (`-1%`) with smooth hold-to-adjust repeat, `Ctrl + Alt + B` (toggle flyout), plus mouse wheel (`±1%`) and 5 preset pills.
- **Silent startup & CLI**: `--startup` (tray-only), `--get`, `--set <0-100>`.
- **Multi-monitor aware** with pin-to-top floating card mode.

---

## 许可证

本项目基于 [MIT License](LICENSE) 开源。
