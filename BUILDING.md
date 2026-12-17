# 构建与测试

[返回使用说明](README.md) · [更新日志](CHANGELOG.md) · [第三方组件](THIRD-PARTY-NOTICES.md)

## 准备环境

在 Windows 10 或 11 x64 上安装 Git 和 [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)。以下命令使用 PowerShell。首次还原需要能访问 NuGet 或已缓存项目依赖。

```powershell
git clone https://github.com/South-Brid/FpsOverlay.git
Set-Location -LiteralPath .\FpsOverlay
New-Item -ItemType Directory -Path .\tools -Force | Out-Null
```

需要采集帧率时，从 [PresentMon Releases](https://github.com/GameTechDev/PresentMon/releases) 下载 2.x 的 x64 命令行程序，放入刚创建的 `tools` 目录。1.1.2 使用 `PresentMon-2.6.1-x64.exe` 验证。保留一份匹配 `PresentMon*.exe` 的工具即可。

项目会把工具复制到构建输出目录。没有 PresentMon 时，仍可编译程序并使用示例数据检查设置窗口和悬浮窗样式。

## 编译和运行

在含有 `FpsOverlay.csproj` 的目录中执行以下命令。

```powershell
dotnet build .\FpsOverlay.csproj -c Release
$app = '.\bin\Release\net9.0-windows\FpsOverlay.exe'
Start-Process -FilePath $app
```

托盘出现蓝色波形图标后双击打开设置。程序限制为单实例，调试前请先从托盘退出其他正在运行的版本。配置文件写入当前可执行文件所在的目录。

## 检查界面

下列命令使用固定的示例数据，不依赖游戏、传感器或管理员权限。运行前先退出常驻程序，避免它遮住测试窗口。

```powershell
$app = '.\bin\Release\net9.0-windows\FpsOverlay.exe'
New-Item -ItemType Directory -Path .\bin\checks -Force | Out-Null
Start-Process -FilePath $app -ArgumentList '--settings-test', '.\bin\checks\settings.png' -WorkingDirectory $PWD.Path -Wait
Start-Process -FilePath $app -ArgumentList '--render-test', '.\bin\checks\render' -WorkingDirectory $PWD.Path -Wait
```

- `--settings-test` 生成 `settings-0.png` 至 `settings-4.png`，分别对应外观、位置、显示项、热键和通用。测试使用默认配置。
- `--render-test` 生成四种样式在四档缩放下的 16 张图片，以及一张 `themes.png` 主题总览。
- `--font-test <目录>` 可另行生成字体对照图。

## 检查真实采集

- `--sensor-test <输出文件>` 连续读取两次传感器，将 CPU、GPU 和内存读数写入文件。缺失项目受硬件、驱动和运行权限影响。
- `--frames-test <进程 ID> <输出文件>` 使用独立的 PresentMon 会话采集约 4 秒，可与常驻程序同时运行。请确保输出文件的父目录已存在。输出包含采集状态、FPS、帧时间和低分位帧率，`samples=2/4` 表示四次采样中有两次读到了有效帧率。
- 源码仓库的 `test-game/tank.html` 可直接在浏览器中打开。按 1、2、3 切换限帧，按 P 切换压力模式，再对照游戏内读数和悬浮窗。浏览器可能由另一个同名进程出帧。

## 生成 Windows x64 版本

```powershell
dotnet publish .\FpsOverlay.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o .\bin\publish\FpsOverlay
```

该命令生成依赖 .NET 9 桌面运行时的单文件主程序。PresentMon 仍作为独立工具放在 `tools` 中。打包前检查该目录的程序是否存在，并保留发布所需的依赖项。

制作标准 ZIP 时，把 `README.md`、`BUILDING.md`、`CHANGELOG.md`、`LICENSE`、`THIRD-PARTY-NOTICES.md` 和说明中引用的 `preview` 图片放到主程序旁。压缩包顶层目录为 `FpsOverlay`。不要包含本机的 `settings.json`、采集日志或可选驱动安装程序。解压到空目录后再运行一次界面与采集检查。

## 数据来源

- **帧率**由 `FrameSource.cs` 从 PresentMon 标准输出解析。优先使用前台进程，其次考虑同名进程或桌面合成器。切换统计进程会清空历史。
- **1% Low 和 0.1% Low** 取最近最多 2,048 个帧时间样本，按从短到长排序，再分别用 1,000 除以第 99 和第 99.9 百分位的帧时间（毫秒）。曲线保留最近最多 90 帧。
- **硬件读数**由 `Sensors.cs` 通过 LibreHardwareMonitor 获取。程序优先尝试 NVIDIA 和 AMD 显卡，必要时使用库的通用枚举接口。系统内存用量由 Windows API 读取。

## 源码导航

| 文件 | 职责 |
| --- | --- |
| `Program.cs`、`TrayApp.cs` | 启动入口、托盘菜单、热键、采集调度、显示时机与窗口定位 |
| `OverlayWindow.cs` | Win32 分层窗口、鼠标穿透和桌面拖动 |
| `Renderer.cs`、`Theme.cs` | GDI+ 绘制、四套布局和六套配色 |
| `SettingsForm.cs`、`SettingsPages.cs` | WinForms 设置窗口、各页选项与托盘状态同步 |
| `SettingsButton.cs`、`SettingsInputs.cs` | 按钮、滑块、百分比输入和下拉框 |
| `SettingsPreview.cs`、`Assets/` | 示例预览、昼夜背景、定位交互和程序图标 |
| `AppSettings.cs`、`Snapshot.cs` | 配置读写、采集快照和示例数据 |
