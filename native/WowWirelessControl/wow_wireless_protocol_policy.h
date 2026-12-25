#ifndef WOW_WIRELESS_PROTOCOL_POLICY_H
#define WOW_WIRELESS_PROTOCOL_POLICY_H

#include <stddef.h>
#include <stdint.h>

#include "wow_wireless_control_abi.h"

typedef struct WWC_URB_REQUEST_FIELDS {
    uint8_t request_type;
    uint8_t request;
    uint16_t value;
    uint16_t index;
    uint32_t length;
    const uint8_t *data;
} WWC_URB_REQUEST_FIELDS;

static uint16_t wwc_read_u16_le(const uint8_t *bytes)
{
    return (uint16_t)((uint16_t)bytes[0] | ((uint16_t)bytes[1] << 8));
}

static uint32_t wwc_read_u32_le(const uint8_t *bytes)
{
    return (uint32_t)bytes[0]
        | ((uint32_t)bytes[1] << 8)
        | ((uint32_t)bytes[2] << 16)
        | ((uint32_t)bytes[3] << 24);
}

static int wwc_data_bytes_are_zero(const uint8_t *data, uint32_t length)
{
    uint32_t index;

    for (index = 0; index < length; ++index) {
        if (data[index] != 0) {
            return 0;
        }
    }
    return 1;
}

static int wwc_is_observed_setting_query(uint8_t selector, uint8_t subselector)
{
    switch (selector) {
    case WWC_SELECTOR_FIRMWARE_VERSION:
    case WWC_SELECTOR_MODEL_NUMBER:
    case WWC_SELECTOR_USB_POLLING_RATE:
    case WWC_SELECTOR_LED_BRIGHTNESS:
    case WWC_SELECTOR_RESOLUTION_LEVEL:
        return subselector == 0;
    case WWC_SELECTOR_MOUSE_RESOLUTION:
        return subselector == 1 || subselector == 2;
    default:
        return 0;
    }
}

static int wwc_is_read_only_status_query(uint8_t selector)
{
    return selector == WWC_SELECTOR_CHARGER || selector == WWC_SELECTOR_RF;
}

static int wwc_get_read_only_urb_fields(
    const uint8_t frame[WWC_FRAME_LENGTH],
    WWC_URB_REQUEST_FIELDS *fields)
{
    uint32_t payload_length;
    uint8_t selector;
    uint8_t subselector;
    uint8_t first_payload_byte;

    if (frame == NULL || fields == NULL) {
        return 0;
    }
    if (!wwc_data_bytes_are_zero(&frame[0], 8)) {
        return 0;
    }
    if (frame[8] != 1) {
        return 0;
    }
    if (frame[9] != WWC_REQUEST_TYPE_STATUS) {
        return 0;
    }
    if (frame[10] != WWC_REQUEST_GET) {
        return 0;
    }
    if (wwc_read_u16_le(&frame[11]) != WWC_STATUS_VALUE) {
        return 0;
    }
    if (wwc_read_u16_le(&frame[13]) != 0) {
        return 0;
    }

    payload_length = wwc_read_u32_le(&frame[79]);
    selector = frame[15];
    subselector = frame[16];
    first_payload_byte = frame[17];

    if (payload_length != WWC_READ_ONLY_QUERY_LENGTH) {
        return 0;
    }

    if (wwc_is_observed_setting_query(selector, subselector)) {
        if (first_payload_byte != 0
            || !wwc_data_bytes_are_zero(&frame[18], 61)) {
            return 0;
        }
    }
    else if (wwc_is_read_only_status_query(selector)) {
        if (!wwc_data_bytes_are_zero(&frame[16], 63)) {
            return 0;
        }
    }
    else {
        return 0;
    }

    fields->request_type = frame[9];
    fields->request = frame[10];
    fields->value = wwc_read_u16_le(&frame[11]);
    fields->index = wwc_read_u16_le(&frame[13]);
    fields->length = payload_length;
    fields->data = &frame[15];
    return 1;
}

static int wwc_is_read_only_frame(const uint8_t frame[WWC_FRAME_LENGTH])
{
    WWC_URB_REQUEST_FIELDS fields;

    return wwc_get_read_only_urb_fields(frame, &fields);
}

static int wwc_is_known_encoded_dpi(uint8_t encoded)
{
    return encoded == WWC_DPI_ENCODED_3200
        || encoded == WWC_DPI_ENCODED_2400
        || encoded == WWC_DPI_ENCODED_2000
        || encoded == WWC_DPI_ENCODED_1600;
}

static int wwc_is_known_light_level(uint8_t encoded)
{
    return encoded >= WWC_LIGHT_LEVEL_MIN && encoded <= WWC_LIGHT_LEVEL_MAX;
}

