using System;
using System.Collections.Generic;
using System.Globalization;
using WoWWirelessStudio.Models;

namespace WoWWirelessStudio.Services;

public static class Localization
{
    private static readonly Dictionary<string, (string En, string Zh)> Strings = new()
    {
        ["Main.Subtitle"] = (
            "Control center for the classic SteelSeries World of Warcraft MMO mouse",
            "魔兽世界经典无线 MMO 鼠标控制中心"),
        ["Main.Settings"] = ("Settings", "设置"),
        ["Main.Refresh"] = ("Refresh", "刷新"),
        ["Main.Refreshing"] = ("Refreshing", "刷新中"),
        ["Main.ApplySettings"] = ("Apply settings", "应用设置"),
        ["Status.Ready"] = ("Ready", "就绪"),
        ["Status.RefreshedAt"] = ("Status refreshed at {0}", "状态已刷新于 {0}"),
        ["Status.DeviceDetected"] = ("Device detected (ID {0})", "已检测到设备（ID {0}）"),
        ["Status.DeviceNotDetected"] = ("Device not detected", "未检测到设备"),
        ["Status.ErrorPrefix"] = ("Error: ", "错误："),
        ["Status.Selected"] = ("Selected {0} (button {1})", "已选择 {0}（按键 {1}）"),
        ["Status.DpiApplied"] = ("DPI applied ({0}) · settings saved", "DPI 已应用（{0}）· 设置已保存"),
        ["Status.SelectButtonFirst"] = ("Select a button first", "请先选择一个按键"),
        ["Status.MappingApplied"] = ("Button updated: {0} → {1}", "按键已更新：{0} → {1}"),
        ["Status.ButtonReset"] = ("{0} reset to its original function", "{0} 已恢复为原始功能"),
        ["Status.AllReset"] = (
            "All {0} button mappings reset to factory",
            "已恢复全部 {0} 个按键映射为出厂功能"),
        ["Status.AllResetPartial"] = (
            "{0} button mappings reset · {1} could not be cleared",
            "已恢复 {0} 个按键映射 · {1} 个未能清除"),
        ["Status.ProfileChanged"] = (
            "Profile: {0} (press Apply settings to save)",
            "配置：{0}（点击“应用设置”保存）"),
        ["Status.SettingsSaved"] = (
            "Settings saved · alert {0}",
            "设置已保存 · 低电量提醒 {0}"),

        ["Battery.Header"] = ("BATTERY", "电量"),
        ["Battery.State.Offline"] = ("OFFLINE", "离线"),
        ["Battery.State.Waiting"] = ("WAITING", "等待中"),
        ["Battery.State.Error"] = ("ERROR", "错误"),
        ["Battery.State.Charging"] = ("CHARGING", "充电中"),
        ["Battery.State.OnBattery"] = ("ON BATTERY", "电池供电"),
        ["Battery.WaitingTelemetry"] = ("Waiting for telemetry", "等待遥测数据"),
        ["Battery.Code"] = ("code {0}", "代码 {0}"),
        ["Battery.Sub.NoMouse"] = ("No mouse detected", "未检测到鼠标"),
        ["Battery.Sub.ChargerError"] = ("Charger reported an error", "充电器上报错误"),
        ["Battery.Sub.UnsupportedCode"] = (
            "Firmware sent an unsupported battery code",
            "固件返回了不支持的电池代码"),
        ["Battery.Sub.Empty"] = ("Battery empty", "电量耗尽"),
        ["Battery.Sub.OnBattery"] = ("On battery", "电池供电"),
        ["Battery.Hint.ChargerError"] = (
            "The charger reported an error. Check the cable or receiver connection and try again.",
            "充电器上报错误。请检查线缆或接收器连接后重试。"),
        ["Battery.Hint.Waiting"] = (
            "The SteelSeries driver did not reply on this poll. The app keeps retrying automatically.",
            "SteelSeries 驱动本次轮询未响应，应用会自动重试。"),
        ["Battery.Hint.UnsupportedCode"] = (
            "The firmware returned a battery code outside the official 0/25/50/75/100 levels.",
            "固件返回了官方 0/25/50/75/100 档位之外的电池代码。"),

        ["Charging.Charging"] = ("Charging", "充电中"),
        ["Charging.NotCharging"] = ("Not charging", "未充电"),
        ["Charging.ChargerIdle"] = ("Charger idle", "充电器空闲"),
        ["Charging.ChargerError"] = ("Charger error", "充电器错误"),
        ["Charging.UnknownMode"] = ("Unknown charger mode ({0})", "未知充电模式（{0}）"),

        ["Link.Header"] = ("LINK & DEVICE", "连接与设备"),
        ["Link.Connection"] = ("Connection", "连接"),
        ["Link.RfStatus"] = ("RF status", "RF 状态"),
        ["Link.Updated"] = ("Updated", "更新时间"),
        ["Link.RawTelemetry"] = ("Raw data", "原始数据"),
        ["Connection.Disconnected"] = ("Disconnected", "未连接"),
        ["Connection.WiredCharging"] = ("Wired / charging", "有线 / 充电中"),
        ["Connection.Wired"] = ("Wired", "有线"),
        ["Connection.Wireless"] = ("Wireless", "无线"),
        ["Connection.Connected"] = ("Connected", "已连接"),
        ["Rf.NoStatus"] = ("No RF status", "无 RF 状态"),
        ["Rf.Idle"] = ("RF idle", "RF 空闲"),
        ["Rf.Connected"] = ("RF connected", "RF 已连接"),
        ["Rf.Active"] = ("RF active", "RF 活动"),
        ["Rf.Pairing"] = ("RF pairing", "RF 配对中"),
        ["Rf.Code"] = ("RF code {0}", "RF 代码 {0}"),
        ["Usb.Wired"] = (
            "USB: wired receiver/device detected (PID 1330)",
            "USB：检测到有线接收器/设备（PID 1330）"),
        ["Usb.Wireless"] = (
            "USB: wireless receiver detected (PID 1332)",
            "USB：检测到无线接收器（PID 1332）"),
        ["Usb.None"] = (
            "USB: no SteelSeries receiver detected",
            "USB：未检测到 SteelSeries 接收器"),
        ["Common.NoData"] = ("No data", "无数据"),
        ["Common.Cancel"] = ("Cancel", "取消"),
        ["Common.Save"] = ("Save", "保存"),

        ["Mappings.Title"] = ("Button mappings", "按键映射"),
        ["Mappings.EditSelected"] = ("Edit selected", "编辑所选"),
        ["Mappings.ResetButton"] = ("Reset button", "重置按键"),
        ["Mappings.ResetAll"] = ("Reset all", "全部重置"),
        ["Mapping.LeftClick"] = ("Left click", "左键"),
        ["Mapping.RightClick"] = ("Right click", "右键"),
        ["Mapping.MiddleClick"] = ("Middle click", "中键"),
        ["Mapping.Back"] = ("Back", "后退"),
        ["Mapping.Forward"] = ("Forward", "前进"),
        ["Mapping.MouseButton"] = ("Mouse {0}", "鼠标键 {0}"),
        ["Mapping.KeyboardUsage"] = ("Keyboard {0}", "键盘 {0}"),
        ["Mapping.CustomHid"] = ("HID {0:00} / {1:000}", "HID {0:00} / {1:000}"),
        ["Mapping.Disabled"] = ("Disabled key", "禁用按键"),
        ["Mapping.Sequence"] = ("{0}", "{0}"),

        ["Dialog.ResetButton.Title"] = ("Reset button mapping", "重置按键映射"),
        ["Dialog.ResetButton.Message"] = (
            "Clear the custom mapping for {0} (button {1})?\n\n" +
            "The button goes back to its original function. If the original function is unknown, use the SteelSeries Engine app to restore the factory profile.",
            "清除 {0}（按键 {1}）的自定义映射？\n\n" +
            "该按键将恢复为原始功能。如果原始功能未知，请使用 SteelSeries Engine 恢复出厂配置。"),
        ["Dialog.ResetAll.Title"] = ("Reset all button mappings", "重置全部按键映射"),
        ["Dialog.ResetAll.Message"] = (
            "Clear every custom button mapping in the mouse firmware?\n\n" +
            "This sweeps all buttons on all profile layers. Buttons then fall back to their factory functions.",
            "清除鼠标固件中的全部自定义按键映射？\n\n" +
            "这会遍历所有配置层的所有按键，之后按键将回退到出厂功能。"),

        ["Diagram.Title"] = ("Mouse", "鼠标"),
        ["Diagram.Hint"] = ("click a numbered button", "点击编号按键"),
        ["Diagram.Top"] = ("Top", "主视图"),
        ["Diagram.Left"] = ("Left", "左视图"),
        ["Diagram.Right"] = ("Right", "右视图"),
        ["Diagram.InGameMode"] = ("In-game mode", "游戏模式"),
        ["Diagram.Caption.Top"] = ("TOP VIEW · 5 buttons", "主视图 · 5 个按键"),
        ["Diagram.Caption.Left"] = ("LEFT VIEW · 4 side buttons", "左视图 · 4 个侧键"),
        ["Diagram.Caption.Right"] = ("RIGHT VIEW · thumb rest", "右视图 · 拇指区"),

        ["Settings.Title"] = ("Settings", "设置"),
        ["Settings.Language"] = ("Language", "界面语言"),
        ["Settings.Cpi1"] = ("CPI stage 1", "CPI 档位 1"),
        ["Settings.Cpi2"] = ("CPI stage 2", "CPI 档位 2"),
        ["Settings.PollingRate"] = ("Polling rate (Hz)", "回报率 (Hz)"),
        ["Settings.LiftOff"] = ("Lift-off distance", "静默高度"),
        ["Lift.Low"] = ("Low", "低"),
        ["Lift.Medium"] = ("Medium", "中"),
        ["Lift.High"] = ("High", "高"),
        ["Settings.Profile"] = ("Profile", "配置"),
        ["Profile.Default"] = ("Default", "默认"),
        ["Profile.OriginalReplica"] = ("Original replica (planned)", "原厂复刻（规划中）"),
        ["Settings.Hint"] = (
            "In-game mode is next to the mouse view. Settings are saved locally.",
            "游戏模式开关位于鼠标视图旁，设置会保存在本地。"),
        ["Settings.ShowInTray"] = ("Show in tray", "托盘显示内容"),
        ["Settings.Tray.BatteryCharging"] = (
            "Battery % and charging state",
            "电量百分比与充电状态"),
        ["Settings.Tray.BatteryOnly"] = ("Battery % only", "仅电量百分比"),
        ["Settings.Tray.IconOnly"] = ("Icon only", "仅图标"),
        ["Settings.LowBatteryAlert"] = ("Low battery alert", "低电量提醒"),
        ["Settings.Alert.Off"] = ("Off", "关闭"),
        ["Settings.Alert.At10"] = ("At 10%", "电量 10% 时"),
        ["Settings.Alert.At20"] = ("At 20%", "电量 20% 时"),
        ["Settings.Alert.At30"] = ("At 30%", "电量 30% 时"),
        ["Settings.Toast.Charging"] = (
            "Show a toast when the mouse starts charging",
            "开始充电时显示通知"),
        ["Settings.Toast.Full"] = (
            "Show a toast when the battery reaches full",
            "电池充满时显示通知"),
        ["Settings.PreviewToast"] = ("Preview a toast now", "立即预览通知"),
        ["Settings.ToastHint"] = (
            "Toasts appear centered above the taskbar and fade out automatically.",
            "通知会在任务栏上方居中显示并自动淡出。"),
        ["Settings.Startup"] = ("Startup", "开机启动"),
        ["Settings.StartupCheck"] = (
            "Launch WoW Wireless Studio when I sign in",
            "登录 Windows 时启动 WoW Wireless Studio"),
        ["Settings.StartupHint"] = (
            "Starts minimized in the system tray and uses the current portable .exe location.",
            "启动后最小化到系统托盘，并使用当前绿色版 .exe 的路径。"),
        ["Settings.StartupError"] = (
            "Could not update the startup setting.\n\n{0}",
            "无法更新开机启动设置。\n\n{0}"),

        ["Tray.Open"] = ("Open WoW Wireless Studio", "打开 WoW Wireless Studio"),
        ["Tray.Settings"] = ("Settings…", "设置…"),
        ["Tray.Exit"] = ("Exit", "退出"),
        ["Tray.StillRunning"] = ("Still running in the system tray.", "仍在系统托盘中运行。"),
        ["Tray.BatteryPending"] = ("battery pending", "电量读取中"),
        ["Tray.NoMouse"] = ("no mouse", "未检测到鼠标"),
        ["Tray.Waiting"] = ("waiting", "等待中"),
        ["Tray.Charging"] = ("charging", "充电中"),
        ["Tray.NotCharging"] = ("not charging", "未充电"),

        ["Toast.Battery"] = ("Battery", "电池"),
        ["Toast.ChargingStarted"] = ("Charging started", "开始充电"),
        ["Toast.ChargingBody"] = ("Mouse is charging · {0}", "鼠标正在充电 · {0}"),
        ["Toast.BatteryFullTitle"] = ("Battery full", "电量已满"),
        ["Toast.BatteryFullBody"] = ("Mouse battery is at {0}", "鼠标电量已达到 {0}"),
        ["Toast.LowBatteryTitle"] = ("Low battery", "低电量"),
        ["Toast.LowBatteryBody"] = ("Mouse battery dropped to {0}", "鼠标电量已降至 {0}"),
        ["Toast.PreviewLowBody"] = ("Preview · mouse battery at 20%", "预览 · 鼠标电量 20%"),
        ["Toast.ChargingPrefix"] = ("Charging · {0}", "充电中 · {0}"),

        ["MappingDialog.Title"] = ("Edit button mapping", "编辑按键映射"),
        ["MappingDialog.Kicker"] = ("BUTTON MAPPING", "按键映射"),
        ["MappingDialog.ButtonLabel"] = ("Button {0}", "按键 {0}"),
        ["MappingDialog.CurrentFormat"] = ("Current action: {0}", "当前动作：{0}"),
        ["MappingDialog.TypeLabel"] = ("Action type", "动作类型"),
        ["MappingDialog.Type.Mouse"] = ("Mouse button", "鼠标按键"),
        ["MappingDialog.Type.Keyboard"] = ("Keyboard key", "键盘按键"),
        ["MappingDialog.Type.Disabled"] = ("Disabled key", "禁用按键"),
        ["MappingDialog.Type.Custom"] = ("Custom HID (advanced)", "自定义 HID（高级）"),
        ["MappingDialog.MouseActionLabel"] = ("Mouse action", "鼠标动作"),
        ["MappingDialog.KeyLabel"] = ("Keyboard key", "键盘按键"),
        ["MappingDialog.ShortcutLabel"] = ("Shortcut recorder", "快捷键录入"),
        ["MappingDialog.RecordShortcut"] = ("Record shortcut", "录制快捷键"),
        ["MappingDialog.Recording"] = ("Press shortcut… (Esc to cancel)", "请按下快捷键…（Esc 取消）"),
        ["MappingDialog.ShortcutHint"] = (
            "Click Record shortcut, then press a combination such as Ctrl+C. Single keys still work from the list below.",
            "点击“录制快捷键”后按下 Ctrl+C 等组合键；单个按键仍可通过下方列表选择。"),
        ["MappingDialog.ShortcutCleared"] = ("Clear shortcut", "清除快捷键"),
        ["MappingDialog.ShortcutWaiting"] = ("Waiting for input…", "等待输入…"),
        ["MappingDialog.ShortcutCaptured"] = ("Captured: {0}", "已录入：{0}"),
        ["MappingDialog.ShortcutNotSupported"] = (
            "This key cannot be recorded. Try a letter, digit, function key or navigation key.",
            "无法录入此按键，请尝试字母、数字、功能键或方向键。"),
        ["MappingDialog.ShortcutUsing"] = ("Active shortcut: {0}", "当前快捷键：{0}"),
        ["MappingDialog.ShortcutUsingNone"] = (
            "No shortcut recorded — choose a single key below.",
            "尚未录入快捷键——可在下方选择单个按键。"),
        ["MappingDialog.KeyCustomOption"] = ("Custom HID usage…", "自定义 HID 用途…"),
        ["MappingDialog.CustomKeyUsageLabel"] = (
            "USB HID usage ID (decimal or 0x hex)",
            "USB HID 用途 ID（十进制或 0x 十六进制）"),
        ["MappingDialog.DisabledHint"] = (
            "This button will send no action.",
            "此按键将不触发任何动作。"),
        ["MappingDialog.CustomPageLabel"] = ("Usage page", "用途页（Usage Page）"),
        ["MappingDialog.CustomUsageLabel"] = ("Usage ID", "用途 ID（Usage ID）"),
        ["MappingDialog.PreviewLabel"] = ("New action", "新动作"),
        ["MappingDialog.PreviewInvalid"] = (
            "Enter a valid HID value",
            "请输入有效的 HID 数值"),
        ["MappingDialog.ErrorPage"] = (
            "Enter a valid usage page (1-65535).",
            "请输入有效的用途页（1–65535）。"),
        ["MappingDialog.ErrorUsage"] = (
            "Enter a valid usage ID (0-65535).",
            "请输入有效的用途 ID（0–65535）。"),
        ["Error.InvalidNumber"] = (
            "Enter a valid positive number.",
            "请输入有效的正数。"),
        ["Error.DriverNotInitialized"] = (
            "Device driver is not initialized.",
            "设备驱动尚未初始化。"),
        ["Error.NoMouse"] = (
            "No mouse found.",
            "未找到鼠标。"),
        ["Error.NoMappingCleared"] = (
            "No button mapping could be cleared.",
            "未能清除任何按键映射。")
    };

