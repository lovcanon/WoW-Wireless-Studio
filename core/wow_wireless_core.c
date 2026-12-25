#include "wow_wireless_core.h"

#include <string.h>
#include <time.h>

static uint64_t core_now_ms(void)
{
    struct timespec ts;

    if (timespec_get(&ts, TIME_UTC) != TIME_UTC) {
        return 0;
    }
    return (uint64_t)ts.tv_sec * 1000U + (uint64_t)(ts.tv_nsec / 1000000L);
}

static int core_selector_is_queryable(uint8_t selector, uint8_t subselector)
{
    switch (selector) {
    case WWC_CORE_SELECTOR_FIRMWARE_VERSION:
    case WWC_CORE_SELECTOR_MODEL_NUMBER:
    case WWC_CORE_SELECTOR_USB_POLLING_RATE:
    case WWC_CORE_SELECTOR_LED_BRIGHTNESS:
    case WWC_CORE_SELECTOR_RESOLUTION_LEVEL:
    case WWC_CORE_SELECTOR_CHARGER:
    case WWC_CORE_SELECTOR_RF:
        return subselector == 0;
    case WWC_CORE_SELECTOR_MOUSE_RESOLUTION:
        return subselector == 1 || subselector == 2;
    default:
        return 0;
    }
}

static int core_setting_value_is_allowed(
    uint8_t setting,
    uint8_t channel,
    uint8_t value)
{
    switch (setting) {
    case WWC_CORE_SETTING_DPI:
        return (channel == 1 || channel == 2) && value >= 1 && value <= 100;
    case WWC_CORE_SETTING_POLLING_RATE:
        return channel == 0 && value >= 1 && value <= 4;
    case WWC_CORE_SETTING_BRIGHTNESS:
    case WWC_CORE_SETTING_PULSATION:
        return (channel == 1 || channel == 2) && value >= 1 && value <= 4;
    case WWC_CORE_SETTING_LIFT_DISTANCE:
        return channel == 0 && value >= 1 && value <= 5;
    default:
        return 0;
    }
}

int wwc_core_query_payload(
    uint8_t selector,
    uint8_t subselector,
    uint8_t payload[WWC_CORE_PAYLOAD_LENGTH])
{
    if (payload == NULL || !core_selector_is_queryable(selector, subselector)) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    memset(payload, 0, WWC_CORE_PAYLOAD_LENGTH);
    payload[0] = selector;
    payload[1] = subselector;
    return WWC_CORE_OK;
}

int wwc_core_setting_payload(
    uint8_t setting,
    uint8_t channel,
    uint8_t value,
    uint8_t payload[WWC_CORE_PAYLOAD_LENGTH])
{
    if (payload == NULL || !core_setting_value_is_allowed(setting, channel, value)) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    memset(payload, 0, WWC_CORE_PAYLOAD_LENGTH);
    payload[0] = setting;
    payload[1] = channel;
    payload[2] = value;
    return WWC_CORE_OK;
}

static int core_transport_is_valid(const wwc_core_transport *transport)
{
    return transport != NULL
        && transport->control_write != NULL
        && transport->read_response != NULL
        && transport->drain != NULL;
}

static void core_drain_until_quiet(const wwc_core_transport *transport)
{
    uint8_t buffer[WWC_CORE_RESPONSE_MAX_LENGTH];
    uint32_t length;
    uint64_t quiet_start;

    transport->drain(transport->context);
    quiet_start = core_now_ms();
    for (;;) {
        uint64_t elapsed = core_now_ms() - quiet_start;
        uint32_t remaining;
        int result;

        if (elapsed >= WWC_CORE_DRAIN_QUIET_MS) {
            break;
        }
        remaining = (uint32_t)(WWC_CORE_DRAIN_QUIET_MS - elapsed);
        result = transport->read_response(
            transport->context, buffer, sizeof(buffer), remaining, &length);
        if (result == WWC_CORE_OK) {
            transport->drain(transport->context);
            quiet_start = core_now_ms();
        }
        else {
            break;
        }
    }
    transport->drain(transport->context);
}

