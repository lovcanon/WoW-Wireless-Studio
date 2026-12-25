import XCTest
import CWowWirelessCore
@testable import WowWirelessKit

final class ProtocolTests: XCTestCase {
    func testQueryPayloadLayout() {
        var payload = [UInt8](repeating: 0xFF, count: 32)
        let result = wwc_core_query_payload(0x40, 0, &payload)
        XCTAssertEqual(result, 0)
        XCTAssertEqual(payload[0], 0x40)
        XCTAssertEqual(payload[1], 0)
        XCTAssertTrue(payload.dropFirst(2).allSatisfy { $0 == 0 })
    }

    func testSettingPayloadValidation() {
        var payload = [UInt8](repeating: 0, count: 32)
        XCTAssertEqual(wwc_core_setting_payload(0x03, 1, 16, &payload), 0)
        XCTAssertEqual(payload[0], 0x03)
        XCTAssertEqual(payload[1], 1)
        XCTAssertEqual(payload[2], 16)
        XCTAssertEqual(wwc_core_setting_payload(0x03, 0, 16, &payload), -1)
        XCTAssertEqual(wwc_core_setting_payload(0x04, 0, 5, &payload), -1)
        XCTAssertEqual(wwc_core_setting_payload(0x0B, 0, 6, &payload), -1)
    }

    func testDpiConversion() {
        var encoded: UInt8 = 0
        var cpi: UInt32 = 0
        XCTAssertEqual(wwc_core_dpi_to_firmware(1600, &encoded), 0)
        XCTAssertEqual(encoded, 16)
        XCTAssertEqual(wwc_core_dpi_from_firmware(100, &cpi), 0)
        XCTAssertEqual(cpi, 10000)
        XCTAssertEqual(wwc_core_dpi_to_firmware(150, &encoded), -1)
    }

    func testPollingConversion() {
        var encoded: UInt8 = 0
        var hertz: UInt32 = 0
        XCTAssertEqual(wwc_core_polling_to_firmware(125, &encoded), 0)
        XCTAssertEqual(encoded, 4)
        XCTAssertEqual(wwc_core_polling_from_firmware(2, &hertz), 0)
        XCTAssertEqual(hertz, 500)
        XCTAssertEqual(wwc_core_polling_to_firmware(2000, &encoded), -1)
    }

    func testBatteryDecode() {
        XCTAssertEqual(wwc_core_battery_percent(0, 0), 0)
        XCTAssertEqual(wwc_core_battery_percent(2, 1), 25)
        XCTAssertEqual(wwc_core_battery_percent(0, 2), 50)
        XCTAssertEqual(wwc_core_battery_percent(0, 4), 75)
        XCTAssertEqual(wwc_core_battery_percent(0, 8), 100)
        XCTAssertEqual(wwc_core_battery_percent(8, 8), -1)
        XCTAssertEqual(wwc_core_battery_percent(0, 3), -1)
    }

    func testDeviceStatusMapping() {
        let charging = DeviceStatus(
            chargeMode: 2, batteryStatus: 4, rfMode: 0, rfStatus: 0)
        XCTAssertEqual(charging.batteryPercent, 75)
        XCTAssertTrue(charging.isCharging)
        XCTAssertEqual(charging.connection, .wiredCharging)
        XCTAssertEqual(charging.rfState, .noStatus)

        let wireless = DeviceStatus(
            chargeMode: 1, batteryStatus: 8, rfMode: 1, rfStatus: 2)
        XCTAssertEqual(wireless.batteryPercent, 100)
        XCTAssertFalse(wireless.isCharging)
        XCTAssertEqual(wireless.connection, .wireless)
        XCTAssertEqual(wireless.rfState, .active)

        let chargerError = DeviceStatus(
            chargeMode: 8, batteryStatus: 8, rfMode: 0, rfStatus: 0)
        XCTAssertNil(chargerError.batteryPercent)
        XCTAssertTrue(chargerError.chargerError)
    }

    func testSettingsDefaults() {
        let settings = MouseSettings()
        XCTAssertEqual(settings.cpi1, 1600)
        XCTAssertEqual(settings.cpi2, 3200)
        XCTAssertEqual(settings.pollingRate, 1000)
        XCTAssertEqual(settings.liftDistance, 3)
        XCTAssertEqual(settings.brightness, 4)
        XCTAssertEqual(settings.pulsation, 1)
    }
}
