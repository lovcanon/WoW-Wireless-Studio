# macOS 版（优先实现）

菜单栏应用 + Swift 库，纯用户态，无需安装任何驱动。要求
macOS 13+，Xcode Command Line Tools（Swift 5.9+）。

## 构建与测试

在仓库根目录（`Package.swift` 所在处）：

```sh
swift build                 # 调试构建
swift test                  # 协议 / 状态模型单元测试
swift run WoWWirelessStudio # 直接运行（菜单栏出现电量图标）
```

打包成 `.app`（菜单栏常驻、无 Dock 图标）：

```sh
sh macos/scripts/make-app.sh
open dist/WoWWirelessStudio.app
```

## 功能（首版）

- 菜单栏显示电量百分比与充电状态，30 秒轮询，断线自动重连。
- 状态：连接方式（有线/充电、无线）、RF 状态、充电器错误提示。
- 设置：两档 CPI（100–10000）、回报率（125/250/500/1000 Hz）、
  离地高度（1–5）、亮度与呼吸速度（1–4）；支持从设备回读
  CPI / 回报率 / 亮度（离地高度与呼吸速度无回读协议）。
- 设置保存于 `~/Library/Application Support/WoWWirelessStudio/settings.json`。

## 权限说明

只打开厂商自定义 HID 接口（MI_00），不抢占系统鼠标/键盘接口，
正常情况下无需任何系统权限。若 macOS 弹出 USB/HID 访问提示，
允许即可。按键重映射属于后续阶段，届时才需要 Accessibility。

## 排障

- 找不到设备：确认接收器已插入且鼠标开机；`system_profiler
  SPUSBDataType` 应能看到 `1038:1332`。
- 查询超时：见 `docs/CROSS_PLATFORM_PLAN.md` 的验证清单第 1 条
  （`0x22` vs `0x21`）。应用默认走与 Windows 驱动字节级一致的
  EP0 控制传输；若系统拿不到 USB 接口会自动回退
  `IOHIDDeviceSetReport`。
- 与 SteelSeries Engine 同时运行可能互相干扰，建议只开一个。
