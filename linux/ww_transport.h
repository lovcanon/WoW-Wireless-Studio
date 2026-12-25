#ifndef WW_TRANSPORT_H
#define WW_TRANSPORT_H

#include <libusb-1.0/libusb.h>

#include "wow_wireless_core.h"

typedef struct ww_transport_device {
    libusb_context *usb_context;
    libusb_device_handle *usb_handle;
    int hidraw_fd;
    int product_id;
} ww_transport_device;

int ww_transport_open(ww_transport_device *device);
void ww_transport_close(ww_transport_device *device);
void ww_transport_init(
    ww_transport_device *device,
    wwc_core_transport *transport);

#endif
