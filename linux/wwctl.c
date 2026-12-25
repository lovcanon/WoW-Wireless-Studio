#include <signal.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

#include "ww_transport.h"

static volatile sig_atomic_t wwctl_stop;

static void wwctl_on_signal(int signal_number)
{
    (void)signal_number;
    wwctl_stop = 1;
}

static const char *wwctl_rf_name(uint8_t mode, uint8_t status)
{
    if (mode == 0 && status == 0) {
        return "no-status";
    }
    switch (status) {
    case 0: return "idle";
    case 1: return "connected";
    case 2: return "active";
    case 3: return "pairing";
    default: return "unknown";
    }
}

static int wwctl_print_status(
    const wwc_core_transport *transport,
    int product_id,
    int json)
{
    uint8_t charge_mode = 0;
    uint8_t battery_status = 0;
    uint8_t rf_mode = 0;
    uint8_t rf_status = 0;
    int percent;
    int result = wwc_core_read_status_pair(
        transport, &charge_mode, &battery_status, &rf_mode, &rf_status);

    if (result != WWC_CORE_OK) {
        fprintf(stderr, "Status query failed (%d).\n", result);
        return 1;
    }
    percent = wwc_core_battery_percent(charge_mode, battery_status);
    if (json) {
        printf(
            "{\"productId\":%d,\"chargeMode\":%u,\"batteryStatus\":%u,"
            "\"batteryPercent\":%d,\"charging\":%s,"
            "\"rfMode\":%u,\"rfStatus\":%u}\n",
            product_id,
            charge_mode,
            battery_status,
            percent,
            wwc_core_is_charging(charge_mode) ? "true" : "false",
            rf_mode,
            rf_status);
    }
    else {
        printf("Device:   1038:%04x\n", product_id);
        if (percent >= 0) {
            printf("Battery:  %d%%\n", percent);
        }
        else {
            printf("Battery:  unknown (chargeMode=%u batteryStatus=%u)\n",
                charge_mode, battery_status);
        }
        printf("Charging: %s\n",
            wwc_core_is_charging(charge_mode) ? "yes" : "no");
        printf("RF:       %s (mode=%u status=%u)\n",
            wwctl_rf_name(rf_mode, rf_status), rf_mode, rf_status);
    }
    return 0;
}

static int wwctl_print_settings(
    const wwc_core_transport *transport,
    int product_id,
    int json)
{
    uint32_t cpi1 = 0;
    uint32_t cpi2 = 0;
    uint32_t polling = 0;
    uint8_t brightness = 0;
    int result;

    result = wwc_core_read_dpi(transport, 1, &cpi1);
    if (result == WWC_CORE_OK) {
        result = wwc_core_read_dpi(transport, 2, &cpi2);
    }
    if (result == WWC_CORE_OK) {
        result = wwc_core_read_polling_rate(transport, &polling);
    }
    if (result == WWC_CORE_OK) {
        result = wwc_core_read_brightness(transport, &brightness);
    }
    if (result != WWC_CORE_OK) {
        fprintf(stderr, "Settings query failed (%d).\n", result);
        return 1;
    }
    if (json) {
        printf(
            "{\"productId\":%d,\"cpi1\":%u,\"cpi2\":%u,"
            "\"pollingRate\":%u,\"brightness\":%u}\n",
            product_id, cpi1, cpi2, polling, brightness);
    }
    else {
        printf("CPI 1:      %u\n", cpi1);
        printf("CPI 2:      %u\n", cpi2);
        printf("Polling:    %u Hz\n", polling);
        printf("Brightness: %u\n", brightness);
        printf("Note: lift distance and pulsation have no read-back query.\n");
    }
    return 0;
}

