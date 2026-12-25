#include "wow_wireless_darwin.h"

#include <CoreFoundation/CoreFoundation.h>
#include <IOKit/IOCFPlugIn.h>
#include <IOKit/IOKitLib.h>
#include <IOKit/hid/IOHIDDevice.h>
#include <IOKit/hid/IOHIDKeys.h>
#include <IOKit/usb/IOUSBLib.h>
#include <pthread.h>
#include <stdbool.h>
#include <stdlib.h>
#include <string.h>

#define WWC_DARWIN_RING_CAPACITY 128U
#define WWC_DARWIN_REPORT_CAPACITY 64U

struct wwc_darwin_device {
    IOHIDDeviceRef hid;
    io_service_t usb_service;
    IOUSBDeviceInterface320 **usb;
    int usb_opened;
    int product_id;

    pthread_t thread;
    int thread_started;
    volatile int stopping;
    volatile int removed;
    volatile int ready;

    pthread_mutex_t mutex;
    pthread_cond_t cond;
    pthread_cond_t ready_cond;

    uint8_t ring[WWC_DARWIN_RING_CAPACITY][WWC_DARWIN_REPORT_CAPACITY];
    uint32_t ring_lengths[WWC_DARWIN_RING_CAPACITY];
    uint32_t ring_head;
    uint32_t ring_count;

    uint8_t callback_buffer[WWC_DARWIN_REPORT_CAPACITY];
};

static int darwin_service_int(io_service_t service, CFStringRef key)
{
    CFTypeRef value = IORegistryEntryCreateCFProperty(
        service, key, kCFAllocatorDefault, 0);
    int result = -1;

    if (value != NULL) {
        if (CFGetTypeID(value) == CFNumberGetTypeID()) {
            int number = 0;
            if (CFNumberGetValue((CFNumberRef)value, kCFNumberIntType, &number)) {
                result = number;
            }
        }
        CFRelease(value);
    }
    return result;
}

static void darwin_input_callback(
    void *context,
    IOReturn result,
    void *sender,
    IOHIDReportType type,
    uint32_t report_id,
    uint8_t *report,
    CFIndex report_length)
{
    wwc_darwin_device *device = (wwc_darwin_device *)context;
    uint32_t slot;

    (void)sender;
    (void)type;
    if (result != kIOReturnSuccess || device == NULL) {
        return;
    }
    if (report_length < 0
        || (uint32_t)report_length + 1U > WWC_DARWIN_REPORT_CAPACITY) {
        return;
    }

    pthread_mutex_lock(&device->mutex);
    if (device->ring_count == WWC_DARWIN_RING_CAPACITY) {
        device->ring_head = (device->ring_head + 1U) % WWC_DARWIN_RING_CAPACITY;
        device->ring_count -= 1U;
    }
    slot = (device->ring_head + device->ring_count) % WWC_DARWIN_RING_CAPACITY;
    device->ring[slot][0] = (uint8_t)report_id;
    if (report_length > 0) {
        memcpy(&device->ring[slot][1], report, (size_t)report_length);
    }
    device->ring_lengths[slot] = (uint32_t)report_length + 1U;
    device->ring_count += 1U;
    pthread_cond_broadcast(&device->cond);
    pthread_mutex_unlock(&device->mutex);
}

static void darwin_removal_callback(void *context, IOReturn result, void *sender)
{
    wwc_darwin_device *device = (wwc_darwin_device *)context;

    (void)result;
    (void)sender;
    if (device != NULL) {
        device->removed = 1;
        pthread_mutex_lock(&device->mutex);
        pthread_cond_broadcast(&device->cond);
        pthread_mutex_unlock(&device->mutex);
    }
}

