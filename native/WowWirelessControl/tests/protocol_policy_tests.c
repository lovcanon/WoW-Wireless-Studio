#include <stddef.h>
#include <stdint.h>

#include "../wow_wireless_protocol_policy.h"

_Static_assert(WWC_ABI_VERSION == 13U, "ABI version must stay explicit");
_Static_assert(WWC_FRAME_LENGTH == 83U, "control frame must be 83 bytes");
_Static_assert(WWC_DATA_LENGTH == 64U, "control payload region must be 64 bytes");
_Static_assert(WWC_READ_ONLY_QUERY_LENGTH == 32U, "query payload must be 32 bytes");
_Static_assert(WWC_DEVICE_TYPE == 0x22U, "IOCTL device type mismatch");
_Static_assert(sizeof(WWC_INPUT_REPORT) == 32U, "input report ABI layout");
_Static_assert(sizeof(WWC_INPUT_REPORT_BATCH) == 4104U, "input batch layout");
_Static_assert(sizeof(WWC_HID_OBSERVATION) == 64U, "HID observation layout");
_Static_assert(sizeof(WWC_HID_OBSERVATION_BATCH) == 8200U, "HID observation batch layout");
_Static_assert(sizeof(WWC_HID_OBSERVATION_STATS) == 88U, "HID observation stats layout");
_Static_assert(sizeof(WWC_HID_IOCTL_TRACE_ENTRY) == 32U, "HID ioctl trace entry layout");
_Static_assert(sizeof(WWC_HID_IOCTL_TRACE_BATCH) == 2056U, "HID ioctl trace batch layout");
_Static_assert(sizeof(WWC_VENDOR_SUPPRESSION_REQUEST) == 8U, "vendor suppression request layout");
_Static_assert(sizeof(WWC_SUPPRESSION_STATE) == 12U, "suppression state layout");
_Static_assert(sizeof(WWC_FIRMWARE_SUPPRESSION_REQUEST) == 8U, "firmware suppression request layout");
_Static_assert(sizeof(WWC_FIRMWARE_SUPPRESSION_STATE) == 16U, "firmware suppression state layout");
_Static_assert(WWC_IOCTL_SET_FIRMWARE_KEY_SUPPRESSION == 0x00222044U, "firmware suppression ioctl code");
_Static_assert(WWC_IOCTL_FIRMWARE_SUPPRESSION_HEARTBEAT == 0x00222048U, "firmware heartbeat ioctl code");
_Static_assert(WWC_IOCTL_GET_FIRMWARE_SUPPRESSION_STATE == 0x0022204CU, "firmware state ioctl code");

static uint32_t expected_ctl_code(uint32_t function)
{
    return (WWC_DEVICE_TYPE << 16) | (function << 2);
}

static void make_query(
    uint8_t frame[WWC_FRAME_LENGTH],
    uint8_t selector,
    uint8_t subselector)
{
    uint32_t index;

    for (index = 0; index < WWC_FRAME_LENGTH; ++index) {
        frame[index] = 0;
    }

    frame[8] = 1;
    frame[9] = WWC_REQUEST_TYPE_STATUS;
    frame[10] = WWC_REQUEST_GET;
    frame[11] = 0x00;
    frame[12] = 0x02;
    frame[15] = selector;
    frame[16] = subselector;
    frame[79] = WWC_READ_ONLY_QUERY_LENGTH;
}

static void make_write(
    uint8_t frame[WWC_FRAME_LENGTH],
    uint16_t index,
    uint8_t encoded)
{
    uint32_t position;

    for (position = 0; position < WWC_FRAME_LENGTH; ++position) {
        frame[position] = 0;
    }

    frame[8] = 1;
    frame[9] = WWC_REQUEST_TYPE_COMMAND;
    frame[10] = WWC_REQUEST_GET;
    frame[11] = (uint8_t)(WWC_COMMAND_VALUE & 0xFF);
    frame[12] = (uint8_t)(WWC_COMMAND_VALUE >> 8);
    frame[13] = (uint8_t)(index & 0xFF);
    frame[14] = (uint8_t)(index >> 8);
    frame[15] = encoded;
    frame[79] = WWC_WRITE_PAYLOAD_LENGTH;
}

static void make_listen_mode(uint8_t frame[WWC_FRAME_LENGTH], uint8_t flag)
{
    uint32_t position;

    for (position = 0; position < WWC_FRAME_LENGTH; ++position) {
        frame[position] = 0;
    }

    frame[8] = 1;
    frame[9] = WWC_REQUEST_TYPE_STATUS;
    frame[10] = WWC_REQUEST_GET;
    frame[11] = 0x00;
    frame[12] = 0x02;
    frame[13] = (uint8_t)(WWC_LISTEN_MODE_INDEX & 0xFF);
    frame[14] = (uint8_t)(WWC_LISTEN_MODE_INDEX >> 8);
    frame[15] = WWC_LISTEN_MODE_REQUEST;
    frame[16] = flag;
    frame[79] = WWC_LISTEN_MODE_PAYLOAD_LENGTH;
}

static void make_save_profile(uint8_t frame[WWC_FRAME_LENGTH])
{
    uint32_t position;

    for (position = 0; position < WWC_FRAME_LENGTH; ++position) {
        frame[position] = 0;
    }

    frame[8] = 1;
    frame[9] = WWC_REQUEST_TYPE_PROFILE;
    frame[10] = WWC_SAVE_PROFILE_REQUEST;
    frame[11] = 0x00;
    frame[12] = 0x02;
    frame[15] = WWC_SAVE_PROFILE_REQUEST;
    frame[79] = WWC_SAVE_PROFILE_PAYLOAD_LENGTH;
}

