<p align="center">
  <img src="resources/screenshots/header.svg" alt="SlimMonitor — Windows hardware monitor" width="100%">
</p>

<p align="center">
  <a href="README.md">简体中文</a>　|　<strong>English</strong>　|　<a href="https://github.com/Serlyra520/SlimMonitor/releases/latest">Latest release</a>　|　<a href="https://github.com/Serlyra520/SlimMonitor/issues">Report an issue</a>
</p>

**SlimMonitor** puts live hardware readings on the Windows desktop and taskbar. Keep an eye on temperatures, power and frame rates, or press **Ctrl + F1** to hide the overlay. Open the monitor log to compare two readings at the same point in time.

![Adaptive layout on light, dark and mixed backgrounds with sample data](resources/screenshots/smart-style.png)

## Download

Windows 10 or 11 x64. Installation and monitoring require administrator privileges. Automatic startup is optional in all packages. Enable it under **Settings → System**.

| Package | Best for | Runtime |
| --- | --- | --- |
| [Light installer](https://github.com/Serlyra520/SlimMonitor/releases/latest/download/SlimMonitor-Setup-x64.exe) | Most PCs and upgrades | Checks for the .NET 8 Desktop Runtime |
| [Offline installer](https://github.com/Serlyra520/SlimMonitor/releases/latest/download/SlimMonitor-Setup-Offline-x64.exe) | Offline PCs | Included |
| [Portable ZIP](https://github.com/Serlyra520/SlimMonitor/releases/latest/download/SlimMonitor-win-x64.zip) | Running from a writable folder | [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/8.0) |

> [!IMPORTANT]
> **Upgrading from LiteMonitor**　Export any samples you want to keep, then exit the old app from the tray. Either installer replaces compatible, registered LiteMonitor builds previously distributed by this project. Launch SlimMonitor once to migrate settings, custom themes and startup preferences. The original data stays in place.

The installed app runs from `%ProgramFiles%\SlimMonitor`. The first time it creates `%LOCALAPPDATA%\SlimMonitor`, it copies settings and history files from `%LOCALAPPDATA%\LiteMonitor`. Existing SlimMonitor data is preserved. Legacy history is kept as files and does not appear in the session log.

For portable use, extract the entire archive and run `SlimMonitor.exe`. To migrate a portable copy, turn off its automatic startup, quit and copy `settings.json`, `TrafficHistory.json` and your custom themes under `resources\themes` into the new folder. Re-enable automatic startup if needed.

## Set up your overlay

New profiles use **Click Through** by default. Right-click the SlimMonitor tray icon and open **Settings → Main Panel**. Turn off **Click Through** to drag the overlay.

- **Auto layout** groups readings vertically or arranges them in a horizontal strip with one or two rows and optional progress bars. Use **Free layout** to position and resize individual readings.
- **Taskbar** has its own labels, units and order. Use the eye buttons in **Monitor Items** to hide labels or units without losing custom text. In **Auto layout**, hide group titles for a more compact panel.
- **Smart style** adapts the overlay to the background. Turn it off to select a theme, adjust opacity or edit the theme. The overlay shortcut can be changed or disabled in **Main Panel**.

![Overlay settings](resources/screenshots/settings-en.png)

## Choose metrics and review trends

Use **Monitor Items → Metric library** to add sensors, storage readings, memory counters, battery health, network latency or per-process usage. Availability depends on your hardware and drivers. Some CPU temperatures require PawnIO. Check its status under **System** and restart SlimMonitor after installation.

FPS, frame time, 1% Low and 0.1% Low use Windows graphics events. The active foreground process takes priority when it renders continuously. Otherwise the busiest rendering window may be selected, including animated wallpapers.

![CPU and GPU load comparison with sample data](resources/screenshots/log-en.png)

Right-click the tray icon and open **Monitor log** to review readings or stop recording. Select another metric with matching units to compare it on the same chart. Click the graph to pin a point, use the arrow keys to navigate and press Esc to release it.

New profiles start recording in memory by default. Closing the log window keeps recording active. Samples stay in memory until exit. **Export to CSV or LOG before quitting.** Change the interval, buffer size and retention period under **System → Monitor log**. At either limit the oldest samples are removed.

## Updates

SlimMonitor checks this repository for a new stable release once a day by default. Disable automatic checks under **System** or check manually in **About**. Click the notification to visit GitHub. Downloads and installation are manual.

## Credits

Developed and maintained by [Serlyra](https://github.com/Serlyra520). Forked from [LiteMonitor by Diorser](https://github.com/Diorser/LiteMonitor).

[Build guide](docs/build.md)　[MIT License](LICENSE)　[Third-party components](resources/licenses/Components.txt)　[Manrope font license](resources/licenses/Manrope.txt)

© 2026 Serlyra / SlimMonitor　　© 2025 Diorser / LiteMonitor Project