    public static string CurrentLanguage { get; private set; } = "en";

    public static bool IsChinese =>
        CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    public static string Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            code = CultureInfo.CurrentUICulture.Name;
        }

        return code.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-CN" : "en";
    }

    public static void SetLanguage(string? code)
    {
        CurrentLanguage = Normalize(code);
    }

    public static string T(string key)
    {
        if (!Strings.TryGetValue(key, out var pair))
        {
            return key;
        }

        return IsChinese ? pair.Zh : pair.En;
    }

    public static string Format(string key, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, T(key), args);

    public static string DescribeButtonName(string name) => name switch
    {
        "Left click" => T("Mapping.LeftClick"),
        "Right click" => T("Mapping.RightClick"),
        "Middle click" => T("Mapping.MiddleClick"),
        "Back" => T("Mapping.Back"),
        "Forward" => T("Mapping.Forward"),
        _ => name
    };

    public static string DescribeMouseAction(uint usage) => usage switch
    {
        1 => T("Mapping.LeftClick"),
        2 => T("Mapping.RightClick"),
        3 => T("Mapping.MiddleClick"),
        4 => T("Mapping.Back"),
        5 => T("Mapping.Forward"),
        _ => Format("Mapping.MouseButton", usage)
    };

    public static string DescribeTarget(uint page, uint usage, bool disabled, uint[]? keySequence = null)
    {
        if (disabled)
        {
            return T("Mapping.Disabled");
        }

        if (page == 7 && keySequence is { Length: > 1 })
        {
            return DescribeKeySequence(keySequence);
        }

        return page switch
        {
            1 => DescribeMouseAction(usage),
            7 => Format("Mapping.KeyboardUsage", usage),
            _ => Format("Mapping.CustomHid", page, usage)
        };
    }

    public static string DescribeMapping(ButtonMapping mapping) =>
        DescribeTarget(mapping.TargetUsagePage, mapping.TargetUsageId, mapping.IsDisabled, mapping.KeySequence);

    public static string DescribeKeySequence(IReadOnlyList<uint> sequence)
    {
        var parts = new string[sequence.Count];
        for (int i = 0; i < sequence.Count; i++)
        {
            parts[i] = DescribeShortcutToken(sequence[i]);
        }

        return string.Join(" + ", parts);
    }

    public static string DescribeShortcutToken(uint usage) => usage switch
    {
        0xE0 or 0xE4 => "Ctrl",
        0xE1 or 0xE5 => "Shift",
        0xE2 or 0xE6 => "Alt",
        0xE3 or 0xE7 => "Win",
        _ => HidKeyCatalog.KeyName(usage)
    };

    public static string DescribeCharging(uint chargeMode) => chargeMode switch
    {
        0 => T("Charging.ChargerError"),
        1 => T("Charging.NotCharging"),
        2 => T("Charging.Charging"),
        4 => T("Charging.ChargerIdle"),
        8 => T("Charging.ChargerError"),
        _ => Format("Charging.UnknownMode", chargeMode)
    };

    public static string DescribeRf(uint mode, uint status)
    {
        if (mode == 0 && status == 0)
        {
            return T("Rf.NoStatus");
        }

        return status switch
        {
            0 => T("Rf.Idle"),
            1 => T("Rf.Connected"),
            2 => T("Rf.Active"),
            3 => T("Rf.Pairing"),
            _ => Format("Rf.Code", status)
        };
    }

    public static string DescribeConnection(uint chargeMode, uint rfMode, string? usbMode)
    {
        if (chargeMode == 2)
        {
            return T("Connection.WiredCharging");
        }

        if (chargeMode is 1 or 4)
        {
            return string.Equals(usbMode, "wired", StringComparison.OrdinalIgnoreCase)
                ? T("Connection.Wired")
                : T("Connection.Wireless");
        }

        if (rfMode > 0)
        {
            return T("Connection.Wireless");
        }

        if (string.Equals(usbMode, "wired", StringComparison.OrdinalIgnoreCase))
        {
            return T("Connection.Wired");
        }

        return T("Connection.Connected");
    }
}