static void *darwin_run_loop_thread(void *context)
{
    wwc_darwin_device *device = (wwc_darwin_device *)context;
    CFRunLoopRef run_loop = CFRunLoopGetCurrent();

    IOHIDDeviceScheduleWithRunLoop(device->hid, run_loop, kCFRunLoopDefaultMode);
    IOHIDDeviceRegisterInputReportCallback(
        device->hid,
        device->callback_buffer,
        WWC_DARWIN_REPORT_CAPACITY,
        darwin_input_callback,
        device);
    IOHIDDeviceRegisterRemovalCallback(device->hid, darwin_removal_callback, device);

    pthread_mutex_lock(&device->mutex);
    device->ready = 1;
    pthread_cond_broadcast(&device->ready_cond);
    pthread_mutex_unlock(&device->mutex);

    while (!device->stopping) {
        CFRunLoopRunInMode(kCFRunLoopDefaultMode, 0.2, false);
    }

    IOHIDDeviceRegisterRemovalCallback(device->hid, NULL, NULL);
    IOHIDDeviceUnscheduleFromRunLoop(device->hid, run_loop, kCFRunLoopDefaultMode);
    return NULL;
}

static io_service_t darwin_find_usb_service(IOHIDDeviceRef hid)
{
    io_service_t current = IOHIDDeviceGetService(hid);

    if (current == IO_OBJECT_NULL) {
        return IO_OBJECT_NULL;
    }
    IOObjectRetain(current);
    while (current != IO_OBJECT_NULL) {
        io_service_t parent = IO_OBJECT_NULL;

        if (IOObjectConformsTo(current, "IOUSBHostDevice")
            || IOObjectConformsTo(current, "IOUSBDevice")) {
            return current;
        }
        if (IORegistryEntryGetParentEntry(current, kIOServicePlane, &parent)
            != KERN_SUCCESS) {
            IOObjectRelease(current);
            return IO_OBJECT_NULL;
        }
        IOObjectRelease(current);
        current = parent;
    }
    return IO_OBJECT_NULL;
}

static void darwin_attach_usb(wwc_darwin_device *device)
{
    IOCFPlugInInterface **plugin = NULL;
    SInt32 score = 0;
    IOReturn status;
    HRESULT query;

    device->usb_service = darwin_find_usb_service(device->hid);
    if (device->usb_service == IO_OBJECT_NULL) {
        return;
    }
    status = IOCreatePlugInInterfaceForService(
        device->usb_service,
        kIOUSBDeviceUserClientTypeID,
        kIOCFPlugInInterfaceID,
        &plugin,
        &score);
    if (status != kIOReturnSuccess || plugin == NULL) {
        return;
    }
    query = (*plugin)->QueryInterface(
        plugin,
        CFUUIDGetUUIDBytes(kIOUSBDeviceInterfaceID320),
        (LPVOID *)&device->usb);
    (*plugin)->Release(plugin);
    if (query != S_OK || device->usb == NULL) {
        device->usb = NULL;
        return;
    }
    status = (*device->usb)->USBDeviceOpen(device->usb);
    if (status == kIOReturnSuccess) {
        device->usb_opened = 1;
    }
    else if (status != kIOReturnExclusiveAccess) {
        (*device->usb)->Release(device->usb);
        device->usb = NULL;
    }
}

