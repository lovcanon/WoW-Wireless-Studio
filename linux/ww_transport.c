#include <ctype.h>
#include <dirent.h>
#include <errno.h>
#include <fcntl.h>
#include <poll.h>
#include <stdio.h>
#include <string.h>
#include <unistd.h>

#include "ww_transport.h"

#define WW_TRANSPORT_REPORT_CAPACITY 64U

static int ww_parse_hid_id(
    const char *line,
    unsigned int *vendor,
    unsigned int *product)
{
    unsigned int bus = 0;

    return sscanf(
        line, "HID_ID=%x:%x:%x", &bus, vendor, product) == 3
        && bus == 0x03;
}

static int ww_find_hidraw(char *path, size_t capacity, int *product_id)
{
    DIR *directory = opendir("/sys/class/hidraw");
    struct dirent *entry;
    int found = 0;

    if (directory == NULL) {
        return 0;
    }
    while ((entry = readdir(directory)) != NULL) {
        char uevent_path[512];
        char line[512];
        FILE *uevent;
        unsigned int vendor = 0;
        unsigned int product = 0;
        int id_matched = 0;
        int phys_matched = 0;

        if (strncmp(entry->d_name, "hidraw", 6) != 0) {
            continue;
        }
        snprintf(
            uevent_path, sizeof(uevent_path),
            "/sys/class/hidraw/%s/device/uevent", entry->d_name);
        uevent = fopen(uevent_path, "r");
        if (uevent == NULL) {
            continue;
        }
        while (fgets(line, sizeof(line), uevent) != NULL) {
            if (strncmp(line, "HID_ID=", 7) == 0) {
                id_matched = ww_parse_hid_id(line, &vendor, &product)
                    && vendor == WWC_CORE_VENDOR_ID
                    && (product == WWC_CORE_PRODUCT_ID_WIRELESS
                        || product == WWC_CORE_PRODUCT_ID_WIRED);
            }
            else if (strncmp(line, "HID_PHYS=", 9) == 0) {
                size_t length = strlen(line);

                while (length > 0 && isspace((unsigned char)line[length - 1])) {
                    length -= 1;
                }
                phys_matched = length >= 6
                    && strcmp(line + length - 6, "input0") == 0;
            }
        }
        fclose(uevent);
        if (id_matched && phys_matched) {
            snprintf(path, capacity, "/dev/%s", entry->d_name);
            *product_id = (int)product;
            found = 1;
            if (product == WWC_CORE_PRODUCT_ID_WIRELESS) {
                break;
            }
        }
    }
    closedir(directory);
    return found;
}

static int ww_control_write(
    void *context,
    uint8_t request_type,
    uint8_t request,
    uint16_t value,
    uint16_t index,
    const uint8_t *data,
    uint32_t length)
{
    ww_transport_device *device = (ww_transport_device *)context;
    int transferred;

    transferred = libusb_control_transfer(
        device->usb_handle,
        request_type,
        request,
        value,
        index,
        (unsigned char *)data,
        (uint16_t)length,
        1000);
    if (transferred == (int)length) {
        return WWC_CORE_OK;
    }
    return WWC_CORE_ERR_TRANSPORT;
}

static int ww_read_response(
    void *context,
    uint8_t *buffer,
    uint32_t capacity,
    uint32_t timeout_ms,
    uint32_t *out_length)
{
    ww_transport_device *device = (ww_transport_device *)context;
    struct pollfd descriptor;
    int ready;
    ssize_t received;

    descriptor.fd = device->hidraw_fd;
    descriptor.events = POLLIN;
    descriptor.revents = 0;
    ready = poll(&descriptor, 1, (int)timeout_ms);
    if (ready == 0) {
        return WWC_CORE_ERR_TIMEOUT;
    }
    if (ready < 0) {
        return errno == EINTR ? WWC_CORE_ERR_TIMEOUT : WWC_CORE_ERR_TRANSPORT;
    }
    received = read(device->hidraw_fd, buffer, capacity);
    if (received > 0) {
        *out_length = (uint32_t)received;
        return WWC_CORE_OK;
    }
    if (received < 0 && errno == EAGAIN) {
        return WWC_CORE_ERR_TIMEOUT;
    }
    return WWC_CORE_ERR_TRANSPORT;
}

static void ww_drain(void *context)
{
    ww_transport_device *device = (ww_transport_device *)context;
    uint8_t buffer[WW_TRANSPORT_REPORT_CAPACITY];

    while (read(device->hidraw_fd, buffer, sizeof(buffer)) > 0) {
    }
}

void ww_transport_init(
    ww_transport_device *device,
    wwc_core_transport *transport)
{
    transport->context = device;
    transport->control_write = ww_control_write;
    transport->read_response = ww_read_response;
    transport->drain = ww_drain;
}

int ww_transport_open(ww_transport_device *device)
{
    char hidraw_path[256];
    int product_id = 0;

    memset(device, 0, sizeof(*device));
    device->hidraw_fd = -1;

    if (!ww_find_hidraw(hidraw_path, sizeof(hidraw_path), &product_id)) {
        fprintf(
            stderr,
            "No WoW wireless receiver found (VID 1038, PID 1332/1330).\n");
        return 0;
    }
    device->product_id = product_id;
    device->hidraw_fd = open(hidraw_path, O_RDWR | O_NONBLOCK);
    if (device->hidraw_fd < 0) {
        fprintf(
            stderr, "Cannot open %s: %s\n",
            hidraw_path, strerror(errno));
        return 0;
    }

    if (libusb_init(&device->usb_context) != 0) {
        fprintf(stderr, "libusb_init failed.\n");
        close(device->hidraw_fd);
        device->hidraw_fd = -1;
        return 0;
    }
    device->usb_handle = libusb_open_device_with_vid_pid(
        device->usb_context,
        WWC_CORE_VENDOR_ID,
        (uint16_t)product_id);
    if (device->usb_handle == NULL) {
        fprintf(
            stderr,
            "Cannot open USB device 1038:%04x. "
            "Install the udev rules from linux/99-wow-wireless.rules "
            "or run as root.\n",
            product_id);
        libusb_exit(device->usb_context);
        device->usb_context = NULL;
        close(device->hidraw_fd);
        device->hidraw_fd = -1;
        return 0;
    }
    return 1;
}

void ww_transport_close(ww_transport_device *device)
{
    if (device->usb_handle != NULL) {
        libusb_close(device->usb_handle);
        device->usb_handle = NULL;
    }
    if (device->usb_context != NULL) {
        libusb_exit(device->usb_context);
        device->usb_context = NULL;
    }
    if (device->hidraw_fd >= 0) {
        close(device->hidraw_fd);
        device->hidraw_fd = -1;
    }
}
