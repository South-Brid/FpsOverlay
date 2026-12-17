# FpsOverlay 性能悬浮窗

在游戏画面上显示帧率和硬件状态的 Windows 悬浮窗。基于开源的 [PresentMon](https://github.com/GameTechDev/PresentMon)（帧率）和 [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)（硬件传感器）。

- **不注入游戏进程**：悬浮窗是一个普通的置顶透明窗口，帧率来自系统的 ETW 事件，不碰游戏内存。
- **不依赖显卡厂商接口读帧率**：NVIDIA、AMD、Intel 显卡的帧率走同一条路径。
- **占用低**：没有用 WPF 或浏览器内核，1 秒刷新时常驻内存约 20 MB，CPU 占用接近 0。

![四种样式之一：详细面板](preview/style-d-detail.png)

## 功能

| 功能 | 说明 |
|---|---|
| 监控项 | FPS、帧时间和曲线、1% Low；CPU 占用 / 温度 / 功耗；GPU 占用 / 温度 / 功耗 / 风扇 / 显存；内存 |
| 四种样式 | A 横条、B 竖排面板、C 极简角标、D 详细面板 |
| 六套主题 | 暗夜、浅色、霓虹、琥珀、深海、高对比，强调色可单独指定 |
| 位置 | 九个预设位置，或解锁后用鼠标拖到任意位置再锁定 |
| 多显示器 | 固定在指定的屏幕，或跟随前台窗口所在的屏幕 |
| 外观 | 字体大小 60%–250%（边框随内容自动伸缩）、底板不透明度 |
| 热键 | 显示/隐藏、切换样式、切换位置，可改可清除 |
| 其他 | 仅在全屏游戏时显示、刷新间隔、开机自启 |

### 样式

| A 横条 | C 极简角标 |
|---|---|
| ![A](preview/style-a-bar.png) | ![C](preview/style-c-mini.png) |

| B 竖排面板 | D 详细面板 |
|---|---|
| ![B](preview/style-b-panel.png) | ![D](preview/style-d-detail.png) |

### 主题

每一行是一套主题，分别放在深色和浅色背景上：

![主题总览](preview/themes.png)

### 设置窗口

![设置窗口](preview/settings-page-0.png)

## 下载和使用

系统要求：Windows 10 / 11（64 位），并安装 [.NET 9 桌面运行时](https://dotnet.microsoft.com/download/dotnet/9.0)。

1. 在 [Releases](https://github.com/South-Brid/FpsOverlay/releases) 下载 `FpsOverlay-vX.Y.Z-win-x64.zip` 并解压。
2. 运行 `FpsOverlay.exe`。程序驻留在系统托盘，悬浮窗默认显示在屏幕上。
3. 右键托盘图标打开「设置…」。设置保存在程序目录的 `settings.json`。

默认热键：

| 热键 | 作用 |
|---|---|
| Ctrl + Shift + O | 显示 / 隐藏悬浮窗 |
| Ctrl + Shift + S | 切换到下一个样式 |
| Ctrl + Shift + P | 切换预设位置 |

### CPU 温度和功耗

这两项需要读取 CPU 的 MSR 寄存器，必须同时满足：

1. 安装 [PawnIO](https://pawnio.eu/) 驱动（LibreHardwareMonitor 使用的内核驱动）。
2. 以管理员身份运行本程序（托盘菜单里有「以管理员身份重启」）。

不满足时这两项显示为 `--`，其他读数不受影响。帧率、GPU 读数、内存都不需要管理员权限。

### 调整位置

托盘菜单点「解锁位置（可拖动）」，或在设置的「位置」页勾选解锁。解锁后悬浮窗带一圈彩色边框，用鼠标拖到合适的位置，再锁定。锁定后鼠标点击会穿透到游戏。

## 工作原理

- **帧率**：以子进程方式启动 PresentMon 命令行版，从它的标准输出读取每一帧的 CSV 记录。选取前台窗口所属进程的帧；前台是多进程程序（Chromium、Electron）时取同名进程中出帧的那个；都没有时回退到桌面合成器（dwm）。
- **硬件传感器**：LibreHardwareMonitorLib。只加载 CPU 和独立显卡（NVIDIA / AMD）的部分，以减少内存占用。
- **悬浮窗**：Win32 分层窗口，GDI+ 渲染到位图后整体提交，支持逐像素透明。

## 已知限制

- 只在 NVIDIA 独显 + Intel 核显的笔记本上实际测试过；AMD 显卡和纯核显机器的传感器路径没有实测。
- 独占全屏（非无边框全屏）的游戏里，置顶窗口可能不显示，请改用无边框全屏。
- 带内核级反作弊的游戏可能拦截 PawnIO 驱动或 ETW 采集，属于这类方案的共同限制。
- 多个程序同时出帧时，帧率取的是前台窗口所属进程，不一定是你眼睛正在看的那个窗口。

## 从源码构建

需要 [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)。

```powershell
git clone https://github.com/South-Brid/FpsOverlay.git
cd FpsOverlay
dotnet build -c Release
```

第三方可执行文件不在仓库里。帧率功能需要自行下载 [PresentMon 2.x 命令行版](https://github.com/GameTechDev/PresentMon/releases)（文件名形如 `PresentMon-2.6.1-x64.exe`），放到项目的 `tools` 目录，构建时会复制到输出目录。

打包成单文件：

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o publish
```

### 测试用小游戏

`test-game/tank.html` 是一个单文件的坦克小游戏，自带帧率显示、限帧（按 1 / 2 / 3）和压力模式（按 P），用浏览器打开后可以拿它的读数和悬浮窗对照。

### 代码结构

| 文件 | 内容 |
|---|---|
| `TrayApp.cs` | 托盘图标、热键、采集线程、显示时机和定位 |
| `OverlayWindow.cs` | 分层窗口、鼠标穿透和拖动 |
| `Renderer.cs` | 四种样式的布局和绘制 |
| `Theme.cs` | 主题配色定义 |
| `FrameSource.cs` | 启动 PresentMon 并统计帧率 |
| `Sensors.cs` | LibreHardwareMonitor 封装 |
| `SettingsForm.cs` | 设置窗口 |
| `AppSettings.cs` | 设置项和读写 |

## 许可证

本项目自身的代码以 [MIT 许可证](LICENSE) 发布。

使用和附带的第三方组件遵循各自的许可证，见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