static IOHIDDeviceRef darwin_find_control_device(int *product_id)
{
    CFMutableDictionaryRef matching = IOServiceMatching(kIOHIDDeviceKey);
    io_iterator_t iterator = IO_OBJECT_NULL;
    io_service_t service;
    IOHIDDeviceRef best = NULL;
    int best_pid = -1;

    if (matching == NULL) {
        return NULL;
    }
    if (IOServiceGetMatchingServices(kIOMainPortDefault, matching, &iterator)
        != KERN_SUCCESS) {
        return NULL;
    }
    while ((service = IOIteratorNext(iterator)) != IO_OBJECT_NULL) {
        int vendor = darwin_service_int(service, CFSTR(kIOHIDVendorIDKey));
        int product = darwin_service_int(service, CFSTR(kIOHIDProductIDKey));
        int input_size = darwin_service_int(
            service, CFSTR(kIOHIDMaxInputReportSizeKey));
        IOHIDDeviceRef candidate;

        if (vendor != (int)WWC_CORE_VENDOR_ID
            || (product != (int)WWC_CORE_PRODUCT_ID_WIRELESS
                && product != (int)WWC_CORE_PRODUCT_ID_WIRED)
            || (input_size != 32 && input_size != 33)) {
            IOObjectRelease(service);
            continue;
        }
        candidate = IOHIDDeviceCreate(kCFAllocatorDefault, service);
        IOObjectRelease(service);
        if (candidate == NULL) {
            continue;
        }
        if (best == NULL
            || (best_pid != (int)WWC_CORE_PRODUCT_ID_WIRELESS
                && product == (int)WWC_CORE_PRODUCT_ID_WIRELESS)) {
            if (best != NULL) {
                CFRelease(best);
            }
            best = candidate;
            best_pid = product;
        }
        else {
            CFRelease(candidate);
        }
    }
    IOObjectRelease(iterator);
    *product_id = best_pid;
    return best;
}

wwc_darwin_device *wwc_darwin_open(void)
{
    wwc_darwin_device *device;
    int product_id = -1;
    IOHIDDeviceRef hid;
    IOReturn status;

    hid = darwin_find_control_device(&product_id);
    if (hid == NULL) {
        return NULL;
    }
    status = IOHIDDeviceOpen(hid, kIOHIDOptionsTypeNone);
    if (status != kIOReturnSuccess) {
        CFRelease(hid);
        return NULL;
    }

    device = (wwc_darwin_device *)calloc(1, sizeof(*device));
    if (device == NULL) {
        IOHIDDeviceClose(hid, kIOHIDOptionsTypeNone);
        CFRelease(hid);
        return NULL;
    }
    device->hid = hid;
    device->product_id = product_id;
    pthread_mutex_init(&device->mutex, NULL);
    pthread_cond_init(&device->cond, NULL);
    pthread_cond_init(&device->ready_cond, NULL);

    darwin_attach_usb(device);

    if (pthread_create(&device->thread, NULL, darwin_run_loop_thread, device)
        != 0) {
        wwc_darwin_close(device);
        return NULL;
    }
    device->thread_started = 1;

    pthread_mutex_lock(&device->mutex);
    while (!device->ready) {
        pthread_cond_wait(&device->ready_cond, &device->mutex);
    }
    pthread_mutex_unlock(&device->mutex);
    return device;
}

void wwc_darwin_close(wwc_darwin_device *device)
{
    if (device == NULL) {
        return;
    }
    device->stopping = 1;
    if (device->thread_started) {
        pthread_join(device->thread, NULL);
    }
    if (device->usb != NULL) {
        if (device->usb_opened) {
            (*device->usb)->USBDeviceClose(device->usb);
        }
        (*device->usb)->Release(device->usb);
    }
    if (device->usb_service != IO_OBJECT_NULL) {
        IOObjectRelease(device->usb_service);
    }
    if (device->hid != NULL) {
        IOHIDDeviceClose(device->hid, kIOHIDOptionsTypeNone);
        CFRelease(device->hid);
    }
    pthread_mutex_destroy(&device->mutex);
    pthread_cond_destroy(&device->cond);
    pthread_cond_destroy(&device->ready_cond);
    free(device);
}

int wwc_darwin_product_id(const wwc_darwin_device *device)
{
    return device != NULL ? device->product_id : -1;
}

int wwc_darwin_uses_raw_control(const wwc_darwin_device *device)
{
    return device != NULL && device->usb != NULL;
}