static int wwc_get_write_urb_fields(
    const uint8_t frame[WWC_FRAME_LENGTH],
    WWC_URB_REQUEST_FIELDS *fields)
{
    uint16_t index;
    uint32_t payload_length;
    uint8_t encoded;
    int allowed;

    if (frame == NULL || fields == NULL) {
        return 0;
    }
    if (!wwc_data_bytes_are_zero(&frame[0], 8)) {
        return 0;
    }
    if (frame[8] != 1) {
        return 0;
    }
    if (frame[9] != WWC_REQUEST_TYPE_COMMAND) {
        return 0;
    }
    if (frame[10] != WWC_REQUEST_GET) {
        return 0;
    }
    if (wwc_read_u16_le(&frame[11]) != WWC_COMMAND_VALUE) {
        return 0;
    }

    index = wwc_read_u16_le(&frame[13]);
    payload_length = wwc_read_u32_le(&frame[79]);
    encoded = frame[15];

    if (payload_length != WWC_WRITE_PAYLOAD_LENGTH) {
        return 0;
    }
    if (!wwc_data_bytes_are_zero(&frame[16], 63)) {
        return 0;
    }

    switch (index) {
    case WWC_WRITE_INDEX_DPI:
        allowed = wwc_is_known_encoded_dpi(encoded);
        break;
    case WWC_WRITE_INDEX_LIGHT_PULSATION:
    case WWC_WRITE_INDEX_LIGHT_INTENSITY:
        allowed = wwc_is_known_light_level(encoded);
        break;
    default:
        allowed = 0;
        break;
    }
    if (!allowed) {
        return 0;
    }

    fields->request_type = frame[9];
    fields->request = frame[10];
    fields->value = wwc_read_u16_le(&frame[11]);
    fields->index = index;
    fields->length = payload_length;
    fields->data = &frame[15];
    return 1;
}

static int wwc_is_write_frame(const uint8_t frame[WWC_FRAME_LENGTH])
{
    WWC_URB_REQUEST_FIELDS fields;

    return wwc_get_write_urb_fields(frame, &fields);
}

static int wwc_get_listen_mode_urb_fields(
    const uint8_t frame[WWC_FRAME_LENGTH],
    WWC_URB_REQUEST_FIELDS *fields)
{
    if (frame == NULL || fields == NULL) {
        return 0;
    }
    if (!wwc_data_bytes_are_zero(&frame[0], 8)) {
        return 0;
    }
    if (frame[8] != 1) {
        return 0;
    }
    if (frame[9] != WWC_REQUEST_TYPE_STATUS) {
        return 0;
    }
    if (frame[10] != WWC_REQUEST_GET) {
        return 0;
    }
    if (wwc_read_u16_le(&frame[11]) != WWC_STATUS_VALUE) {
        return 0;
    }
    if (wwc_read_u16_le(&frame[13]) != WWC_LISTEN_MODE_INDEX) {
        return 0;
    }
    if (wwc_read_u32_le(&frame[79]) != WWC_LISTEN_MODE_PAYLOAD_LENGTH) {
        return 0;
    }
    if (frame[15] != WWC_LISTEN_MODE_REQUEST) {
        return 0;
    }
    if (frame[16] != 0 && frame[16] != 1) {
        return 0;
    }
    if (!wwc_data_bytes_are_zero(&frame[17], 62)) {
        return 0;
    }

    fields->request_type = frame[9];
    fields->request = frame[10];
    fields->value = wwc_read_u16_le(&frame[11]);
    fields->index = wwc_read_u16_le(&frame[13]);
    fields->length = WWC_LISTEN_MODE_PAYLOAD_LENGTH;
    fields->data = &frame[15];
    return 1;
}

static int wwc_is_listen_mode_frame(const uint8_t frame[WWC_FRAME_LENGTH])
{
    WWC_URB_REQUEST_FIELDS fields;

    return wwc_get_listen_mode_urb_fields(frame, &fields);
}

static int wwc_get_save_profile_urb_fields(
    const uint8_t frame[WWC_FRAME_LENGTH],
    WWC_URB_REQUEST_FIELDS *fields)
{
    if (frame == NULL || fields == NULL) {
        return 0;
    }
    if (!wwc_data_bytes_are_zero(&frame[0], 8)) {
        return 0;
    }
    if (frame[8] != 1) {
        return 0;
    }
    if (frame[9] != WWC_REQUEST_TYPE_PROFILE) {
        return 0;
    }
    if (frame[10] != WWC_SAVE_PROFILE_REQUEST) {
        return 0;
    }
    if (wwc_read_u16_le(&frame[11]) != WWC_STATUS_VALUE) {
        return 0;
    }
    if (wwc_read_u16_le(&frame[13]) != WWC_SAVE_PROFILE_INDEX) {
        return 0;
    }
    if (wwc_read_u32_le(&frame[79]) != WWC_SAVE_PROFILE_PAYLOAD_LENGTH) {
        return 0;
    }
    if (frame[15] != WWC_SAVE_PROFILE_REQUEST) {
        return 0;
    }
    if (!wwc_data_bytes_are_zero(&frame[16], 63)) {
        return 0;
    }

    fields->request_type = frame[9];
    fields->request = frame[10];
    fields->value = wwc_read_u16_le(&frame[11]);
    fields->index = WWC_SAVE_PROFILE_INDEX;
    fields->length = WWC_SAVE_PROFILE_PAYLOAD_LENGTH;
    fields->data = &frame[15];
    return 1;
}

