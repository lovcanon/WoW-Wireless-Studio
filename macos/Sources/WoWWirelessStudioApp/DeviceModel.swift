import Combine
import Foundation
import WowWirelessKit

final class DeviceModel: ObservableObject {
    @Published private(set) var status: DeviceStatus?
    @Published private(set) var isConnected = false
    @Published private(set) var isBusy = false
    @Published private(set) var lastError: String?
    @Published var settings: MouseSettings

    private let store = SettingsStore()
    private var device: WowDevice?
    private let worker = DispatchQueue(label: "wow.wireless.worker")
    private var timer: Timer?

    init() {
        settings = store.load()
        timer = Timer.scheduledTimer(withTimeInterval: 30, repeats: true) {
            [weak self] _ in
            self?.refresh()
        }
        refresh()
        reloadFromDevice()
    }

    var menuTitle: String {
        guard isConnected else {
            return "🖱 —"
        }
        guard let percent = status?.batteryPercent else {
            return "🖱 ?"
        }
        if status?.isCharging == true {
            return "⚡︎ \(percent)%"
        }
        return "🖱 \(percent)%"
    }

    var statusSummary: String {
        guard isConnected, let status else {
            return "未连接"
        }
        if status.chargerError {
            return "电量未知（充电器错误）"
        }
        guard let percent = status.batteryPercent else {
            return "电量代码 \(status.batteryStatus)（未识别）"
        }
        return status.isCharging ? "电量 \(percent)% · 充电中" : "电量 \(percent)%"
    }

    var connectionSummary: String {
        guard isConnected, let status else {
            return "连接：未连接"
        }
        switch status.connection {
        case .wiredCharging: return "连接：有线 / 充电中"
        case .wireless: return "连接：无线"
        case .connected: return "连接：已连接"
        }
    }

    var rfSummary: String {
        guard isConnected, let status else {
            return "RF：无数据"
        }
        switch status.rfState {
        case .noStatus: return "RF：无状态"
        case .idle: return "RF：空闲"
        case .connected: return "RF：已连接"
        case .active: return "RF：活动"
        case .pairing: return "RF：配对中"
        case .code(let value): return "RF：代码 \(value)"
        }
    }

    func refresh() {
        perform { device in
            let status = try device.readStatus()
            return { model in
                model.status = status
            }
        }
    }

    func reloadFromDevice() {
        let snapshot = settings
        perform { device in
            let updated = try device.readDeviceSettings(into: snapshot)
            return { model in
                model.settings = updated
                model.store.save(updated)
            }
        }
    }

    func applySettings() {
        let snapshot = settings
        store.save(snapshot)
        perform { device in
            try device.apply(snapshot)
            let status = try device.readStatus()
            return { model in
                model.status = status
            }
        }
    }

    func saveSettings() {
        store.save(settings)
    }

    private func perform(
        _ operation: @escaping (WowDevice) throws -> (DeviceModel) -> Void
    ) {
        isBusy = true
        worker.async { [weak self] in
            guard let self else {
                return
            }
            do {
                let device = try self.deviceOrOpen()
                let update = try operation(device)
                DispatchQueue.main.async {
                    update(self)
                    self.isConnected = true
                    self.lastError = nil
                    self.isBusy = false
                }
            } catch {
                DispatchQueue.main.async {
                    self.fail(error)
                }
            }
        }
    }

    private func deviceOrOpen() throws -> WowDevice {
        if let device {
            return device
        }
        let opened = try WowDevice()
        device = opened
        return opened
    }

    private func fail(_ error: Error) {
        isBusy = false
        lastError = Self.describe(error)
        if let wowError = error as? WowError,
           wowError == .transport || wowError == .deviceNotFound {
            worker.async { [weak self] in
                self?.device = nil
            }
            isConnected = false
            status = nil
        }
    }

    private static func describe(_ error: Error) -> String {
        guard let wowError = error as? WowError else {
            return error.localizedDescription
        }
        switch wowError {
        case .deviceNotFound:
            return "未找到 WoW 无线鼠标接收器（VID 1038 / PID 1332 或 1330）。"
        case .invalidArgument:
            return "设置值超出设备允许范围。"
        case .transport:
            return "与设备通信失败，稍后自动重试。"
        case .timeout:
            return "设备未响应查询，稍后自动重试。"
        case .protocolError:
            return "设备返回了无法识别的数据。"
        }
    }
}