int wwc_core_query(
    const wwc_core_transport *transport,
    uint8_t selector,
    uint8_t subselector,
    uint8_t *first,
    uint8_t *second)
{
    uint8_t payload[WWC_CORE_PAYLOAD_LENGTH];
    uint8_t buffer[WWC_CORE_RESPONSE_MAX_LENGTH];
    uint64_t deadline;
    int result;

    if (!core_transport_is_valid(transport) || first == NULL || second == NULL) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    result = wwc_core_query_payload(selector, subselector, payload);
    if (result != WWC_CORE_OK) {
        return result;
    }

    core_drain_until_quiet(transport);

    result = transport->control_write(
        transport->context,
        WWC_CORE_REQUEST_TYPE_STATUS,
        WWC_CORE_CONTROL_REQUEST,
        WWC_CORE_CONTROL_VALUE,
        WWC_CORE_CONTROL_INDEX,
        payload,
        WWC_CORE_PAYLOAD_LENGTH);
    if (result != WWC_CORE_OK) {
        return WWC_CORE_ERR_TRANSPORT;
    }

    deadline = core_now_ms() + WWC_CORE_RESPONSE_TIMEOUT_MS;
    for (;;) {
        uint64_t now = core_now_ms();
        uint32_t remaining;
        uint32_t length = 0;

        if (now >= deadline) {
            return WWC_CORE_ERR_TIMEOUT;
        }
        remaining = (uint32_t)(deadline - now);
        result = transport->read_response(
            transport->context, buffer, sizeof(buffer), remaining, &length);
        if (result == WWC_CORE_ERR_TIMEOUT) {
            return WWC_CORE_ERR_TIMEOUT;
        }
        if (result != WWC_CORE_OK) {
            return WWC_CORE_ERR_TRANSPORT;
        }
        if (length >= WWC_CORE_RESPONSE_MIN_LENGTH
            && buffer[0] == WWC_CORE_RESPONSE_REPORT_ID) {
            *first = buffer[1];
            *second = buffer[2];
            return WWC_CORE_OK;
        }
    }
}

int wwc_core_write_setting(
    const wwc_core_transport *transport,
    uint8_t setting,
    uint8_t channel,
    uint8_t value)
{
    uint8_t payload[WWC_CORE_PAYLOAD_LENGTH];
    int result;

    if (!core_transport_is_valid(transport)) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    result = wwc_core_setting_payload(setting, channel, value, payload);
    if (result != WWC_CORE_OK) {
        return result;
    }
    result = transport->control_write(
        transport->context,
        WWC_CORE_REQUEST_TYPE_PROFILE,
        WWC_CORE_CONTROL_REQUEST,
        WWC_CORE_CONTROL_VALUE,
        WWC_CORE_CONTROL_INDEX,
        payload,
        WWC_CORE_PAYLOAD_LENGTH);
    return result == WWC_CORE_OK ? WWC_CORE_OK : WWC_CORE_ERR_TRANSPORT;
}

int wwc_core_read_status_pair(
    const wwc_core_transport *transport,
    uint8_t *charge_mode,
    uint8_t *battery_status,
    uint8_t *rf_mode,
    uint8_t *rf_status)
{
    int result;

    if (charge_mode == NULL || battery_status == NULL
        || rf_mode == NULL || rf_status == NULL) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    result = wwc_core_query(
        transport, WWC_CORE_SELECTOR_CHARGER, 0, charge_mode, battery_status);
    if (result != WWC_CORE_OK) {
        return result;
    }
    return wwc_core_query(
        transport, WWC_CORE_SELECTOR_RF, 0, rf_mode, rf_status);
}

int wwc_core_dpi_to_firmware(uint32_t cpi, uint8_t *value)
{
    if (value == NULL || cpi < 100 || cpi > 10000 || cpi % 100 != 0) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    *value = (uint8_t)(cpi / 100U);
    return WWC_CORE_OK;
}

int wwc_core_dpi_from_firmware(uint8_t value, uint32_t *cpi)
{
    if (cpi == NULL || value < 1 || value > 100) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    *cpi = (uint32_t)value * 100U;
    return WWC_CORE_OK;
}

int wwc_core_polling_to_firmware(uint32_t hertz, uint8_t *value)
{
    if (value == NULL) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    switch (hertz) {
    case 1000:
        *value = 1;
        return WWC_CORE_OK;
    case 500:
        *value = 2;
        return WWC_CORE_OK;
    case 250:
        *value = 3;
        return WWC_CORE_OK;
    case 125:
        *value = 4;
        return WWC_CORE_OK;
    default:
        return WWC_CORE_ERR_ARGUMENT;
    }
}