static void make_driver_mode(uint8_t frame[WWC_FRAME_LENGTH])
{
    uint32_t position;

    for (position = 0; position < WWC_FRAME_LENGTH; ++position) {
        frame[position] = 0;
    }

    frame[8] = 1;
    frame[9] = WWC_REQUEST_TYPE_PROFILE;
    frame[10] = WWC_SAVE_PROFILE_REQUEST;
    frame[11] = 0x00;
    frame[12] = 0x02;
    frame[15] = WWC_DRIVER_MODE_COMMAND;
    frame[16] = WWC_DRIVER_MODE_VALUE;
    frame[79] = WWC_DRIVER_MODE_PAYLOAD_LENGTH;
}

static void make_kkd_setting(
    uint8_t frame[WWC_FRAME_LENGTH],
    uint8_t setting,
    uint8_t channel,
    uint8_t value)
{
    uint32_t position;

    for (position = 0; position < WWC_FRAME_LENGTH; ++position) {
        frame[position] = 0;
    }

    frame[8] = 1;
    frame[9] = WWC_REQUEST_TYPE_PROFILE;
    frame[10] = WWC_REQUEST_GET;
    frame[11] = 0x00;
    frame[12] = 0x02;
    frame[15] = setting;
    frame[16] = channel;
    frame[17] = value;
    frame[79] = WWC_KKD_SETTING_PAYLOAD_LENGTH;
}

static int test_abi(void)
{
    if (WWC_IOCTL_GET_ABI_VERSION != expected_ctl_code(0x800U)) {
        return __LINE__;
    }
    if (WWC_IOCTL_SEND_READ_ONLY_FRAME != expected_ctl_code(0x801U)) {
        return __LINE__;
    }
    if (WWC_IOCTL_SEND_WRITE_FRAME != expected_ctl_code(0x802U)) {
        return __LINE__;
    }
    if (WWC_IOCTL_GET_LAST_URB_STATUS != expected_ctl_code(0x803U)) {
        return __LINE__;
    }
    if (WWC_IOCTL_SEND_LISTEN_MODE_FRAME != expected_ctl_code(0x804U)) {
        return __LINE__;
    }
    if (WWC_IOCTL_SEND_SAVE_PROFILE_FRAME != expected_ctl_code(0x805U)) {
        return __LINE__;
    }
    if (WWC_IOCTL_SEND_DRIVER_MODE_FRAME != expected_ctl_code(0x806U)) {
        return __LINE__;
    }
    if (WWC_IOCTL_SEND_KKD_SETTING_FRAME != expected_ctl_code(0x807U)) {
        return __LINE__;
    }
    if (WWC_IOCTL_GET_ABI_VERSION == WWC_IOCTL_SEND_READ_ONLY_FRAME) {
        return __LINE__;
    }
    if (WWC_IOCTL_SEND_WRITE_FRAME == WWC_IOCTL_SEND_READ_ONLY_FRAME) {
        return __LINE__;
    }
    if (WWC_IOCTL_SEND_LISTEN_MODE_FRAME == WWC_IOCTL_SEND_WRITE_FRAME) {
        return __LINE__;
    }
    if (WWC_IOCTL_SEND_SAVE_PROFILE_FRAME == WWC_IOCTL_SEND_WRITE_FRAME) {
        return __LINE__;
    }
    if (WWC_IOCTL_SEND_DRIVER_MODE_FRAME == WWC_IOCTL_SEND_SAVE_PROFILE_FRAME) {
        return __LINE__;
    }
    if (WWC_IOCTL_GET_HID_OBSERVATIONS != expected_ctl_code(0x80AU)) {
        return __LINE__;
    }
    if (WWC_IOCTL_GET_HID_OBSERVATION_STATS != expected_ctl_code(0x80BU)) {
        return __LINE__;
    }
    if (WWC_IOCTL_GET_HID_IOCTL_TRACE != expected_ctl_code(0x80CU)) {
        return __LINE__;
    }
    if (WWC_IOCTL_SET_VENDOR_SUPPRESSION != expected_ctl_code(0x80DU)) {
        return __LINE__;
    }
    if (WWC_IOCTL_SUPPRESSION_HEARTBEAT != expected_ctl_code(0x80EU)) {
        return __LINE__;
    }
    if (WWC_IOCTL_GET_SUPPRESSION_STATE != expected_ctl_code(0x80FU)) {
        return __LINE__;
    }
    if (WWC_SUPPRESSION_ALLOWED_MASK != 0xDCU) {
        return __LINE__;
    }
    if (WWC_IOCTL_SEND_KKD_SETTING_FRAME == WWC_IOCTL_SEND_WRITE_FRAME) {
        return __LINE__;
    }
    return 0;
}

static int test_valid_suppression_masks(void)
{
    static const uint32_t allowed[] = {
        0x00U, 0x04U, 0x08U, 0x10U, 0x40U, 0x80U,
        0x0CU, 0x1CU, 0xDCU, 0xC0U, 0x90U
    };
    uint32_t index;
    uint32_t effective;

    for (index = 0; index < sizeof(allowed) / sizeof(allowed[0]); ++index) {
        if (!wwc_vendor_suppression_mask_is_valid(allowed[index])) {
            return __LINE__;
        }
        effective = 0xFFFFFFFFU;
        if (!wwc_get_vendor_suppression_fields(1U, allowed[index], &effective)
            || effective != allowed[index]) {
            return __LINE__;
        }
    }
    return 0;
}

static int test_rejected_suppression_masks(void)
{
    static const uint32_t rejected[] = {
        0x01U, 0x02U, 0x20U, 0x03U, 0x05U, 0x24U,
        0xDDU, 0xFFU, 0x100U, 0x80000000U, 0xFFFFFFFFU
    };
    uint32_t index;
    uint32_t effective;

    for (index = 0; index < sizeof(rejected) / sizeof(rejected[0]); ++index) {
        if (wwc_vendor_suppression_mask_is_valid(rejected[index])) {
            return __LINE__;
        }
        effective = 0;
        if (wwc_get_vendor_suppression_fields(1U, rejected[index], &effective)) {
            return __LINE__;
        }
    }
    effective = 0;
    if (wwc_get_vendor_suppression_fields(2U, 0x08U, &effective)
        || wwc_get_vendor_suppression_fields(0xFFFFFFFFU, 0x08U, &effective)
        || wwc_get_vendor_suppression_fields(1U, 0x08U, NULL)) {
        return __LINE__;
    }
    return 0;
}

