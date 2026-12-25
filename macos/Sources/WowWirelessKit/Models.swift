import CWowWirelessCore
import Foundation

public struct MouseSettings: Codable, Equatable {
    public var cpi1: Int
    public var cpi2: Int
    public var pollingRate: Int
    public var liftDistance: Int
    public var brightness: Int
    public var pulsation: Int

    public init(
        cpi1: Int = 1600,
        cpi2: Int = 3200,
        pollingRate: Int = 1000,
        liftDistance: Int = 3,
        brightness: Int = 4,
        pulsation: Int = 1
    ) {
        self.cpi1 = cpi1
        self.cpi2 = cpi2
        self.pollingRate = pollingRate
        self.liftDistance = liftDistance
        self.brightness = brightness
        self.pulsation = pulsation
    }
}

public struct DeviceStatus: Equatable {
    public enum Connection: Equatable {
        case wiredCharging
        case wireless
        case connected
    }

    public enum RfState: Equatable {
        case noStatus
        case idle
        case connected
        case active
        case pairing
        case code(UInt8)
    }

    public let chargeMode: UInt8
    public let batteryStatus: UInt8
    public let rfMode: UInt8
    public let rfStatus: UInt8

    public init(chargeMode: UInt8, batteryStatus: UInt8, rfMode: UInt8, rfStatus: UInt8) {
        self.chargeMode = chargeMode
        self.batteryStatus = batteryStatus
        self.rfMode = rfMode
        self.rfStatus = rfStatus
    }

    public var batteryPercent: Int? {
        let percent = wwc_core_battery_percent(chargeMode, batteryStatus)
        return percent < 0 ? nil : Int(percent)
    }

    public var isCharging: Bool { chargeMode == 2 }

    public var chargerError: Bool { chargeMode == 0 || chargeMode == 8 }

    public var rfState: RfState {
        if rfMode == 0 && rfStatus == 0 {
            return .noStatus
        }
        switch rfStatus {
        case 0: return .idle
        case 1: return .connected
        case 2: return .active
        case 3: return .pairing
        default: return .code(rfStatus)
        }
    }

    public var connection: Connection {
        if chargeMode == 2 {
            return .wiredCharging
        }
        if chargeMode == 1 || chargeMode == 4 || rfMode > 0 {
            return .wireless
        }
        return .connected
    }
}

public enum WowError: Error, Equatable {
    case deviceNotFound
    case invalidArgument
    case transport
    case timeout
    case protocolError

    init(result: Int32) {
        switch result {
        case -1: self = .invalidArgument
        case -2: self = .transport
        case -3: self = .timeout
        default: self = .protocolError
        }
    }
}
