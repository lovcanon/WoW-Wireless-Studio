#include <stdio.h>
#include <string.h>

#include "wow_wireless_core.h"

static int failures;

#define CHECK(condition) \
    do { \
        if (!(condition)) { \
            failures += 1; \
            fprintf(stderr, "FAIL %s:%d %s\n", __FILE__, __LINE__, #condition); \
        } \
    } while (0)

typedef struct fake_transport_state {
    uint8_t last_request_type;
    uint8_t last_request;
    uint16_t last_value;
    uint16_t last_index;
    uint8_t last_payload[WWC_CORE_PAYLOAD_LENGTH];
    uint32_t last_length;
    int control_result;
    int write_count;
    int drain_count;
    uint8_t responses[8][WWC_CORE_RESPONSE_MAX_LENGTH];
    uint32_t response_lengths[8];
    int response_count;
    int response_cursor;
} fake_transport_state;

static fake_transport_state fake_state;

static void fake_reset(void)
{
    memset(&fake_state, 0, sizeof(fake_state));
    fake_state.control_result = WWC_CORE_OK;
}

static void fake_push_response(uint8_t first, uint8_t second)
{
    int slot = fake_state.response_count;

    memset(fake_state.responses[slot], 0, WWC_CORE_RESPONSE_MAX_LENGTH);
    fake_state.responses[slot][0] = 0;
    fake_state.responses[slot][1] = first;
    fake_state.responses[slot][2] = second;
    fake_state.response_lengths[slot] = WWC_CORE_RESPONSE_MIN_LENGTH;
    fake_state.response_count += 1;
}

static int fake_control_write(
    void *context,
    uint8_t request_type,
    uint8_t request,
    uint16_t value,
    uint16_t index,
    const uint8_t *data,
    uint32_t length)
{
    (void)context;
    fake_state.last_request_type = request_type;
    fake_state.last_request = request;
    fake_state.last_value = value;
    fake_state.last_index = index;
    fake_state.last_length = length;
    if (length <= WWC_CORE_PAYLOAD_LENGTH) {
        memcpy(fake_state.last_payload, data, length);
    }
    fake_state.write_count += 1;
    return fake_state.control_result;
}

static int fake_read_response(
    void *context,
    uint8_t *buffer,
    uint32_t capacity,
    uint32_t timeout_ms,
    uint32_t *out_length)
{
    int slot;

    (void)context;
    (void)timeout_ms;
    if (fake_state.write_count == 0
        || fake_state.response_cursor >= fake_state.response_count) {
        return WWC_CORE_ERR_TIMEOUT;
    }
    slot = fake_state.response_cursor;
    fake_state.response_cursor += 1;
    if (fake_state.response_lengths[slot] > capacity) {
        return WWC_CORE_ERR_TRANSPORT;
    }
    memcpy(buffer, fake_state.responses[slot], fake_state.response_lengths[slot]);
    *out_length = fake_state.response_lengths[slot];
    return WWC_CORE_OK;
}

static void fake_drain(void *context)
{
    (void)context;
    fake_state.drain_count += 1;
}

static void fake_transport_init(wwc_core_transport *transport)
{
    transport->context = NULL;
    transport->control_write = fake_control_write;
    transport->read_response = fake_read_response;
    transport->drain = fake_drain;
}

static void test_query_payload(void)
{
    uint8_t payload[WWC_CORE_PAYLOAD_LENGTH];
    uint32_t index;

    CHECK(wwc_core_query_payload(WWC_CORE_SELECTOR_CHARGER, 0, payload) == WWC_CORE_OK);
    CHECK(payload[0] == 0x40 && payload[1] == 0);
    for (index = 2; index < WWC_CORE_PAYLOAD_LENGTH; ++index) {
        CHECK(payload[index] == 0);
    }
    CHECK(wwc_core_query_payload(WWC_CORE_SELECTOR_MOUSE_RESOLUTION, 1, payload) == WWC_CORE_OK);
    CHECK(wwc_core_query_payload(WWC_CORE_SELECTOR_MOUSE_RESOLUTION, 2, payload) == WWC_CORE_OK);
    CHECK(wwc_core_query_payload(WWC_CORE_SELECTOR_MOUSE_RESOLUTION, 0, payload) == WWC_CORE_ERR_ARGUMENT);
    CHECK(wwc_core_query_payload(WWC_CORE_SELECTOR_CHARGER, 1, payload) == WWC_CORE_ERR_ARGUMENT);
    CHECK(wwc_core_query_payload(0x99, 0, payload) == WWC_CORE_ERR_ARGUMENT);
}

static void test_setting_payload(void)
{
    uint8_t payload[WWC_CORE_PAYLOAD_LENGTH];

    CHECK(wwc_core_setting_payload(WWC_CORE_SETTING_DPI, 1, 16, payload) == WWC_CORE_OK);
    CHECK(payload[0] == 0x03 && payload[1] == 1 && payload[2] == 16);
    CHECK(wwc_core_setting_payload(WWC_CORE_SETTING_DPI, 0, 16, payload) == WWC_CORE_ERR_ARGUMENT);
    CHECK(wwc_core_setting_payload(WWC_CORE_SETTING_DPI, 1, 0, payload) == WWC_CORE_ERR_ARGUMENT);
    CHECK(wwc_core_setting_payload(WWC_CORE_SETTING_DPI, 1, 101, payload) == WWC_CORE_ERR_ARGUMENT);
    CHECK(wwc_core_setting_payload(WWC_CORE_SETTING_POLLING_RATE, 0, 4, payload) == WWC_CORE_OK);
    CHECK(wwc_core_setting_payload(WWC_CORE_SETTING_POLLING_RATE, 1, 4, payload) == WWC_CORE_ERR_ARGUMENT);
    CHECK(wwc_core_setting_payload(WWC_CORE_SETTING_POLLING_RATE, 0, 5, payload) == WWC_CORE_ERR_ARGUMENT);
    CHECK(wwc_core_setting_payload(WWC_CORE_SETTING_LIFT_DISTANCE, 0, 5, payload) == WWC_CORE_OK);
    CHECK(wwc_core_setting_payload(WWC_CORE_SETTING_LIFT_DISTANCE, 0, 6, payload) == WWC_CORE_ERR_ARGUMENT);
    CHECK(wwc_core_setting_payload(WWC_CORE_SETTING_BRIGHTNESS, 2, 4, payload) == WWC_CORE_OK);
    CHECK(wwc_core_setting_payload(WWC_CORE_SETTING_PULSATION, 1, 1, payload) == WWC_CORE_OK);
    CHECK(wwc_core_setting_payload(WWC_CORE_SETTING_PULSATION, 1, 0, payload) == WWC_CORE_ERR_ARGUMENT);
}

static void test_conversions(void)
{
    uint8_t encoded = 0;
    uint32_t decoded = 0;

    CHECK(wwc_core_dpi_to_firmware(1600, &encoded) == WWC_CORE_OK && encoded == 16);
    CHECK(wwc_core_dpi_to_firmware(10000, &encoded) == WWC_CORE_OK && encoded == 100);
    CHECK(wwc_core_dpi_to_firmware(150, &encoded) == WWC_CORE_ERR_ARGUMENT);
    CHECK(wwc_core_dpi_to_firmware(0, &encoded) == WWC_CORE_ERR_ARGUMENT);
    CHECK(wwc_core_dpi_to_firmware(10100, &encoded) == WWC_CORE_ERR_ARGUMENT);
    CHECK(wwc_core_dpi_from_firmware(16, &decoded) == WWC_CORE_OK && decoded == 1600);
    CHECK(wwc_core_dpi_from_firmware(0, &decoded) == WWC_CORE_ERR_ARGUMENT);
    CHECK(wwc_core_dpi_from_firmware(101, &decoded) == WWC_CORE_ERR_ARGUMENT);

    CHECK(wwc_core_polling_to_firmware(1000, &encoded) == WWC_CORE_OK && encoded == 1);
    CHECK(wwc_core_polling_to_firmware(500, &encoded) == WWC_CORE_OK && encoded == 2);
    CHECK(wwc_core_polling_to_firmware(250, &encoded) == WWC_CORE_OK && encoded == 3);
    CHECK(wwc_core_polling_to_firmware(125, &encoded) == WWC_CORE_OK && encoded == 4);
    CHECK(wwc_core_polling_to_firmware(8000, &encoded) == WWC_CORE_ERR_ARGUMENT);
    CHECK(wwc_core_polling_from_firmware(1, &decoded) == WWC_CORE_OK && decoded == 1000);
    CHECK(wwc_core_polling_from_firmware(4, &decoded) == WWC_CORE_OK && decoded == 125);
    CHECK(wwc_core_polling_from_firmware(0, &decoded) == WWC_CORE_ERR_ARGUMENT);
    CHECK(wwc_core_polling_from_firmware(5, &decoded) == WWC_CORE_ERR_ARGUMENT);
}

static void test_battery_decode(void)
{
    CHECK(wwc_core_battery_percent(0, 0) == 0);
    CHECK(wwc_core_battery_percent(0, 1) == 25);
    CHECK(wwc_core_battery_percent(0, 2) == 50);
    CHECK(wwc_core_battery_percent(0, 4) == 75);
    CHECK(wwc_core_battery_percent(0, 8) == 100);
    CHECK(wwc_core_battery_percent(2, 4) == 75);
    CHECK(wwc_core_battery_percent(8, 8) == -1);
    CHECK(wwc_core_battery_percent(0, 3) == -1);
    CHECK(wwc_core_is_charging(2) == 1);
    CHECK(wwc_core_is_charging(0) == 0);
    CHECK(wwc_core_is_charging(8) == 0);
}

static void test_query_flow(void)
{
    wwc_core_transport transport;
    uint8_t first = 0;
    uint8_t second = 0;

    fake_transport_init(&transport);
    fake_reset();
    fake_push_response(0x02, 0x04);

    CHECK(wwc_core_query(&transport, WWC_CORE_SELECTOR_CHARGER, 0, &first, &second) == WWC_CORE_OK);
    CHECK(first == 0x02 && second == 0x04);
    CHECK(fake_state.last_request_type == WWC_CORE_REQUEST_TYPE_STATUS);
    CHECK(fake_state.last_request == WWC_CORE_CONTROL_REQUEST);
    CHECK(fake_state.last_value == WWC_CORE_CONTROL_VALUE);
    CHECK(fake_state.last_index == WWC_CORE_CONTROL_INDEX);
    CHECK(fake_state.last_length == WWC_CORE_PAYLOAD_LENGTH);
    CHECK(fake_state.last_payload[0] == WWC_CORE_SELECTOR_CHARGER);
    CHECK(fake_state.write_count == 1);
}

static void test_query_timeout(void)
{
    wwc_core_transport transport;
    uint8_t first = 0;
    uint8_t second = 0;

    fake_transport_init(&transport);
    fake_reset();
    CHECK(wwc_core_query(&transport, WWC_CORE_SELECTOR_RF, 0, &first, &second) == WWC_CORE_ERR_TIMEOUT);
    CHECK(fake_state.write_count == 1);
}

static void test_query_transport_failure(void)
{
    wwc_core_transport transport;
    uint8_t first = 0;
    uint8_t second = 0;

    fake_transport_init(&transport);
    fake_reset();
    fake_state.control_result = WWC_CORE_ERR_TRANSPORT;
    CHECK(wwc_core_query(&transport, WWC_CORE_SELECTOR_RF, 0, &first, &second) == WWC_CORE_ERR_TRANSPORT);
}

static void test_status_pair(void)
{
    wwc_core_transport transport;
    uint8_t charge_mode = 0;
    uint8_t battery = 0;
    uint8_t rf_mode = 0;
    uint8_t rf_status = 0;
    int result;

    fake_transport_init(&transport);
    fake_reset();
    result = wwc_core_read_status_pair(
        &transport, &charge_mode, &battery, &rf_mode, &rf_status);
    CHECK(result == WWC_CORE_ERR_TIMEOUT);
    CHECK(fake_state.write_count == 1);
    CHECK(fake_state.last_payload[0] == WWC_CORE_SELECTOR_CHARGER);
}

static void test_write_setting_flow(void)
{
    wwc_core_transport transport;

    fake_transport_init(&transport);
    fake_reset();
    CHECK(wwc_core_write_dpi(&transport, 1, 1600) == WWC_CORE_OK);
    CHECK(fake_state.last_request_type == WWC_CORE_REQUEST_TYPE_PROFILE);
    CHECK(fake_state.last_payload[0] == WWC_CORE_SETTING_DPI);
    CHECK(fake_state.last_payload[1] == 1);
    CHECK(fake_state.last_payload[2] == 16);
    CHECK(wwc_core_write_polling_rate(&transport, 250) == WWC_CORE_OK);
    CHECK(fake_state.last_payload[2] == 3);
    CHECK(wwc_core_write_lift_distance(&transport, 3) == WWC_CORE_OK);
    CHECK(fake_state.last_payload[0] == WWC_CORE_SETTING_LIFT_DISTANCE);
    CHECK(wwc_core_write_brightness(&transport, 1, 4) == WWC_CORE_OK);
    CHECK(wwc_core_write_pulsation(&transport, 1, 1) == WWC_CORE_OK);
    CHECK(wwc_core_write_dpi(&transport, 1, 150) == WWC_CORE_ERR_ARGUMENT);
    CHECK(wwc_core_write_lift_distance(&transport, 9) == WWC_CORE_ERR_ARGUMENT);
    CHECK(fake_state.write_count == 5);
}

static void test_invalid_transport(void)
{
    uint8_t first = 0;
    uint8_t second = 0;

    CHECK(wwc_core_query(NULL, WWC_CORE_SELECTOR_RF, 0, &first, &second) == WWC_CORE_ERR_ARGUMENT);
    CHECK(wwc_core_write_setting(NULL, WWC_CORE_SETTING_DPI, 1, 16) == WWC_CORE_ERR_ARGUMENT);
}

int main(void)
{
    test_query_payload();
    test_setting_payload();
    test_conversions();
    test_battery_decode();
    test_query_flow();
    test_query_timeout();
    test_query_transport_failure();
    test_status_pair();
    test_write_setting_flow();
    test_invalid_transport();

    if (failures != 0) {
        fprintf(stderr, "%d check(s) failed\n", failures);
        return 1;
    }
    printf("core tests passed\n");
    return 0;
}