static int test_suppression_disable_clears_mask(void)
{
    uint32_t effective;

    effective = 0xFFFFFFFFU;
    if (!wwc_get_vendor_suppression_fields(0U, 0xDCU, &effective)
        || effective != 0U) {
        return __LINE__;
    }
    effective = 0xFFFFFFFFU;
    if (!wwc_get_vendor_suppression_fields(0U, 0x01U, &effective)
        || effective != 0U) {
        return __LINE__;
    }
    effective = 0xFFFFFFFFU;
    if (!wwc_get_vendor_suppression_fields(0U, 0xFFFFFFFFU, &effective)
        || effective != 0U) {
        return __LINE__;
    }
    return 0;
}

static int test_suppression_report_transform(void)
{
    uint8_t report[WWC_SUPPRESSION_REPORT_LENGTH];
    uint8_t suppressed[WWC_SUPPRESSION_REPORT_LENGTH];

    report[0] = WWC_SUPPRESSION_REPORT_ID;
    report[1] = 0xDCU;
    report[2] = 0x00U;
    if (!wwc_apply_vendor_suppression(report, 3U, 0x08U, suppressed)
        || suppressed[0] != 0x00U
        || suppressed[1] != 0xD4U
        || suppressed[2] != 0x00U
        || report[1] != 0xDCU) {
        return __LINE__;
    }
    if (!wwc_apply_vendor_suppression(report, 3U, 0xDCU, suppressed)
        || suppressed[1] != 0x00U) {
        return __LINE__;
    }
    if (!wwc_apply_vendor_suppression(report, 3U, 0x04U, suppressed)
        || suppressed[1] != 0xD8U) {
        return __LINE__;
    }
    report[1] = 0x04U;
    if (wwc_apply_vendor_suppression(report, 3U, 0x08U, suppressed)) {
        return __LINE__;
    }
    report[1] = 0xDCU;
    if (wwc_apply_vendor_suppression(report, 3U, 0x00U, suppressed)
        || wwc_apply_vendor_suppression(report, 2U, 0x08U, suppressed)
        || wwc_apply_vendor_suppression(report, 4U, 0x08U, suppressed)
        || wwc_apply_vendor_suppression(report, 3U, 0x01U, suppressed)
        || wwc_apply_vendor_suppression(NULL, 3U, 0x08U, suppressed)
        || wwc_apply_vendor_suppression(report, 3U, 0x08U, NULL)) {
        return __LINE__;
    }
    report[0] = 0x01U;
    if (wwc_apply_vendor_suppression(report, 3U, 0x08U, suppressed)) {
        return __LINE__;
    }
    return 0;
}

static int test_firmware_keyboard_transform(void)
{
    uint8_t previous[WWC_FIRMWARE_MAX_KEYBOARD_REPORT];
    uint8_t report[WWC_FIRMWARE_MAX_KEYBOARD_REPORT];
    uint8_t suppressed[WWC_FIRMWARE_MAX_KEYBOARD_REPORT];
    uint8_t key_flags[WWC_FIRMWARE_KEYBOARD_KEYS];
    uint8_t mod_flags[WWC_FIRMWARE_KEYBOARD_MODS];
    uint32_t previous_length = 0;
    uint32_t index;

    for (index = 0; index < WWC_FIRMWARE_KEYBOARD_KEYS; ++index) {
        key_flags[index] = 0;
    }
    for (index = 0; index < WWC_FIRMWARE_KEYBOARD_MODS; ++index) {
        mod_flags[index] = 0;
    }
    for (index = 0; index < WWC_FIRMWARE_MAX_KEYBOARD_REPORT; ++index) {
        previous[index] = 0;
        report[index] = 0;
    }

    report[0] = 0x01U;
    if (wwc_firmware_transform_keyboard(
            previous, previous_length, report, 9U, 0,
            key_flags, mod_flags, suppressed)
        || suppressed[0] != 0x01U) {
        return __LINE__;
    }
    for (index = 0; index < 9U; ++index) {
        previous[index] = report[index];
    }
    previous_length = 9U;

    report[3] = 0x24U;
    if (!wwc_firmware_transform_keyboard(
            previous, previous_length, report, 9U, 1,
            key_flags, mod_flags, suppressed)
        || suppressed[3] != 0x00U
        || suppressed[0] != 0x01U
        || key_flags[0] != 1) {
        return __LINE__;
    }
    for (index = 0; index < 9U; ++index) {
        previous[index] = report[index];
    }
    if (!wwc_firmware_transform_keyboard(
            previous, previous_length, report, 9U, 1,
            key_flags, mod_flags, suppressed)
        || suppressed[3] != 0x00U) {
        return __LINE__;
    }

    report[1] = 0x02U;
    if (!wwc_firmware_transform_keyboard(
            previous, previous_length, report, 9U, 1,
            key_flags, mod_flags, suppressed)
        || suppressed[1] != 0x00U
        || mod_flags[1] != 1) {
        return __LINE__;
    }
    for (index = 0; index < 9U; ++index) {
        previous[index] = report[index];
    }

    if (!wwc_firmware_transform_keyboard(
            previous, previous_length, report, 9U, 0,
            key_flags, mod_flags, suppressed)
        || suppressed[1] != 0x00U
        || suppressed[3] != 0x00U) {
        return __LINE__;
    }

    report[1] = 0x00U;
    report[3] = 0x00U;
    report[4] = 0x04U;
    if (wwc_firmware_transform_keyboard(
            previous, previous_length, report, 9U, 0,
            key_flags, mod_flags, suppressed)
        || suppressed[4] != 0x04U
        || key_flags[0] != 0
        || mod_flags[1] != 0) {
        return __LINE__;
    }
    for (index = 0; index < 9U; ++index) {
        previous[index] = report[index];
    }

    if (wwc_firmware_transform_keyboard(
            previous, previous_length, report, 9U, 1,
            key_flags, mod_flags, suppressed)
        || suppressed[4] != 0x04U) {
        return __LINE__;
    }
    report[5] = 0x05U;
    if (!wwc_firmware_transform_keyboard(
            previous, previous_length, report, 9U, 1,
            key_flags, mod_flags, suppressed)
        || suppressed[5] != 0x00U
        || suppressed[4] != 0x04U) {
        return __LINE__;
    }

    report[0] = 0x00U;
    report[2] = 0x24U;
    report[4] = 0x00U;
    for (index = 0; index < 9U; ++index) {
        previous[index] = 0;
    }
    previous_length = 8U;
    if (!wwc_firmware_transform_keyboard(
            previous, previous_length, report, 8U, 1,
            key_flags, mod_flags, suppressed)
        || suppressed[2] != 0x00U) {
        return __LINE__;
    }
    if (wwc_firmware_transform_keyboard(
            previous, previous_length, report, 7U, 1,
            key_flags, mod_flags, suppressed)
        || wwc_firmware_transform_keyboard(
            previous, previous_length, report, 10U, 1,
            key_flags, mod_flags, suppressed)
        || wwc_firmware_transform_keyboard(
            previous, previous_length, NULL, 8U, 1,
            key_flags, mod_flags, suppressed)
        || wwc_firmware_transform_keyboard(
            previous, previous_length, report, 8U, 1,
            key_flags, mod_flags, NULL)) {
        return __LINE__;
    }
    return 0;
}