static int wwc_is_save_profile_frame(const uint8_t frame[WWC_FRAME_LENGTH])
{
    WWC_URB_REQUEST_FIELDS fields;

    return wwc_get_save_profile_urb_fields(frame, &fields);
}

static int wwc_get_driver_mode_urb_fields(
    const uint8_t frame[WWC_FRAME_LENGTH],
    WWC_URB_REQUEST_FIELDS *fields)
{
    if (frame == NULL || fields == NULL) {
        return 0;
    }
    if (!wwc_data_bytes_are_zero(&frame[0], 8)) {
        return 0;
    }
    if (frame[8] != 1) {
        return 0;
    }
    if (frame[9] != WWC_REQUEST_TYPE_PROFILE) {
        return 0;
    }
    if (frame[10] != WWC_SAVE_PROFILE_REQUEST) {
        return 0;
    }
    if (wwc_read_u16_le(&frame[11]) != WWC_STATUS_VALUE) {
        return 0;
    }
    if (wwc_read_u16_le(&frame[13]) != WWC_SAVE_PROFILE_INDEX) {
        return 0;
    }
    if (wwc_read_u32_le(&frame[79]) != WWC_DRIVER_MODE_PAYLOAD_LENGTH) {
        return 0;
    }
    if (frame[15] != WWC_DRIVER_MODE_COMMAND) {
        return 0;
    }
    if (frame[16] != WWC_DRIVER_MODE_VALUE) {
        return 0;
    }
    if (!wwc_data_bytes_are_zero(&frame[17], 62)) {
        return 0;
    }

    fields->request_type = frame[9];
    fields->request = frame[10];
    fields->value = wwc_read_u16_le(&frame[11]);
    fields->index = WWC_SAVE_PROFILE_INDEX;
    fields->length = WWC_DRIVER_MODE_PAYLOAD_LENGTH;
    fields->data = &frame[15];
    return 1;
}

static int wwc_is_driver_mode_frame(const uint8_t frame[WWC_FRAME_LENGTH])
{
    WWC_URB_REQUEST_FIELDS fields;

    return wwc_get_driver_mode_urb_fields(frame, &fields);
}

static int wwc_kkd_setting_value_is_allowed(
    uint8_t setting,
    uint8_t channel,
    uint8_t value)
{
    switch (setting) {
    case WWC_KKD_SETTING_DPI:
        if (channel == 1 || channel == 2) {
            return value >= 1 && value <= 100;
        }
        return 0;
    case WWC_KKD_SETTING_POLLING_RATE:
        if (channel == 0) {
            return value >= 1 && value <= 4;
        }
        return 0;
    case WWC_KKD_SETTING_BRIGHTNESS:
    case WWC_KKD_SETTING_PULSATION:
        if (channel == 1 || channel == 2) {
            return value >= 1 && value <= 4;
        }
        return 0;
    case WWC_KKD_SETTING_LIFT_DISTANCE:
        if (channel == 0) {
            return value >= 1 && value <= 5;
        }
        return 0;
    default:
        return 0;
    }
}

static int wwc_get_kkd_setting_urb_fields(
    const uint8_t frame[WWC_FRAME_LENGTH],
    WWC_URB_REQUEST_FIELDS *fields)
{
    uint8_t setting;
    uint8_t channel;
    uint8_t value;

    if (frame == NULL || fields == NULL) {
        return 0;
    }
    if (!wwc_data_bytes_are_zero(&frame[0], 8)) {
        return 0;
    }
    if (frame[8] != 1) {
        return 0;
    }
    if (frame[9] != WWC_REQUEST_TYPE_PROFILE) {
        return 0;
    }
    if (frame[10] != WWC_REQUEST_GET) {
        return 0;
    }
    if (wwc_read_u16_le(&frame[11]) != WWC_STATUS_VALUE) {
        return 0;
    }
    if (wwc_read_u16_le(&frame[13]) != 0) {
        return 0;
    }
    if (wwc_read_u32_le(&frame[79]) != WWC_KKD_SETTING_PAYLOAD_LENGTH) {
        return 0;
    }
    setting = frame[15];
    channel = frame[16];
    value = frame[17];
    if (!wwc_kkd_setting_value_is_allowed(setting, channel, value)) {
        return 0;
    }
    if (!wwc_data_bytes_are_zero(&frame[18], 61)) {
        return 0;
    }

    fields->request_type = frame[9];
    fields->request = frame[10];
    fields->value = wwc_read_u16_le(&frame[11]);
    fields->index = 0;
    fields->length = WWC_KKD_SETTING_PAYLOAD_LENGTH;
    fields->data = &frame[15];
    return 1;
}