static int wwctl_apply_setting(
    const wwc_core_transport *transport,
    const char *name,
    const char *value_text)
{
    char *end = NULL;
    unsigned long value;
    int result;

    value = strtoul(value_text, &end, 10);
    if (end == value_text || *end != '\0') {
        fprintf(stderr, "Invalid value: %s\n", value_text);
        return 1;
    }
    if (strcmp(name, "dpi1") == 0) {
        result = wwc_core_write_dpi(transport, 1, (uint32_t)value);
    }
    else if (strcmp(name, "dpi2") == 0) {
        result = wwc_core_write_dpi(transport, 2, (uint32_t)value);
    }
    else if (strcmp(name, "polling") == 0) {
        result = wwc_core_write_polling_rate(transport, (uint32_t)value);
    }
    else if (strcmp(name, "lift") == 0) {
        result = wwc_core_write_lift_distance(transport, (uint32_t)value);
    }
    else if (strcmp(name, "brightness") == 0) {
        result = wwc_core_write_brightness(transport, 1, (uint32_t)value);
    }
    else if (strcmp(name, "pulsation") == 0) {
        result = wwc_core_write_pulsation(transport, 1, (uint32_t)value);
    }
    else {
        fprintf(stderr, "Unknown setting: %s\n", name);
        return 1;
    }
    if (result == WWC_CORE_ERR_ARGUMENT) {
        fprintf(stderr, "Value out of range for %s.\n", name);
        return 1;
    }
    if (result != WWC_CORE_OK) {
        fprintf(stderr, "Write failed (%d).\n", result);
        return 1;
    }
    printf("Applied %s=%lu\n", name, value);
    return 0;
}

static void wwctl_usage(void)
{
    printf(
        "Usage: wwctl <command> [args]\n"
        "  status [--json]                 battery / charging / RF state\n"
        "  get [--json]                    readable device settings\n"
        "  set <name> <value>              dpi1 dpi2 polling lift brightness pulsation\n"
        "  monitor [seconds]               poll status until Ctrl+C (default 30s)\n"
        "Examples:\n"
        "  wwctl status\n"
        "  wwctl set dpi1 1600\n"
        "  wwctl set polling 1000\n");
}

int main(int argc, char **argv)
{
    ww_transport_device device;
    wwc_core_transport transport;
    int json = 0;
    int exit_code = 1;
    const char *command;

    if (argc < 2) {
        wwctl_usage();
        return 1;
    }
    command = argv[1];
    if (strcmp(command, "help") == 0 || strcmp(command, "--help") == 0) {
        wwctl_usage();
        return 0;
    }
    json = (argc > 2 && strcmp(argv[2], "--json") == 0)
        || (argc > 3 && strcmp(argv[3], "--json") == 0);

    if (!ww_transport_open(&device)) {
        return 1;
    }
    ww_transport_init(&device, &transport);

    if (strcmp(command, "status") == 0) {
        exit_code = wwctl_print_status(&transport, device.product_id, json);
    }
    else if (strcmp(command, "get") == 0) {
        exit_code = wwctl_print_settings(&transport, device.product_id, json);
    }
    else if (strcmp(command, "set") == 0 && argc >= 4) {
        exit_code = wwctl_apply_setting(&transport, argv[2], argv[3]);
    }
    else if (strcmp(command, "monitor") == 0) {
        unsigned int interval = 30;

        if (argc > 2 && strcmp(argv[2], "--json") != 0) {
            interval = (unsigned int)strtoul(argv[2], NULL, 10);
            if (interval == 0) {
                interval = 30;
            }
        }
        signal(SIGINT, wwctl_on_signal);
        signal(SIGTERM, wwctl_on_signal);
        exit_code = 0;
        while (!wwctl_stop) {
            unsigned int slept = 0;

            if (wwctl_print_status(&transport, device.product_id, json) != 0) {
                exit_code = 1;
            }
            fflush(stdout);
            while (!wwctl_stop && slept < interval) {
                sleep(1);
                slept += 1;
            }
        }
    }
    else {
        wwctl_usage();
    }

    ww_transport_close(&device);
    return exit_code;
}