static int test_valid_queries(void)
{
    static const uint8_t setting_pairs[][2] = {
        { WWC_SELECTOR_FIRMWARE_VERSION, 0 },
        { WWC_SELECTOR_MODEL_NUMBER, 0 },
        { WWC_SELECTOR_USB_POLLING_RATE, 0 },
        { WWC_SELECTOR_LED_BRIGHTNESS, 0 },
        { WWC_SELECTOR_RESOLUTION_LEVEL, 0 },
        { WWC_SELECTOR_MOUSE_RESOLUTION, 1 },
        { WWC_SELECTOR_MOUSE_RESOLUTION, 2 },
    };
    uint8_t frame[WWC_FRAME_LENGTH];
    WWC_URB_REQUEST_FIELDS fields;
    uint32_t index;

    for (index = 0; index < sizeof(setting_pairs) / sizeof(setting_pairs[0]);
        ++index) {
        make_query(frame, setting_pairs[index][0], setting_pairs[index][1]);
        if (!wwc_get_read_only_urb_fields(frame, &fields)) {
            return __LINE__;
        }
        if (fields.request_type != WWC_REQUEST_TYPE_STATUS
            || fields.request != WWC_REQUEST_GET
            || fields.value != WWC_STATUS_VALUE
            || fields.index != 0
            || fields.length != WWC_READ_ONLY_QUERY_LENGTH
            || fields.data != &frame[15]) {
            return __LINE__;
        }
        if (!wwc_is_read_only_frame(frame)) {
            return __LINE__;
        }
    }

    make_query(frame, WWC_SELECTOR_CHARGER, 0);
    if (!wwc_get_read_only_urb_fields(frame, &fields)) {
        return __LINE__;
    }
    make_query(frame, WWC_SELECTOR_RF, 0);
    if (!wwc_get_read_only_urb_fields(frame, &fields)) {
        return __LINE__;
    }

    return 0;
}

static int test_valid_writes(void)
{
    static const uint8_t dpi_payloads[] = {
        WWC_DPI_ENCODED_3200,
        WWC_DPI_ENCODED_2400,
        WWC_DPI_ENCODED_2000,
        WWC_DPI_ENCODED_1600
    };
    uint8_t frame[WWC_FRAME_LENGTH];
    WWC_URB_REQUEST_FIELDS fields;
    uint32_t index;
    uint8_t encoded;

    for (index = 0;
        index < sizeof(dpi_payloads) / sizeof(dpi_payloads[0]);
        ++index) {
        make_write(frame, WWC_WRITE_INDEX_DPI, dpi_payloads[index]);
        if (!wwc_get_write_urb_fields(frame, &fields)) {
            return __LINE__;
        }
        if (fields.request_type != WWC_REQUEST_TYPE_COMMAND
            || fields.request != WWC_REQUEST_GET
            || fields.value != WWC_COMMAND_VALUE
            || fields.index != WWC_WRITE_INDEX_DPI
            || fields.length != WWC_WRITE_PAYLOAD_LENGTH
            || fields.data != &frame[15]) {
            return __LINE__;
        }
        if (!wwc_is_write_frame(frame) || wwc_is_read_only_frame(frame)) {
            return __LINE__;
        }
    }

    for (encoded = WWC_LIGHT_LEVEL_MIN;
        encoded <= WWC_LIGHT_LEVEL_MAX;
        ++encoded) {
        make_write(frame, WWC_WRITE_INDEX_LIGHT_PULSATION, encoded);
        if (!wwc_is_write_frame(frame)) {
            return __LINE__;
        }
        make_write(frame, WWC_WRITE_INDEX_LIGHT_INTENSITY, encoded);
        if (!wwc_is_write_frame(frame)) {
            return __LINE__;
        }
    }

    return 0;
}

