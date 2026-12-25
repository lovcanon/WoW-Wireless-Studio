# macOS / Linux 跨平台实现方案

> 状态：首版实现已落地（`core/`、`macos/`、`linux/`），尚未在真实
> macOS / Linux 硬件上验证。本文同时是移植说明与验证清单。

## 结论：不需要内核驱动

Windows 版依赖内核层（原厂 `BSteelLink` COM 驱动，或本仓库的
`native/WowWirelessControl` 过滤驱动草案）只做两件与设备通信相关的事：

1. 通过 USB 端点 0 发送 class 控制传输（查询 / 写设置）。
2. 从 MI_00 厂商自定义 HID 接口的中断 IN 端点读取 33 字节响应。

这两件事在 macOS 和 Linux 上都可以完全在用户态完成：

- macOS：IOKit HID（`IOHIDDevice`）读取输入报告；EP0 控制传输通过
  `IOUSBDeviceInterface::DeviceRequest`（无需 kext / DriverKit）。
- Linux：`hidraw` 读取输入报告；EP0 控制传输通过 libusb
  （无需 claim 接口，内核 HID 驱动保持挂载）。

因此跨平台版本不提供“驱动”，只提供用户态实现。Windows
过滤驱动承担的第三项职责——按键抑制 / 重映射——属于第二阶段
（见下文“后续阶段”）。

## 协议摘要（与 Windows 独立驱动路径一致）

设备：SteelSeries WoW 无线鼠标，VID `0x1038`，无线接收器 PID
`0x1332`（有线 PID `0x1330`）。复合设备三个接口：MI_00 厂商控制、
MI_01 鼠标、MI_02 键盘。

所有查询 / 写入都是 EP0 上的 32 字节 OUT 控制传输：

| 用途 | bmRequestType | bRequest | wValue | wIndex | 数据 |
| --- | --- | --- | --- | --- | --- |
| 只读查询 | `0x22` | `0x09` | `0x0200` | 0 | `[selector, subselector, 0…]` |
| 写设置（KKD） | `0x21` | `0x09` | `0x0200` | 0 | `[setting, channel, value, 0…]` |

查询 selector：固件 `0x10`、型号 `0x11`、CPI `0x13`（子通道 1/2）、
回报率 `0x14`、亮度 `0x15`、分辨率档 `0x16`、充电器 `0x40`、RF `0x41`。

写入 setting：CPI `0x03`（通道 1/2，值 = CPI/100，1–100）、回报率
`0x04`（通道 0，1=1000 / 2=500 / 3=250 / 4=125 Hz）、亮度 `0x05`、
呼吸 `0x07`（通道 1/2，1–4）、离地高度 `0x0B`（通道 0，1–5）。

响应不在控制传输内返回，而是 MI_00 中断 IN 端点的 33 字节 HID 输入
报告：`byte0=0`（报告 ID），`byte1/byte2` 为 mode/status 或数值。
写入不产生响应报告。查询前需清空积压报告并等待 200 ms 静默窗口，
查询后 500 ms 内接受首个合法报告（与
`Services/Native/WowWirelessControlClient.cs` 相同）。

电量：`chargeMode==2` 表示充电中，`chargeMode==8`（或 0）表示充电器
异常；`batteryStatus` 为档位：0→0%、1→25%、2→50%、4→75%、8→100%。
RF：`mode==0 && status==0` 无状态；status 0 空闲 / 1 已连接 / 2 活动 /
3 配对中。

## 目录结构

| 路径 | 内容 |
| --- | --- |
| `core/` | 可移植 C11 协议核心：帧构建、取值校验、查询/写入时序、电量解码；CMake 单元测试 |
| `macos/Sources/CWowWirelessDarwin/` | macOS 传输层：IOKit HID 输入 + EP0 控制传输（IOUSBLib，回退 `IOHIDDeviceSetReport`） |
| `macos/Sources/WowWirelessKit/` | Swift 封装：设备会话、状态模型、设置存储 |
| `macos/Sources/WoWWirelessStudioApp/` | SwiftUI 菜单栏应用（macOS 13+） |
| `macos/Tests/` | Swift 单元测试（协议映射 / 电量 / 状态模型） |
| `linux/` | `wwstudio` GTK4 图形界面 + `wwctl` CLI（共用 `ww_transport`，hidraw + libusb）、Makefile、udev 规则、desktop 文件 |
| `Package.swift` | SwiftPM 包定义（位于仓库根，指向 `core/` 与 `macos/`） |

## macOS 实现要点

- 设备发现：遍历 `IOHIDDevice` 服务，匹配 VID/PID 且
  `MaxInputReportSize` 为 32/33（MI_00 的唯一特征；MI_01 鼠标报告
  3 字节、MI_02 键盘报告 8/9 字节），优先无线 PID `0x1332`。
- 输入：`IOHIDDeviceRegisterInputReportCallback` 在专用线程的
  RunLoop 上接收报告，回调把 `reportID` 前置补回，归一化为与
  Windows `ReadFile` 相同的 33 字节布局，写入环形缓冲。
