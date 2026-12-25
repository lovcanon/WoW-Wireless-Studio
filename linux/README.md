# Linux 版

图形界面 `wwstudio`（GTK4）+ 命令行工具 `wwctl`，纯用户态
（hidraw + libusb），无需内核驱动，内核自带的 HID 驱动保持挂载，
鼠标键盘功能不受影响。两者共用 `ww_transport` 传输层与 `core/`
协议核心。

## 构建

依赖：C11 编译器、make、pkg-config、libusb-1.0 开发包
（Debian/Ubuntu：`sudo apt install build-essential pkg-config
libusb-1.0-0-dev`；Fedora：`sudo dnf install gcc make pkgconf
libusb1-devel`；Arch：`sudo pacman -S base-devel libusb`）。

图形界面另需 GTK4 开发包（Debian/Ubuntu：`sudo apt install
libgtk-4-dev`；Fedora：`sudo dnf install gtk4-devel`；Arch：
`sudo pacman -S gtk4`）。只编 CLI 可以 `make wwctl`，不依赖 GTK。

```sh
cd linux
make            # 同时构建 wwctl 与 wwstudio
```

## 图形界面

```sh
./wwstudio
```

- 设备状态：电量进度条（含充电中标记）、连接方式、RF 状态、
  充电器错误提示；30 秒自动轮询，断线自动重连。
- 指针：两档 CPI（100–10000，步进 100）、回报率
  （125/250/500/1000 Hz）、离地高度（1–5）。
- 灯光：亮度与呼吸速度（1–4）。
- “从设备读取”回读 CPI / 回报率 / 亮度；“应用设置”写入全部设置。
- 设置保存于 `~/.config/WoWWirelessStudio/settings.ini`
  （应用设置与关闭窗口时自动保存）。
- 可选：把 `wwstudio.desktop` 安装到
  `~/.local/share/applications/`（`Exec` 改为实际路径）即可从
  应用菜单启动。

## 权限（udev 规则）

```sh
sudo make install-rules   # 安装 99-wow-wireless.rules 并重新加载
```

之后重新插拔接收器（或重新登录），本地登录用户即可访问，无需
root。规则通过 `TAG+="uaccess"` 授权，不放开全局写权限。

## 使用

```sh
./wwctl status              # 电量 / 充电 / RF 状态
./wwctl status --json
./wwctl get                 # 回读 CPI1/CPI2、回报率、亮度
./wwctl set dpi1 1600       # 100–10000，步进 100
./wwctl set dpi2 3200
./wwctl set polling 1000    # 125 / 250 / 500 / 1000
./wwctl set lift 3          # 1–5
./wwctl set brightness 4    # 1–4
./wwctl set pulsation 1     # 1–4
./wwctl monitor 10          # 每 10 秒轮询状态，Ctrl+C 退出
```

离地高度与呼吸速度只能写入，固件没有提供回读查询。

## 核心逻辑测试

```sh
cmake -S ../core -B ../core/build
cmake --build ../core/build
ctest --test-dir ../core/build
```

真机验证清单见 `docs/CROSS_PLATFORM_PLAN.md`。