static int test_rejected_queries(void)
{
    uint8_t frame[WWC_FRAME_LENGTH];
    WWC_URB_REQUEST_FIELDS fields;
    uint32_t index;

    if (wwc_get_read_only_urb_fields(NULL, &fields)
        || wwc_get_read_only_urb_fields(frame, NULL)) {
        return __LINE__;
    }

    for (index = 0; index < 8; ++index) {
        make_query(frame, WWC_SELECTOR_MODEL_NUMBER, 0);
        frame[index] = 1;
        if (wwc_is_read_only_frame(frame)) {
            return __LINE__;
        }
    }

    make_query(frame, WWC_SELECTOR_MODEL_NUMBER, 0);
    frame[8] = 0;
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }
    make_query(frame, WWC_SELECTOR_MODEL_NUMBER, 0);
    frame[8] = 2;
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }

    make_query(frame, WWC_SELECTOR_MODEL_NUMBER, 0);
    frame[9] = 0;
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }
    make_query(frame, WWC_SELECTOR_MODEL_NUMBER, 0);
    frame[10] = 0x0A;
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }
    make_query(frame, WWC_SELECTOR_MODEL_NUMBER, 0);
    frame[11] = 1;
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }
    make_query(frame, WWC_SELECTOR_MODEL_NUMBER, 0);
    frame[13] = 1;
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }

    make_query(frame, WWC_SELECTOR_MODEL_NUMBER, 0);
    frame[79] = 31;
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }
    make_query(frame, WWC_SELECTOR_MODEL_NUMBER, 0);
    frame[79] = 33;
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }

    make_query(frame, 0x12, 0);
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }
    make_query(frame, WWC_SELECTOR_FIRMWARE_VERSION, 1);
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }
    make_query(frame, WWC_SELECTOR_MOUSE_RESOLUTION, 0);
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }
    make_query(frame, WWC_SELECTOR_MOUSE_RESOLUTION, 3);
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }
    make_query(frame, WWC_SELECTOR_CHARGER, 1);
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }
    make_query(frame, WWC_SELECTOR_RF, 1);
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }

    make_query(frame, WWC_SELECTOR_LED_BRIGHTNESS, 0);
    frame[17] = 1;
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }
    make_query(frame, WWC_SELECTOR_LED_BRIGHTNESS, 0);
    frame[18] = 1;
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }
    make_query(frame, WWC_SELECTOR_LED_BRIGHTNESS, 0);
    frame[78] = 1;
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }
    make_query(frame, WWC_SELECTOR_CHARGER, 0);
    frame[78] = 1;
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }

    make_query(frame, WWC_SELECTOR_LED_BRIGHTNESS, 0);
    frame[9] = 0;
    frame[10] = 0x09;
    frame[11] = 0x00;
    frame[12] = 0x03;
    frame[13] = 1;
    frame[14] = 0;
    frame[79] = 1;
    if (wwc_is_read_only_frame(frame)) {
        return __LINE__;
    }

    make_query(frame, WWC_SELECTOR_MODEL_NUMBER, 0);
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }

    return 0;
}

static int test_rejected_writes(void)
{
    uint8_t frame[WWC_FRAME_LENGTH];
    WWC_URB_REQUEST_FIELDS fields;
    uint32_t index;

    if (wwc_get_write_urb_fields(NULL, &fields)
        || wwc_get_write_urb_fields(frame, NULL)) {
        return __LINE__;
    }

    make_write(frame, WWC_WRITE_INDEX_DPI, WWC_DPI_ENCODED_1600);
    if (wwc_get_write_urb_fields(frame, &fields) == 0) {
        return __LINE__;
    }

    for (index = 0; index < 8; ++index) {
        make_write(frame, WWC_WRITE_INDEX_DPI, WWC_DPI_ENCODED_1600);
        frame[index] = 1;
        if (wwc_is_write_frame(frame)) {
            return __LINE__;
        }
    }

    make_write(frame, WWC_WRITE_INDEX_DPI, WWC_DPI_ENCODED_1600);
    frame[8] = 0;
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }

    make_write(frame, WWC_WRITE_INDEX_DPI, WWC_DPI_ENCODED_1600);
    frame[9] = WWC_REQUEST_TYPE_STATUS;
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }

    make_write(frame, WWC_WRITE_INDEX_DPI, WWC_DPI_ENCODED_1600);
    frame[10] = 0x0A;
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }

    make_write(frame, WWC_WRITE_INDEX_DPI, WWC_DPI_ENCODED_1600);
    frame[11] = 0x01;
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }

    make_write(frame, WWC_WRITE_INDEX_DPI, WWC_DPI_ENCODED_1600);
    frame[79] = 0;
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }

    make_write(frame, WWC_WRITE_INDEX_DPI, WWC_DPI_ENCODED_1600);
    frame[79] = 2;
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }

    make_write(frame, WWC_WRITE_INDEX_DPI, WWC_DPI_ENCODED_1600);
    frame[80] = 1;
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }

    make_write(frame, WWC_WRITE_INDEX_DPI, 0x02);
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }
    make_write(frame, WWC_WRITE_INDEX_DPI, 0x06);
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }

    make_write(frame, WWC_WRITE_INDEX_DPI, WWC_DPI_ENCODED_1600);
    frame[16] = 1;
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }

    make_write(frame, WWC_WRITE_INDEX_DPI, WWC_DPI_ENCODED_1600);
    frame[78] = 1;
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }

    make_write(frame, WWC_WRITE_INDEX_LIGHT_INTENSITY, 0);
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }
    make_write(frame, WWC_WRITE_INDEX_LIGHT_INTENSITY, 5);
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }
    make_write(frame, WWC_WRITE_INDEX_LIGHT_PULSATION, 0);
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }
    make_write(frame, WWC_WRITE_INDEX_LIGHT_PULSATION, 5);
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }

    make_write(frame, 0x0103U, 0x01);
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }
    make_write(frame, 0x0002U, 0x01);
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }

    make_query(frame, WWC_SELECTOR_MODEL_NUMBER, 0);
    if (wwc_is_write_frame(frame)) {
        return __LINE__;
    }

    return 0;
}

