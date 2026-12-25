#ifndef WOW_WIRELESS_DARWIN_H
#define WOW_WIRELESS_DARWIN_H

#include <stdint.h>

#include "wow_wireless_core.h"

#ifdef __cplusplus
extern "C" {
#endif

typedef struct wwc_darwin_device wwc_darwin_device;

wwc_darwin_device *wwc_darwin_open(void);
void wwc_darwin_close(wwc_darwin_device *device);

int wwc_darwin_product_id(const wwc_darwin_device *device);
int wwc_darwin_uses_raw_control(const wwc_darwin_device *device);

int wwc_darwin_control_write(
    wwc_darwin_device *device,
    uint8_t request_type,
    uint8_t request,
    uint16_t value,
    uint16_t index,
    const uint8_t *data,
    uint32_t length);

int wwc_darwin_read_response(
    wwc_darwin_device *device,
    uint8_t *buffer,
    uint32_t capacity,
    uint32_t timeout_ms,
    uint32_t *out_length);

void wwc_darwin_drain(wwc_darwin_device *device);

void wwc_darwin_transport(
    wwc_darwin_device *device,
    wwc_core_transport *transport);

#ifdef __cplusplus
}
#endif

#endif
