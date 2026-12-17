# 第三方组件

下表区分主程序依赖、独立工具和可选驱动。版本以 FpsOverlay 1.1.1 的项目文件和标准 Windows x64 包为准。

| 组件 | 版本 | 提供方式 | 用途 |
| --- | --- | --- | --- |
| LibreHardwareMonitorLib | 0.9.6 | 通过 NuGet 引用，随主程序打包 | CPU、GPU 和显存等硬件读数 |
| PresentMon CLI | 2.6.1 x64 | 标准包的 `tools` 目录 | 通过 ETW 采集帧数据 |
| PawnIO | 可选 | 标准包不含安装程序 | 在支持的硬件上读取 CPU 温度和功耗 |

从 GitHub 下载源码时，需另行准备 PresentMon 才能采集帧率。具体步骤见[构建与测试](BUILDING.md)。

## LibreHardwareMonitorLib

上游项目为 [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)，使用 [Mozilla Public License 2.0](https://www.mozilla.org/MPL/2.0/)。FpsOverlay 使用未修改的 [LibreHardwareMonitorLib 0.9.6](https://www.nuget.org/packages/LibreHardwareMonitorLib/0.9.6)。

## PresentMon

[PresentMon](https://github.com/GameTechDev/PresentMon) 使用 MIT 许可证。标准包附带未修改的 `tools/PresentMon-2.6.1-x64.exe`，由主程序以子进程方式启动。以下为许可证原文。

```
Copyright (C) 2017-2024 Intel Corporation

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## PawnIO

需要 CPU 温度和功耗读数时，可从 [PawnIO 官网](https://pawnio.eu/) 获取驱动，或查阅[安装程序项目](https://github.com/namazso/PawnIO.Setup)。本地整合包附带的 `PawnIO_setup.exe` 需要手动运行。FpsOverlay 不会自动安装驱动。
