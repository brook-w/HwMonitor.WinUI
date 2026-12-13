# HwMonitor.WinUI

简体中文 · [English](README.en.md) · [MIT](LICENSE)

我写这个工具的起因很简单。铭瑄 Sync2 的灯效不太符合我的预期，有时点了也没反应。原厂风扇软件调曲线也不够灵活。我的三把冷排风扇和三把机箱风扇共用一个集线器，我想一边看 CPU 温度和实际转速，一边调整这六把风扇的响应，再顺手把主板灯光调好。

这是个人维护的 Windows 桌面工具，界面为简体中文，与铭瑄官方无隶属关系。仓库只包含 WinUI 3 实现。

> **下载前请先看兼容性。** 实机验证范围只有铭瑄 MS-iCraft Z890 Pacific 上的下述接线。传感器可读、风扇可写、RGB 可用是三件独立的事。公开源码可以直接编译，实机灯控还需要自行提供两份匹配的第三方 DLL。首次在其他机器上使用时，请只观察读数，先不要应用调速或开启自启。

**一个窗口看温度、调风扇、改灯光。** Windows x64 单文件约 98.6 MiB（含本地灯控组件），监控页打开并运行彩虹灯效时，两个进程合计约 160 MiB 专用物理内存。[查看测量条件](#资源占用实测)

![监控页，展示 CPU 温度趋势、风扇转速、主板电压、内存温度和硬盘寿命](docs/dashboard.png)

## 相比铭瑄原厂工具，我用起来更顺手的地方

下面的对比基于我在这台机器上使用 Sync2 和 MAXSUN FanControl 的经历。不同主板和原厂软件版本的表现可能不同。

| 我遇到的问题 | HwMonitor.WinUI 的做法 |
| --- | --- |
| 调风扇和改灯光要在两套软件之间切换 | **同一个窗口**切换监控、调速和 RGB。调速时仍能看到 CPU 温度、目标占空比和实际转速。 |
| 六把风扇一起提速时，想单独调好低温噪声和高温散热 | **六点曲线可拖动**，支持固定占空比和可选低温停转。先保存草稿，确认后再应用，也可以一键交还主板。 |
| Sync2 偶尔点击后看不出是否生效 | **11 个灯效直接点选**，界面区分预览与已应用状态。可以重新检测控制器，查看设备或组件错误。 |
| 重启后希望保留自己调好的方案 | 记录已应用的曲线和灯效。在设备和反馈满足条件时恢复。灯控使用本地 ENE 组件，实测无需让 Sync2 服务常驻。 |

## 功能实拍

### 风扇曲线与低温停转

拖动节点或使用右侧滑块微调。图中的绿色标记表示当前工作点。CPU 通道的 90°C 是这套曲线的全速点，低温停转另有起转逻辑。

![CPU 通道的六点 PWM 曲线、实时反馈与低温停转开关](docs/fan-curve.png)

### 固定占空比与水泵测速

左图是 50% 固定占空比的编辑预览，尚未写入硬件。右图是这台机器的水泵通道，只显示转速。点击图片可看大图。

| 固定占空比草稿 | 水泵只读通道 |
| --- | --- |
| [![固定占空比编辑器](docs/fan-fixed.png)](docs/fan-fixed.png) | [![水泵转速和只读提示](docs/pump.png)](docs/pump.png) |

### RGB 快捷灯效

实拍时主板正在运行彩虹灯效，速度 50%，灯效亮度 1%。可以直接切换效果、拖动滑块或选用亮度预设。

![RGB 灯效快捷按钮、速度与亮度设置](docs/rgb.png)

### 音乐响应与常驻设置

左图在预览音乐模式的配色，顶部仍显示已应用的彩虹灯效。右图可设置主题、登录自启、托盘行为和全局灯光亮度。

| 音乐模式与配色预览 | 外观、托盘和全局亮度 |
| --- | --- |
| [![音乐模式、反馈条和预设色板](docs/rgb-audio.png)](docs/rgb-audio.png) | [![深色、浅色、跟随系统及常驻设置](docs/settings.png)](docs/settings.png) |

## 资源占用实测

| Windows x64 Release 单文件 | 大小 |
| --- | ---: |
| 公开源码构建，不含第三方灯控 DLL | 98.4 MiB |
| 本机构建，含两份灯控 DLL | 98.6 MiB |
| 本机运行版本的单版本解压缓存，另占磁盘 | 231.5 MiB |

| 运行状态 | 主程序 | RGB 子进程 | 合计 |
| --- | ---: | ---: | ---: |
| 监控页可见 | 130.4 MiB | 29.5 MiB | **159.7 MiB** |
| 隐藏到托盘 | 127.3 MiB | 29.3 MiB | **156.6 MiB** |

在下方实测环境中保持风扇控制和彩虹灯效运行。用 Windows 性能计数器 `WorkingSetPrivate` 测量专用物理内存，每种状态约每秒采样一次，取 5 次中位数。合计按每次两个进程之和单独取中位数。文件大小来自重构后的 Release 构建，内存和缓存来自本机正在运行的重构前版本。数据仅供参考，未对原厂程序做同条件测试。

## 实测环境

| 项目 | 开发和验证时使用的配置 |
| --- | --- |
| 系统 | Windows 10 专业工作站版 22H2，x64，19045.6466 |
| 主板 | MAXSUN MS-iCraft Z890 Pacific，BIOS E2.2D，ITE IT8613E Super I/O |
| CPU 与散热 | Intel Core Ultra 7 270K Plus，华硕 ROG 龙神系列一体式水冷 |
| 显卡 | NVIDIA GeForce RTX 3080 Ti |
| 内存与存储 | Acer BL.9BWWR.374，DDR5-6000，2 × 16 GB。Crucial P3 Plus 1 TB（CT1000P3PSSD8） |
| 开发与驱动 | .NET SDK 11.0.101，win-x64，已安装并运行 PawnIO |

这是复现参考。显卡、内存和硬盘可以不同，页面按硬件实际返回的传感器显示。

## 兼容范围与风险

| 功能 | 实现条件与限制 |
| --- | --- |
| 硬件监控 | 使用 [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) 读取传感器。其他铭瑄或其他品牌主板也可能读到部分信息。缺失字段不能当作 0。 |
| 风扇控制 | 当前只枚举名为 `ITE IT8613E` 的可写控制器。手动应用会检查芯片、温度和转速等条件，**不会核验主板接线**。启动时自动恢复另要求板名包含 `Z890 Pacific` 并有转速反馈。 |
| 主板灯光 | 要求匹配的 ENE 组件、唯一设备、`MAXSUN MOTHERBOARD LED ENE` 标识、264 个灯位和匹配的效果布局。其他控制器需要独立适配。 |

很多带 Super I/O 的主板有进一步适配的可能。芯片型号、固件、接口映射、电压分压比例和 PWM 控制权都可能不同。**不能据此推断所有铭瑄主板或所有 Super I/O 通道都可安全调速。**

- 在这台机器上，`FAN 3` 对应 CPU_FAN，控制六把风扇，页面只显示一路转速反馈。`FAN 2` 是水泵测速，设为只读。水泵和冷头小风扇由华硕软件调节。其他机器的同号通道可能用途完全不同。
- 请保留 BIOS 散热保护，退出可能争用同一接口的控制软件。先核对主板手册、实际接线和转速反馈。不要用停转来辨认水泵。若出现异常，点 **全部交还主板** 并核实转速确已恢复。
- 错误调速可能导致过热、关机或硬件损坏。应用有冲突检测、回读检查和失速处理，但无法覆盖接线错误、进程崩溃等情况。请自行评估风险。软件按 MIT 许可原样提供，不作兼容性或适用性保证。

## 开发与构建

使用 Windows x64 和 [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0)。项目面向 Windows SDK 10.0.26100.0，声明的最低系统版本为 10.0.19041.0。最低版本不代表经过实测。首次还原需要访问 NuGet。

```powershell
git clone https://github.com/brook-w/HwMonitor.WinUI.git
cd HwMonitor.WinUI
dotnet --version
dotnet restore HwMonitor.slnx
dotnet build HwMonitor.slnx -c Debug
dotnet publish src/HwMonitor.WinUI/HwMonitor.WinUI.csproj -c Release
```

- 调试时可在支持该 SDK 的 Visual Studio 中打开 [`HwMonitor.slnx`](HwMonitor.slnx)。程序清单请求管理员权限。若调试器无法启动进程，可从调试输出目录直接运行程序并接受 UAC 提示。
- Release 在 `publish\HwMonitor.exe` 生成自包含单文件。WinUI 资源一并打包，首次运行会解压到用户缓存。SDK 可能提示 `NETSDK1244`，项目为 WinUI 资源和本机组件保留了完整解压模式。
- 源码不依赖同级旧项目。只使用监控和风扇功能时可跳过下节。

## 可选的 RGB 组件

从你有权使用的原厂安装包取得匹配的 x64 文件，放在仓库根目录（与 `HwMonitor.slnx` 同级）下的 `LocalEne\`。该目录已被 Git 忽略。用 `Get-FileHash .\LocalEne\*.dll -Algorithm SHA256` 核对后重新执行 `dotnet publish src/HwMonitor.WinUI/HwMonitor.WinUI.csproj -c Release`。

| DLL | SHA-256 |
| --- | --- |
| `AacHal_x64.dll` | `6AE18A6D75410A7826E92992FA74D9B4824FDC78D1E6C624372EFBCABCD246A5` |
| `SK_64.dll` | `D60FC0DE78CAE289B9A157A6D7177266BD338B47084C3AAD36EDB2B573549EA1` |

两份文件齐全时会嵌入本地发布包。运行时会再次校验哈希和设备布局。版本不符时不要绕过检查。这些文件未随仓库分发，也不受本项目 MIT 许可覆盖。分享自行构建的 EXE 前，请确认你对其中所有组件拥有再分发权。

支持静态、呼吸、彩虹、关灯、颜色循环、星空、波浪、彗星、音乐、输入响应和温度联动。音乐使用播放设备电平，键闪依据系统输入活动。先退出其他灯控软件，在 **RGB → 重新检测** 确认后再应用。

## 部署与日常使用

1. 将自己构建的 `HwMonitor.exe` 放到固定、可信的目录，双击并确认管理员权限。无需另装 .NET 运行时。驱动独立于 EXE。若底层传感器缺失，请确认 [PawnIO](https://pawnio.eu/) 的安装状态和硬件支持情况。
2. 打开 **温度**，检查最近 60 秒趋势、各核心、风扇和设备读数。CPU 封装功耗已包含核心功耗。未标定电压按原始通道显示，不能直接当作 12 V 或 5 V 供电。软件不会用 CPU 和 GPU 功耗相加冒充整机功耗。
3. 确认接线后进入 **风扇调速**，选择固定占空比或六点曲线。**保存方案** 只写草稿，**应用到当前通道** 才会调速。CPU 通道在 90°C 请求全速，其余可控通道为 75°C。这些是软件曲线端点，与处理器温度上限无关。
4. 可选的 CPU 低温停转在低于 55°C 持续 10 秒后请求 0%，达到 60°C 时通常从 20% 起转，快速升温或异常时会提高输出。集线器收到 0% 仍可能保持低速，以实测 RPM 为准。
5. **设置** 可切换深色、浅色、跟随系统、最小化到托盘和登录自启。点 X 隐藏窗口，右键托盘图标选择 **退出** 才会结束。自启使用当前用户的计划任务。迁移位置前关闭自启，迁移后重新开启。

已应用的配置保存在 `%LOCALAPPDATA%\HwMonitor\applied.json`，草稿在同目录的 `fan-<编号>.json`，界面偏好位于 `HKCU\Software\HwMonitor`。换主板或改变接线前，先释放控制、关闭自启并退出，备份并移走旧配置。更新时先退出，再替换 EXE。

## 技术与源码导航

从 [解决方案](HwMonitor.slnx) 打开 [WinUI 项目](src/HwMonitor.WinUI/)。应用入口是 [App.xaml.cs](src/HwMonitor.WinUI/App.xaml.cs)。主窗口的 XAML 和分部类位于同一目录，硬件控制和系统集成各自独立。

| 模块 | 技术与文件 |
| --- | --- |
| 桌面与图形 | C#、.NET 11、WinUI 3、XAML、Windows App SDK 2.7.2、Win2D 1.4.0、Windows SDK BuildTools 10.0.28000.3231。[Views](src/HwMonitor.WinUI/Views/) |
| 采集与调速 | LibreHardwareMonitorLib 0.9.6、Super I/O、PWM、分段线性插值与回差。[Monitoring](src/HwMonitor.WinUI/Monitoring/)、[Fans](src/HwMonitor.WinUI/Fans/) |
| 灯光 | 原生 DLL 互操作、COM、Windows Core Audio、独立 `--ene-render` 子进程、标准流和 JSON。[Lighting](src/HwMonitor.WinUI/Lighting/) |
| 系统集成 | Win32 托盘、任务计划程序、注册表、System.Text.Json。[Platform](src/HwMonitor.WinUI/Platform/)、[Settings](src/HwMonitor.WinUI/Settings/) |

适配新主板时，请先提交脱敏的主板型号、BIOS、Super I/O 名称、只读传感器列表及已核实的接线。不要直接套用现有通道常量。

## 许可

原创代码采用 [MIT](LICENSE)。第三方库及驱动各自遵循原许可，其中 LibreHardwareMonitorLib 使用 MPL-2.0。

## 致谢

感谢 [OpenAI Codex](https://openai.com/codex/)。从弄清主板上的风扇通道，到反复调试灯效、绘制曲线，再到把整个 WinUI 3 应用打包成一个 EXE，单靠我一个人完成这些工作会花很长时间。Codex 帮我把想法写成代码，也让我有更多时间在自己的电脑上验证每次调整的效果。
