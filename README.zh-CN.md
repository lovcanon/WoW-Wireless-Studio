# WoW Wireless Studio 中文说明

> 本项目是独立、非官方的非商业桌面工具，不是 OSI 认可的开源项目。
> 当前源码版本：**v0.9.0-beta**。

## 项目状态

- 仓库源码和文档以 **PolyForm Noncommercial 1.0.0** 协议公开，允许非商业使用、修改和分发，但不允许商业使用。
- 商业用途必须另行取得书面商业授权并付费，详见 `COMMERCIAL_LICENSE.md`。
- 原厂 DLL、固件、Logo、产品图片等第三方材料**不在本项目许可范围内**，也不会进入公开 Git 仓库。
- 本地构建或源码使用需要用户自行合法获取 SteelSeries Engine 2.9.2014.1 及其组件，并遵守原厂条款。
- 本项目与 SteelSeries、Blizzard Entertainment 没有关联，也未获得其赞助、认证或背书。

## 功能

- 从固件电量档位（`Power0 / Power25 / Power50 / Power75 / Power100`）解码电量百分比、充电状态和 RF 连接状态。
- 状态区分 Offline / Waiting / Charging / On battery，不显示笼统的 Unknown 占位。
- 系统托盘图标显示电量，并支持低电量、开始充电、充满电的通知提醒。
- 调整 CPI（两档）、回报率、离地高度和游戏模式（开启后停用自定义按键映射，
  改由魔兽世界按角色绑定扩展按键；需同时在游戏内勾选“游戏菜单 → 界面 →
  鼠标 → 检测魔兽世界游戏鼠标”）。
- 三视图鼠标示意图包含 10 个编号按键，点击编号会联动右侧按键映射列表。
- 支持按键重映射、单键重置和完整重置；支持快捷键录制（例如 `Ctrl+C`），但暂不支持定时多步宏。
- 按键测试窗口（顶部工具栏的“按键测试”按钮）：按下任意按键示意图实时点亮，逐键统计单击次数，
  区分故意双击与疑似微动故障双击（阈值默认 80 毫秒、可调），滚轮上下计数并检测回跳，
  附时间戳事件日志。基于 Raw Input 捕获，窗口在后台时也能记录按键。
- 支持桌面快捷方式、开始菜单快捷方式以及“开机启动并最小化到系统托盘”。
- 设置保存到 `%LOCALAPPDATA%\WoWWirelessStudio\settings.json`。

## 系统要求

- Windows 10 或 Windows 11，64 位。
- 原厂 SteelSeries 驱动（来自 Engine **2.9.2014.1**）已随包附带，位于 `drivers/SteelSeriesDrivers/`。
  以管理员身份运行一次 `Install-Drivers.cmd` 即可，或自行安装 SteelSeries Engine 2.9.2014.1。
  Engine 3 / GG 不提供 `BSteelLink`。驱动文件只随维护者的本地打包分发;
  公开构建请自行从原厂安装 Engine 2.9.2014.1。
- 发布版本是自包含程序，不需要额外安装 .NET 运行时。

`LICENSE`（PolyForm Noncommercial 1.0.0）只覆盖项目自有源码。维护者本地
`vendor/SteelSeriesDrivers/` 下的 SteelSeries 驱动二进制因原厂条款未明确
允许再分发而未入库，也不在 `LICENSE` 授权范围内。

Engine 不需要一直打开，也不要求安装在固定盘符；程序会从注册表
`BSteelLink.BusDriver\CLSID` 解析 COM 服务路径，找不到时会回退到
exe 旁边的 `drivers/SteelSeriesDrivers/` 目录。

## 绿色版使用

`WoW-Wireless-Studio-win-x64.zip` 是解压即用的绿色包，不包含安装程序，也不会把文件复制到 `Program Files` 或 `%LOCALAPPDATA%\Programs`。

1. 将压缩包完整解压到任意可写目录。
2. 双击 `WoWWirelessStudio.exe` 运行。

绿色包内容包括：

