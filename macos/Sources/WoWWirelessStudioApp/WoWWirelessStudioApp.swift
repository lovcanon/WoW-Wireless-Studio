import AppKit
import SwiftUI
import WowWirelessKit

final class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.accessory)
    }
}

@main
struct WoWWirelessStudioApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var appDelegate
    @StateObject private var model = DeviceModel()

    var body: some Scene {
        MenuBarExtra {
            MenuContent(model: model)
        } label: {
            Text(model.menuTitle)
        }
        Window("WoW Wireless Studio 设置", id: "settings") {
            SettingsView(model: model)
                .frame(width: 440)
        }
        .windowResizability(.contentSize)
    }
}

struct MenuContent: View {
    @ObservedObject var model: DeviceModel
    @Environment(\.openWindow) private var openWindow

    var body: some View {
        Text(model.statusSummary)
        Text(model.connectionSummary)
        Text(model.rfSummary)
        if let error = model.lastError {
            Text("⚠️ \(error)")
        }
        Divider()
        Button("立即刷新") {
            model.refresh()
        }
        Button("设置…") {
            openWindow(id: "settings")
            NSApp.activate(ignoringOtherApps: true)
        }
        Divider()
        Button("退出 WoW Wireless Studio") {
            NSApplication.shared.terminate(nil)
        }
    }
}

struct SettingsView: View {
    @ObservedObject var model: DeviceModel

    var body: some View {
        Form {
            Section("设备状态") {
                Text(model.statusSummary)
                Text(model.connectionSummary)
                Text(model.rfSummary)
                if let error = model.lastError {
                    Text("⚠️ \(error)").foregroundStyle(.orange)
                }
                HStack {
                    Button("立即刷新") {
                        model.refresh()
                    }
                    Button("从设备读取设置") {
                        model.reloadFromDevice()
                    }
                }
                .disabled(model.isBusy)
            }
            Section("指针") {
                Stepper(
                    "CPI 档位 1：\(model.settings.cpi1)",
                    value: $model.settings.cpi1,
                    in: 100...10000,
                    step: 100)
                Stepper(
                    "CPI 档位 2：\(model.settings.cpi2)",
                    value: $model.settings.cpi2,
                    in: 100...10000,
                    step: 100)
                Picker("回报率", selection: $model.settings.pollingRate) {
                    Text("125 Hz").tag(125)
                    Text("250 Hz").tag(250)
                    Text("500 Hz").tag(500)
                    Text("1000 Hz").tag(1000)
                }
                Stepper(
                    "离地高度：\(model.settings.liftDistance)",
                    value: $model.settings.liftDistance,
                    in: 1...5)
            }
            Section("灯光") {
                Picker("亮度", selection: $model.settings.brightness) {
                    ForEach(1...4, id: \.self) { level in
                        Text("\(level)").tag(level)
                    }
                }
                Picker("呼吸速度", selection: $model.settings.pulsation) {
                    ForEach(1...4, id: \.self) { level in
                        Text("\(level)").tag(level)
                    }
                }
            }
            Section {
                HStack {
                    Button("应用设置到设备") {
                        model.applySettings()
                    }
                    .disabled(model.isBusy || !model.isConnected)
                    Button("仅保存") {
                        model.saveSettings()
                    }
                }
            }
        }
        .formStyle(.grouped)
        .padding()
    }
}
