# 第三方组件

本项目使用或随发布包分发以下第三方组件，它们各自遵循自己的许可证。

## LibreHardwareMonitorLib

- 来源：https://github.com/LibreHardwareMonitor/LibreHardwareMonitor
- 许可证：Mozilla Public License 2.0（https://www.mozilla.org/MPL/2.0/）
- 用法：通过 NuGet 引用，未修改，编译进发布的可执行文件。

## PresentMon

- 来源：https://github.com/GameTechDev/PresentMon
- 许可证：MIT
- 用法：发布包的 `tools` 目录里附带官方发布的命令行版可执行文件，未修改。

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

- 来源：https://pawnio.eu/ ，https://github.com/namazso/PawnIO.Setup
- 用法：不随本项目分发。读取 CPU 温度和功耗时由 LibreHardwareMonitorLib 调用，需要用户自行安装。