- 控制：从 HID 服务沿 IORegistry 父链找到 `IOUSBHostDevice`，通过
  `IOCreatePlugInInterfaceForService` 取得 `IOUSBDeviceInterface320`，
  用 `DeviceRequest` 原样发送 `0x22/0x21` 控制传输（与 Windows 驱动
  字节级一致）。`USBDeviceOpen` 遇到 `kIOReturnExclusiveAccess` 视为
  正常（系统驱动已占用接口，控制传输仍可用，与 libusb darwin 后端
  相同策略）。拿不到 USB 接口时回退 `IOHIDDeviceSetReport(Output)`
  （bmRequestType 变为 `0x21`，见“风险”）。
- 打开 MI_00 使用 `kIOHIDOptionsTypeNone`：厂商自定义 usage page
  不属于系统指针/键盘设备，无需 Input Monitoring / Accessibility
  权限，也无需 root。
- 应用：菜单栏显示电量与充电状态，30 秒轮询，断线自动重连；设置
  窗口支持两档 CPI（100–10000，步进 100）、回报率、离地高度、亮度、
  呼吸速度；设置持久化到
  `~/Library/Application Support/WoWWirelessStudio/settings.json`。

构建与运行见 `macos/README.md`。

## Linux 实现要点

- 设备发现：扫描 `/sys/class/hidraw/*/device/uevent`，匹配
  `HID_ID=0003:00001038:00001332/1330` 且 `HID_PHYS` 以 `input0`
  结尾（复合设备的第一个 HID 输入即 MI_00）。
- 输入：`/dev/hidrawN` 非阻塞读 + `poll` 超时；`hidraw` 读出的字节
  流与 Windows 一致（含前置报告 ID 0）。
- 控制：libusb `libusb_control_transfer` 原样发送 `0x22/0x21`，
  不 claim 接口、不 detach 内核驱动，鼠标键盘功能不受影响。
- 权限：`99-wow-wireless.rules` 通过 `TAG+="uaccess"` 把 USB 设备
  节点与 hidraw 节点授权给本地登录用户，无需 root。
- CLI：`wwctl status / get / set / monitor`。
- GUI：`wwstudio`（GTK4）。设备 I/O 在独立工作线程执行，结果经
  `g_idle_add` 回到主循环更新 UI；30 秒轮询、断线重连、设置持久化
  到 `~/.config/WoWWirelessStudio/settings.ini`（GKeyFile）。

构建与运行见 `linux/README.md`。

## 风险与真机验证清单

以下每一项都需要在真实设备上确认，当前实现基于 Windows 路径的
字节级观察：

1. **`0x22`（recipient=endpoint）查询是否被固件接受。** Windows
   原厂驱动用 `0x22`；macOS 主路径与 Linux libusb 均原样复刻。若
   查询超时，尝试把查询的 bmRequestType 改为 `0x21`（KKD 写入已
   确认使用 `0x21`）。macOS 回退路径（`IOHIDDeviceSetReport`）即
   天然的 `0x21` 对照组。
2. **MI_00 选择启发式**（MaxInputReportSize 32/33）在 macOS 上是否
   唯一命中；必要时追加 usage page 过滤。
3. **macOS 报告归一化**：确认回调给出的 `reportID/length` 组合还原
   出 33 字节布局（`byte0=0`）。
4. **有线 PID `0x1330`** 的行为差异（电量语义可能不同）。
5. **设置持久性**：与 Windows 独立驱动路径一致，首版不发送
   save-profile 帧（`0x21/0x09` + `[0x09,…]`），断电后设置是否保留
   需真机确认；如需持久化再补 `WWC_IOCTL_SEND_SAVE_PROFILE_FRAME`
   对应的控制传输。
6. **写入间隔**：原厂 COM 路径每次写入间隔 50 ms；独立驱动路径无
   间隔。若真机出现丢写，在 `apply` 序列中加入 50 ms 间隔。
7. **接收器休眠**：鼠标长时间静置后查询是否仍响应（Windows 路径
   未发送 listen-mode 帧即可工作，预期一致）。

## 后续阶段（未实现）

- 按键重映射 / 快捷键序列：macOS 需 `CGEventTap`（Accessibility
  权限）拦截 MI_01/MI_02 输出并注入按键；Linux 需 `evdev grab` +
  `uinput`。对应 Windows 的 `ButtonMappingSession` / 抑制逻辑。
- 按键测试窗口、逐键统计与双击检测。
- 低电量 / 充电通知（macOS `UNUserNotificationCenter`，Linux
  `notify-send` / D-Bus）。
- 开机启动（macOS `SMAppService`，Linux systemd user unit）。
- macOS 完整设置界面（配置文件、多语言）；Linux 托盘图标
  （StatusNotifierItem）与低电量桌面通知。

## 本地验证状态

- `core/tests/core_tests.c`：已在开发机（Windows，tcc + 时间垫片）
  编译并全部通过（帧布局、取值校验、查询/写入时序、电量表、
  转换函数）。在 macOS / Linux 上可用
  `cmake -S core -B core/build && cmake --build core/build
  && ctest --test-dir core/build` 复验。
- `linux/wwctl.c`、`linux/ww_transport.c`、`linux/wwstudio.c`、
  `macos/Sources/CWowWirelessDarwin/*.c`：已用桩头文件做编译级
  检查（语法/类型通过）；链接与运行需目标平台真实头文件与库。
- `macos/` Swift 源码与 `macos/Tests/`：开发机无 Swift 工具链，
  未编译；需在 macOS 13+ / Swift 5.9+ 上 `swift build && swift test`。
- 真机联调：按上文清单逐项确认。
