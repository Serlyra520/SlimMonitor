# 构建 SlimMonitor

使用 .NET 8 SDK 编译 Windows x64 程序。Windows 上的安装包构建需要 Python 3.9 或更高版本和 NSIS 3。将 `makensis.exe` 加入 PATH，或通过环境变量 `MAKENSIS` 指定路径。

```powershell
dotnet build SlimMonitor.sln -c Release
python installer/build.py
python installer/build.py --offline
python installer/build.py --portable
```

三个发行文件均输出到 `bin`。安装版使用项目中的 `SlimMonitorInstalled` 构建属性，便携版使用程序目录保存设置。修改图标源文件 [app.svg](../resources/assets/app.svg) 后，安装 librsvg 的 `rsvg-convert` 并运行 `python installer/icon.py` 生成多尺寸 ICO。

## 发布前检查

[项目文件](https://github.com/Serlyra520/SlimMonitor/blob/master/SlimMonitor.csproj) 中的 Version 作为更新比较依据，GitHub 正式版标签使用 `v` 加相同版本号。FileVersion 使用对应的四段数字。更新检查只读取本仓库的最新正式版。

```powershell
dotnet run --project test/监控回归 -c Release -- --release
dotnet run --project test/监控回归 -c Release -- --ui
```

第一条命令使用本地响应检查版本比较、请求失败和设置迁移。第二条命令需要可交互的 Windows 桌面。