| 文件 | 用途 |
| --- | --- |
| `WoWWirelessStudio.exe` | 自包含单文件程序，内嵌界面素材 |
| `PortableShortcuts.cmd` | 可选快捷方式助手，双击运行 |
| `PortableShortcuts.ps1` | 可通过脚本调用的快捷方式/开机启动助手 |
| `Install-Drivers.cmd` | 一次性原厂驱动安装助手（需管理员权限） |
| `Install-Drivers.ps1` | 可通过脚本调用的驱动安装助手 |
| `drivers/SteelSeriesDrivers/` | 原厂 SteelSeries 驱动包（来自 Engine 2.9.2014.1） |
| `README.txt` | 简短使用说明 |
| `LICENSE`、`THIRD_PARTY_NOTICES.md`、`docs/third-party/` | 许可与第三方通知 |

### 原厂驱动安装

在维护者本地打包出来的机器上，以管理员身份运行一次
`Install-Drivers.cmd`（会自动请求提权）。它会安装
`drivers/SteelSeriesDrivers/` 中带签名的 SteelBus 枚举驱动，并注册
`BSteelLink` COM 服务，因此不再需要单独安装 SteelSeries Engine。
如果机器上已安装 Engine 2.9.2014.1，可以跳过此步骤。

随包驱动是 SteelSeries 专有二进制，仅供已获授权使用的机器；请勿把该压缩包
或驱动文件作为公开发布资产上传。

### 快捷方式和开机启动

双击 `PortableShortcuts.cmd` 可以打开勾选界面：

- **桌面快捷方式**
- **开始菜单快捷方式**
- **随 Windows 启动**：登录后最小化到系统托盘

助手只会创建或删除指向当前解压目录中可执行文件的快捷方式，不会复制程序，不写入卸载项，也不需要管理员权限。

也可以通过 PowerShell 调用：

```powershell
powershell -ExecutionPolicy Bypass -File .\PortableShortcuts.ps1
powershell -ExecutionPolicy Bypass -File .\PortableShortcuts.ps1 -NoGui -Desktop -StartMenu -Startup
powershell -ExecutionPolicy Bypass -File .\PortableShortcuts.ps1 -Remove
```

程序内“设置”中也有“随 Windows 启动”复选框。两种方式管理的是同一个当前用户启动项：
`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\WoWWirelessStudio`。

如果移动了绿色版目录，请再次运行 `PortableShortcuts.cmd` 更新快捷方式目标。设置和崩溃日志保存在
`%LOCALAPPDATA%\WoWWirelessStudio`；删除该目录可以重置程序。

## 从源码构建

本地维护者如已合法取得原厂库和素材，可以运行：

```powershell
.\build.ps1
```