static int test_valid_listen_mode(void)
{
    uint8_t flag;
    uint8_t frame[WWC_FRAME_LENGTH];
    WWC_URB_REQUEST_FIELDS fields;

    for (flag = 0; flag <= 1; ++flag) {
        make_listen_mode(frame, flag);
        if (!wwc_get_listen_mode_urb_fields(frame, &fields)) {
            return __LINE__;
        }
        if (fields.request_type != WWC_REQUEST_TYPE_STATUS
            || fields.request != WWC_REQUEST_GET
            || fields.value != WWC_STATUS_VALUE
            || fields.index != WWC_LISTEN_MODE_INDEX
            || fields.length != WWC_LISTEN_MODE_PAYLOAD_LENGTH
            || fields.data != &frame[15]) {
            return __LINE__;
        }
        if (!wwc_is_listen_mode_frame(frame)
            || wwc_is_read_only_frame(frame)
            || wwc_is_write_frame(frame)) {
            return __LINE__;
        }
    }
    return 0;
}

static int test_rejected_listen_mode(void)
{
    uint8_t frame[WWC_FRAME_LENGTH];
    WWC_URB_REQUEST_FIELDS fields;
    uint32_t index;

    if (wwc_get_listen_mode_urb_fields(NULL, &fields)
        || wwc_get_listen_mode_urb_fields(frame, NULL)) {
        return __LINE__;
    }

    for (index = 0; index < 8; ++index) {
        make_listen_mode(frame, 0);
        frame[index] = 1;
        if (wwc_is_listen_mode_frame(frame)) {
            return __LINE__;
        }
    }

    make_listen_mode(frame, 0);
    frame[8] = 0;
    if (wwc_is_listen_mode_frame(frame)) {
        return __LINE__;
    }

    make_listen_mode(frame, 0);
    frame[9] = WWC_REQUEST_TYPE_COMMAND;
    if (wwc_is_listen_mode_frame(frame)) {
        return __LINE__;
    }

    make_listen_mode(frame, 0);
    frame[10] = 0x0A;
    if (wwc_is_listen_mode_frame(frame)) {
        return __LINE__;
    }

    make_listen_mode(frame, 0);
    frame[11] = 0x01;
    if (wwc_is_listen_mode_frame(frame)) {
        return __LINE__;
    }

    make_listen_mode(frame, 0);
    frame[13] = 0x00;
    frame[14] = 0x00;
    if (wwc_is_listen_mode_frame(frame)) {
        return __LINE__;
    }

    make_listen_mode(frame, 0);
    frame[15] = 0x06;
    if (wwc_is_listen_mode_frame(frame)) {
        return __LINE__;
    }

    make_listen_mode(frame, 2);
    if (wwc_is_listen_mode_frame(frame)) {
        return __LINE__;
    }

    make_listen_mode(frame, 0);
    frame[17] = 1;
    if (wwc_is_listen_mode_frame(frame)) {
        return __LINE__;
    }

    make_listen_mode(frame, 0);
    frame[78] = 1;
    if (wwc_is_listen_mode_frame(frame)) {
        return __LINE__;
    }

    make_listen_mode(frame, 0);
    frame[79] = 7;
    if (wwc_is_listen_mode_frame(frame)) {
        return __LINE__;
    }

    make_listen_mode(frame, 0);
    frame[80] = 1;
    if (wwc_is_listen_mode_frame(frame)) {
        return __LINE__;
    }

    make_write(frame, WWC_WRITE_INDEX_DPI, WWC_DPI_ENCODED_1600);
    if (wwc_is_listen_mode_frame(frame)) {
        return __LINE__;
    }

    make_query(frame, WWC_SELECTOR_MODEL_NUMBER, 0);
    if (wwc_is_listen_mode_frame(frame)) {
        return __LINE__;
    }

    return 0;
}

static int test_valid_save_profile(void)
{
    uint8_t frame[WWC_FRAME_LENGTH];
    WWC_URB_REQUEST_FIELDS fields;

    make_save_profile(frame);
    if (!wwc_get_save_profile_urb_fields(frame, &fields)) {
        return __LINE__;
    }
    if (fields.request_type != WWC_REQUEST_TYPE_PROFILE
        || fields.request != WWC_SAVE_PROFILE_REQUEST
        || fields.value != WWC_STATUS_VALUE
        || fields.index != WWC_SAVE_PROFILE_INDEX
        || fields.length != WWC_SAVE_PROFILE_PAYLOAD_LENGTH
        || fields.data != &frame[15]) {
        return __LINE__;
    }
    if (!wwc_is_save_profile_frame(frame)
        || wwc_is_read_only_frame(frame)
        || wwc_is_write_frame(frame)
        || wwc_is_listen_mode_frame(frame)) {
        return __LINE__;
    }

    return 0;
}

static int test_rejected_save_profile(void)
{
    uint8_t frame[WWC_FRAME_LENGTH];
    WWC_URB_REQUEST_FIELDS fields;
    uint32_t index;

    if (wwc_get_save_profile_urb_fields(NULL, &fields)
        || wwc_get_save_profile_urb_fields(frame, NULL)) {
        return __LINE__;
    }

    for (index = 0; index < 8; ++index) {
        make_save_profile(frame);
        frame[index] = 1;
        if (wwc_is_save_profile_frame(frame)) {
            return __LINE__;
        }
    }

    make_save_profile(frame);
    frame[8] = 0;
    if (wwc_is_save_profile_frame(frame)) {
        return __LINE__;
    }

    make_save_profile(frame);
    frame[9] = WWC_REQUEST_TYPE_COMMAND;
    if (wwc_is_save_profile_frame(frame)) {
        return __LINE__;
    }

    make_save_profile(frame);
    frame[10] = 0x0A;
    if (wwc_is_save_profile_frame(frame)) {
        return __LINE__;
    }

    make_save_profile(frame);
    frame[11] = 0x01;
    if (wwc_is_save_profile_frame(frame)) {
        return __LINE__;
    }

    make_save_profile(frame);
    frame[13] = 0x01;
    if (wwc_is_save_profile_frame(frame)) {
        return __LINE__;
    }

    make_save_profile(frame);
    frame[15] = 0x02;
    if (wwc_is_save_profile_frame(frame)) {
        return __LINE__;
    }

    make_save_profile(frame);
    frame[16] = 1;
    if (wwc_is_save_profile_frame(frame)) {
        return __LINE__;
    }

    make_save_profile(frame);
    frame[78] = 1;
    if (wwc_is_save_profile_frame(frame)) {
        return __LINE__;
    }

    make_save_profile(frame);
    frame[79] = 31;
    if (wwc_is_save_profile_frame(frame)) {
        return __LINE__;
    }

    make_save_profile(frame);
    frame[80] = 1;
    if (wwc_is_save_profile_frame(frame)) {
        return __LINE__;
    }

    make_write(frame, WWC_WRITE_INDEX_DPI, WWC_DPI_ENCODED_1600);
    if (wwc_is_save_profile_frame(frame)) {
        return __LINE__;
    }

    make_query(frame, WWC_SELECTOR_MODEL_NUMBER, 0);
    if (wwc_is_save_profile_frame(frame)) {
        return __LINE__;
    }

    make_listen_mode(frame, 0);
    if (wwc_is_save_profile_frame(frame)) {
        return __LINE__;
    }

    return 0;
}