static int wwc_is_kkd_setting_frame(const uint8_t frame[WWC_FRAME_LENGTH])
{
    WWC_URB_REQUEST_FIELDS fields;

    return wwc_get_kkd_setting_urb_fields(frame, &fields);
}

static int wwc_vendor_suppression_mask_is_valid(uint32_t mask)
{
    return (mask & ~(uint32_t)WWC_SUPPRESSION_ALLOWED_MASK) == 0;
}

static int wwc_get_vendor_suppression_fields(
    uint32_t enable,
    uint32_t mask,
    uint32_t *effective_mask)
{
    if (effective_mask == NULL) {
        return 0;
    }
    if (enable == 0) {
        *effective_mask = 0;
        return 1;
    }
    if (enable != 1) {
        return 0;
    }
    if (!wwc_vendor_suppression_mask_is_valid(mask)) {
        return 0;
    }
    *effective_mask = mask;
    return 1;
}

static uint8_t wwc_apply_vendor_suppression(
    const uint8_t *report,
    uint32_t length,
    uint32_t mask,
    uint8_t *suppressed)
{
    if (report == NULL || suppressed == NULL
        || length != WWC_SUPPRESSION_REPORT_LENGTH
        || report[0] != WWC_SUPPRESSION_REPORT_ID
        || !wwc_vendor_suppression_mask_is_valid(mask)) {
        return 0;
    }
    suppressed[0] = report[0];
    suppressed[1] =
        (uint8_t)(report[WWC_SUPPRESSION_BITMAP_OFFSET]
            & (uint8_t)~mask);
    suppressed[2] = report[2];
    return suppressed[1] != report[WWC_SUPPRESSION_BITMAP_OFFSET];
}

static uint8_t wwc_firmware_transform_keyboard(
    const uint8_t *previous,
    uint32_t previous_length,
    const uint8_t *report,
    uint32_t length,
    int active,
    uint8_t key_suppressed[WWC_FIRMWARE_KEYBOARD_KEYS],
    uint8_t mod_suppressed[WWC_FIRMWARE_KEYBOARD_MODS],
    uint8_t *suppressed)
{
    uint32_t offset;
    uint32_t index;
    uint32_t bit;
    uint8_t modifiers;
    uint8_t previous_modifiers;
    uint8_t changed = 0;

    if (report == NULL || suppressed == NULL
        || (length != WWC_FIRMWARE_MAX_KEYBOARD_REPORT
            && length != WWC_FIRMWARE_MAX_KEYBOARD_REPORT - 1)) {
        return 0;
    }
    offset = length == WWC_FIRMWARE_MAX_KEYBOARD_REPORT ? 1U : 0U;
    for (index = 0; index < length; ++index) {
        suppressed[index] = report[index];
    }
    modifiers = report[offset];
    previous_modifiers = previous != NULL && previous_length == length
        ? previous[offset]
        : 0;
    for (bit = 0; bit < WWC_FIRMWARE_KEYBOARD_MODS; ++bit) {
        uint8_t present = (modifiers & (1U << bit)) != 0;
        uint8_t was_present = (previous_modifiers & (1U << bit)) != 0;

        if (!present) {
            mod_suppressed[bit] = 0;
            continue;
        }
        if (!was_present) {
            mod_suppressed[bit] = active ? 1 : 0;
        }
        if (mod_suppressed[bit]) {
            suppressed[offset] =
                (uint8_t)(suppressed[offset] & (uint8_t)~(1U << bit));
            changed = 1;
        }
    }
    for (index = 0; index < WWC_FIRMWARE_KEYBOARD_KEYS; ++index) {
        uint32_t slot = offset + 2 + index;
        uint8_t usage = report[slot];
        uint8_t previous_usage =
            previous != NULL && previous_length == length
                ? previous[slot]
                : 0;

        if (usage == 0) {
            key_suppressed[index] = 0;
            continue;
        }
        if (usage != previous_usage) {
            key_suppressed[index] = active ? 1 : 0;
        }
        if (key_suppressed[index]) {
            suppressed[slot] = 0;
            changed = 1;
        }
    }
    return changed;
}

#endif
