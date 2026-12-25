#ifndef WOW_WIRELESS_CORE_H
#define WOW_WIRELESS_CORE_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define WWC_CORE_VENDOR_ID 0x1038U
#define WWC_CORE_PRODUCT_ID_WIRELESS 0x1332U
#define WWC_CORE_PRODUCT_ID_WIRED 0x1330U

#define WWC_CORE_PAYLOAD_LENGTH 32U
#define WWC_CORE_RESPONSE_REPORT_ID 0x00U
#define WWC_CORE_RESPONSE_MIN_LENGTH 33U
#define WWC_CORE_RESPONSE_MAX_LENGTH 64U

#define WWC_CORE_REQUEST_TYPE_STATUS 0x22U
#define WWC_CORE_REQUEST_TYPE_PROFILE 0x21U
#define WWC_CORE_CONTROL_REQUEST 0x09U
#define WWC_CORE_CONTROL_VALUE 0x0200U
#define WWC_CORE_CONTROL_INDEX 0x0000U

#define WWC_CORE_RESPONSE_TIMEOUT_MS 500U
#define WWC_CORE_DRAIN_QUIET_MS 200U

#define WWC_CORE_SELECTOR_FIRMWARE_VERSION 0x10U
#define WWC_CORE_SELECTOR_MODEL_NUMBER 0x11U
#define WWC_CORE_SELECTOR_MOUSE_RESOLUTION 0x13U
#define WWC_CORE_SELECTOR_USB_POLLING_RATE 0x14U
#define WWC_CORE_SELECTOR_LED_BRIGHTNESS 0x15U
#define WWC_CORE_SELECTOR_RESOLUTION_LEVEL 0x16U
#define WWC_CORE_SELECTOR_CHARGER 0x40U
#define WWC_CORE_SELECTOR_RF 0x41U

#define WWC_CORE_SETTING_DPI 0x03U
#define WWC_CORE_SETTING_POLLING_RATE 0x04U
#define WWC_CORE_SETTING_BRIGHTNESS 0x05U
#define WWC_CORE_SETTING_PULSATION 0x07U
#define WWC_CORE_SETTING_LIFT_DISTANCE 0x0BU

enum wwc_core_result {
    WWC_CORE_OK = 0,
    WWC_CORE_ERR_ARGUMENT = -1,
    WWC_CORE_ERR_TRANSPORT = -2,
    WWC_CORE_ERR_TIMEOUT = -3,
    WWC_CORE_ERR_PROTOCOL = -4
};

typedef struct wwc_core_transport {
    void *context;
    int (*control_write)(
        void *context,
        uint8_t request_type,
        uint8_t request,
        uint16_t value,
        uint16_t index,
        const uint8_t *data,
        uint32_t length);
    int (*read_response)(
        void *context,
        uint8_t *buffer,
        uint32_t capacity,
        uint32_t timeout_ms,
        uint32_t *out_length);
    void (*drain)(void *context);
} wwc_core_transport;

int wwc_core_query_payload(
    uint8_t selector,
    uint8_t subselector,
    uint8_t payload[WWC_CORE_PAYLOAD_LENGTH]);

int wwc_core_setting_payload(
    uint8_t setting,
    uint8_t channel,
    uint8_t value,
    uint8_t payload[WWC_CORE_PAYLOAD_LENGTH]);

int wwc_core_query(
    const wwc_core_transport *transport,
    uint8_t selector,
    uint8_t subselector,
    uint8_t *first,
    uint8_t *second);

int wwc_core_write_setting(
    const wwc_core_transport *transport,
    uint8_t setting,
    uint8_t channel,
    uint8_t value);

int wwc_core_read_status_pair(
    const wwc_core_transport *transport,
    uint8_t *charge_mode,
    uint8_t *battery_status,
    uint8_t *rf_mode,
    uint8_t *rf_status);

int wwc_core_read_dpi(
    const wwc_core_transport *transport,
    uint8_t channel,
    uint32_t *cpi);

int wwc_core_read_polling_rate(
    const wwc_core_transport *transport,
    uint32_t *hertz);

int wwc_core_read_brightness(
    const wwc_core_transport *transport,
    uint8_t *level);

int wwc_core_write_dpi(
    const wwc_core_transport *transport,
    uint8_t channel,
    uint32_t cpi);

int wwc_core_write_polling_rate(
    const wwc_core_transport *transport,
    uint32_t hertz);

int wwc_core_write_lift_distance(
    const wwc_core_transport *transport,
    uint32_t level);

int wwc_core_write_brightness(
    const wwc_core_transport *transport,
    uint8_t channel,
    uint32_t level);

int wwc_core_write_pulsation(
    const wwc_core_transport *transport,
    uint8_t channel,
    uint32_t level);

int wwc_core_dpi_to_firmware(uint32_t cpi, uint8_t *value);
int wwc_core_dpi_from_firmware(uint8_t value, uint32_t *cpi);
int wwc_core_polling_to_firmware(uint32_t hertz, uint8_t *value);
int wwc_core_polling_from_firmware(uint8_t value, uint32_t *hertz);

int wwc_core_battery_percent(uint8_t charge_mode, uint8_t battery_status);
int wwc_core_is_charging(uint8_t charge_mode);

#ifdef __cplusplus
}
#endif

#endif