脚本会还原依赖、构建、发布自包含单文件，并在 `publish\` 下生成绿色版压缩包。脚本把 NuGet 缓存放在仓库内的 `.dotnet-home` 和 `NuGet` 目录中，不依赖可写的 `%USERPROFILE%\.nuget`。

公开源码仓库不包含原厂 DLL 和原厂素材，因此从公开仓库检出后需要自行提供合法副本（或使用替代实现/替代素材）。这些原厂文件不受本项目 `LICENSE` 覆盖，详见 `assets/README.md` 和 `PROVENANCE.md`。

手动发布命令：

```powershell
dotnet publish -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:DebugType=None -o publish\win-x64
```

## 项目目录

| 路径 | 用途 |
| --- | --- |
| `Views/` | WPF 窗口、通知、托盘设置和鼠标示意图 |
| `Services/` | COM 设备访问、托盘图标、设置存储 |
| `Models/` | 设备状态快照和设置模型 |
| `core/` | macOS/Linux 共用的可移植 C11 协议核心（纯用户态，无需驱动） |
| `macos/` | macOS 菜单栏应用（SwiftUI + IOKit）、Swift 包源码与测试 |
| `linux/` | Linux GTK4 图形界面（`wwstudio`）+ `wwctl` 命令行（hidraw + libusb）、Makefile、udev 规则 |
| `portable/` | 绿色版快捷方式/开机启动助手及说明 |
| `docs/` | 第三方许可原文、发布检查清单和合规说明 |
| `tools/` | 公开仓库预检脚本 |
| `assets/` | 本地原厂库和素材，不进入公开 Git |
| `LICENSE`、`TRADEMARKS.md`、`PROVENANCE.md` | 许可、商标和来源说明 |

## 相关文档

- `LICENSE`：PolyForm Noncommercial 1.0.0 许可正文
- `COMMERCIAL_LICENSE.md`：商业授权联系方式和范围
- `CONTRIBUTING.md`、`CLA.md`：贡献和再许可条款
- `THIRD_PARTY_NOTICES.md`：第三方依赖与第三方材料清单
- `docs/third-party/`：第三方许可与通知原文
- `PROVENANCE.md`：开发和来源记录
- `docs/CROSS_PLATFORM_PLAN.md`：macOS/Linux 跨平台方案、协议摘要与真机验证清单
- `TRADEMARKS.md`：独立性和商标声明
- `docs/PUBLICATION_CHECKLIST.md`：公开发布前核查清单
- `docs/LEGAL_REVIEW.md`：供法律审阅的问题清单

## 常见问题

| 现象 | 处理方式 |
| --- | --- |
| 状态显示 Offline / Waiting | 确认接收器或线缆已连接，并且 SteelSeries Engine 2.9.2014.1 至少启动过一次，然后点击 **Refresh**。 |
| 无法识别设备 | 检查接收器或线缆，确认已安装 Engine 2.9.2014.1（Engine 3 / GG 不提供 `BSteelLink`）。 |
| 某个按键卡住（例如 Ctrl 一直按下） | 选中该按键后点击 **Reset button**，或点击 **Reset all** 清除所有层并恢复出厂行为。 |
| 状态长时间不更新 | SteelSeries HID 桥接偶尔会在其他进程轮询时失败；程序会保留上一帧、自动重试，并在 **Raw data** 中显示原始数据。 |

崩溃日志位于 `%LOCALAPPDATA%\WoWWirelessStudio\crash.log`。公开提交问题前，请先删除日志和设置文件中的设备标识、路径及其他个人信息。

## 协议说明和限制

接口观察自 SteelSeries Engine 2.9.2014.1 随附的库，涉及以下方法：

- `IBusDriver.EnumerateDevices`、`GetDeviceID`
- `IBusDriver.KKDGetChargerStatus`、`KKDPoolRFStatus`
- `IBusDriver.SetDeviceEntryDirect`、`ClearDeviceEntry`
- `IBusDriver.SetListenMode`、`SetNullMapping`
- `IBusDriver.KKDMouseResolution`、`KKDLedBrightness`、
  `DiabloLedPulsationSpeed`、`DiabloMouseLiftoffDistance`、
  `KKDUsbPoolingRate`、`KKDSaveProfileSetting`

这些内容属于互操作性说明，不构成对任何原厂库的授权。详见 `PROVENANCE.md`。

- 固件电量只上报五个离散档位：`0 → 0%`、`1 → 25%`、`2 → 50%`、`4 → 75%`、`8 → 100%`；非官方档位显示原始码，不猜测百分比。
- 按键映射使用 HID usage page/usage，支持单键、禁用按键、自定义 HID 项和组合快捷键，不支持定时多步宏。

## 独立性和免责声明

WoW Wireless Studio 是独立的非官方项目，与 SteelSeries、Blizzard Entertainment 及其关联公司没有关联，也未获得其赞助、认可、认证或授权。SteelSeries、World of Warcraft、WoW、Blizzard Entertainment 及相关名称、Logo、产品图片和商标归各自权利人所有，详见 `TRADEMARKS.md`。

软件和文档按“现状”提供，不附带任何明示或暗示的保证。在法律允许的范围内，维护者不对因使用本项目产生的任何索赔、损害或其他责任负责。本仓库内容不构成法律意见；使用者应自行遵守原厂条款、固件和安全要求、无线电法规及适用法律。
