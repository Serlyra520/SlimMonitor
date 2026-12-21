<p align="center">
  <img src="resources/screenshots/header.svg" alt="SlimMonitor — Windows hardware monitor" width="100%">
</p>

<p align="center">
  <strong>简体中文</strong>　｜　<a href="README.en.md">English</a>　｜　<a href="https://github.com/Serlyra520/SlimMonitor/releases/latest">下载最新版</a>　｜　<a href="docs/metrics.md">指标指南</a>　｜　<a href="https://github.com/Serlyra520/SlimMonitor/issues">反馈问题</a>
</p>

**SlimMonitor** 是一款轻量的 Windows 桌面与任务栏硬件监控工具。把温度、功耗和帧率放到屏幕一角，按 **Ctrl + F1** 随时隐藏或显示。想知道游戏在哪一刻掉帧，可以打开监控日志，回看帧率、负载和温度的变化。

![同一套监控布局在浅色、深色和混合背景下的效果，使用示例数据](resources/screenshots/smart-style.png)

## 下载与安装

支持 **Windows 10 / 11 x64**，安装和运行需要管理员权限。首次使用推荐轻量安装版。

| 下载 | 适合场景 | 运行时 |
| --- | --- | --- |
| [轻量安装版](https://github.com/Serlyra520/SlimMonitor/releases/latest/download/SlimMonitor-Setup-x64.exe) | 日常使用、从旧安装版升级 | 安装时检查 .NET 8 桌面运行时 |
| [离线安装版](https://github.com/Serlyra520/SlimMonitor/releases/latest/download/SlimMonitor-Setup-Offline-x64.exe) | 离线电脑或不方便单独安装运行时 | 已内置 |
| [便携版](https://github.com/Serlyra520/SlimMonitor/releases/latest/download/SlimMonitor-win-x64.zip) | 解压到可写目录，运行 `SlimMonitor.exe` | 需要 [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/8.0) |

> [!IMPORTANT]
> **从 LiteMonitor 升级**　先导出需要保留的监控日志，再从托盘退出旧版。已有本项目早期 LiteMonitor 安装版的用户可直接运行新版安装包，无需先卸载。首次启动会复制旧设置、自定义主题和历史数据文件，原件保留。请启动一次 SlimMonitor 以完成开机启动迁移。[查看兼容范围和便携版迁移方法](docs/install.md)

## 让监控适应桌面

<table>
<tr>
<td width="48%"><img src="resources/screenshots/automatic.png" alt="双列自动布局示例"></td>
<td>

**自动布局**　纵向可隐藏分组标题，紧凑排列读数。横向支持单行、双行和进度条，宽度不足时自动换行。

**自由布局**　拖动指标，调整大小、样式和位置，保存多套布局。

**任务栏**　单独设置名称、单位和顺序，桌面浮窗可以保持另一套配置。

</td>
</tr>
</table>

右键浮窗、任务栏监控区或托盘图标打开菜单。进入 **设置面板 → 监控浮窗**，可以修改快捷键、开启鼠标穿透或边缘吸附。智能调整样式会根据背景调整配色、字号、缩放和透明度，不保存屏幕图像。关闭后可手动调整主题。

[紧凑排列](resources/screenshots/compact.png)　[横向进度条](resources/screenshots/horizontal-bars.png)　[自由画布](resources/screenshots/canvas.png)　[八款主题](resources/screenshots/themes.png)　[主题编辑器](resources/screenshots/designer.png)

## 选取指标，回看变化

在 **设置面板 → 监控项 → 指标库** 中添加指标。点击名称或单位旁的眼睛按钮即可单独隐藏，再次点击恢复原来的文字。[查看显示设置](docs/metrics.md#名称单位与分组)

| 类别 | 常用指标 |
| --- | --- |
| 处理器与显卡 | 使用率、温度、频率、功耗、显存、风扇转速 |
| 游戏 | 实时 FPS、帧时间、1% Low、0.1% Low |
| 内存与存储 | 内存占用、提交量、磁盘活动时间、读写速度、剩余空间 |
| 网络与进程 | 上传、下载、延迟、丢包率、指定进程的资源占用 |
| 设备传感器 | 主板温度、水泵、电池健康度及硬件提供的其他读数 |

帧率通过 Windows 图形事件采集。多个应用同时渲染时，优先显示持续渲染的前台应用。部分 CPU 温度需要 PawnIO，在 **硬件与系统** 查看驱动状态，安装后重启 SlimMonitor。[读取条件与统计口径](docs/metrics.md)

![监控日志中的 CPU 与 GPU 使用率对比，使用示例数据](resources/screenshots/log.png)

**右键 → 监控日志 → 开始记录**。选择指标和时间范围，可叠加同单位的第二条曲线。点击曲线固定时间点，用左右方向键逐点查看。日志默认关闭，开启后只保留本次运行的内存记录。**退出前手动导出 CSV 或 LOG**，关闭日志窗口仍会继续记录。

<details>
<summary>查看设置面板、指标库和更新入口</summary>

![监控浮窗设置](resources/screenshots/settings.png)
![指标库](resources/screenshots/library.png)
![硬件与系统](resources/screenshots/system.png)

</details>

[v0.2 修订版测试范围](https://github.com/Serlyra520/SlimMonitor/blob/master/docs/reports/2026-12-21-v0.2-hotfix.md)

## 版本更新

默认每天自动检查一次本仓库的正式发布版。可在 **设置面板 → 硬件与系统** 关闭检查，或在 **关于 SlimMonitor** 中手动检查。发现新版后点击提示前往 GitHub，选择安装包自行更新。程序不会自动下载或运行安装包。

## 作者与许可

由 [Serlyra](https://github.com/Serlyra520) 开发维护，基于 [Diorser 的 LiteMonitor](https://github.com/Diorser/LiteMonitor) 分叉。感谢原作者及上游贡献者。

[构建指南](docs/build.md)　[MIT License](LICENSE)　[第三方组件与许可](resources/licenses/Components.txt)　[Manrope 字体许可](resources/licenses/Manrope.txt)

© 2026 Serlyra / SlimMonitor　　© 2025 Diorser / LiteMonitor Project
