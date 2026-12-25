#include <ntddk.h>
#include <usb.h>
#include <usbdlib.h>
#include <usbioctl.h>
#include <hidport.h>
#include <wdmsec.h>

#include "wow_wireless_control_abi.h"
#include "wow_wireless_protocol_policy.h"

#define WWC_POOL_TAG 'CWWW'
#define WWC_SYMBOLIC_LINK_NAME L"\\DosDevices\\WowWirelessControl"
#define WWC_HARDWARE_ID_MI_00 L"USB\\VID_1038&PID_1332&MI_00"
#define WWC_HARDWARE_ID_MI_01 L"USB\\VID_1038&PID_1332&MI_01"
#define WWC_HARDWARE_ID_MI_02 L"USB\\VID_1038&PID_1332&MI_02"
#define WWC_HARDWARE_ID_WIRED_MI_00 L"USB\\VID_1038&PID_1330&MI_00"
#define WWC_HARDWARE_ID_WIRED_MI_01 L"USB\\VID_1038&PID_1330&MI_01"
#define WWC_HARDWARE_ID_WIRED_MI_02 L"USB\\VID_1038&PID_1330&MI_02"
#define WWC_HID_HARDWARE_ID_MI_00 L"HID\\VID_1038&PID_1332&MI_00"
#define WWC_HID_HARDWARE_ID_MI_01 L"HID\\VID_1038&PID_1332&MI_01"
#define WWC_HID_HARDWARE_ID_MI_02 L"HID\\VID_1038&PID_1332&MI_02"
#define WWC_HID_HARDWARE_ID_WIRED_MI_00 L"HID\\VID_1038&PID_1330&MI_00"
#define WWC_HID_HARDWARE_ID_WIRED_MI_01 L"HID\\VID_1038&PID_1330&MI_01"
#define WWC_HID_HARDWARE_ID_WIRED_MI_02 L"HID\\VID_1038&PID_1330&MI_02"
#define WWC_HID_HARDWARE_ID_VKBD L"HID\\VID_1038&PID_1000&MI_00"
#define WWC_CONTEXT_SIGNATURE 0x43575757UL
#define WWC_IO_COOLDOWN_100NS ((LONGLONG)200000)
#define WWC_INPUT_RING_CAPACITY 1024U

typedef enum _WWC_DEVICE_KIND {
    WWC_DEVICE_KIND_CONTROL = 1,
    WWC_DEVICE_KIND_FILTER = 2,
    WWC_DEVICE_KIND_HID = 3
} WWC_DEVICE_KIND;

typedef enum _WWC_TARGET_SLOT {
    WWC_TARGET_SLOT_MI_00 = 0,
    WWC_TARGET_SLOT_MI_01 = 1,
    WWC_TARGET_SLOT_MI_02 = 2,
    WWC_TARGET_SLOT_VKBD = 3,
    WWC_TARGET_SLOT_COUNT = 4
} WWC_TARGET_SLOT;

typedef struct _WWC_CONTEXT_HEADER {
    ULONG Signature;
    ULONG Kind;
} WWC_CONTEXT_HEADER, *PWWC_CONTEXT_HEADER;

C_ASSERT(sizeof(URB) == 0x98);
C_ASSERT(sizeof(struct _URB_CONTROL_VENDOR_OR_CLASS_REQUEST) == 0x88);
C_ASSERT(
    FIELD_OFFSET(struct _URB_CONTROL_VENDOR_OR_CLASS_REQUEST,
        RequestTypeReservedBits) == 0x80);
C_ASSERT(
    FIELD_OFFSET(struct _URB_CONTROL_VENDOR_OR_CLASS_REQUEST, Request) == 0x81);
C_ASSERT(
    FIELD_OFFSET(struct _URB_CONTROL_VENDOR_OR_CLASS_REQUEST, Value) == 0x82);
C_ASSERT(
    FIELD_OFFSET(struct _URB_CONTROL_VENDOR_OR_CLASS_REQUEST, Index) == 0x84);
C_ASSERT(
    FIELD_OFFSET(struct _URB_CONTROL_VENDOR_OR_CLASS_REQUEST,
        TransferBufferLength) == 0x24);
C_ASSERT(
    FIELD_OFFSET(struct _URB_CONTROL_VENDOR_OR_CLASS_REQUEST,
        TransferBuffer) == 0x28);
C_ASSERT(sizeof(WWC_INPUT_REPORT) == 32);
C_ASSERT(sizeof(WWC_INPUT_REPORT_BATCH) == 4104);
C_ASSERT(sizeof(WWC_HID_OBSERVATION) == 64);
C_ASSERT(sizeof(WWC_HID_OBSERVATION_BATCH) == 8200);
C_ASSERT(sizeof(WWC_HID_OBSERVATION_STATS) == 88);
C_ASSERT(sizeof(WWC_HID_IOCTL_TRACE_ENTRY) == 32);
C_ASSERT(sizeof(WWC_HID_IOCTL_TRACE_BATCH) == 2056);
C_ASSERT(sizeof(WWC_VENDOR_SUPPRESSION_REQUEST) == 8);
C_ASSERT(sizeof(WWC_SUPPRESSION_STATE) == 12);
C_ASSERT(sizeof(WWC_FIRMWARE_SUPPRESSION_REQUEST) == 8);
C_ASSERT(sizeof(WWC_FIRMWARE_SUPPRESSION_STATE) == 16);

typedef struct _WWC_FILTER_CONTEXT {
    WWC_CONTEXT_HEADER Header;
    IO_REMOVE_LOCK RemoveLock;
    PDEVICE_OBJECT NextDevice;
    PDEVICE_OBJECT PhysicalDeviceObject;
    KSPIN_LOCK StateLock;
    BOOLEAN IsTarget;
    BOOLEAN Removed;
    ULONG TargetSlot;
    BOOLEAN IsHidUpperFilter;
} WWC_FILTER_CONTEXT, *PWWC_FILTER_CONTEXT;

typedef struct _WWC_INPUT_RING {
    KSPIN_LOCK Lock;
    WWC_INPUT_REPORT Reports[WWC_INPUT_RING_CAPACITY];
    ULONG ReadPosition;
    ULONG WritePosition;
    ULONG Count;
    ULONG Sequence;
} WWC_INPUT_RING, *PWWC_INPUT_RING;

typedef struct _WWC_HID_OBSERVATION_RING {
    KSPIN_LOCK Lock;
    WWC_HID_OBSERVATION Observations[WWC_HID_OBSERVATION_BATCH_CAPACITY];
    ULONG ReadPosition;
    ULONG WritePosition;
    ULONG Count;
    ULONG Sequence;
} WWC_HID_OBSERVATION_RING, *PWWC_HID_OBSERVATION_RING;

typedef struct _WWC_HID_IOCTL_TRACE_RING {
    KSPIN_LOCK Lock;
    WWC_HID_IOCTL_TRACE_ENTRY Entries[WWC_HID_IOCTL_TRACE_CAPACITY];
    ULONG ReadPosition;
    ULONG WritePosition;
    ULONG Count;
    ULONG Sequence;
} WWC_HID_IOCTL_TRACE_RING, *PWWC_HID_IOCTL_TRACE_RING;

typedef struct _WWC_CONTROL_CONTEXT {
    WWC_CONTEXT_HEADER Header;
    IO_REMOVE_LOCK RemoveLock;
    PDEVICE_OBJECT TargetDevice[WWC_TARGET_SLOT_COUNT];
    PWWC_FILTER_CONTEXT TargetContext[WWC_TARGET_SLOT_COUNT];
    PDEVICE_OBJECT HidFilterDevice[WWC_TARGET_SLOT_COUNT];
    KSPIN_LOCK StateLock;
    KSEMAPHORE IoGate;
    LARGE_INTEGER LastIoCompleted;
    WWC_LAST_URB_STATUS LastUrbStatus;
    WWC_INPUT_RING InputRing;
    WWC_INPUT_CAPTURE_STATS InputStats;
    WWC_HID_OBSERVATION_RING HidRing;
    WWC_HID_OBSERVATION_STATS HidStats;
    WWC_HID_IOCTL_TRACE_RING HidIoctlTrace;
    LONG SuppressionEnabled;
    LONG SuppressionMask;
    volatile LONG64 SuppressionLastHeartbeat;
    volatile LONG64 SuppressionDeadline;
    LONG ControlHandleCount;
    KTIMER SuppressionTimer;
    KDPC SuppressionDpc;
    LONG FirmwareEnabled;
    LONG FirmwareVendorMask;
    volatile LONG64 FirmwareDeadline;
    ULONG FirmwarePrevBitmap;
    ULONG FirmwareSuppressedReports;
    UCHAR FirmwarePrevKeyboard[WWC_FIRMWARE_MAX_KEYBOARD_REPORT];
    ULONG FirmwarePrevKeyboardLength;
    UCHAR FirmwareKeySuppressed[WWC_FIRMWARE_KEYBOARD_KEYS];
    UCHAR FirmwareModSuppressed[WWC_FIRMWARE_KEYBOARD_MODS];
} WWC_CONTROL_CONTEXT, *PWWC_CONTROL_CONTEXT;

typedef struct _WWC_URB_CONTEXT {
    KEVENT CompletionEvent;
    NTSTATUS CallStatus;
    NTSTATUS CompletionStatus;
    USBD_STATUS UrbStatus;
    LONG CompletionObserved;
    PURB Urb;
} WWC_URB_CONTEXT, *PWWC_URB_CONTEXT;

static PDEVICE_OBJECT g_ControlDevice = NULL;
static KSPIN_LOCK g_ControlStateLock;

static PDEVICE_OBJECT WwcReferenceControlDevice(VOID)
{
    PDEVICE_OBJECT controlDevice;
    KIRQL irql;

    KeAcquireSpinLock(&g_ControlStateLock, &irql);
    controlDevice = g_ControlDevice;
    if (controlDevice != NULL) {
        ObReferenceObject(controlDevice);
    }
    KeReleaseSpinLock(&g_ControlStateLock, irql);
    return controlDevice;
}

static VOID WwcDereferenceControlDevice(PDEVICE_OBJECT ControlDevice)
{
    if (ControlDevice != NULL) {
        ObDereferenceObject(ControlDevice);
    }
}

static VOID WwcDisableSuppression(PWWC_CONTROL_CONTEXT ControlContext)
{
    InterlockedExchange(&ControlContext->SuppressionMask, 0);
    InterlockedExchange(&ControlContext->SuppressionEnabled, 0);
    InterlockedExchange64(&ControlContext->SuppressionDeadline, 0);
}

static VOID WwcDisableFirmwareSuppression(
    PWWC_CONTROL_CONTEXT ControlContext);