static int test_valid_driver_mode(void)
{
    uint8_t frame[WWC_FRAME_LENGTH];
    WWC_URB_REQUEST_FIELDS fields;

    make_driver_mode(frame);
    if (!wwc_get_driver_mode_urb_fields(frame, &fields)) {
        return __LINE__;
    }
    if (fields.request_type != WWC_REQUEST_TYPE_PROFILE
        || fields.request != WWC_SAVE_PROFILE_REQUEST
        || fields.value != WWC_STATUS_VALUE
        || fields.index != WWC_SAVE_PROFILE_INDEX
        || fields.length != WWC_DRIVER_MODE_PAYLOAD_LENGTH
        || fields.data != &frame[15]) {
        return __LINE__;
    }
    if (!wwc_is_driver_mode_frame(frame)
        || wwc_is_read_only_frame(frame)
        || wwc_is_write_frame(frame)
        || wwc_is_listen_mode_frame(frame)
        || wwc_is_save_profile_frame(frame)) {
        return __LINE__;
    }
    return 0;
}

static int test_rejected_driver_mode(void)
{
    uint8_t frame[WWC_FRAME_LENGTH];
    WWC_URB_REQUEST_FIELDS fields;
    uint32_t index;

    if (wwc_get_driver_mode_urb_fields(NULL, &fields)
        || wwc_get_driver_mode_urb_fields(frame, NULL)) {
        return __LINE__;
    }

    for (index = 0; index < 8; ++index) {
        make_driver_mode(frame);
        frame[index] = 1;
        if (wwc_is_driver_mode_frame(frame)) {
            return __LINE__;
        }
    }

    make_driver_mode(frame);
    frame[8] = 0;
    if (wwc_is_driver_mode_frame(frame)) {
        return __LINE__;
    }

    make_driver_mode(frame);
    frame[9] = WWC_REQUEST_TYPE_COMMAND;
    if (wwc_is_driver_mode_frame(frame)) {
        return __LINE__;
    }

    make_driver_mode(frame);
    frame[10] = 0x0A;
    if (wwc_is_driver_mode_frame(frame)) {
        return __LINE__;
    }

    make_driver_mode(frame);
    frame[11] = 0x01;
    if (wwc_is_driver_mode_frame(frame)) {
        return __LINE__;
    }

    make_driver_mode(frame);
    frame[13] = 0x01;
    if (wwc_is_driver_mode_frame(frame)) {
        return __LINE__;
    }

    make_driver_mode(frame);
    frame[15] = 0x31;
    if (wwc_is_driver_mode_frame(frame)) {
        return __LINE__;
    }

    make_driver_mode(frame);
    frame[16] = 0x01;
    if (wwc_is_driver_mode_frame(frame)) {
        return __LINE__;
    }

    make_driver_mode(frame);
    frame[17] = 1;
    if (wwc_is_driver_mode_frame(frame)) {
        return __LINE__;
    }

    make_driver_mode(frame);
    frame[78] = 1;
    if (wwc_is_driver_mode_frame(frame)) {
        return __LINE__;
    }

    make_driver_mode(frame);
    frame[79] = 31;
    if (wwc_is_driver_mode_frame(frame)) {
        return __LINE__;
    }

    make_driver_mode(frame);
    frame[80] = 1;
    if (wwc_is_driver_mode_frame(frame)) {
        return __LINE__;
    }

    make_write(frame, WWC_WRITE_INDEX_DPI, WWC_DPI_ENCODED_1600);
    if (wwc_is_driver_mode_frame(frame)) {
        return __LINE__;
    }

    make_query(frame, WWC_SELECTOR_MODEL_NUMBER, 0);
    if (wwc_is_driver_mode_frame(frame)) {
        return __LINE__;
    }

    make_listen_mode(frame, 0);
    if (wwc_is_driver_mode_frame(frame)) {
        return __LINE__;
    }

    make_save_profile(frame);
    if (wwc_is_driver_mode_frame(frame)) {
        return __LINE__;
    }

    return 0;
}

