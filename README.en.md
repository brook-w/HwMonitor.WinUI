# HwMonitor.WinUI

[简体中文](README.md) · English · [MIT](LICENSE)

I built this Windows app because I was unhappy with the lighting effects in MAXSUN Sync2, which sometimes ignored clicks. The stock fan utility also gave me too little control over the curve. My three radiator fans and three case fans share one hub. I wanted to tune their response while watching CPU temperature and actual RPM, then adjust the motherboard lighting in the same window.

This is an independent project with a Simplified Chinese interface. It has no affiliation with MAXSUN. This repository contains only the WinUI 3 implementation.

> **Check compatibility before downloading.** Hardware testing covers one MS-iCraft Z890 Pacific with the wiring below. Sensor access, fan control and RGB each have different requirements. The source builds without vendor files. Physical RGB output requires two matching third-party DLLs. On a new machine, start with monitoring only and leave login startup off.

![Live dashboard showing CPU history, fan channels and hardware readings](docs/dashboard.png)

## Tested system

| Component | Development and test configuration |
| --- | --- |
| OS | Windows 10 Pro for Workstations 22H2, x64, build 19045.6466 |
| Motherboard | MAXSUN MS-iCraft Z890 Pacific, BIOS E2.2D, ITE IT8613E Super I/O |
| CPU and cooling | Intel Core Ultra 7 270K Plus, ASUS ROG Ryujin series AIO |
| GPU | NVIDIA GeForce RTX 3080 Ti |
| Memory and storage | Acer BL.9BWWR.374, DDR5-6000, 2 × 16 GB. Crucial P3 Plus 1 TB (CT1000P3PSSD8) |
| Toolchain and driver | .NET SDK 11.0.101, win-x64, PawnIO installed and running |

Use this table as a reference for reproducing the setup. Other graphics cards, memory modules and drives may expose different metrics.

## Compatibility and risk

| Feature | Requirements and limits |
| --- | --- |
| Monitoring | [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) provides sensor readings. Other MAXSUN boards and other brands may expose a subset. Missing measurements do not imply zero. |
| Fan control | The app currently selects writable outputs only on `ITE IT8613E`. Manual control checks the chip, temperature and RPM feedback but **cannot verify wiring**. Automatic restore also requires a board name containing `Z890 Pacific` and valid RPM feedback. |
| RGB | Requires the matching ENE libraries, one device identified as `MAXSUN MOTHERBOARD LED ENE`, 264 LED positions and the expected effect layout. Other controllers require separate support. |

Many boards with a Super I/O chip are candidates for future support. Chip models, firmware, header mappings, voltage dividers and PWM ownership vary. **Do not assume every MAXSUN board or every Super I/O channel supports safe fan control.**

- On the tested system, `FAN 3` is CPU_FAN. It drives six fans through a hub with one tachometer signal. `FAN 2` reports pump RPM and is read-only. ASUS software controls the pump and the small fan inside the cooler. The same numbers may refer to different devices on your system.
- Keep firmware thermal protection enabled. Close competing control utilities. Verify the manual, physical wiring and tachometer readings before applying settings. Never identify a pump by stopping it. If readings become abnormal, use **全部交还主板** (return all channels to firmware) and verify that cooling recovers.
- Incorrect control may cause overheating, shutdown or hardware damage. Conflict detection, readback checks and stall recovery cannot cover incorrect wiring or a process crash. Evaluate these risks before use. The software is provided as is under the MIT license without a guarantee of compatibility or fitness for your hardware.

## Development and build

Use Windows x64 and the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0). The project targets Windows SDK 10.0.26100.0 and declares 10.0.19041.0 as the minimum OS version. Only the environment above has been tested. Initial restore requires access to NuGet.

```powershell
git clone https://github.com/brook-w/HwMonitor.WinUI.git
cd HwMonitor.WinUI
dotnet --version
dotnet restore HwMonitor.slnx
dotnet build HwMonitor.slnx -c Debug
dotnet publish src/HwMonitor.WinUI/HwMonitor.WinUI.csproj -c Release
```

- For debugging, open [`HwMonitor.slnx`](HwMonitor.slnx) in a compatible Visual Studio installation. The manifest requests administrator privileges. If the debugger cannot launch it, start the debug executable directly and accept the UAC prompt.
- Release produces one self-contained `publish\HwMonitor.exe`. WinUI resources and native dependencies extract into a user cache on first launch. SDK warning `NETSDK1244` refers to the full extraction mode used by this project.
- No sibling project is required. Skip the next section for monitoring and fan control.