static VOID WwcDisableSuppressionGlobal(VOID)
{
    PDEVICE_OBJECT controlDevice = WwcReferenceControlDevice();

    if (controlDevice != NULL) {
        WwcDisableSuppression(
            (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension);
        WwcDisableFirmwareSuppression(
            (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension);
        WwcDereferenceControlDevice(controlDevice);
    }
}

static LONG WwcSuppressionEffectiveMask(PWWC_CONTROL_CONTEXT ControlContext)
{
    LONG mask;

    if (InterlockedCompareExchange(
            &ControlContext->SuppressionEnabled, 0, 0) == 0) {
        return 0;
    }
    if (InterlockedCompareExchange64(
            &ControlContext->SuppressionDeadline, 0, 0) == 0) {
        return 0;
    }
    if ((LONG64)KeQueryInterruptTime()
        >= InterlockedCompareExchange64(
            &ControlContext->SuppressionDeadline, 0, 0)) {
        WwcDisableSuppression(ControlContext);
        return 0;
    }
    mask = InterlockedCompareExchange(
        &ControlContext->SuppressionMask, 0, 0);
    if (!wwc_vendor_suppression_mask_is_valid((ULONG)mask)) {
        return 0;
    }
    return mask;
}

static KDEFERRED_ROUTINE WwcSuppressionDpcRoutine;

static VOID WwcSuppressionDpcRoutine(
    PKDPC Dpc,
    PVOID DeferredContext,
    PVOID SystemArgument1,
    PVOID SystemArgument2)
{
    PDEVICE_OBJECT controlDevice;

    UNREFERENCED_PARAMETER(Dpc);
    UNREFERENCED_PARAMETER(DeferredContext);
    UNREFERENCED_PARAMETER(SystemArgument1);
    UNREFERENCED_PARAMETER(SystemArgument2);

    controlDevice = WwcReferenceControlDevice();
    if (controlDevice != NULL) {
        PWWC_CONTROL_CONTEXT controlContext =
            (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension;

        if (InterlockedCompareExchange(
                &controlContext->SuppressionEnabled, 0, 0) != 0) {
            LONG64 deadline = InterlockedCompareExchange64(
                &controlContext->SuppressionDeadline, 0, 0);

            if (deadline == 0
                || (LONG64)KeQueryInterruptTime() >= deadline) {
                WwcDisableSuppression(controlContext);
            }
        }
        if (InterlockedCompareExchange(
                &controlContext->FirmwareEnabled, 0, 0) != 0) {
            LONG64 deadline = InterlockedCompareExchange64(
                &controlContext->FirmwareDeadline, 0, 0);

            if (deadline != 0
                && (LONG64)KeQueryInterruptTime() >= deadline) {
                InterlockedExchange64(&controlContext->FirmwareDeadline, 0);
            }
        }
        WwcDereferenceControlDevice(controlDevice);
    }
}

static VOID WwcDisableFirmwareSuppression(
    PWWC_CONTROL_CONTEXT ControlContext)
{
    KIRQL irql;

    InterlockedExchange64(&ControlContext->FirmwareDeadline, 0);
    InterlockedExchange(&ControlContext->FirmwareEnabled, 0);
    InterlockedExchange(&ControlContext->FirmwareVendorMask, 0);
    KeAcquireSpinLock(&ControlContext->StateLock, &irql);
    ControlContext->FirmwarePrevBitmap = 0;
    ControlContext->FirmwarePrevKeyboardLength = 0;
    RtlZeroMemory(
        ControlContext->FirmwarePrevKeyboard,
        sizeof(ControlContext->FirmwarePrevKeyboard));
    RtlZeroMemory(
        ControlContext->FirmwareKeySuppressed,
        sizeof(ControlContext->FirmwareKeySuppressed));
    RtlZeroMemory(
        ControlContext->FirmwareModSuppressed,
        sizeof(ControlContext->FirmwareModSuppressed));
    KeReleaseSpinLock(&ControlContext->StateLock, irql);
}

static BOOLEAN WwcFirmwareSuppressionActive(
    PWWC_CONTROL_CONTEXT ControlContext)
{
    LONG64 deadline;

    if (InterlockedCompareExchange(
            &ControlContext->FirmwareEnabled, 0, 0) == 0) {
        return FALSE;
    }
    deadline = InterlockedCompareExchange64(
        &ControlContext->FirmwareDeadline, 0, 0);
    if (deadline == 0) {
        return FALSE;
    }
    if ((LONG64)KeQueryInterruptTime() >= deadline) {
        InterlockedExchange64(&ControlContext->FirmwareDeadline, 0);
        return FALSE;
    }
    return TRUE;
}

static VOID WwcFirmwareVendorBitmap(
    PWWC_CONTROL_CONTEXT ControlContext,
    ULONG Bitmap)
{
    LONG mask;
    LONG64 now;
    ULONG watched;
    ULONG previousWatched;
    KIRQL irql;

    if (InterlockedCompareExchange(
            &ControlContext->FirmwareEnabled, 0, 0) == 0) {
        return;
    }
    mask = InterlockedCompareExchange(
        &ControlContext->FirmwareVendorMask, 0, 0);
    if (!wwc_vendor_suppression_mask_is_valid((ULONG)mask)) {
        return;
    }

    KeAcquireSpinLock(&ControlContext->StateLock, &irql);
    watched = Bitmap & (ULONG)mask;
    previousWatched = ControlContext->FirmwarePrevBitmap & (ULONG)mask;
    ControlContext->FirmwarePrevBitmap = Bitmap;
    KeReleaseSpinLock(&ControlContext->StateLock, irql);

    now = (LONG64)KeQueryInterruptTime();
    if (watched != 0) {
        InterlockedExchange64(
            &ControlContext->FirmwareDeadline,
            now + WWC_FIRMWARE_SUPPRESSION_TIMEOUT_100NS);
    }
    else if (previousWatched != 0) {
        InterlockedExchange64(
            &ControlContext->FirmwareDeadline,
            now + WWC_FIRMWARE_RELEASE_GRACE_100NS);
    }
}

static BOOLEAN WwcFirmwareTransformKeyboard(
    PWWC_CONTROL_CONTEXT ControlContext,
    const UCHAR *Report,
    ULONG Length,
    UCHAR *Suppressed)
{
    BOOLEAN changed;
    KIRQL irql;

    KeAcquireSpinLock(&ControlContext->StateLock, &irql);
    changed = wwc_firmware_transform_keyboard(
        ControlContext->FirmwarePrevKeyboard,
        ControlContext->FirmwarePrevKeyboardLength,
        Report,
        Length,
        WwcFirmwareSuppressionActive(ControlContext) ? 1 : 0,
        ControlContext->FirmwareKeySuppressed,
        ControlContext->FirmwareModSuppressed,
        Suppressed) != 0;
    if (Length <= WWC_FIRMWARE_MAX_KEYBOARD_REPORT) {
        RtlCopyMemory(ControlContext->FirmwarePrevKeyboard, Report, Length);
        ControlContext->FirmwarePrevKeyboardLength = Length;
    }
    if (changed) {
        ++ControlContext->FirmwareSuppressedReports;
    }
    KeReleaseSpinLock(&ControlContext->StateLock, irql);
    return changed;
}

static NTSTATUS WwcDispatch(PDEVICE_OBJECT DeviceObject, PIRP Irp);
static BOOLEAN WwcHidIsReadReport(PIO_STACK_LOCATION Stack);

static VOID WwcPushInputReport(
    PWWC_CONTROL_CONTEXT ControlContext,
    ULONG Interface,
    const UCHAR *Data,
    ULONG Length,
    ULONG Status)
{
    KIRQL irql;
    PWWC_INPUT_RING ring;
    WWC_INPUT_REPORT *report;

    if (ControlContext == NULL || Length == 0) {
        return;
    }
    if (Length > WWC_INPUT_MAX_REPORT_LENGTH) {
        Length = WWC_INPUT_MAX_REPORT_LENGTH;
    }

    ring = &ControlContext->InputRing;
    KeAcquireSpinLock(&ring->Lock, &irql);
    report = &ring->Reports[ring->WritePosition];
    RtlZeroMemory(report, sizeof(*report));
    report->Interface = Interface;
    report->Sequence = ++ring->Sequence;
    report->Length = Length;
    report->Status = Status;
    RtlCopyMemory(report->Data, Data, Length);
    ring->WritePosition =
        (ring->WritePosition + 1) % WWC_INPUT_RING_CAPACITY;
    if (ring->Count < WWC_INPUT_RING_CAPACITY) {
        ++ring->Count;
    }
    else {
        ring->ReadPosition =
            (ring->ReadPosition + 1) % WWC_INPUT_RING_CAPACITY;
    }
    KeReleaseSpinLock(&ring->Lock, irql);
}

static VOID WwcPushHidObservation(
    PWWC_CONTROL_CONTEXT ControlContext,
    ULONG Target,
    ULONG MajorFunction,
    ULONG SourceStage,
    const UCHAR *Data,
    ULONG Length,
    ULONG Status)
{
    KIRQL irql;
    PWWC_HID_OBSERVATION_RING ring;
    WWC_HID_OBSERVATION *observation;

    if (ControlContext == NULL) {
        return;
    }
    if (Length > WWC_HID_MAX_REPORT_LENGTH) {
        Length = WWC_HID_MAX_REPORT_LENGTH;
    }
    ring = &ControlContext->HidRing;
    KeAcquireSpinLock(&ring->Lock, &irql);
    ++ControlContext->HidStats.HidRingPushes;
    observation = &ring->Observations[ring->WritePosition];
    RtlZeroMemory(observation, sizeof(*observation));
    observation->Target = Target;
    observation->Sequence = ++ring->Sequence;
    observation->Length = Length;
    observation->Status = Status;
    observation->MajorFunction = MajorFunction;
    observation->SourceStage = SourceStage;
    if (Data != NULL && Length > 0) {
        RtlCopyMemory(observation->Data, Data, Length);
    }
    ring->WritePosition =
        (ring->WritePosition + 1) % WWC_HID_OBSERVATION_BATCH_CAPACITY;
    if (ring->Count < WWC_HID_OBSERVATION_BATCH_CAPACITY) {
        ++ring->Count;
    }
    else {
        ring->ReadPosition =
            (ring->ReadPosition + 1) % WWC_HID_OBSERVATION_BATCH_CAPACITY;
    }
    KeReleaseSpinLock(&ring->Lock, irql);
}

static VOID WwcCountHidObservation(
    PWWC_CONTROL_CONTEXT ControlContext,
    ULONG Target,
    ULONG Kind)
{
    KIRQL irql;

    if (ControlContext == NULL || Target < WWC_HID_TARGET_MI_00
        || Target > WWC_HID_TARGET_MI_02) {
        return;
    }
    KeAcquireSpinLock(&ControlContext->StateLock, &irql);
    if (Target == WWC_HID_TARGET_MI_00) {
        switch (Kind) {
        case 1: ++ControlContext->HidStats.Mi00Reads; break;
        case 2: ++ControlContext->HidStats.Mi00Captured; break;
        case 3: ++ControlContext->HidStats.Mi00FailedCompletions; break;
        case 4: ++ControlContext->HidStats.Mi00InternalIoctls; break;
        case 5: ++ControlContext->HidStats.Mi00OtherIrps; break;
        default: break;
        }
    }
    else if (Target == WWC_HID_TARGET_MI_01) {
        switch (Kind) {
        case 1: ++ControlContext->HidStats.Mi01Reads; break;
        case 2: ++ControlContext->HidStats.Mi01Captured; break;
        case 3: ++ControlContext->HidStats.Mi01FailedCompletions; break;
        case 4: ++ControlContext->HidStats.Mi01InternalIoctls; break;
        case 5: ++ControlContext->HidStats.Mi01OtherIrps; break;
        default: break;
        }
    }
    else {
        switch (Kind) {
        case 1: ++ControlContext->HidStats.Mi02Reads; break;
        case 2: ++ControlContext->HidStats.Mi02Captured; break;
        case 3: ++ControlContext->HidStats.Mi02FailedCompletions; break;
        case 4: ++ControlContext->HidStats.Mi02InternalIoctls; break;
        case 5: ++ControlContext->HidStats.Mi02OtherIrps; break;
        default: break;
        }
    }
    KeReleaseSpinLock(&ControlContext->StateLock, irql);
}

static VOID WwcSetHidFilter(PDEVICE_OBJECT FilterDevice, ULONG TargetSlot)
{
    PDEVICE_OBJECT controlDevice = WwcReferenceControlDevice();

    if (controlDevice == NULL || TargetSlot >= WWC_TARGET_SLOT_COUNT) {
        WwcDereferenceControlDevice(controlDevice);
        return;
    }
    {
        PWWC_CONTROL_CONTEXT controlContext =
            (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension;
        KIRQL irql;

        KeAcquireSpinLock(&controlContext->StateLock, &irql);
        controlContext->HidFilterDevice[TargetSlot] = FilterDevice;
        if (TargetSlot == WWC_TARGET_SLOT_MI_00) {
            controlContext->HidStats.BoundMi00 = 1U;
        }
        else if (TargetSlot == WWC_TARGET_SLOT_MI_01) {
            controlContext->HidStats.BoundMi01 = 1U;
        }
        else if (TargetSlot == WWC_TARGET_SLOT_MI_02) {
            controlContext->HidStats.BoundMi02 = 1U;
        }
        KeReleaseSpinLock(&controlContext->StateLock, irql);
    }
    WwcDereferenceControlDevice(controlDevice);
}

static BOOLEAN WwcClearHidFilter(PDEVICE_OBJECT FilterDevice, ULONG TargetSlot)
{
    PDEVICE_OBJECT controlDevice = WwcReferenceControlDevice();
    BOOLEAN cleared = FALSE;

    if (controlDevice == NULL || TargetSlot >= WWC_TARGET_SLOT_COUNT) {
        WwcDereferenceControlDevice(controlDevice);
        return FALSE;
    }
    {
        PWWC_CONTROL_CONTEXT controlContext =
            (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension;
        KIRQL irql;

        KeAcquireSpinLock(&controlContext->StateLock, &irql);
        if (controlContext->HidFilterDevice[TargetSlot] == FilterDevice) {
            controlContext->HidFilterDevice[TargetSlot] = NULL;
            cleared = TRUE;
            if (TargetSlot == WWC_TARGET_SLOT_MI_00) {
                controlContext->HidStats.BoundMi00 = 0U;
            }
            else if (TargetSlot == WWC_TARGET_SLOT_MI_01) {
                controlContext->HidStats.BoundMi01 = 0U;
            }
            else if (TargetSlot == WWC_TARGET_SLOT_MI_02) {
                controlContext->HidStats.BoundMi02 = 0U;
            }
        }
        KeReleaseSpinLock(&controlContext->StateLock, irql);
    }
    WwcDereferenceControlDevice(controlDevice);
    if (cleared
        && (TargetSlot == WWC_TARGET_SLOT_MI_02
            || TargetSlot == WWC_TARGET_SLOT_VKBD)) {
        WwcDisableSuppressionGlobal();
    }
    return cleared;
}

static BOOLEAN WwcHidFilterPresent(
    PWWC_CONTROL_CONTEXT ControlContext,
    ULONG TargetSlot)
{
    KIRQL irql;
    BOOLEAN present;

    KeAcquireSpinLock(&ControlContext->StateLock, &irql);
    present = TargetSlot < WWC_TARGET_SLOT_COUNT
        && ControlContext->HidFilterDevice[TargetSlot] != NULL;
    KeReleaseSpinLock(&ControlContext->StateLock, irql);
    return present;
}

static VOID WwcPushHidIoctlTrace(
    PWWC_CONTROL_CONTEXT ControlContext,
    ULONG Target,
    PIO_STACK_LOCATION Stack,
    BOOLEAN AtCompletion,
    PIRP Irp)
{
    KIRQL irql;
    PWWC_HID_IOCTL_TRACE_RING ring;
    WWC_HID_IOCTL_TRACE_ENTRY *entry;

    if (ControlContext == NULL) {
        return;
    }
    ring = &ControlContext->HidIoctlTrace;
    KeAcquireSpinLock(&ring->Lock, &irql);
    entry = &ring->Entries[ring->WritePosition];
    RtlZeroMemory(entry, sizeof(*entry));
    entry->Target = Target;
    entry->Sequence = ++ring->Sequence;
    entry->MajorFunction = Stack->MajorFunction;
    entry->IoControlCode = Stack->Parameters.DeviceIoControl.IoControlCode;
    entry->InputBufferLength =
        Stack->Parameters.DeviceIoControl.InputBufferLength;
    entry->OutputBufferLength =
        Stack->Parameters.DeviceIoControl.OutputBufferLength;
    if (AtCompletion) {
        entry->Status = (ULONG)Irp->IoStatus.Status;
        entry->Information = (ULONG)Irp->IoStatus.Information;
    }
    else {
        entry->Status = 0xFFFFFFFFUL;
        entry->Information = 0xFFFFFFFFUL;
    }
    ring->WritePosition =
        (ring->WritePosition + 1) % WWC_HID_IOCTL_TRACE_CAPACITY;
    if (ring->Count < WWC_HID_IOCTL_TRACE_CAPACITY) {
        ++ring->Count;
    }
    else {
        ring->ReadPosition =
            (ring->ReadPosition + 1) % WWC_HID_IOCTL_TRACE_CAPACITY;
    }
    KeReleaseSpinLock(&ring->Lock, irql);
}

static VOID WwcRecordInputObservation(
    PWWC_CONTROL_CONTEXT ControlContext,
    ULONG Interface,
    ULONG kind,
    ULONG urbFunction,
    ULONG extra)
{
    KIRQL irql;

    if (ControlContext == NULL) {
        return;
    }
    KeAcquireSpinLock(&ControlContext->StateLock, &irql);
    if (Interface == WWC_INPUT_INTERFACE_MI_01) {
        if (kind == 1) {
            ++ControlContext->InputStats.Mi01InternalIoctls;
        }
        else if (kind == 2) {
            ++ControlContext->InputStats.Mi01UrbTransfers;
        }
        else if (kind == 3) {
            ++ControlContext->InputStats.Mi01CapturedReports;
        }
        else if (kind == 4) {
            ++ControlContext->InputStats.Mi01CompletionErrors;
        }
        else {
            ++ControlContext->InputStats.Mi01OtherUrbFunctions;
        }
        if (kind == 6) {
            ControlContext->InputStats.Mi01LastInternalIoctl = extra;
        }
        else if (kind == 7) {
            ControlContext->InputStats.Mi01LastReadLength = extra;
        }
    }
    else if (Interface == WWC_INPUT_INTERFACE_MI_02) {
        if (kind == 1) {
            ++ControlContext->InputStats.Mi02InternalIoctls;
        }
        else if (kind == 2) {
            ++ControlContext->InputStats.Mi02UrbTransfers;
        }
        else if (kind == 3) {
            ++ControlContext->InputStats.Mi02CapturedReports;
        }
        else if (kind == 4) {
            ++ControlContext->InputStats.Mi02CompletionErrors;
        }
        else {
            ++ControlContext->InputStats.Mi02OtherUrbFunctions;
        }
        if (kind == 6) {
            ControlContext->InputStats.Mi02LastInternalIoctl = extra;
        }
        else if (kind == 7) {
            ControlContext->InputStats.Mi02LastReadLength = extra;
        }
    }
    if (urbFunction < 16) {
        if (Interface == WWC_INPUT_INTERFACE_MI_01) {
            ++ControlContext->InputStats.Mi01UrbFunctionHistogram[urbFunction];
        }
        else if (Interface == WWC_INPUT_INTERFACE_MI_02) {
            ++ControlContext->InputStats.Mi02UrbFunctionHistogram[urbFunction];
        }
    }
    KeReleaseSpinLock(&ControlContext->StateLock, irql);
}

static VOID WwcRecordIrpArrival(
    PWWC_CONTROL_CONTEXT ControlContext,
    ULONG Interface,
    PIO_STACK_LOCATION Stack)
{
    KIRQL irql;
    ULONG major = Stack->MajorFunction;

    if (ControlContext == NULL) {
        return;
    }
    KeAcquireSpinLock(&ControlContext->StateLock, &irql);
    if (Interface == WWC_INPUT_INTERFACE_MI_01) {
        if (major < 32) {
            ++ControlContext->InputStats.Mi01MajorFunctionCounts[major];
        }
        if (major == IRP_MJ_INTERNAL_DEVICE_CONTROL) {
            ControlContext->InputStats.Mi01LastInternalIoctl =
                Stack->Parameters.DeviceIoControl.IoControlCode;
            ControlContext->InputStats.Mi01LastReadLength =
                Stack->Parameters.DeviceIoControl.OutputBufferLength;
        }
    }
    else if (Interface == WWC_INPUT_INTERFACE_MI_02) {
        if (major < 32) {
            ++ControlContext->InputStats.Mi02MajorFunctionCounts[major];
        }
        if (major == IRP_MJ_INTERNAL_DEVICE_CONTROL) {
            ControlContext->InputStats.Mi02LastInternalIoctl =
                Stack->Parameters.DeviceIoControl.IoControlCode;
            ControlContext->InputStats.Mi02LastReadLength =
                Stack->Parameters.DeviceIoControl.OutputBufferLength;
        }
    }
    KeReleaseSpinLock(&ControlContext->StateLock, irql);
}

static NTSTATUS WwcInputCaptureCompletion(
    PDEVICE_OBJECT DeviceObject,
    PIRP Irp,
    PVOID Context)
{
    PWWC_FILTER_CONTEXT filterContext = (PWWC_FILTER_CONTEXT)Context;
    PIO_STACK_LOCATION stack;
    PURB urb;
    PDEVICE_OBJECT controlDevice;

    UNREFERENCED_PARAMETER(DeviceObject);

    stack = IoGetCurrentIrpStackLocation(Irp);
    controlDevice = WwcReferenceControlDevice();
    if (controlDevice == NULL) {
        IoReleaseRemoveLock(&filterContext->RemoveLock, Irp);
        if (Irp->PendingReturned) {
            IoMarkIrpPending(Irp);
        }
        return STATUS_CONTINUE_COMPLETION;
    }
    if (stack->MajorFunction == IRP_MJ_INTERNAL_DEVICE_CONTROL
        && stack->Parameters.DeviceIoControl.IoControlCode
            == IOCTL_INTERNAL_USB_SUBMIT_URB) {
        urb = (PURB)stack->Parameters.Others.Argument1;
        if (urb != NULL
            && urb->UrbHeader.Function
                == URB_FUNCTION_BULK_OR_INTERRUPT_TRANSFER) {
            WwcRecordInputObservation(
                (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension,
                filterContext->TargetSlot == WWC_TARGET_SLOT_MI_01
                    ? WWC_INPUT_INTERFACE_MI_01
                    : WWC_INPUT_INTERFACE_MI_02,
                2,
                urb->UrbHeader.Function,
                0);
            if (NT_SUCCESS(Irp->IoStatus.Status)
                && urb->UrbHeader.Status == USBD_STATUS_SUCCESS
                && urb->UrbBulkOrInterruptTransfer.TransferBufferLength > 0
                && urb->UrbBulkOrInterruptTransfer.TransferBuffer != NULL) {
                WwcPushInputReport(
                    (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension,
                    filterContext->TargetSlot == WWC_TARGET_SLOT_MI_01
                        ? WWC_INPUT_INTERFACE_MI_01
                        : WWC_INPUT_INTERFACE_MI_02,
                    (const UCHAR *)
                        urb->UrbBulkOrInterruptTransfer.TransferBuffer,
                    urb->UrbBulkOrInterruptTransfer.TransferBufferLength,
                    urb->UrbHeader.Status);
                WwcRecordInputObservation(
                    (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension,
                    filterContext->TargetSlot == WWC_TARGET_SLOT_MI_01
                        ? WWC_INPUT_INTERFACE_MI_01
                        : WWC_INPUT_INTERFACE_MI_02,
                    3,
                    urb->UrbHeader.Function,
                    0);
                if (filterContext->TargetSlot == WWC_TARGET_SLOT_MI_02
                    && urb->UrbBulkOrInterruptTransfer.TransferBufferLength
                        >= 2) {
                    WwcFirmwareVendorBitmap(
                        (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension,
                        ((const UCHAR *)urb->UrbBulkOrInterruptTransfer
                            .TransferBuffer)[1]);
                }
            }
            else if (!NT_SUCCESS(Irp->IoStatus.Status)
                || urb->UrbHeader.Status != USBD_STATUS_SUCCESS) {
                WwcRecordInputObservation(
                    (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension,
                    filterContext->TargetSlot == WWC_TARGET_SLOT_MI_01
                        ? WWC_INPUT_INTERFACE_MI_01
                        : WWC_INPUT_INTERFACE_MI_02,
                    4,
                    urb->UrbHeader.Function,
                    0);
            }
        }
        else if (urb != NULL) {
            WwcRecordInputObservation(
                (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension,
                filterContext->TargetSlot == WWC_TARGET_SLOT_MI_01
                    ? WWC_INPUT_INTERFACE_MI_01
                    : WWC_INPUT_INTERFACE_MI_02,
                5,
                urb->UrbHeader.Function,
                0);
        }
    }
    else {
        WwcRecordInputObservation(
            (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension,
            filterContext->TargetSlot == WWC_TARGET_SLOT_MI_01
                ? WWC_INPUT_INTERFACE_MI_01
                : WWC_INPUT_INTERFACE_MI_02,
            1,
            0,
            stack->Parameters.DeviceIoControl.IoControlCode);
    }
    WwcDereferenceControlDevice(controlDevice);

    IoReleaseRemoveLock(&filterContext->RemoveLock, Irp);
    if (Irp->PendingReturned) {
        IoMarkIrpPending(Irp);
    }
    return STATUS_CONTINUE_COMPLETION;
}

static NTSTATUS WwcForwardCompletion(
    PDEVICE_OBJECT DeviceObject,
    PIRP Irp,
    PVOID Context)
{
    PWWC_FILTER_CONTEXT context = (PWWC_FILTER_CONTEXT)Context;

    UNREFERENCED_PARAMETER(DeviceObject);

    IoReleaseRemoveLock(&context->RemoveLock, Irp);
    if (Irp->PendingReturned) {
        IoMarkIrpPending(Irp);
    }
    return STATUS_CONTINUE_COMPLETION;
}

static NTSTATUS WwcForwardIrp(PDEVICE_OBJECT DeviceObject, PIRP Irp)
{
    PWWC_FILTER_CONTEXT context =
        (PWWC_FILTER_CONTEXT)DeviceObject->DeviceExtension;
    PIO_STACK_LOCATION stack = IoGetCurrentIrpStackLocation(Irp);
    BOOLEAN captureInput = FALSE;
    PURB submittedUrb = NULL;
    NTSTATUS status;

    status = IoAcquireRemoveLock(&context->RemoveLock, Irp);
    if (!NT_SUCCESS(status)) {
        Irp->IoStatus.Status = status;
        Irp->IoStatus.Information = 0;
        IoCompleteRequest(Irp, IO_NO_INCREMENT);
        return status;
    }
    if (context->NextDevice == NULL) {
        Irp->IoStatus.Status = STATUS_INVALID_DEVICE_REQUEST;
        Irp->IoStatus.Information = 0;
        IoReleaseRemoveLock(&context->RemoveLock, Irp);
        IoCompleteRequest(Irp, IO_NO_INCREMENT);
        return STATUS_INVALID_DEVICE_REQUEST;
    }

    if (context->TargetSlot == WWC_TARGET_SLOT_MI_01
        || context->TargetSlot == WWC_TARGET_SLOT_MI_02) {
        PDEVICE_OBJECT controlDevice = WwcReferenceControlDevice();

        if (controlDevice != NULL) {
            WwcRecordIrpArrival(
                (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension,
                context->TargetSlot == WWC_TARGET_SLOT_MI_01
                    ? WWC_INPUT_INTERFACE_MI_01
                    : WWC_INPUT_INTERFACE_MI_02,
                stack);
            WwcDereferenceControlDevice(controlDevice);
        }
    }

    captureInput =
        (context->TargetSlot == WWC_TARGET_SLOT_MI_01
            || context->TargetSlot == WWC_TARGET_SLOT_MI_02)
        && stack->MajorFunction == IRP_MJ_INTERNAL_DEVICE_CONTROL
        && stack->Parameters.DeviceIoControl.IoControlCode
            == IOCTL_INTERNAL_USB_SUBMIT_URB;
    if (captureInput) {
        submittedUrb = (PURB)stack->Parameters.Others.Argument1;
        if (submittedUrb != NULL) {
            PDEVICE_OBJECT controlDevice = WwcReferenceControlDevice();

            if (controlDevice != NULL) {
                WwcRecordInputObservation(
                    (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension,
                    context->TargetSlot == WWC_TARGET_SLOT_MI_01
                        ? WWC_INPUT_INTERFACE_MI_01
                        : WWC_INPUT_INTERFACE_MI_02,
                    submittedUrb->UrbHeader.Function
                            == URB_FUNCTION_BULK_OR_INTERRUPT_TRANSFER
                        ? 2
                        : 5,
                    submittedUrb->UrbHeader.Function,
                    0);
                WwcDereferenceControlDevice(controlDevice);
            }
        }
    }

    IoCopyCurrentIrpStackLocationToNext(Irp);
    if (captureInput) {
        IoSetCompletionRoutine(
            Irp,
            WwcInputCaptureCompletion,
            context,
            TRUE,
            TRUE,
            TRUE);
    }
    else {
        IoSetCompletionRoutine(
            Irp,
            WwcForwardCompletion,
            context,
            TRUE,
            TRUE,
            TRUE);
    }
    return IoCallDriver(context->NextDevice, Irp);
}

static ULONG WwcHidTargetForSlot(ULONG TargetSlot)
{
    return TargetSlot == WWC_TARGET_SLOT_MI_00
        ? WWC_HID_TARGET_MI_00
        : TargetSlot == WWC_TARGET_SLOT_MI_01
            ? WWC_HID_TARGET_MI_01
            : TargetSlot == WWC_TARGET_SLOT_MI_02
                ? WWC_HID_TARGET_MI_02
                : WWC_HID_TARGET_VKBD;
}

static NTSTATUS WwcHidReadCompletion(
    PDEVICE_OBJECT DeviceObject,
    PIRP Irp,
    PVOID Context)
{
    PWWC_FILTER_CONTEXT filterContext = (PWWC_FILTER_CONTEXT)Context;
    PDEVICE_OBJECT controlDevice = WwcReferenceControlDevice();
    ULONG target = WwcHidTargetForSlot(filterContext->TargetSlot);
    PIO_STACK_LOCATION stack = IoGetCurrentIrpStackLocation(Irp);
    ULONG length = NT_SUCCESS(Irp->IoStatus.Status)
        ? (ULONG)Irp->IoStatus.Information
        : 0;
    BOOLEAN traceIoctl =
        stack->MajorFunction == IRP_MJ_DEVICE_CONTROL
        || stack->MajorFunction == IRP_MJ_INTERNAL_DEVICE_CONTROL;

    ULONG flags = DeviceObject->Flags;

    if (controlDevice != NULL) {
        WwcPushHidObservation(
            (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension,
            target,
            stack->MajorFunction,
            8,
            NULL,
            0,
            (ULONG)Irp->IoStatus.Status);
    }

    if (controlDevice != NULL) {
        PWWC_CONTROL_CONTEXT controlContext =
            (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension;
        const UCHAR *data = NULL;
        UCHAR snapshot[WWC_HID_MAX_REPORT_LENGTH];
        BOOLEAN snapshotValid = FALSE;

        if (length > WWC_HID_MAX_REPORT_LENGTH) {
            length = WWC_HID_MAX_REPORT_LENGTH;
        }
        if (NT_SUCCESS(Irp->IoStatus.Status)
            && length > 0
            && Irp->UserBuffer != NULL
            && Irp->RequestorMode == KernelMode
            && KeGetCurrentIrql() <= APC_LEVEL) {
            __try {
                RtlCopyMemory(snapshot, Irp->UserBuffer, length);
                snapshotValid = TRUE;
            }
            __except (EXCEPTION_EXECUTE_HANDLER) {
                snapshotValid = FALSE;
            }
        }
        if (NT_SUCCESS(Irp->IoStatus.Status)
            && length > 0
            && !snapshotValid
            && Irp->UserBuffer != NULL
            && Irp->RequestorMode == UserMode
            && KeGetCurrentIrql() == PASSIVE_LEVEL) {
            __try {
                ProbeForRead(Irp->UserBuffer, length, sizeof(UCHAR));
                RtlCopyMemory(snapshot, Irp->UserBuffer, length);
                snapshotValid = TRUE;
            }
            __except (EXCEPTION_EXECUTE_HANDLER) {
                snapshotValid = FALSE;
            }
        }
        if (Irp->MdlAddress != NULL
            && KeGetCurrentIrql() <= DISPATCH_LEVEL) {
            PVOID mapped = MmGetSystemAddressForMdlSafe(
                Irp->MdlAddress,
                NormalPagePriority | MdlMappingNoExecute);

            if (mapped != NULL) {
                ULONG available = MmGetMdlByteCount(Irp->MdlAddress);

                if (length > available) {
                    length = available;
                }
                data = (const UCHAR *)mapped;
            }
        }
        else if (Irp->AssociatedIrp.SystemBuffer != NULL) {
            ULONG available = stack->MajorFunction == IRP_MJ_READ
                ? stack->Parameters.Read.Length
                : stack->Parameters.DeviceIoControl.OutputBufferLength;

            if (length > available) {
                length = available;
            }
            data = (const UCHAR *)Irp->AssociatedIrp.SystemBuffer;
        }
        if (data == NULL && snapshotValid) {
            data = snapshot;
        }
        if (data == NULL) {
            length = 0;
        }
        {
            ULONG diagnostic = (ULONG)Irp->IoStatus.Status;

            if (Irp->MdlAddress != NULL) {
                diagnostic |= 0x40000000U;
            }
            if (Irp->AssociatedIrp.SystemBuffer != NULL) {
                diagnostic |= 0x20000000U;
            }
            if (Irp->UserBuffer != NULL) {
                diagnostic |= 0x10000000U;
            }
            if ((flags & DO_BUFFERED_IO) != 0) {
                diagnostic |= 0x04000000U;
            }
            if ((flags & DO_DIRECT_IO) != 0) {
                diagnostic |= 0x08000000U;
            }
            diagnostic |= (ULONG)(Irp->RequestorMode & 1) << 27;
            WwcPushHidObservation(
                controlContext,
                target,
                stack->MajorFunction,
                9,
                NULL,
                0,
                diagnostic);
        }
        if (NT_SUCCESS(Irp->IoStatus.Status) && data != NULL && length > 0) {
            WwcCountHidObservation(controlContext, target, 2);
            WwcPushHidObservation(
                controlContext,
                target,
                stack->MajorFunction,
                2,
                data,
                length,
                (ULONG)Irp->IoStatus.Status);
        }
        else {
            WwcCountHidObservation(controlContext, target, 3);
            if (NT_SUCCESS(Irp->IoStatus.Status)) {
                WwcPushHidObservation(
                    controlContext,
                    target,
                    stack->MajorFunction,
                    2,
                    NULL,
                    0,
                    (ULONG)Irp->IoStatus.Status);
            }
        }
        if (target == WWC_HID_TARGET_MI_02
            && stack->MajorFunction == IRP_MJ_READ
            && NT_SUCCESS(Irp->IoStatus.Status)
            && data != NULL
            && length == WWC_SUPPRESSION_REPORT_LENGTH) {
            LONG mask = WwcSuppressionEffectiveMask(controlContext);
            UCHAR suppressed[WWC_SUPPRESSION_REPORT_LENGTH];

            if (mask != 0
                && wwc_apply_vendor_suppression(
                    data,
                    length,
                    (ULONG)mask,
                    suppressed)) {
                BOOLEAN applied = FALSE;

                if (Irp->MdlAddress != NULL
                    && KeGetCurrentIrql() <= DISPATCH_LEVEL) {
                    PVOID mapped = MmGetSystemAddressForMdlSafe(
                        Irp->MdlAddress,
                        NormalPagePriority | MdlMappingNoExecute);

                    if (mapped != NULL
                        && MmGetMdlByteCount(Irp->MdlAddress) >= length) {
                        ((PUCHAR)mapped)[WWC_SUPPRESSION_BITMAP_OFFSET] =
                            suppressed[WWC_SUPPRESSION_BITMAP_OFFSET];
                        applied = TRUE;
                    }
                }
                else if (Irp->AssociatedIrp.SystemBuffer != NULL) {
                    ((PUCHAR)Irp->AssociatedIrp.SystemBuffer)
                        [WWC_SUPPRESSION_BITMAP_OFFSET] =
                        suppressed[WWC_SUPPRESSION_BITMAP_OFFSET];
                    applied = TRUE;
                }
                else if (Irp->UserBuffer != NULL) {
                    if (Irp->RequestorMode == KernelMode
                        && KeGetCurrentIrql() <= APC_LEVEL) {
                        __try {
                            ((PUCHAR)Irp->UserBuffer)
                                [WWC_SUPPRESSION_BITMAP_OFFSET] =
                                suppressed[WWC_SUPPRESSION_BITMAP_OFFSET];
                            applied = TRUE;
                        }
                        __except (EXCEPTION_EXECUTE_HANDLER) {
                            applied = FALSE;
                        }
                    }
                    else if (Irp->RequestorMode == UserMode
                        && KeGetCurrentIrql() == PASSIVE_LEVEL) {
                        __try {
                            ProbeForWrite(
                                (PUCHAR)Irp->UserBuffer
                                    + WWC_SUPPRESSION_BITMAP_OFFSET,
                                sizeof(UCHAR),
                                sizeof(UCHAR));
                            ((volatile UCHAR *)Irp->UserBuffer)
                                [WWC_SUPPRESSION_BITMAP_OFFSET] =
                                suppressed[WWC_SUPPRESSION_BITMAP_OFFSET];
                            applied = TRUE;
                        }
                        __except (EXCEPTION_EXECUTE_HANDLER) {
                            applied = FALSE;
                        }
                    }
                }
                if (applied) {
                    WwcPushHidObservation(
                        controlContext,
                        target,
                        stack->MajorFunction,
                        10,
                        suppressed,
                        length,
                        (ULONG)Irp->IoStatus.Status);
                }
            }
        }
        if (target == WWC_HID_TARGET_VKBD
            && WwcHidIsReadReport(stack)
            && NT_SUCCESS(Irp->IoStatus.Status)
            && data != NULL
            && (length == WWC_FIRMWARE_MAX_KEYBOARD_REPORT
                || length == WWC_FIRMWARE_MAX_KEYBOARD_REPORT - 1)) {
            UCHAR suppressed[WWC_FIRMWARE_MAX_KEYBOARD_REPORT];

            if (WwcFirmwareTransformKeyboard(
                    controlContext,
                    data,
                    length,
                    suppressed)) {
                BOOLEAN applied = FALSE;

                if (Irp->MdlAddress != NULL
                    && KeGetCurrentIrql() <= DISPATCH_LEVEL) {
                    PVOID mapped = MmGetSystemAddressForMdlSafe(
                        Irp->MdlAddress,
                        NormalPagePriority | MdlMappingNoExecute);

                    if (mapped != NULL
                        && MmGetMdlByteCount(Irp->MdlAddress) >= length) {
                        RtlCopyMemory(mapped, suppressed, length);
                        applied = TRUE;
                    }
                }
                else if (Irp->AssociatedIrp.SystemBuffer != NULL) {
                    RtlCopyMemory(
                        Irp->AssociatedIrp.SystemBuffer,
                        suppressed,
                        length);
                    applied = TRUE;
                }
                else if (Irp->UserBuffer != NULL) {
                    if (Irp->RequestorMode == KernelMode
                        && KeGetCurrentIrql() <= APC_LEVEL) {
                        __try {
                            RtlCopyMemory(
                                Irp->UserBuffer,
                                suppressed,
                                length);
                            applied = TRUE;
                        }
                        __except (EXCEPTION_EXECUTE_HANDLER) {
                            applied = FALSE;
                        }
                    }
                    else if (Irp->RequestorMode == UserMode
                        && KeGetCurrentIrql() == PASSIVE_LEVEL) {
                        __try {
                            ProbeForWrite(
                                Irp->UserBuffer,
                                length,
                                sizeof(UCHAR));
                            for (ULONG copyIndex = 0;
                                 copyIndex < length;
                                 ++copyIndex) {
                                ((volatile UCHAR *)Irp->UserBuffer)
                                    [copyIndex] = suppressed[copyIndex];
                            }
                            applied = TRUE;
                        }
                        __except (EXCEPTION_EXECUTE_HANDLER) {
                            applied = FALSE;
                        }
                    }
                }
                if (applied) {
                    WwcPushHidObservation(
                        controlContext,
                        target,
                        stack->MajorFunction,
                        11,
                        suppressed,
                        length,
                        (ULONG)Irp->IoStatus.Status);
                }
            }
        }
        if (traceIoctl) {
            WwcPushHidIoctlTrace(controlContext, target, stack, TRUE, Irp);
        }
        WwcDereferenceControlDevice(controlDevice);
    }
    IoReleaseRemoveLock(&filterContext->RemoveLock, Irp);
    if (Irp->PendingReturned) {
        IoMarkIrpPending(Irp);
    }
    return STATUS_CONTINUE_COMPLETION;
}

static BOOLEAN WwcHidIsReadReport(PIO_STACK_LOCATION Stack)
{
    if (Stack->MajorFunction == IRP_MJ_READ) {
        return TRUE;
    }
    if ((Stack->MajorFunction == IRP_MJ_INTERNAL_DEVICE_CONTROL
            || Stack->MajorFunction == IRP_MJ_DEVICE_CONTROL)
        && (Stack->Parameters.DeviceIoControl.IoControlCode
                == IOCTL_HID_READ_REPORT
            || Stack->Parameters.DeviceIoControl.IoControlCode
                == IOCTL_HID_GET_INPUT_REPORT)) {
        return TRUE;
    }
    return FALSE;
}

static NTSTATUS WwcHidIoctlTraceCompletion(
    PDEVICE_OBJECT DeviceObject,
    PIRP Irp,
    PVOID Context)
{
    PWWC_FILTER_CONTEXT filterContext = (PWWC_FILTER_CONTEXT)Context;
    PDEVICE_OBJECT controlDevice = WwcReferenceControlDevice();
    ULONG target = WwcHidTargetForSlot(filterContext->TargetSlot);

    UNREFERENCED_PARAMETER(DeviceObject);

    if (controlDevice != NULL) {
        WwcPushHidIoctlTrace(
            (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension,
            target,
            IoGetCurrentIrpStackLocation(Irp),
            TRUE,
            Irp);
        WwcDereferenceControlDevice(controlDevice);
    }
    IoReleaseRemoveLock(&filterContext->RemoveLock, Irp);
    if (Irp->PendingReturned) {
        IoMarkIrpPending(Irp);
    }
    return STATUS_CONTINUE_COMPLETION;
}

static NTSTATUS WwcHidForwardIrp(PDEVICE_OBJECT DeviceObject, PIRP Irp)
{
    PWWC_FILTER_CONTEXT context =
        (PWWC_FILTER_CONTEXT)DeviceObject->DeviceExtension;
    PIO_STACK_LOCATION stack = IoGetCurrentIrpStackLocation(Irp);
    ULONG target = WwcHidTargetForSlot(context->TargetSlot);
    PDEVICE_OBJECT controlDevice;
    BOOLEAN readReport = WwcHidIsReadReport(stack);
    BOOLEAN traceIoctl =
        stack->MajorFunction == IRP_MJ_DEVICE_CONTROL
        || stack->MajorFunction == IRP_MJ_INTERNAL_DEVICE_CONTROL;
    NTSTATUS status;

    status = IoAcquireRemoveLock(&context->RemoveLock, Irp);
    if (!NT_SUCCESS(status)) {
        Irp->IoStatus.Status = status;
        Irp->IoStatus.Information = 0;
        IoCompleteRequest(Irp, IO_NO_INCREMENT);
        return status;
    }
    if (context->NextDevice == NULL) {
        Irp->IoStatus.Status = STATUS_DELETE_PENDING;
        Irp->IoStatus.Information = 0;
        IoReleaseRemoveLock(&context->RemoveLock, Irp);
        IoCompleteRequest(Irp, IO_NO_INCREMENT);
        return STATUS_DELETE_PENDING;
    }

    controlDevice = WwcReferenceControlDevice();
    if (controlDevice != NULL) {
        PWWC_CONTROL_CONTEXT controlContext =
            (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension;

        if (readReport) {
            WwcCountHidObservation(controlContext, target, 1);
        }
        else if (stack->MajorFunction == IRP_MJ_INTERNAL_DEVICE_CONTROL) {
            WwcCountHidObservation(controlContext, target, 4);
        }
        else if (stack->MajorFunction != IRP_MJ_CREATE
            && stack->MajorFunction != IRP_MJ_CLOSE
            && stack->MajorFunction != IRP_MJ_CLEANUP
            && stack->MajorFunction != IRP_MJ_PNP
            && stack->MajorFunction != IRP_MJ_POWER) {
            WwcCountHidObservation(controlContext, target, 5);
        }
        if (traceIoctl) {
            WwcPushHidIoctlTrace(controlContext, target, stack, FALSE, Irp);
        }
        WwcDereferenceControlDevice(controlDevice);
    }

    IoCopyCurrentIrpStackLocationToNext(Irp);
    if (readReport) {
        IoSetCompletionRoutine(
            Irp,
            WwcHidReadCompletion,
            context,
            TRUE,
            TRUE,
            TRUE);
    }
    else if (traceIoctl) {
        IoSetCompletionRoutine(
            Irp,
            WwcHidIoctlTraceCompletion,
            context,
            TRUE,
            TRUE,
            TRUE);
    }
    else {
        IoSetCompletionRoutine(
            Irp,
            WwcForwardCompletion,
            context,
            TRUE,
            TRUE,
            TRUE);
    }
    return IoCallDriver(context->NextDevice, Irp);
}

static NTSTATUS WwcHidPnp(PDEVICE_OBJECT DeviceObject, PIRP Irp)
{
    PWWC_FILTER_CONTEXT context =
        (PWWC_FILTER_CONTEXT)DeviceObject->DeviceExtension;
    PIO_STACK_LOCATION stack = IoGetCurrentIrpStackLocation(Irp);
    NTSTATUS status;

    if (stack->MinorFunction == IRP_MN_REMOVE_DEVICE) {
        KIRQL irql;

        status = IoAcquireRemoveLock(&context->RemoveLock, Irp);
        if (!NT_SUCCESS(status)) {
            Irp->IoStatus.Status = STATUS_SUCCESS;
            Irp->IoStatus.Information = 0;
            WwcClearHidFilter(DeviceObject, context->TargetSlot);
            if (context->NextDevice != NULL) {
                IoSkipCurrentIrpStackLocation(Irp);
                return IoCallDriver(context->NextDevice, Irp);
            }
            IoCompleteRequest(Irp, IO_NO_INCREMENT);
            return STATUS_SUCCESS;
        }
        KeAcquireSpinLock(&context->StateLock, &irql);
        context->Removed = TRUE;
        KeReleaseSpinLock(&context->StateLock, irql);
        WwcClearHidFilter(DeviceObject, context->TargetSlot);
        IoSkipCurrentIrpStackLocation(Irp);
        status = IoCallDriver(context->NextDevice, Irp);
        IoReleaseRemoveLockAndWait(&context->RemoveLock, Irp);
        if (context->NextDevice != NULL) {
            IoDetachDevice(context->NextDevice);
            context->NextDevice = NULL;
        }
        IoDeleteDevice(DeviceObject);
        return status;
    }

    if (stack->MinorFunction == IRP_MN_SURPRISE_REMOVAL) {
        KIRQL irql;

        status = IoAcquireRemoveLock(&context->RemoveLock, Irp);
        if (!NT_SUCCESS(status)) {
            WwcClearHidFilter(DeviceObject, context->TargetSlot);
            if (context->NextDevice != NULL) {
                IoSkipCurrentIrpStackLocation(Irp);
                return IoCallDriver(context->NextDevice, Irp);
            }
            Irp->IoStatus.Status = STATUS_SUCCESS;
            Irp->IoStatus.Information = 0;
            IoCompleteRequest(Irp, IO_NO_INCREMENT);
            return STATUS_SUCCESS;
        }

        KeAcquireSpinLock(&context->StateLock, &irql);
        context->Removed = TRUE;
        KeReleaseSpinLock(&context->StateLock, irql);
        WwcClearHidFilter(DeviceObject, context->TargetSlot);
        Irp->IoStatus.Status = STATUS_SUCCESS;
        Irp->IoStatus.Information = 0;
        IoSkipCurrentIrpStackLocation(Irp);
        status = IoCallDriver(context->NextDevice, Irp);
        IoReleaseRemoveLock(&context->RemoveLock, Irp);
        return status;
    }

    return WwcHidForwardIrp(DeviceObject, Irp);
}

static BOOLEAN WwcHardwareIdsContainTarget(
    PDEVICE_OBJECT PhysicalDeviceObject,
    ULONG *targetSlot)
{
    static const WCHAR *const targetHardwareIds[6] = {
        WWC_HARDWARE_ID_MI_00,
        WWC_HARDWARE_ID_MI_01,
        WWC_HARDWARE_ID_MI_02,
        WWC_HARDWARE_ID_WIRED_MI_00,
        WWC_HARDWARE_ID_WIRED_MI_01,
        WWC_HARDWARE_ID_WIRED_MI_02
    };
    ULONG bufferLength = 0;
    ULONG resultLength = 0;
    ULONG characterCount;
    ULONG offset = 0;
    ULONG candidate;
    NTSTATUS status;
    PWCHAR buffer;
    BOOLEAN matched = FALSE;

    status = IoGetDeviceProperty(
        PhysicalDeviceObject,
        DevicePropertyHardwareID,
        0,
        NULL,
        &bufferLength);
    if (status != STATUS_BUFFER_TOO_SMALL
        || bufferLength < sizeof(WCHAR)) {
        return FALSE;
    }

    buffer = (PWCHAR)ExAllocatePoolZero(PagedPool, bufferLength, WWC_POOL_TAG);
    if (buffer == NULL) {
        return FALSE;
    }

    status = IoGetDeviceProperty(
        PhysicalDeviceObject,
        DevicePropertyHardwareID,
        bufferLength,
        buffer,
        &resultLength);
    if (NT_SUCCESS(status)) {
        characterCount = resultLength / sizeof(WCHAR);
        while (offset < characterCount) {
            UNICODE_STRING hardwareId;
            UNICODE_STRING expectedId;
            ULONG length = 0;

            while (offset + length < characterCount
                && buffer[offset + length] != L'\0') {
                ++length;
            }
            hardwareId.Buffer = &buffer[offset];
            hardwareId.Length = (USHORT)(length * sizeof(WCHAR));
            hardwareId.MaximumLength = hardwareId.Length;
            for (candidate = 0; candidate < 6; ++candidate) {
                RtlInitUnicodeString(&expectedId, targetHardwareIds[candidate]);
                if (RtlEqualUnicodeString(&hardwareId, &expectedId, TRUE)) {
                    *targetSlot = candidate % 3;
                    matched = TRUE;
                    break;
                }
            }
            if (matched) {
                break;
            }

            offset += length + 1;
        }
    }

    ExFreePoolWithTag(buffer, WWC_POOL_TAG);
    return matched;
}

static BOOLEAN WwcHardwareIdsContainHidTarget(
    PDEVICE_OBJECT PhysicalDeviceObject,
    ULONG *targetSlot)
{
    static const WCHAR *const targetHardwareIds[7] = {
        WWC_HID_HARDWARE_ID_MI_00,
        WWC_HID_HARDWARE_ID_MI_01,
        WWC_HID_HARDWARE_ID_MI_02,
        WWC_HID_HARDWARE_ID_WIRED_MI_00,
        WWC_HID_HARDWARE_ID_WIRED_MI_01,
        WWC_HID_HARDWARE_ID_WIRED_MI_02,
        WWC_HID_HARDWARE_ID_VKBD
    };
    ULONG bufferLength = 0;
    ULONG resultLength = 0;
    ULONG characterCount;
    ULONG offset = 0;
    ULONG candidate;
    NTSTATUS status;
    PWCHAR buffer;
    BOOLEAN matched = FALSE;

    status = IoGetDeviceProperty(
        PhysicalDeviceObject,
        DevicePropertyHardwareID,
        0,
        NULL,
        &bufferLength);
    if (status != STATUS_BUFFER_TOO_SMALL
        || bufferLength < sizeof(WCHAR)) {
        return FALSE;
    }
    buffer = (PWCHAR)ExAllocatePoolZero(PagedPool, bufferLength, WWC_POOL_TAG);
    if (buffer == NULL) {
        return FALSE;
    }
    status = IoGetDeviceProperty(
        PhysicalDeviceObject,
        DevicePropertyHardwareID,
        bufferLength,
        buffer,
        &resultLength);
    if (NT_SUCCESS(status)) {
        characterCount = resultLength / sizeof(WCHAR);
        while (offset < characterCount) {
            UNICODE_STRING hardwareId;
            UNICODE_STRING expectedId;
            ULONG length = 0;

            while (offset + length < characterCount
                && buffer[offset + length] != L'\0') {
                ++length;
            }
            hardwareId.Buffer = &buffer[offset];
            hardwareId.Length = (USHORT)(length * sizeof(WCHAR));
            hardwareId.MaximumLength = hardwareId.Length;
            for (candidate = 0; candidate < 7; ++candidate) {
                RtlInitUnicodeString(&expectedId, targetHardwareIds[candidate]);
                if (RtlEqualUnicodeString(&hardwareId, &expectedId, TRUE)) {
                    *targetSlot = candidate < 3 ? candidate
                        : (candidate == 6 ? WWC_TARGET_SLOT_VKBD : candidate - 3);
                    matched = TRUE;
                    break;
                }
            }
            if (matched) {
                break;
            }
            offset += length + 1;
        }
    }
    ExFreePoolWithTag(buffer, WWC_POOL_TAG);
    return matched;
}

static VOID WwcClearTarget(PDEVICE_OBJECT FilterDevice, ULONG TargetSlot)
{
    PDEVICE_OBJECT controlDevice = WwcReferenceControlDevice();

    if (controlDevice != NULL) {
        PWWC_CONTROL_CONTEXT controlContext =
            (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension;
        KIRQL irql;

        KeAcquireSpinLock(&controlContext->StateLock, &irql);
        if (TargetSlot < WWC_TARGET_SLOT_COUNT
            && controlContext->TargetDevice[TargetSlot] == FilterDevice) {
            controlContext->TargetDevice[TargetSlot] = NULL;
            controlContext->TargetContext[TargetSlot] = NULL;
        }
        KeReleaseSpinLock(&controlContext->StateLock, irql);
        WwcDereferenceControlDevice(controlDevice);
    }
}

static VOID WwcSetTarget(PDEVICE_OBJECT FilterDevice, ULONG TargetSlot)
{
    PDEVICE_OBJECT controlDevice = WwcReferenceControlDevice();

    if (controlDevice == NULL) {
        return;
    }

    {
        PWWC_CONTROL_CONTEXT controlContext =
            (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension;
        KIRQL irql;

        KeAcquireSpinLock(&controlContext->StateLock, &irql);
        if (TargetSlot < WWC_TARGET_SLOT_COUNT) {
            controlContext->TargetDevice[TargetSlot] = FilterDevice;
            controlContext->TargetContext[TargetSlot] =
                (PWWC_FILTER_CONTEXT)FilterDevice->DeviceExtension;
        }
        KeReleaseSpinLock(&controlContext->StateLock, irql);
    }
    WwcDereferenceControlDevice(controlDevice);
}

static NTSTATUS WwcAddDevice(
    PDRIVER_OBJECT DriverObject,
    PDEVICE_OBJECT PhysicalDeviceObject)
{
    PDEVICE_OBJECT filterDevice = NULL;
    PWWC_FILTER_CONTEXT context;
    ULONG targetSlot = WWC_TARGET_SLOT_COUNT;
    BOOLEAN isHidUpperFilter = FALSE;
    NTSTATUS status;

    if (!WwcHardwareIdsContainTarget(PhysicalDeviceObject, &targetSlot)) {
        if (!WwcHardwareIdsContainHidTarget(
            PhysicalDeviceObject,
            &targetSlot)) {
            return STATUS_SUCCESS;
        }
        isHidUpperFilter = TRUE;
    }

    status = IoCreateDevice(
        DriverObject,
        sizeof(WWC_FILTER_CONTEXT),
        NULL,
        FILE_DEVICE_UNKNOWN,
        FILE_DEVICE_SECURE_OPEN,
        FALSE,
        &filterDevice);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    context = (PWWC_FILTER_CONTEXT)filterDevice->DeviceExtension;
    RtlZeroMemory(context, sizeof(*context));
    context->Header.Signature = WWC_CONTEXT_SIGNATURE;
    context->Header.Kind = WWC_DEVICE_KIND_FILTER;
    context->PhysicalDeviceObject = PhysicalDeviceObject;
    context->IsTarget = TRUE;
    context->TargetSlot = targetSlot;
    context->IsHidUpperFilter = isHidUpperFilter;
    KeInitializeSpinLock(&context->StateLock);
    IoInitializeRemoveLock(&context->RemoveLock, WWC_POOL_TAG, 0, 0);
    if (!isHidUpperFilter) {
        filterDevice->Flags |= DO_POWER_PAGABLE;
    }

    status = IoAttachDeviceToDeviceStackSafe(
        filterDevice,
        PhysicalDeviceObject,
        &context->NextDevice);
    if (!NT_SUCCESS(status)) {
        IoDeleteDevice(filterDevice);
        return status;
    }

    filterDevice->DeviceType = PhysicalDeviceObject->DeviceType;
    filterDevice->Characteristics = PhysicalDeviceObject->Characteristics;
    filterDevice->Flags |=
        PhysicalDeviceObject->Flags
        & (DO_BUFFERED_IO | DO_DIRECT_IO | DO_POWER_PAGABLE);
    filterDevice->AlignmentRequirement =
        PhysicalDeviceObject->AlignmentRequirement;
    filterDevice->Flags &= ~DO_DEVICE_INITIALIZING;

    if (isHidUpperFilter) {
        WwcSetHidFilter(filterDevice, targetSlot);
    }
    else {
        WwcSetTarget(filterDevice, targetSlot);
    }
    return STATUS_SUCCESS;
}

static NTSTATUS WwcPnp(PDEVICE_OBJECT DeviceObject, PIRP Irp)
{
    PWWC_FILTER_CONTEXT context =
        (PWWC_FILTER_CONTEXT)DeviceObject->DeviceExtension;
    PIO_STACK_LOCATION stack = IoGetCurrentIrpStackLocation(Irp);
    NTSTATUS status;

    if (stack->MinorFunction == IRP_MN_REMOVE_DEVICE) {
        KIRQL irql;

        status = IoAcquireRemoveLock(&context->RemoveLock, Irp);
        if (!NT_SUCCESS(status)) {
            Irp->IoStatus.Status = STATUS_SUCCESS;
            Irp->IoStatus.Information = 0;
            WwcClearTarget(DeviceObject, context->TargetSlot);
            if (context->NextDevice != NULL) {
                IoSkipCurrentIrpStackLocation(Irp);
                return IoCallDriver(context->NextDevice, Irp);
            }
            IoCompleteRequest(Irp, IO_NO_INCREMENT);
            return STATUS_SUCCESS;
        }

        KeAcquireSpinLock(&context->StateLock, &irql);
        context->Removed = TRUE;
        KeReleaseSpinLock(&context->StateLock, irql);
        WwcClearTarget(DeviceObject, context->TargetSlot);
        IoSkipCurrentIrpStackLocation(Irp);
        status = IoCallDriver(context->NextDevice, Irp);
        IoReleaseRemoveLockAndWait(&context->RemoveLock, Irp);
        if (context->NextDevice != NULL) {
            IoDetachDevice(context->NextDevice);
            context->NextDevice = NULL;
        }
        IoDeleteDevice(DeviceObject);
        return status;
    }

    if (stack->MinorFunction == IRP_MN_SURPRISE_REMOVAL) {
        KIRQL irql;

        status = IoAcquireRemoveLock(&context->RemoveLock, Irp);
        if (!NT_SUCCESS(status)) {
            WwcClearTarget(DeviceObject, context->TargetSlot);
            if (context->NextDevice != NULL) {
                IoSkipCurrentIrpStackLocation(Irp);
                return IoCallDriver(context->NextDevice, Irp);
            }
            Irp->IoStatus.Status = STATUS_SUCCESS;
            Irp->IoStatus.Information = 0;
            IoCompleteRequest(Irp, IO_NO_INCREMENT);
            return STATUS_SUCCESS;
        }

        KeAcquireSpinLock(&context->StateLock, &irql);
        context->Removed = TRUE;
        KeReleaseSpinLock(&context->StateLock, irql);
        WwcClearTarget(DeviceObject, context->TargetSlot);

        Irp->IoStatus.Status = STATUS_SUCCESS;
        Irp->IoStatus.Information = 0;
        IoSkipCurrentIrpStackLocation(Irp);
        status = IoCallDriver(context->NextDevice, Irp);
        IoReleaseRemoveLock(&context->RemoveLock, Irp);
        return status;
    }

    return WwcForwardIrp(DeviceObject, Irp);
}

static IO_COMPLETION_ROUTINE WwcUrbCompletion;

static NTSTATUS WwcUrbCompletion(
    PDEVICE_OBJECT DeviceObject,
    PIRP Irp,
    PVOID Context)
{
    PWWC_URB_CONTEXT urbContext = (PWWC_URB_CONTEXT)Context;

    UNREFERENCED_PARAMETER(DeviceObject);

    urbContext->CompletionStatus = Irp->IoStatus.Status;
    urbContext->UrbStatus = urbContext->Urb->UrbHeader.Status;
    InterlockedExchange(&urbContext->CompletionObserved, 1);
    KeSetEvent(&urbContext->CompletionEvent, IO_NO_INCREMENT, FALSE);
    return STATUS_MORE_PROCESSING_REQUIRED;
}

typedef enum _WWC_FRAME_OPERATION {
    WWC_FRAME_OPERATION_READ_ONLY = 1,
    WWC_FRAME_OPERATION_WRITE = 2,
    WWC_FRAME_OPERATION_LISTEN_MODE = 3,
    WWC_FRAME_OPERATION_SAVE_PROFILE = 4,
    WWC_FRAME_OPERATION_DRIVER_MODE = 5,
    WWC_FRAME_OPERATION_KKD_SETTING = 6
} WWC_FRAME_OPERATION;

static NTSTATUS WwcSubmitValidatedUrb(
    PDEVICE_OBJECT TargetDevice,
    const UCHAR frame[WWC_FRAME_LENGTH],
    WWC_FRAME_OPERATION operation,
    WWC_LAST_URB_STATUS *diagnostic)
{
    PWWC_URB_CONTEXT urbContext;
    PURB urb;
    PIRP irp;
    PUCHAR dataBuffer;
    PIO_STACK_LOCATION nextStack;
    WWC_URB_REQUEST_FIELDS fields;
    NTSTATUS finalStatus;
    USBD_STATUS urbStatus;
    NTSTATUS status;

    RtlZeroMemory(diagnostic, sizeof(*diagnostic));
    diagnostic->Operation = (ULONG)operation;

    if (operation == WWC_FRAME_OPERATION_READ_ONLY) {
        if (!wwc_get_read_only_urb_fields(frame, &fields)) {
            diagnostic->FinalStatus = STATUS_ACCESS_DENIED;
            return STATUS_ACCESS_DENIED;
        }
    }
    else if (operation == WWC_FRAME_OPERATION_WRITE) {
        if (!wwc_get_write_urb_fields(frame, &fields)) {
            diagnostic->FinalStatus = STATUS_ACCESS_DENIED;
            return STATUS_ACCESS_DENIED;
        }
    }
    else if (operation == WWC_FRAME_OPERATION_LISTEN_MODE) {
        if (!wwc_get_listen_mode_urb_fields(frame, &fields)) {
            diagnostic->FinalStatus = STATUS_ACCESS_DENIED;
            return STATUS_ACCESS_DENIED;
        }
    }
    else if (operation == WWC_FRAME_OPERATION_SAVE_PROFILE) {
        if (!wwc_get_save_profile_urb_fields(frame, &fields)) {
            diagnostic->FinalStatus = STATUS_ACCESS_DENIED;
            return STATUS_ACCESS_DENIED;
        }
    }
    else if (operation == WWC_FRAME_OPERATION_DRIVER_MODE) {
        if (!wwc_get_driver_mode_urb_fields(frame, &fields)) {
            diagnostic->FinalStatus = STATUS_ACCESS_DENIED;
            return STATUS_ACCESS_DENIED;
        }
    }
    else if (operation == WWC_FRAME_OPERATION_KKD_SETTING) {
        if (!wwc_get_kkd_setting_urb_fields(frame, &fields)) {
            diagnostic->FinalStatus = STATUS_ACCESS_DENIED;
            return STATUS_ACCESS_DENIED;
        }
    }
    else {
        diagnostic->FinalStatus = STATUS_ACCESS_DENIED;
        return STATUS_ACCESS_DENIED;
    }

    urbContext = (PWWC_URB_CONTEXT)ExAllocatePoolZero(
        NonPagedPoolNx,
        sizeof(*urbContext),
        WWC_POOL_TAG);
    if (urbContext == NULL) {
        diagnostic->FinalStatus = STATUS_INSUFFICIENT_RESOURCES;
        return STATUS_INSUFFICIENT_RESOURCES;
    }

    urb = (PURB)ExAllocatePoolZero(
        NonPagedPoolNx,
        sizeof(URB),
        WWC_POOL_TAG);
    dataBuffer = (PUCHAR)ExAllocatePoolZero(
        NonPagedPoolNx,
        WWC_DATA_LENGTH,
        WWC_POOL_TAG);
    if (urb == NULL || dataBuffer == NULL) {
        if (urb != NULL) {
            ExFreePoolWithTag(urb, WWC_POOL_TAG);
        }
        if (dataBuffer != NULL) {
            ExFreePoolWithTag(dataBuffer, WWC_POOL_TAG);
        }
        ExFreePoolWithTag(urbContext, WWC_POOL_TAG);
        diagnostic->FinalStatus = STATUS_INSUFFICIENT_RESOURCES;
        return STATUS_INSUFFICIENT_RESOURCES;
    }

    RtlCopyMemory(dataBuffer, fields.data, WWC_DATA_LENGTH);
    RtlZeroMemory(urb, sizeof(URB));
    urb->UrbHeader.Length = sizeof(struct _URB_CONTROL_VENDOR_OR_CLASS_REQUEST);
    urb->UrbHeader.Function = URB_FUNCTION_CLASS_INTERFACE;
    urb->UrbControlVendorClassRequest.TransferFlags = 0;
    urb->UrbControlVendorClassRequest.TransferBufferLength = fields.length;
    urb->UrbControlVendorClassRequest.TransferBuffer = dataBuffer;
    urb->UrbControlVendorClassRequest.TransferBufferMDL = NULL;
    urb->UrbControlVendorClassRequest.UrbLink = NULL;
    urb->UrbControlVendorClassRequest.RequestTypeReservedBits = fields.request_type;
    urb->UrbControlVendorClassRequest.Request = fields.request;
    urb->UrbControlVendorClassRequest.Value = fields.value;
    urb->UrbControlVendorClassRequest.Index = fields.index;

    irp = IoAllocateIrp(TargetDevice->StackSize, FALSE);
    if (irp == NULL) {
        ExFreePoolWithTag(dataBuffer, WWC_POOL_TAG);
        ExFreePoolWithTag(urb, WWC_POOL_TAG);
        ExFreePoolWithTag(urbContext, WWC_POOL_TAG);
        diagnostic->FinalStatus = STATUS_INSUFFICIENT_RESOURCES;
        return STATUS_INSUFFICIENT_RESOURCES;
    }

    KeInitializeEvent(&urbContext->CompletionEvent, NotificationEvent, FALSE);
    urbContext->CallStatus = STATUS_PENDING;
    urbContext->CompletionStatus = STATUS_PENDING;
    urbContext->UrbStatus = (USBD_STATUS)0xFFFFFFFFU;
    urbContext->CompletionObserved = 0;
    urbContext->Urb = urb;
    irp->RequestorMode = KernelMode;
    irp->Tail.Overlay.Thread = (PETHREAD)KeGetCurrentThread();
    nextStack = IoGetNextIrpStackLocation(irp);
    nextStack->MajorFunction = IRP_MJ_INTERNAL_DEVICE_CONTROL;
    nextStack->DeviceObject = TargetDevice;
    nextStack->Parameters.DeviceIoControl.IoControlCode =
        IOCTL_INTERNAL_USB_SUBMIT_URB;
    nextStack->Parameters.Others.Argument1 = urb;

    IoSetCompletionRoutine(
        irp,
        WwcUrbCompletion,
        urbContext,
        TRUE,
        TRUE,
        TRUE);

    status = IoCallDriver(TargetDevice, irp);
    urbContext->CallStatus = status;
    if (status == STATUS_PENDING) {
        KeWaitForSingleObject(
            &urbContext->CompletionEvent,
            Executive,
            KernelMode,
            FALSE,
            NULL);
    }

    if (urbContext->CompletionObserved != 0) {
        finalStatus = urbContext->CompletionStatus;
        urbStatus = urbContext->UrbStatus;
    }
    else {
        finalStatus = status;
        urbStatus = urb->UrbHeader.Status;
    }

    diagnostic->CallStatus = (ULONG)status;
    diagnostic->IrpStatus = (ULONG)finalStatus;
    diagnostic->UrbStatus = (ULONG)urbStatus;
    diagnostic->CompletionObserved = (ULONG)urbContext->CompletionObserved;

    status = finalStatus;
    if (NT_SUCCESS(finalStatus) && urbStatus != USBD_STATUS_SUCCESS) {
        status = STATUS_IO_DEVICE_ERROR;
    }
    diagnostic->FinalStatus = (ULONG)status;

    IoFreeIrp(irp);
    ExFreePoolWithTag(dataBuffer, WWC_POOL_TAG);
    ExFreePoolWithTag(urb, WWC_POOL_TAG);
    ExFreePoolWithTag(urbContext, WWC_POOL_TAG);
    return status;
}

static NTSTATUS WwcResetControlPipe(PWWC_CONTROL_CONTEXT ControlContext)
{
    PDEVICE_OBJECT targetDevice = NULL;
    PWWC_FILTER_CONTEXT targetContext = NULL;
    PWWC_URB_CONTEXT urbContext;
    PURB urb;
    PIRP irp;
    PIO_STACK_LOCATION nextStack;
    KIRQL irql;
    NTSTATUS status;

    KeAcquireSpinLock(&ControlContext->StateLock, &irql);
    targetDevice = ControlContext->TargetDevice[WWC_TARGET_SLOT_MI_00];
    targetContext = ControlContext->TargetContext[WWC_TARGET_SLOT_MI_00];
    if (targetDevice == NULL || targetContext == NULL) {
        KeReleaseSpinLock(&ControlContext->StateLock, irql);
        return STATUS_DEVICE_NOT_READY;
    }
    status = IoAcquireRemoveLock(&targetContext->RemoveLock, ControlContext);
    KeReleaseSpinLock(&ControlContext->StateLock, irql);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    urbContext = (PWWC_URB_CONTEXT)ExAllocatePoolZero(
        NonPagedPoolNx,
        sizeof(*urbContext),
        WWC_POOL_TAG);
    urb = (PURB)ExAllocatePoolZero(
        NonPagedPoolNx,
        sizeof(URB),
        WWC_POOL_TAG);
    if (urbContext == NULL || urb == NULL) {
        if (urbContext != NULL) {
            ExFreePoolWithTag(urbContext, WWC_POOL_TAG);
        }
        if (urb != NULL) {
            ExFreePoolWithTag(urb, WWC_POOL_TAG);
        }
        IoReleaseRemoveLock(&targetContext->RemoveLock, ControlContext);
        return STATUS_INSUFFICIENT_RESOURCES;
    }

    irp = IoAllocateIrp(targetDevice->StackSize, FALSE);
    if (irp == NULL) {
        ExFreePoolWithTag(urb, WWC_POOL_TAG);
        ExFreePoolWithTag(urbContext, WWC_POOL_TAG);
        IoReleaseRemoveLock(&targetContext->RemoveLock, ControlContext);
        return STATUS_INSUFFICIENT_RESOURCES;
    }

    RtlZeroMemory(urb, sizeof(URB));
    urb->UrbHeader.Length =
        sizeof(struct _URB_CONTROL_VENDOR_OR_CLASS_REQUEST);
    urb->UrbHeader.Function = URB_FUNCTION_CLASS_INTERFACE;
    urb->UrbControlVendorClassRequest.TransferFlags =
        USBD_TRANSFER_DIRECTION_OUT;
    urb->UrbControlVendorClassRequest.TransferBufferLength = 0;
    urb->UrbControlVendorClassRequest.TransferBuffer = NULL;
    urb->UrbControlVendorClassRequest.TransferBufferMDL = NULL;
    urb->UrbControlVendorClassRequest.UrbLink = NULL;
    urb->UrbControlVendorClassRequest.RequestTypeReservedBits = 0x02;
    urb->UrbControlVendorClassRequest.Request = 0x01;
    urb->UrbControlVendorClassRequest.Value = 0;
    urb->UrbControlVendorClassRequest.Index = 0;

    KeInitializeEvent(&urbContext->CompletionEvent, NotificationEvent, FALSE);
    urbContext->CompletionStatus = STATUS_PENDING;
    urbContext->UrbStatus = (USBD_STATUS)0xFFFFFFFFU;
    urbContext->CompletionObserved = 0;
    urbContext->Urb = urb;
    irp->RequestorMode = KernelMode;
    irp->Tail.Overlay.Thread = (PETHREAD)KeGetCurrentThread();
    nextStack = IoGetNextIrpStackLocation(irp);
    nextStack->MajorFunction = IRP_MJ_INTERNAL_DEVICE_CONTROL;
    nextStack->DeviceObject = targetDevice;
    nextStack->Parameters.DeviceIoControl.IoControlCode =
        IOCTL_INTERNAL_USB_SUBMIT_URB;
    nextStack->Parameters.Others.Argument1 = urb;
    IoSetCompletionRoutine(
        irp,
        WwcUrbCompletion,
        urbContext,
        TRUE,
        TRUE,
        TRUE);

    status = IoCallDriver(targetDevice, irp);
    if (status == STATUS_PENDING) {
        KeWaitForSingleObject(
            &urbContext->CompletionEvent,
            Executive,
            KernelMode,
            FALSE,
            NULL);
    }
    if (urbContext->CompletionObserved != 0) {
        status = urbContext->CompletionStatus;
        if (NT_SUCCESS(status)
            && urbContext->UrbStatus != USBD_STATUS_SUCCESS) {
            status = STATUS_IO_DEVICE_ERROR;
        }
    }

    KeAcquireSpinLock(&ControlContext->StateLock, &irql);
    ControlContext->LastUrbStatus.CallStatus = (ULONG)status;
    ControlContext->LastUrbStatus.IrpStatus =
        (ULONG)urbContext->CompletionStatus;
    ControlContext->LastUrbStatus.UrbStatus = (ULONG)urbContext->UrbStatus;
    ControlContext->LastUrbStatus.Operation = 0x700U;
    ControlContext->LastUrbStatus.CompletionObserved =
        (ULONG)urbContext->CompletionObserved;
    ControlContext->LastUrbStatus.FinalStatus = (ULONG)status;
    KeReleaseSpinLock(&ControlContext->StateLock, irql);

    IoFreeIrp(irp);
    ExFreePoolWithTag(urb, WWC_POOL_TAG);
    ExFreePoolWithTag(urbContext, WWC_POOL_TAG);
    IoReleaseRemoveLock(&targetContext->RemoveLock, ControlContext);
    return status;
}

static NTSTATUS WwcSendValidatedFrameSerialized(
    PDEVICE_OBJECT ControlDevice,
    PIRP Irp,
    WWC_FRAME_OPERATION operation)
{
    PUCHAR frame = (PUCHAR)Irp->AssociatedIrp.SystemBuffer;
    PWWC_CONTROL_CONTEXT controlContext;
    PDEVICE_OBJECT targetDevice = NULL;
    PWWC_FILTER_CONTEXT targetContext = NULL;
    PIRP referenceIrp = Irp;
    KIRQL irql;
    NTSTATUS status;
    WWC_LAST_URB_STATUS diagnostic;

    controlContext = (PWWC_CONTROL_CONTEXT)ControlDevice->DeviceExtension;
    KeAcquireSpinLock(&controlContext->StateLock, &irql);
    targetDevice = controlContext->TargetDevice[WWC_TARGET_SLOT_MI_00];
    targetContext = controlContext->TargetContext[WWC_TARGET_SLOT_MI_00];
    if (targetDevice == NULL || targetContext == NULL) {
        KeReleaseSpinLock(&controlContext->StateLock, irql);
        return STATUS_DEVICE_NOT_READY;
    }
    status = IoAcquireRemoveLock(&targetContext->RemoveLock, referenceIrp);
    KeReleaseSpinLock(&controlContext->StateLock, irql);
    if (!NT_SUCCESS(status)) {
        return STATUS_DEVICE_NOT_READY;
    }

    KeAcquireSpinLock(&targetContext->StateLock, &irql);
    if (targetContext->Removed) {
        KeReleaseSpinLock(&targetContext->StateLock, irql);
        IoReleaseRemoveLock(&targetContext->RemoveLock, referenceIrp);
        return STATUS_DEVICE_NOT_READY;
    }
    KeReleaseSpinLock(&targetContext->StateLock, irql);

    status = WwcSubmitValidatedUrb(
        targetDevice,
        frame,
        operation,
        &diagnostic);

    if (diagnostic.UrbStatus == (ULONG)USBD_STATUS_STALL_PID
        || diagnostic.UrbStatus == (ULONG)USBD_STATUS_ENDPOINT_HALTED) {
        NTSTATUS resetStatus = WwcResetControlPipe(controlContext);

        if (NT_SUCCESS(resetStatus)) {
            diagnostic.Operation |= 0x100U;
        }
        else {
            diagnostic.Operation |= 0x200U;
        }
    }

    KeAcquireSpinLock(&controlContext->StateLock, &irql);
    controlContext->LastUrbStatus = diagnostic;
    KeReleaseSpinLock(&controlContext->StateLock, irql);

    IoReleaseRemoveLock(&targetContext->RemoveLock, referenceIrp);
    return status;
}

static NTSTATUS WwcSendValidatedFrame(
    PDEVICE_OBJECT ControlDevice,
    PIRP Irp,
    WWC_FRAME_OPERATION operation)
{
    PIO_STACK_LOCATION stack = IoGetCurrentIrpStackLocation(Irp);
    PUCHAR frame = (PUCHAR)Irp->AssociatedIrp.SystemBuffer;
    PWWC_CONTROL_CONTEXT controlContext;
    NTSTATUS status;

    if (stack->Parameters.DeviceIoControl.InputBufferLength != WWC_FRAME_LENGTH
        || stack->Parameters.DeviceIoControl.OutputBufferLength != 0) {
        return STATUS_INVALID_PARAMETER;
    }
    if (frame == NULL) {
        return STATUS_ACCESS_DENIED;
    }
    if (operation == WWC_FRAME_OPERATION_READ_ONLY) {
        if (!wwc_is_read_only_frame(frame)) {
            return STATUS_ACCESS_DENIED;
        }
    }
    else if (operation == WWC_FRAME_OPERATION_WRITE) {
        if (!wwc_is_write_frame(frame)) {
            return STATUS_ACCESS_DENIED;
        }
    }
    else if (operation == WWC_FRAME_OPERATION_LISTEN_MODE) {
        if (!wwc_is_listen_mode_frame(frame)) {
            return STATUS_ACCESS_DENIED;
        }
    }
    else if (operation == WWC_FRAME_OPERATION_SAVE_PROFILE) {
        if (!wwc_is_save_profile_frame(frame)) {
            return STATUS_ACCESS_DENIED;
        }
    }
    else if (operation == WWC_FRAME_OPERATION_DRIVER_MODE) {
        if (!wwc_is_driver_mode_frame(frame)) {
            return STATUS_ACCESS_DENIED;
        }
    }
    else if (operation == WWC_FRAME_OPERATION_KKD_SETTING) {
        if (!wwc_is_kkd_setting_frame(frame)) {
            return STATUS_ACCESS_DENIED;
        }
    }
    else {
        return STATUS_ACCESS_DENIED;
    }

    controlContext = (PWWC_CONTROL_CONTEXT)ControlDevice->DeviceExtension;
    status = KeWaitForSingleObject(
        &controlContext->IoGate,
        Executive,
        KernelMode,
        FALSE,
        NULL);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    {
        LARGE_INTEGER now;
        LARGE_INTEGER remaining;

        KeQuerySystemTime(&now);
        if (controlContext->LastIoCompleted.QuadPart != 0
            && now.QuadPart < controlContext->LastIoCompleted.QuadPart) {
            remaining.QuadPart =
                controlContext->LastIoCompleted.QuadPart - now.QuadPart;
            while (remaining.QuadPart > 0) {
                KeDelayExecutionThread(
                    KernelMode,
                    FALSE,
                    &remaining);
                KeQuerySystemTime(&now);
                remaining.QuadPart =
                    controlContext->LastIoCompleted.QuadPart - now.QuadPart;
            }
        }
    }

    status = WwcSendValidatedFrameSerialized(
        ControlDevice,
        Irp,
        operation);
    KeQuerySystemTime(&controlContext->LastIoCompleted);
    controlContext->LastIoCompleted.QuadPart += WWC_IO_COOLDOWN_100NS;
    KeReleaseSemaphore(
        &controlContext->IoGate,
        IO_NO_INCREMENT,
        1,
        FALSE);
    return status;
}

static NTSTATUS WwcDeviceControl(PDEVICE_OBJECT DeviceObject, PIRP Irp)
{
    PWWC_CONTROL_CONTEXT context =
        (PWWC_CONTROL_CONTEXT)DeviceObject->DeviceExtension;
    PIO_STACK_LOCATION stack = IoGetCurrentIrpStackLocation(Irp);
    ULONG ioctl = stack->Parameters.DeviceIoControl.IoControlCode;
    NTSTATUS status;

    if (ioctl == WWC_IOCTL_GET_HID_OBSERVATIONS) {
        PWWC_HID_OBSERVATION_BATCH earlyBatch =
            (PWWC_HID_OBSERVATION_BATCH)Irp->AssociatedIrp.SystemBuffer;

        if (stack->Parameters.DeviceIoControl.OutputBufferLength
            >= sizeof(WWC_HID_OBSERVATION_BATCH) && earlyBatch != NULL) {
            earlyBatch->Count = 0;
            earlyBatch->Reserved = 0xABCD0000U
                | (context->HidRing.Count & 0xFFFFU);
        }
    }

    status = IoAcquireRemoveLock(&context->RemoveLock, Irp);
    if (!NT_SUCCESS(status)) {
        Irp->IoStatus.Status = status;
        Irp->IoStatus.Information = 0;
        IoCompleteRequest(Irp, IO_NO_INCREMENT);
        return status;
    }

    switch (ioctl) {
    case WWC_IOCTL_GET_ABI_VERSION:
        if (stack->Parameters.DeviceIoControl.OutputBufferLength < sizeof(ULONG)) {
            status = STATUS_BUFFER_TOO_SMALL;
            Irp->IoStatus.Information = 0;
        } else {
            *(PULONG)Irp->AssociatedIrp.SystemBuffer = WWC_ABI_VERSION;
            status = STATUS_SUCCESS;
            Irp->IoStatus.Information = sizeof(ULONG);
        }
        break;
    case WWC_IOCTL_SEND_READ_ONLY_FRAME:
        status = WwcSendValidatedFrame(
            DeviceObject,
            Irp,
            WWC_FRAME_OPERATION_READ_ONLY);
        Irp->IoStatus.Information = 0;
        break;
    case WWC_IOCTL_SEND_WRITE_FRAME:
        status = WwcSendValidatedFrame(
            DeviceObject,
            Irp,
            WWC_FRAME_OPERATION_WRITE);
        Irp->IoStatus.Information = 0;
        break;
    case WWC_IOCTL_SEND_LISTEN_MODE_FRAME:
        status = WwcSendValidatedFrame(
            DeviceObject,
            Irp,
            WWC_FRAME_OPERATION_LISTEN_MODE);
        Irp->IoStatus.Information = 0;
        break;
    case WWC_IOCTL_SEND_SAVE_PROFILE_FRAME:
        status = WwcSendValidatedFrame(
            DeviceObject,
            Irp,
            WWC_FRAME_OPERATION_SAVE_PROFILE);
        Irp->IoStatus.Information = 0;
        break;
    case WWC_IOCTL_SEND_DRIVER_MODE_FRAME:
        status = WwcSendValidatedFrame(
            DeviceObject,
            Irp,
            WWC_FRAME_OPERATION_DRIVER_MODE);
        Irp->IoStatus.Information = 0;
        break;
    case WWC_IOCTL_SEND_KKD_SETTING_FRAME:
        status = WwcSendValidatedFrame(
            DeviceObject,
            Irp,
            WWC_FRAME_OPERATION_KKD_SETTING);
        Irp->IoStatus.Information = 0;
        break;
    case WWC_IOCTL_GET_LAST_URB_STATUS:
        if (stack->Parameters.DeviceIoControl.OutputBufferLength
            < sizeof(WWC_LAST_URB_STATUS)) {
            status = STATUS_BUFFER_TOO_SMALL;
            Irp->IoStatus.Information = 0;
        } else {
            KIRQL irql;

            KeAcquireSpinLock(&context->StateLock, &irql);
            *(PWWC_LAST_URB_STATUS)Irp->AssociatedIrp.SystemBuffer =
                context->LastUrbStatus;
            KeReleaseSpinLock(&context->StateLock, irql);
            status = STATUS_SUCCESS;
            Irp->IoStatus.Information = sizeof(WWC_LAST_URB_STATUS);
        }
        break;
    case WWC_IOCTL_GET_INPUT_REPORTS:
        if (stack->Parameters.DeviceIoControl.OutputBufferLength
            < sizeof(WWC_INPUT_REPORT_BATCH)) {
            status = STATUS_BUFFER_TOO_SMALL;
            Irp->IoStatus.Information = 0;
        } else {
            PWWC_INPUT_REPORT_BATCH batch =
                (PWWC_INPUT_REPORT_BATCH)Irp->AssociatedIrp.SystemBuffer;
            PWWC_INPUT_RING ring = &context->InputRing;
            KIRQL irql;
            ULONG index;

            RtlZeroMemory(batch, sizeof(*batch));
            KeAcquireSpinLock(&ring->Lock, &irql);
            for (index = 0;
                 index < ring->Count && index < WWC_INPUT_BATCH_REPORTS;
                 ++index) {
                batch->Reports[index] =
                    ring->Reports[ring->ReadPosition];
                ring->ReadPosition =
                    (ring->ReadPosition + 1) % WWC_INPUT_RING_CAPACITY;
            }
            batch->Count = index;
            ring->Count -= index;
            KeReleaseSpinLock(&ring->Lock, irql);
            status = STATUS_SUCCESS;
            Irp->IoStatus.Information = sizeof(WWC_INPUT_REPORT_BATCH);
        }
        break;
    case WWC_IOCTL_GET_INPUT_CAPTURE_STATS:
        if (stack->Parameters.DeviceIoControl.OutputBufferLength
            < sizeof(WWC_INPUT_CAPTURE_STATS)) {
            status = STATUS_BUFFER_TOO_SMALL;
            Irp->IoStatus.Information = 0;
        } else {
            KIRQL irql;

            KeAcquireSpinLock(&context->StateLock, &irql);
            *(PWWC_INPUT_CAPTURE_STATS)Irp->AssociatedIrp.SystemBuffer =
                context->InputStats;
            KeReleaseSpinLock(&context->StateLock, irql);
            status = STATUS_SUCCESS;
            Irp->IoStatus.Information = sizeof(WWC_INPUT_CAPTURE_STATS);
        }
        break;
    case WWC_IOCTL_GET_HID_OBSERVATIONS:
        if (stack->Parameters.DeviceIoControl.OutputBufferLength
            < sizeof(WWC_HID_OBSERVATION_BATCH)) {
            status = STATUS_BUFFER_TOO_SMALL;
            Irp->IoStatus.Information = 0;
        }
        else {
            PWWC_HID_OBSERVATION_BATCH batch =
                (PWWC_HID_OBSERVATION_BATCH)Irp->AssociatedIrp.SystemBuffer;
            PWWC_HID_OBSERVATION_RING ring = &context->HidRing;
            KIRQL irql;
            ULONG index;

            RtlZeroMemory(batch, sizeof(*batch));
            KeAcquireSpinLock(&ring->Lock, &irql);
            context->HidStats.HidRingReads++;
            context->HidStats.HidRingCount = ring->Count;
            for (index = 0;
                 index < ring->Count
                    && index < WWC_HID_OBSERVATION_BATCH_CAPACITY;
                 ++index) {
                batch->Observations[index] =
                    ring->Observations[ring->ReadPosition];
                ring->ReadPosition =
                    (ring->ReadPosition + 1) % WWC_HID_OBSERVATION_BATCH_CAPACITY;
            }
            batch->Count = index;
            ring->Count -= index;
            batch->Reserved = 0xEE000000U
                | ((ring->WritePosition & 0xFFU) << 8)
                | (ring->Count & 0xFFU);
            KeReleaseSpinLock(&ring->Lock, irql);
            status = STATUS_SUCCESS;
            Irp->IoStatus.Information = sizeof(WWC_HID_OBSERVATION_BATCH);
        }
        break;
    case WWC_IOCTL_GET_HID_OBSERVATION_STATS:
        if (stack->Parameters.DeviceIoControl.OutputBufferLength
            < sizeof(WWC_HID_OBSERVATION_STATS)) {
            status = STATUS_BUFFER_TOO_SMALL;
            Irp->IoStatus.Information = 0;
        }
        else {
            KIRQL irql;

            KeAcquireSpinLock(&context->StateLock, &irql);
            *(PWWC_HID_OBSERVATION_STATS)Irp->AssociatedIrp.SystemBuffer =
                context->HidStats;
            KeReleaseSpinLock(&context->StateLock, irql);
            status = STATUS_SUCCESS;
            Irp->IoStatus.Information = sizeof(WWC_HID_OBSERVATION_STATS);
        }
        break;
    case WWC_IOCTL_GET_HID_IOCTL_TRACE:
        if (stack->Parameters.DeviceIoControl.OutputBufferLength
            < sizeof(WWC_HID_IOCTL_TRACE_BATCH)) {
            status = STATUS_BUFFER_TOO_SMALL;
            Irp->IoStatus.Information = 0;
        }
        else {
            PWWC_HID_IOCTL_TRACE_BATCH batch =
                (PWWC_HID_IOCTL_TRACE_BATCH)Irp->AssociatedIrp.SystemBuffer;
            PWWC_HID_IOCTL_TRACE_RING ring = &context->HidIoctlTrace;
            KIRQL irql;
            ULONG index;

            RtlZeroMemory(batch, sizeof(*batch));
            KeAcquireSpinLock(&ring->Lock, &irql);
            for (index = 0;
                 index < ring->Count
                    && index < WWC_HID_IOCTL_TRACE_CAPACITY;
                 ++index) {
                batch->Entries[index] =
                    ring->Entries[ring->ReadPosition];
                ring->ReadPosition =
                    (ring->ReadPosition + 1) % WWC_HID_IOCTL_TRACE_CAPACITY;
            }
            batch->Count = index;
            ring->Count -= index;
            KeReleaseSpinLock(&ring->Lock, irql);
            status = STATUS_SUCCESS;
            Irp->IoStatus.Information = sizeof(WWC_HID_IOCTL_TRACE_BATCH);
        }
        break;
    case WWC_IOCTL_SET_VENDOR_SUPPRESSION:
        if (stack->Parameters.DeviceIoControl.InputBufferLength
                != sizeof(WWC_VENDOR_SUPPRESSION_REQUEST)
            || stack->Parameters.DeviceIoControl.OutputBufferLength != 0) {
            status = STATUS_INVALID_PARAMETER;
            Irp->IoStatus.Information = 0;
        }
        else {
            PWWC_VENDOR_SUPPRESSION_REQUEST request =
                (PWWC_VENDOR_SUPPRESSION_REQUEST)
                    Irp->AssociatedIrp.SystemBuffer;
            uint32_t effectiveMask = 0;

            if (request == NULL
                || !wwc_get_vendor_suppression_fields(
                    request->Enable,
                    request->Mask,
                    &effectiveMask)) {
                status = STATUS_INVALID_PARAMETER;
            }
            else if (effectiveMask != 0
                && !WwcHidFilterPresent(context, WWC_TARGET_SLOT_MI_02)) {
                status = STATUS_DEVICE_NOT_READY;
            }
            else {
                if (effectiveMask != 0) {
                    LONG64 now = (LONG64)KeQueryInterruptTime();

                    InterlockedExchange64(
                        &context->SuppressionLastHeartbeat, now);
                    InterlockedExchange64(
                        &context->SuppressionDeadline,
                        now + WWC_SUPPRESSION_TIMEOUT_100NS);
                    InterlockedExchange(
                        &context->SuppressionMask, (LONG)effectiveMask);
                    InterlockedExchange(
                        &context->SuppressionEnabled, 1);
                }
                else {
                    WwcDisableSuppression(context);
                }
                status = STATUS_SUCCESS;
            }
            Irp->IoStatus.Information = 0;
        }
        break;
    case WWC_IOCTL_SUPPRESSION_HEARTBEAT:
        if (stack->Parameters.DeviceIoControl.InputBufferLength != 0
            || stack->Parameters.DeviceIoControl.OutputBufferLength != 0) {
            status = STATUS_INVALID_PARAMETER;
            Irp->IoStatus.Information = 0;
        }
        else {
            LONG64 now = (LONG64)KeQueryInterruptTime();

            InterlockedExchange64(
                &context->SuppressionLastHeartbeat, now);
            if (InterlockedCompareExchange(
                    &context->SuppressionEnabled, 0, 0) != 0) {
                InterlockedExchange64(
                    &context->SuppressionDeadline,
                    now + WWC_SUPPRESSION_TIMEOUT_100NS);
            }
            status = STATUS_SUCCESS;
            Irp->IoStatus.Information = 0;
        }
        break;
    case WWC_IOCTL_GET_SUPPRESSION_STATE:
        if (stack->Parameters.DeviceIoControl.OutputBufferLength
            < sizeof(WWC_SUPPRESSION_STATE)) {
            status = STATUS_BUFFER_TOO_SMALL;
            Irp->IoStatus.Information = 0;
        }
        else {
            PWWC_SUPPRESSION_STATE state =
                (PWWC_SUPPRESSION_STATE)Irp->AssociatedIrp.SystemBuffer;
            LONG enabled = InterlockedCompareExchange(
                &context->SuppressionEnabled, 0, 0);
            LONG mask = InterlockedCompareExchange(
                &context->SuppressionMask, 0, 0);
            LONG active = WwcSuppressionEffectiveMask(context);

            state->Enabled = enabled != 0 ? 1U : 0U;
            state->Mask = (ULONG)mask;
            state->Active = active != 0 ? 1U : 0U;
            status = STATUS_SUCCESS;
            Irp->IoStatus.Information = sizeof(WWC_SUPPRESSION_STATE);
        }
        break;
    case WWC_IOCTL_RESET_CONTROL_PIPE:
        status = WwcResetControlPipe(context);
        Irp->IoStatus.Information = 0;
        break;
    case WWC_IOCTL_SET_FIRMWARE_KEY_SUPPRESSION:
        if (stack->Parameters.DeviceIoControl.InputBufferLength
                != sizeof(WWC_FIRMWARE_SUPPRESSION_REQUEST)
            || stack->Parameters.DeviceIoControl.OutputBufferLength != 0) {
            status = STATUS_INVALID_PARAMETER;
            Irp->IoStatus.Information = 0;
        }
        else {
            PWWC_FIRMWARE_SUPPRESSION_REQUEST request =
                (PWWC_FIRMWARE_SUPPRESSION_REQUEST)
                    Irp->AssociatedIrp.SystemBuffer;

            if (request == NULL
                || !wwc_vendor_suppression_mask_is_valid(
                    request->VendorMask)) {
                status = STATUS_INVALID_PARAMETER;
            }
            else if (request->Enable != 0
                && request->VendorMask != 0
                && !WwcHidFilterPresent(context, WWC_TARGET_SLOT_VKBD)) {
                status = STATUS_DEVICE_NOT_READY;
            }
            else if (request->Enable != 0 && request->VendorMask != 0) {
                InterlockedExchange(
                    &context->FirmwareVendorMask, (LONG)request->VendorMask);
                InterlockedExchange64(&context->FirmwareDeadline, 0);
                InterlockedExchange(&context->FirmwareEnabled, 1);
                status = STATUS_SUCCESS;
            }
            else {
                WwcDisableFirmwareSuppression(context);
                status = STATUS_SUCCESS;
            }
            Irp->IoStatus.Information = 0;
        }
        break;
    case WWC_IOCTL_FIRMWARE_SUPPRESSION_HEARTBEAT:
        if (stack->Parameters.DeviceIoControl.InputBufferLength != 0
            || stack->Parameters.DeviceIoControl.OutputBufferLength != 0) {
            status = STATUS_INVALID_PARAMETER;
            Irp->IoStatus.Information = 0;
        }
        else {
            if (InterlockedCompareExchange(
                    &context->FirmwareEnabled, 0, 0) != 0
                && InterlockedCompareExchange64(
                    &context->FirmwareDeadline, 0, 0) != 0) {
                InterlockedExchange64(
                    &context->FirmwareDeadline,
                    (LONG64)KeQueryInterruptTime()
                        + WWC_FIRMWARE_SUPPRESSION_TIMEOUT_100NS);
            }
            status = STATUS_SUCCESS;
            Irp->IoStatus.Information = 0;
        }
        break;
    case WWC_IOCTL_GET_FIRMWARE_SUPPRESSION_STATE:
        if (stack->Parameters.DeviceIoControl.OutputBufferLength
            < sizeof(WWC_FIRMWARE_SUPPRESSION_STATE)) {
            status = STATUS_BUFFER_TOO_SMALL;
            Irp->IoStatus.Information = 0;
        }
        else {
            PWWC_FIRMWARE_SUPPRESSION_STATE state =
                (PWWC_FIRMWARE_SUPPRESSION_STATE)
                    Irp->AssociatedIrp.SystemBuffer;
            KIRQL irql;

            state->Enabled = InterlockedCompareExchange(
                &context->FirmwareEnabled, 0, 0) != 0 ? 1U : 0U;
            state->VendorMask = (ULONG)InterlockedCompareExchange(
                &context->FirmwareVendorMask, 0, 0);
            state->Active = WwcFirmwareSuppressionActive(context) ? 1U : 0U;
            KeAcquireSpinLock(&context->StateLock, &irql);
            state->SuppressedReports = context->FirmwareSuppressedReports;
            KeReleaseSpinLock(&context->StateLock, irql);
            status = STATUS_SUCCESS;
            Irp->IoStatus.Information =
                sizeof(WWC_FIRMWARE_SUPPRESSION_STATE);
        }
        break;
    default:
        status = STATUS_INVALID_DEVICE_REQUEST;
        Irp->IoStatus.Information = 0;
        break;
    }

    Irp->IoStatus.Status = status;
    IoReleaseRemoveLock(&context->RemoveLock, Irp);
    IoCompleteRequest(Irp, IO_NO_INCREMENT);
    return status;
}

static NTSTATUS WwcControlCreateClose(PDEVICE_OBJECT DeviceObject, PIRP Irp)
{
    PWWC_CONTROL_CONTEXT context =
        (PWWC_CONTROL_CONTEXT)DeviceObject->DeviceExtension;
    NTSTATUS status = IoAcquireRemoveLock(&context->RemoveLock, Irp);

    if (NT_SUCCESS(status)
        && IoGetCurrentIrpStackLocation(Irp)->MajorFunction
            == IRP_MJ_CREATE) {
        InterlockedIncrement(&context->ControlHandleCount);
    }
    Irp->IoStatus.Status = status;
    Irp->IoStatus.Information = 0;
    if (NT_SUCCESS(status)) {
        IoReleaseRemoveLock(&context->RemoveLock, Irp);
    }
    IoCompleteRequest(Irp, IO_NO_INCREMENT);
    return status;
}

static NTSTATUS WwcControlCleanup(PDEVICE_OBJECT DeviceObject, PIRP Irp)
{
    PWWC_CONTROL_CONTEXT context =
        (PWWC_CONTROL_CONTEXT)DeviceObject->DeviceExtension;
    NTSTATUS status = IoAcquireRemoveLock(&context->RemoveLock, Irp);

    if (NT_SUCCESS(status)) {
        if (InterlockedDecrement(&context->ControlHandleCount) <= 0) {
            WwcDisableSuppression(context);
            WwcDisableFirmwareSuppression(context);
        }
        IoReleaseRemoveLock(&context->RemoveLock, Irp);
    }
    Irp->IoStatus.Status = status;
    Irp->IoStatus.Information = 0;
    IoCompleteRequest(Irp, IO_NO_INCREMENT);
    return status;
}

static NTSTATUS WwcCreateControlDevice(PDRIVER_OBJECT DriverObject)
{
    DECLARE_CONST_UNICODE_STRING(
        controlSddl,
        L"D:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;GRGW;;;BU)");
    UNICODE_STRING deviceName;
    UNICODE_STRING symbolicLinkName;
    PDEVICE_OBJECT device = NULL;
    PWWC_CONTROL_CONTEXT context;
    NTSTATUS status;

    RtlInitUnicodeString(&deviceName, L"\\Device\\WowWirelessControl");
    status = IoCreateDeviceSecure(
        DriverObject,
        sizeof(WWC_CONTROL_CONTEXT),
        &deviceName,
        WWC_DEVICE_TYPE,
        FILE_DEVICE_SECURE_OPEN,
        FALSE,
        &controlSddl,
        NULL,
        &device);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    context = (PWWC_CONTROL_CONTEXT)device->DeviceExtension;
    RtlZeroMemory(context, sizeof(*context));
    context->Header.Signature = WWC_CONTEXT_SIGNATURE;
    context->Header.Kind = WWC_DEVICE_KIND_CONTROL;
    KeInitializeSpinLock(&context->StateLock);
    KeInitializeSpinLock(&context->InputRing.Lock);
    KeInitializeSpinLock(&context->HidRing.Lock);
    KeInitializeSpinLock(&context->HidIoctlTrace.Lock);
    KeInitializeSemaphore(&context->IoGate, 1, 1);
    IoInitializeRemoveLock(&context->RemoveLock, WWC_POOL_TAG, 0, 0);
    KeInitializeTimerEx(&context->SuppressionTimer, NotificationTimer);
    KeInitializeDpc(&context->SuppressionDpc, WwcSuppressionDpcRoutine, NULL);
    {
        LARGE_INTEGER dueTime;

        dueTime.QuadPart = -WWC_SUPPRESSION_TIMER_PERIOD_100NS;
        KeSetTimerEx(
            &context->SuppressionTimer,
            dueTime,
            (LONG)(WWC_SUPPRESSION_TIMER_PERIOD_100NS / 10000),
            &context->SuppressionDpc);
    }
    device->Flags |= DO_BUFFERED_IO;

    RtlInitUnicodeString(&symbolicLinkName, WWC_SYMBOLIC_LINK_NAME);
    status = IoCreateSymbolicLink(&symbolicLinkName, &deviceName);
    if (!NT_SUCCESS(status)) {
        IoDeleteDevice(device);
        return status;
    }

    device->Flags &= ~DO_DEVICE_INITIALIZING;
    {
        KIRQL irql;

        KeAcquireSpinLock(&g_ControlStateLock, &irql);
        g_ControlDevice = device;
        KeReleaseSpinLock(&g_ControlStateLock, irql);
    }
    return STATUS_SUCCESS;
}

static VOID WwcUnload(PDRIVER_OBJECT DriverObject)
{
    PDEVICE_OBJECT controlDevice;
    KIRQL irql;

    KeAcquireSpinLock(&g_ControlStateLock, &irql);
    controlDevice = g_ControlDevice;
    g_ControlDevice = NULL;
    KeReleaseSpinLock(&g_ControlStateLock, irql);
    if (controlDevice != NULL) {
        PWWC_CONTROL_CONTEXT context =
            (PWWC_CONTROL_CONTEXT)controlDevice->DeviceExtension;
        UNICODE_STRING symbolicLinkName;

        IoAcquireRemoveLock(&context->RemoveLock, DriverObject);
        IoReleaseRemoveLockAndWait(&context->RemoveLock, DriverObject);
        WwcDisableSuppression(context);
        WwcDisableFirmwareSuppression(context);
        KeCancelTimer(&context->SuppressionTimer);
        KeFlushQueuedDpcs();
        RtlInitUnicodeString(&symbolicLinkName, WWC_SYMBOLIC_LINK_NAME);
        IoDeleteSymbolicLink(&symbolicLinkName);
        IoDeleteDevice(controlDevice);
    }
}

NTSTATUS DriverEntry(
    PDRIVER_OBJECT DriverObject,
    PUNICODE_STRING RegistryPath)
{
    ULONG index;
    NTSTATUS status;

    UNREFERENCED_PARAMETER(RegistryPath);

    KeInitializeSpinLock(&g_ControlStateLock);
    for (index = 0; index <= IRP_MJ_MAXIMUM_FUNCTION; ++index) {
        DriverObject->MajorFunction[index] = WwcDispatch;
    }
    DriverObject->DriverUnload = WwcUnload;
    DriverObject->DriverExtension->AddDevice = WwcAddDevice;

    status = WwcCreateControlDevice(DriverObject);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    return STATUS_SUCCESS;
}

static NTSTATUS WwcDispatch(PDEVICE_OBJECT DeviceObject, PIRP Irp)
{
    PWWC_CONTEXT_HEADER header = (PWWC_CONTEXT_HEADER)DeviceObject->DeviceExtension;

    if (header != NULL
        && header->Signature == WWC_CONTEXT_SIGNATURE
        && header->Kind == WWC_DEVICE_KIND_CONTROL) {
        switch (IoGetCurrentIrpStackLocation(Irp)->MajorFunction) {
        case IRP_MJ_CREATE:
        case IRP_MJ_CLOSE:
            return WwcControlCreateClose(DeviceObject, Irp);
        case IRP_MJ_CLEANUP:
            return WwcControlCleanup(DeviceObject, Irp);
        case IRP_MJ_DEVICE_CONTROL:
            return WwcDeviceControl(DeviceObject, Irp);
        default:
            Irp->IoStatus.Status = STATUS_INVALID_DEVICE_REQUEST;
            Irp->IoStatus.Information = 0;
            IoCompleteRequest(Irp, IO_NO_INCREMENT);
            return STATUS_INVALID_DEVICE_REQUEST;
        }
    }

    if (header != NULL
        && header->Signature == WWC_CONTEXT_SIGNATURE
        && header->Kind == WWC_DEVICE_KIND_FILTER
        && ((PWWC_FILTER_CONTEXT)header)->IsHidUpperFilter) {
        if (IoGetCurrentIrpStackLocation(Irp)->MajorFunction == IRP_MJ_PNP) {
            return WwcHidPnp(DeviceObject, Irp);
        }
        return WwcHidForwardIrp(DeviceObject, Irp);
    }

    if (IoGetCurrentIrpStackLocation(Irp)->MajorFunction == IRP_MJ_PNP) {
        return WwcPnp(DeviceObject, Irp);
    }
    return WwcForwardIrp(DeviceObject, Irp);
}