static int test_valid_kkd_settings(void)
{
    static const uint8_t allowed[][3] = {
        { WWC_KKD_SETTING_DPI, 1, 0x01 },
        { WWC_KKD_SETTING_DPI, 1, 0x10 },
        { WWC_KKD_SETTING_DPI, 1, 0x64 },
        { WWC_KKD_SETTING_DPI, 2, 0x20 },
        { WWC_KKD_SETTING_BRIGHTNESS, 1, 0x01 },
        { WWC_KKD_SETTING_BRIGHTNESS, 1, 0x04 },
        { WWC_KKD_SETTING_BRIGHTNESS, 2, 0x02 },
        { WWC_KKD_SETTING_PULSATION, 1, 0x01 },
        { WWC_KKD_SETTING_PULSATION, 1, 0x04 },
        { WWC_KKD_SETTING_PULSATION, 2, 0x02 },
        { WWC_KKD_SETTING_POLLING_RATE, 0, 0x01 },
        { WWC_KKD_SETTING_POLLING_RATE, 0, 0x04 },
        { WWC_KKD_SETTING_LIFT_DISTANCE, 0, 0x01 },
        { WWC_KKD_SETTING_LIFT_DISTANCE, 0, 0x05 }
    };
    uint8_t frame[WWC_FRAME_LENGTH];
    WWC_URB_REQUEST_FIELDS fields;
    uint32_t index;

    for (index = 0; index < sizeof(allowed) / sizeof(allowed[0]);
        ++index) {
        make_kkd_setting(
            frame, allowed[index][0], allowed[index][1], allowed[index][2]);
        if (!wwc_get_kkd_setting_urb_fields(frame, &fields)) {
            return __LINE__;
        }
        if (fields.request_type != WWC_REQUEST_TYPE_PROFILE
            || fields.request != WWC_REQUEST_GET
            || fields.value != WWC_STATUS_VALUE
            || fields.index != 0
            || fields.length != WWC_KKD_SETTING_PAYLOAD_LENGTH
            || fields.data != &frame[15]) {
            return __LINE__;
        }
        if (!wwc_is_kkd_setting_frame(frame)
            || wwc_is_read_only_frame(frame)
            || wwc_is_write_frame(frame)
            || wwc_is_save_profile_frame(frame)
            || wwc_is_driver_mode_frame(frame)) {
            return __LINE__;
        }
    }
    return 0;
}

static int test_rejected_kkd_settings(void)
{
    uint8_t frame[WWC_FRAME_LENGTH];
    WWC_URB_REQUEST_FIELDS fields;
    uint32_t index;

    if (wwc_get_kkd_setting_urb_fields(NULL, &fields)
        || wwc_get_kkd_setting_urb_fields(frame, NULL)) {
        return __LINE__;
    }

    for (index = 0; index < 8; ++index) {
        make_kkd_setting(frame, WWC_KKD_SETTING_DPI, 1, 0x10);
        frame[index] = 1;
        if (wwc_is_kkd_setting_frame(frame)) {
            return __LINE__;
        }
    }

    make_kkd_setting(frame, WWC_KKD_SETTING_DPI, 1, 0x10);
    frame[8] = 0;
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_DPI, 1, 0x10);
    frame[9] = WWC_REQUEST_TYPE_COMMAND;
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_DPI, 1, 0x10);
    frame[10] = 0x0A;
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_DPI, 1, 0x10);
    frame[11] = 0x01;
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_DPI, 1, 0x10);
    frame[13] = 0x01;
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_DPI, 1, 0x10);
    frame[79] = 31;
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_DPI, 1, 0x10);
    frame[80] = 1;
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }

    make_kkd_setting(frame, 0x02, 1, 0x10);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, 0x06, 1, 0x10);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, 0x31, 0, 0);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }

    make_kkd_setting(frame, WWC_KKD_SETTING_DPI, 0, 0x10);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_DPI, 1, 0x00);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_DPI, 1, 101);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_DPI, 2, 101);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }

    make_kkd_setting(frame, WWC_KKD_SETTING_BRIGHTNESS, 1, 0x05);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_BRIGHTNESS, 2, 0x05);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_BRIGHTNESS, 0, 0x04);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_PULSATION, 1, 0x05);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_PULSATION, 2, 0x05);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_POLLING_RATE, 0, 0x00);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_POLLING_RATE, 0, 0x05);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_POLLING_RATE, 1, 0x01);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_LIFT_DISTANCE, 0, 0x00);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_LIFT_DISTANCE, 0, 0x06);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_LIFT_DISTANCE, 1, 0x01);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }

    make_kkd_setting(frame, WWC_KKD_SETTING_DPI, 1, 0x10);
    frame[18] = 1;
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_kkd_setting(frame, WWC_KKD_SETTING_DPI, 1, 0x10);
    frame[78] = 1;
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }

    make_save_profile(frame);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_driver_mode(frame);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_write(frame, WWC_WRITE_INDEX_DPI, WWC_DPI_ENCODED_1600);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    make_query(frame, WWC_SELECTOR_MODEL_NUMBER, 0);
    if (wwc_is_kkd_setting_frame(frame)) {
        return __LINE__;
    }
    return 0;
}

int main(void)
{
    int result;

    result = test_abi();
    if (result != 0) {
        return result;
    }
    result = test_valid_queries();
    if (result != 0) {
        return result;
    }
    result = test_valid_writes();
    if (result != 0) {
        return result;
    }
    result = test_rejected_writes();
    if (result != 0) {
        return result;
    }
    result = test_valid_listen_mode();
    if (result != 0) {
        return result;
    }
    result = test_rejected_listen_mode();
    if (result != 0) {
        return result;
    }
    result = test_valid_save_profile();
    if (result != 0) {
        return result;
    }
    result = test_rejected_save_profile();
    if (result != 0) {
        return result;
    }
    result = test_valid_driver_mode();
    if (result != 0) {
        return result;
    }
    result = test_rejected_driver_mode();
    if (result != 0) {
        return result;
    }
    result = test_valid_kkd_settings();
    if (result != 0) {
        return result;
    }
    result = test_rejected_kkd_settings();
    if (result != 0) {
        return result;
    }
    result = test_valid_suppression_masks();
    if (result != 0) {
        return result;
    }
    result = test_rejected_suppression_masks();
    if (result != 0) {
        return result;
    }
    result = test_suppression_disable_clears_mask();
    if (result != 0) {
        return result;
    }
    result = test_suppression_report_transform();
    if (result != 0) {
        return result;
    }
    result = test_firmware_keyboard_transform();
    if (result != 0) {
        return result;
    }
    return test_rejected_queries();
}


