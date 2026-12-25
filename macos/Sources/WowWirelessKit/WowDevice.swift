import CWowWirelessCore
import CWowWirelessDarwin
import Foundation

public final class WowDevice {
    private let handle: OpaquePointer
    private var transport: wwc_core_transport
    private let queue = DispatchQueue(label: "wow.wireless.device")

    public init() throws {
        guard let opened = wwc_darwin_open() else {
            throw WowError.deviceNotFound
        }
        handle = opened
        transport = wwc_core_transport()
        wwc_darwin_transport(opened, &transport)
    }

    deinit {
        wwc_darwin_close(handle)
    }

    public var productId: Int { Int(wwc_darwin_product_id(handle)) }

    public var usesRawControl: Bool { wwc_darwin_uses_raw_control(handle) != 0 }

    public func readStatus() throws -> DeviceStatus {
        try queue.sync {
            var chargeMode: UInt8 = 0
            var batteryStatus: UInt8 = 0
            var rfMode: UInt8 = 0
            var rfStatus: UInt8 = 0
            let result = wwc_core_read_status_pair(
                &transport, &chargeMode, &batteryStatus, &rfMode, &rfStatus)
            try Self.check(result)
            return DeviceStatus(
                chargeMode: chargeMode,
                batteryStatus: batteryStatus,
                rfMode: rfMode,
                rfStatus: rfStatus)
        }
    }

    public func readDeviceSettings(into settings: MouseSettings) throws -> MouseSettings {
        try queue.sync {
            var updated = settings
            var cpi: UInt32 = 0
            var hertz: UInt32 = 0
            var brightness: UInt8 = 0
            try Self.check(wwc_core_read_dpi(&transport, 1, &cpi))
            updated.cpi1 = Int(cpi)
            try Self.check(wwc_core_read_dpi(&transport, 2, &cpi))
            updated.cpi2 = Int(cpi)
            try Self.check(wwc_core_read_polling_rate(&transport, &hertz))
            updated.pollingRate = Int(hertz)
            try Self.check(wwc_core_read_brightness(&transport, &brightness))
            updated.brightness = Int(brightness)
            return updated
        }
    }

    public func apply(_ settings: MouseSettings) throws {
        try queue.sync {
            try Self.check(wwc_core_write_dpi(&transport, 1, UInt32(settings.cpi1)))
            try Self.check(wwc_core_write_dpi(&transport, 2, UInt32(settings.cpi2)))
            try Self.check(wwc_core_write_polling_rate(&transport, UInt32(settings.pollingRate)))
            try Self.check(wwc_core_write_lift_distance(&transport, UInt32(settings.liftDistance)))
            try Self.check(wwc_core_write_brightness(&transport, 1, UInt32(settings.brightness)))
            try Self.check(wwc_core_write_pulsation(&transport, 1, UInt32(settings.pulsation)))
        }
    }

    private static func check(_ result: Int32) throws {
        if result != 0 {
            throw WowError(result: result)
        }
    }
}