## Optional RGB components

Obtain the matching x64 files from a vendor package you are authorized to use. Place both under `LocalEne\` in the repository root next to `HwMonitor.slnx`. Git ignores that directory. Verify them with `Get-FileHash .\LocalEne\*.dll -Algorithm SHA256` and run `dotnet publish src/HwMonitor.WinUI/HwMonitor.WinUI.csproj -c Release` again.

| DLL | SHA-256 |
| --- | --- |
| `AacHal_x64.dll` | `6AE18A6D75410A7826E92992FA74D9B4824FDC78D1E6C624372EFBCABCD246A5` |
| `SK_64.dll` | `D60FC0DE78CAE289B9A157A6D7177266BD338B47084C3AAD36EDB2B573549EA1` |

If both files are present, the local build embeds them. The renderer checks file hashes and device layout at runtime. Do not bypass a mismatch. These files are excluded from this repository and from its MIT license. Check redistribution rights for all embedded components before sharing a locally built EXE.

Effects include static, breathing, rainbow, off, color cycle, starry sky, wave, comet, audio, input activity and temperature response. Audio mode uses playback levels. Input mode responds to system input activity. Close other lighting controllers and select **RGB → 重新检测** (detect again) before applying an effect.

## Deployment and operation

1. Put the built `HwMonitor.exe` in a trusted, stable directory. Double-click and approve elevation. No separate .NET runtime is required. Hardware drivers are separate. If low-level readings are absent, check [PawnIO](https://pawnio.eu/) installation and hardware support.
2. Open **温度** (temperature) to inspect the 60-second plot, individual cores, fans and other devices. CPU package power includes core power. Uncalibrated voltage channels cannot be assumed to represent the 12 V or 5 V rails. The app does not infer whole-system power by adding CPU and GPU readings.
3. After verifying wiring, select **风扇调速** (fan control) and choose fixed duty or a six-point curve. **保存方案** saves a draft. **应用到当前通道** applies it. The CPU channel requests full duty at 90°C and other controllable channels at 75°C. These software thresholds are independent of processor thermal limits.
4. Optional CPU fan stop requests 0% after 10 seconds below 55°C. At 60°C restart normally begins at 20%. Rapid heating or a fault may raise the output. Some hubs still spin at 0% duty. Check RPM.
5. **设置** (settings) offers dark, light and system themes, minimize-to-tray and startup at login. X hides the window. Right-click the tray icon and choose **退出** to exit. Startup uses a per-user scheduled task. Disable it before moving the EXE and enable it again afterward.

Applied settings live in `%LOCALAPPDATA%\HwMonitor\applied.json`. Drafts use `fan-<channel>.json` in the same directory. UI preferences live under `HKCU\Software\HwMonitor`. Before changing boards or wiring, release control, disable startup, exit, then back up and move the old configuration out of the way. Exit before replacing the EXE during an upgrade.

## Technology and source map

Open the [solution](HwMonitor.slnx) to load the [WinUI project](src/HwMonitor.WinUI/). Start with [App.xaml.cs](src/HwMonitor.WinUI/App.xaml.cs). The main window and its partial classes share a view folder. Hardware control and Windows integration live in separate folders.

| Area | Implementation |
| --- | --- |
| Desktop and charts | C#, .NET 11, WinUI 3, XAML, Windows App SDK 2.7.2, Win2D 1.4.0, Windows SDK BuildTools 10.0.28000.3231. [Views](src/HwMonitor.WinUI/Views/) |
| Sensors and cooling | LibreHardwareMonitorLib 0.9.6, Super I/O, PWM, piecewise linear interpolation and hysteresis. [Monitoring](src/HwMonitor.WinUI/Monitoring/) · [Fans](src/HwMonitor.WinUI/Fans/) |
| Lighting | Native DLL interop, COM, Windows Core Audio, a separate `--ene-render` worker, standard streams and JSON. [Lighting](src/HwMonitor.WinUI/Lighting/) |
| Windows integration | Win32 tray, Task Scheduler, registry and System.Text.Json. [Platform](src/HwMonitor.WinUI/Platform/) · [Settings](src/HwMonitor.WinUI/Settings/) |

To propose another board, share the model, BIOS revision, Super I/O name, a redacted read-only sensor list and verified header wiring. Verify the mapping independently before reusing any channel IDs.

## License

Original code is available under the [MIT license](LICENSE). Third-party components and drivers retain their own licenses, including MPL-2.0 for LibreHardwareMonitorLib.
