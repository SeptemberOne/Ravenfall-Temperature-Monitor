# Ravenfall Temperature Monitor (v1.2.0)

A compact, Speccy-inspired Windows hardware inventory and real-time temperature monitoring utility in a Steam-style dark theme.

## Features
- **Compact No-Scroll Summary View**: Displays OS, CPU, RAM, Motherboard, Graphics, and Storage specs (selectable & copyable with `Ctrl+C` or right-click → Copy) with live color-coded temperature readouts (`#A4D007` cool, `#E5A93B` warm, `#D94126` hot).
- **Steam-Style Dark Theme**: Native dark title bar and dark-mode context menus.
- **Docked Taskbar Overlay**: Transparent, borderless two-line CPU / GPU readout vertically centered inside the Windows taskbar with horizontal drag positioning, position lock, and right-click `Open Temp Monitor` / `Hide taskbar temps` / `Exit`.
- **Close-to-Tray**: Closing the main window (`X`) hides it to the single app tray icon so monitoring and overlays keep running in the background. Use `Exit` from the tray or overlay right-click menu to quit completely.
- **Floating Mini-Pill Overlay**: Optional borderless, always-on-top, draggable pill overlay.
- **Persistent Settings**: Saves toggle states, overlay positions, and window size to `%LOCALAPPDATA%\RavenfallPcTemp\settings.json`.

## Requirements
- **Windows 10 / 11 (x64)**
- **Administrator privileges** (requested automatically via `app.manifest` for low-level hardware sensors)
- **PawnIO driver** for full CPU and motherboard sensor access (`winget install PawnIO`)

## Download
Grab the standalone executable from the [Releases](https://github.com/SeptemberOne/Ravenfall-Temperature-Monitor/releases) page.

## Build from Source
Requires the **.NET 8 SDK**:

```powershell
dotnet build "RavenfallPcTemp\RavenfallPcTemp.csproj" -c Release

dotnet publish "RavenfallPcTemp\RavenfallPcTemp.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

## Credits
Developed by [Ravenfall Technologies](https://ravenfall.uk).