int wwc_darwin_control_write(
    wwc_darwin_device *device,
    uint8_t request_type,
    uint8_t request,
    uint16_t value,
    uint16_t index,
    const uint8_t *data,
    uint32_t length)
{
    IOUSBDevRequest usb_request;
    IOReturn status;

    if (device == NULL || data == NULL || device->removed) {
        return WWC_CORE_ERR_TRANSPORT;
    }
    if (length > 0xFFFFU) {
        return WWC_CORE_ERR_ARGUMENT;
    }

    if (device->usb != NULL) {
        memset(&usb_request, 0, sizeof(usb_request));
        usb_request.bmRequestType = request_type;
        usb_request.bRequest = request;
        usb_request.wValue = value;
        usb_request.wIndex = index;
        usb_request.wLength = (UInt16)length;
        usb_request.pData = (void *)data;
        status = (*device->usb)->DeviceRequest(device->usb, &usb_request);
        if (status != kIOReturnSuccess) {
            return WWC_CORE_ERR_TRANSPORT;
        }
        if (usb_request.wLenDone != length) {
            return WWC_CORE_ERR_PROTOCOL;
        }
        return WWC_CORE_OK;
    }

    status = IOHIDDeviceSetReport(
        device->hid,
        kIOHIDReportTypeOutput,
        0,
        data,
        (CFIndex)length);
    return status == kIOReturnSuccess ? WWC_CORE_OK : WWC_CORE_ERR_TRANSPORT;
}

int wwc_darwin_read_response(
    wwc_darwin_device *device,
    uint8_t *buffer,
    uint32_t capacity,
    uint32_t timeout_ms,
    uint32_t *out_length)
{
    struct timespec wait_time;
    int wait_result = 0;

    if (device == NULL || buffer == NULL || out_length == NULL) {
        return WWC_CORE_ERR_ARGUMENT;
    }
    wait_time.tv_sec = (time_t)(timeout_ms / 1000U);
    wait_time.tv_nsec = (long)(timeout_ms % 1000U) * 1000000L;

    pthread_mutex_lock(&device->mutex);
    while (device->ring_count == 0 && !device->removed && wait_result == 0) {
        wait_result = pthread_cond_timedwait_relative_np(
            &device->cond, &device->mutex, &wait_time);
    }
    if (device->ring_count > 0) {
        uint32_t slot = device->ring_head;
        uint32_t length = device->ring_lengths[slot];

        if (length > capacity) {
            pthread_mutex_unlock(&device->mutex);
            return WWC_CORE_ERR_TRANSPORT;
        }
        memcpy(buffer, device->ring[slot], length);
        *out_length = length;
        device->ring_head = (slot + 1U) % WWC_DARWIN_RING_CAPACITY;
        device->ring_count -= 1U;
        pthread_mutex_unlock(&device->mutex);
        return WWC_CORE_OK;
    }
    pthread_mutex_unlock(&device->mutex);
    return device->removed ? WWC_CORE_ERR_TRANSPORT : WWC_CORE_ERR_TIMEOUT;
}

void wwc_darwin_drain(wwc_darwin_device *device)
{
    if (device == NULL) {
        return;
    }
    pthread_mutex_lock(&device->mutex);
    device->ring_head = 0;
    device->ring_count = 0;
    pthread_mutex_unlock(&device->mutex);
}

static int darwin_transport_control(
    void *context,
    uint8_t request_type,
    uint8_t request,
    uint16_t value,
    uint16_t index,
    const uint8_t *data,
    uint32_t length)
{
    return wwc_darwin_control_write(
        (wwc_darwin_device *)context,
        request_type, request, value, index, data, length);
}

static int darwin_transport_read(
    void *context,
    uint8_t *buffer,
    uint32_t capacity,
    uint32_t timeout_ms,
    uint32_t *out_length)
{
    return wwc_darwin_read_response(
        (wwc_darwin_device *)context, buffer, capacity, timeout_ms, out_length);
}

static void darwin_transport_drain(void *context)
{
    wwc_darwin_drain((wwc_darwin_device *)context);
}

void wwc_darwin_transport(
    wwc_darwin_device *device,
    wwc_core_transport *transport)
{
    if (transport == NULL) {
        return;
    }
    transport->context = device;
    transport->control_write = darwin_transport_control;
    transport->read_response = darwin_transport_read;
    transport->drain = darwin_transport_drain;
}