int wwc_core_polling_from_firmware(uint8_t value, uint32_t *hertz)
{
    if (hertz == NULL) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    switch (value) {
    case 1:
        *hertz = 1000;
        return WWC_CORE_OK;
    case 2:
        *hertz = 500;
        return WWC_CORE_OK;
    case 3:
        *hertz = 250;
        return WWC_CORE_OK;
    case 4:
        *hertz = 125;
        return WWC_CORE_OK;
    default:
        return WWC_CORE_ERR_ARGUMENT;
    }
}

int wwc_core_read_dpi(
    const wwc_core_transport *transport,
    uint8_t channel,
    uint32_t *cpi)
{
    uint8_t first = 0;
    uint8_t second = 0;
    int result;

    if (cpi == NULL || (channel != 1 && channel != 2)) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    result = wwc_core_query(
        transport, WWC_CORE_SELECTOR_MOUSE_RESOLUTION, channel, &first, &second);
    if (result != WWC_CORE_OK) {
        return result;
    }
    if (wwc_core_dpi_from_firmware(first, cpi) != WWC_CORE_OK) {
        return WWC_CORE_ERR_PROTOCOL;
    }
    return WWC_CORE_OK;
}

int wwc_core_read_polling_rate(
    const wwc_core_transport *transport,
    uint32_t *hertz)
{
    uint8_t first = 0;
    uint8_t second = 0;
    int result;

    if (hertz == NULL) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    result = wwc_core_query(
        transport, WWC_CORE_SELECTOR_USB_POLLING_RATE, 0, &first, &second);
    if (result != WWC_CORE_OK) {
        return result;
    }
    if (wwc_core_polling_from_firmware(first, hertz) != WWC_CORE_OK) {
        return WWC_CORE_ERR_PROTOCOL;
    }
    return WWC_CORE_OK;
}

int wwc_core_read_brightness(
    const wwc_core_transport *transport,
    uint8_t *level)
{
    uint8_t first = 0;
    uint8_t second = 0;
    int result;

    if (level == NULL) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    result = wwc_core_query(
        transport, WWC_CORE_SELECTOR_LED_BRIGHTNESS, 0, &first, &second);
    if (result != WWC_CORE_OK) {
        return result;
    }
    if (first < 1 || first > 4) {
        return WWC_CORE_ERR_PROTOCOL;
    }
    *level = first;
    return WWC_CORE_OK;
}

int wwc_core_write_dpi(
    const wwc_core_transport *transport,
    uint8_t channel,
    uint32_t cpi)
{
    uint8_t encoded = 0;

    if (wwc_core_dpi_to_firmware(cpi, &encoded) != WWC_CORE_OK) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    return wwc_core_write_setting(
        transport, WWC_CORE_SETTING_DPI, channel, encoded);
}

int wwc_core_write_polling_rate(
    const wwc_core_transport *transport,
    uint32_t hertz)
{
    uint8_t encoded = 0;

    if (wwc_core_polling_to_firmware(hertz, &encoded) != WWC_CORE_OK) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    return wwc_core_write_setting(
        transport, WWC_CORE_SETTING_POLLING_RATE, 0, encoded);
}

int wwc_core_write_lift_distance(
    const wwc_core_transport *transport,
    uint32_t level)
{
    if (level < 1 || level > 5) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    return wwc_core_write_setting(
        transport, WWC_CORE_SETTING_LIFT_DISTANCE, 0, (uint8_t)level);
}

int wwc_core_write_brightness(
    const wwc_core_transport *transport,
    uint8_t channel,
    uint32_t level)
{
    if (level < 1 || level > 4) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    return wwc_core_write_setting(
        transport, WWC_CORE_SETTING_BRIGHTNESS, channel, (uint8_t)level);
}

int wwc_core_write_pulsation(
    const wwc_core_transport *transport,
    uint8_t channel,
    uint32_t level)
{
    if (level < 1 || level > 4) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    return wwc_core_write_setting(
        transport, WWC_CORE_SETTING_PULSATION, channel, (uint8_t)level);
}

int wwc_core_battery_percent(uint8_t charge_mode, uint8_t battery_status)
{
    if (charge_mode == 8) {
        return -1;
    }
    switch (battery_status) {
    case 0:
        return 0;
    case 1:
        return 25;
    case 2:
        return 50;
    case 4:
        return 75;
    case 8:
        return 100;
    default:
        return -1;
    }
}

int wwc_core_is_charging(uint8_t charge_mode)
{
    return charge_mode == 2;
}
