#include <gtk/gtk.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "ww_transport.h"

#ifndef G_APPLICATION_DEFAULT_FLAGS
#define G_APPLICATION_DEFAULT_FLAGS G_APPLICATION_FLAGS_NONE
#endif

typedef struct WwSettings {
    int cpi1;
    int cpi2;
    int polling;
    int lift;
    int brightness;
    int pulsation;
} WwSettings;

enum WwOperation {
    WW_OP_STATUS,
    WW_OP_READ,
    WW_OP_APPLY
};

typedef struct WwApp {
    GtkApplication *application;
    GtkWidget *window;
    GtkWidget *device_label;
    GtkWidget *battery_bar;
    GtkWidget *connection_label;
    GtkWidget *rf_label;
    GtkWidget *error_label;
    GtkWidget *cpi1_spin;
    GtkWidget *cpi2_spin;
    GtkWidget *lift_spin;
    GtkWidget *polling_drop;
    GtkWidget *brightness_drop;
    GtkWidget *pulsation_drop;
    GtkWidget *refresh_button;
    GtkWidget *read_button;
    GtkWidget *apply_button;
    ww_transport_device device;
    wwc_core_transport transport;
    gboolean device_open;
    GMutex device_mutex;
    gboolean busy;
} WwApp;

typedef struct WwJob {
    WwApp *app;
    int operation;
    WwSettings snapshot;
    WwSettings read_back;
    int result;
    int not_found;
    int product_id;
    uint8_t charge_mode;
    uint8_t battery_status;
    uint8_t rf_mode;
    uint8_t rf_status;
} WwJob;

static const int polling_values[] = {125, 250, 500, 1000};

static WwSettings ww_default_settings(void)
{
    WwSettings settings;

    settings.cpi1 = 1600;
    settings.cpi2 = 3200;
    settings.polling = 1000;
    settings.lift = 3;
    settings.brightness = 4;
    settings.pulsation = 1;
    return settings;
}

static char *ww_settings_path(void)
{
    char *directory = g_build_filename(
        g_get_user_config_dir(), "WoWWirelessStudio", NULL);
    char *path;

    g_mkdir_with_parents(directory, 0700);
    path = g_build_filename(directory, "settings.ini", NULL);
    g_free(directory);
    return path;
}

static int ww_key_int(
    GKeyFile *key_file,
    const char *key,
    int fallback,
    int minimum,
    int maximum)
{
    int value = g_key_file_get_integer(
        key_file, "settings", key, NULL);

    if (value < minimum || value > maximum) {
        return fallback;
    }
    return value;
}

static WwSettings ww_load_settings(void)
{
    WwSettings settings = ww_default_settings();
    GKeyFile *key_file = g_key_file_new();
    char *path = ww_settings_path();

    if (g_key_file_load_from_file(key_file, path, G_KEY_FILE_NONE, NULL)) {
        settings.cpi1 = ww_key_int(key_file, "cpi1", settings.cpi1, 100, 10000);
        settings.cpi2 = ww_key_int(key_file, "cpi2", settings.cpi2, 100, 10000);
        settings.polling = ww_key_int(
            key_file, "polling", settings.polling, 125, 1000);
        settings.lift = ww_key_int(key_file, "lift", settings.lift, 1, 5);
        settings.brightness = ww_key_int(
            key_file, "brightness", settings.brightness, 1, 4);
        settings.pulsation = ww_key_int(
            key_file, "pulsation", settings.pulsation, 1, 4);
    }
    g_key_file_free(key_file);
    g_free(path);
    return settings;
}

static void ww_save_settings(WwSettings settings)
{
    GKeyFile *key_file = g_key_file_new();
    char *path = ww_settings_path();

    g_key_file_set_integer(key_file, "settings", "cpi1", settings.cpi1);
    g_key_file_set_integer(key_file, "settings", "cpi2", settings.cpi2);
    g_key_file_set_integer(key_file, "settings", "polling", settings.polling);
    g_key_file_set_integer(key_file, "settings", "lift", settings.lift);
    g_key_file_set_integer(
        key_file, "settings", "brightness", settings.brightness);
    g_key_file_set_integer(
        key_file, "settings", "pulsation", settings.pulsation);
    g_key_file_save_to_file(key_file, path, NULL);
    g_key_file_free(key_file);
    g_free(path);
}

static int ww_polling_index(int hertz)
{
    size_t index;

    for (index = 0; index < G_N_ELEMENTS(polling_values); ++index) {
        if (polling_values[index] == hertz) {
            return (int)index;
        }
    }
    return 3;
}

static WwSettings ww_ui_settings(WwApp *app)
{
    WwSettings settings;
    unsigned int selected;

    settings.cpi1 = gtk_spin_button_get_value_as_int(
        GTK_SPIN_BUTTON(app->cpi1_spin));
    settings.cpi2 = gtk_spin_button_get_value_as_int(
        GTK_SPIN_BUTTON(app->cpi2_spin));
    selected = gtk_drop_down_get_selected(GTK_DROP_DOWN(app->polling_drop));
    settings.polling = selected < G_N_ELEMENTS(polling_values)
        ? polling_values[selected]
        : 1000;
    settings.lift = gtk_spin_button_get_value_as_int(
        GTK_SPIN_BUTTON(app->lift_spin));
    selected = gtk_drop_down_get_selected(GTK_DROP_DOWN(app->brightness_drop));
    settings.brightness = (int)selected + 1;
    selected = gtk_drop_down_get_selected(GTK_DROP_DOWN(app->pulsation_drop));
    settings.pulsation = (int)selected + 1;
    return settings;
}

static void ww_ui_set_settings(WwApp *app, WwSettings settings)
{
    gtk_spin_button_set_value(GTK_SPIN_BUTTON(app->cpi1_spin), settings.cpi1);
    gtk_spin_button_set_value(GTK_SPIN_BUTTON(app->cpi2_spin), settings.cpi2);
    gtk_drop_down_set_selected(
        GTK_DROP_DOWN(app->polling_drop), ww_polling_index(settings.polling));
    gtk_spin_button_set_value(GTK_SPIN_BUTTON(app->lift_spin), settings.lift);
    gtk_drop_down_set_selected(
        GTK_DROP_DOWN(app->brightness_drop), settings.brightness - 1);
    gtk_drop_down_set_selected(
        GTK_DROP_DOWN(app->pulsation_drop), settings.pulsation - 1);
}

static void ww_ui_set_status(WwApp *app, const WwJob *job)
{
    int percent = wwc_core_battery_percent(
        job->charge_mode, job->battery_status);
    int charging = wwc_core_is_charging(job->charge_mode);
    char text[128];
    const char *connection;
    const char *rf;

    if (percent >= 0) {
        snprintf(
            text, sizeof(text),
            charging ? "电量 %d%%（充电中）" : "电量 %d%%", percent);
        gtk_progress_bar_set_fraction(
            GTK_PROGRESS_BAR(app->battery_bar), percent / 100.0);
    }
    else if (job->charge_mode == 0 || job->charge_mode == 8) {
        snprintf(text, sizeof(text), "电量未知（充电器错误）");
        gtk_progress_bar_set_fraction(GTK_PROGRESS_BAR(app->battery_bar), 0);
    }
    else {
        snprintf(
            text, sizeof(text), "电量代码 %u（未识别）", job->battery_status);
        gtk_progress_bar_set_fraction(GTK_PROGRESS_BAR(app->battery_bar), 0);
    }
    gtk_progress_bar_set_text(GTK_PROGRESS_BAR(app->battery_bar), text);

    if (job->charge_mode == 2) {
        connection = "连接：有线 / 充电中";
    }
    else if (job->charge_mode == 1 || job->charge_mode == 4
        || job->rf_mode > 0) {
        connection = "连接：无线";
    }
    else {
        connection = "连接：已连接";
    }
    gtk_label_set_text(GTK_LABEL(app->connection_label), connection);

    if (job->rf_mode == 0 && job->rf_status == 0) {
        rf = "RF：无状态";
    }
    else {
        switch (job->rf_status) {
        case 0: rf = "RF：空闲"; break;
        case 1: rf = "RF：已连接"; break;
        case 2: rf = "RF：活动"; break;
        case 3: rf = "RF：配对中"; break;
        default: rf = "RF：未知代码"; break;
        }
    }
    gtk_label_set_text(GTK_LABEL(app->rf_label), rf);

    snprintf(
        text, sizeof(text), "设备：1038:%04x", job->product_id);
    gtk_label_set_text(GTK_LABEL(app->device_label), text);
}

static void ww_ui_set_disconnected(WwApp *app)
{
    gtk_progress_bar_set_fraction(GTK_PROGRESS_BAR(app->battery_bar), 0);
    gtk_progress_bar_set_text(GTK_PROGRESS_BAR(app->battery_bar), "未连接");
    gtk_label_set_text(GTK_LABEL(app->connection_label), "连接：未连接");
    gtk_label_set_text(GTK_LABEL(app->rf_label), "RF：无数据");
    gtk_label_set_text(GTK_LABEL(app->device_label), "设备：—");
}

static const char *ww_error_text(const WwJob *job)
{
    if (job->not_found) {
        return "未找到接收器（VID 1038 / PID 1332 或 1330）。"
               "请确认已插入，并安装 linux/99-wow-wireless.rules。";
    }
    switch (job->result) {
    case WWC_CORE_ERR_TIMEOUT:
        return "设备未响应查询，稍后自动重试。";
    case WWC_CORE_ERR_ARGUMENT:
        return "设置值超出设备允许范围。";
    case WWC_CORE_ERR_PROTOCOL:
        return "设备返回了无法识别的数据。";
    default:
        return "与设备通信失败，稍后自动重试。";
    }
}

static gboolean ww_job_finished(gpointer data)
{
    WwJob *job = (WwJob *)data;
    WwApp *app = job->app;

    app->busy = FALSE;
    gtk_widget_set_sensitive(app->refresh_button, TRUE);
    gtk_widget_set_sensitive(app->read_button, TRUE);
    gtk_widget_set_sensitive(app->apply_button, TRUE);

    if (job->result == WWC_CORE_OK) {
        ww_ui_set_status(app, job);
        if (job->operation == WW_OP_READ) {
            ww_ui_set_settings(app, job->read_back);
            ww_save_settings(job->read_back);
        }
        else if (job->operation == WW_OP_APPLY) {
            ww_save_settings(job->snapshot);
        }
        gtk_label_set_text(GTK_LABEL(app->error_label), "");
        gtk_widget_set_visible(app->error_label, FALSE);
    }
    else {
        char *markup = g_markup_printf_escaped(
            "<span foreground=\"orange\">%s</span>", ww_error_text(job));

        gtk_label_set_markup(GTK_LABEL(app->error_label), markup);
        gtk_widget_set_visible(app->error_label, TRUE);
        g_free(markup);
        if (job->not_found || job->result == WWC_CORE_ERR_TRANSPORT) {
            ww_ui_set_disconnected(app);
        }
    }
    g_free(job);
    return G_SOURCE_REMOVE;
}

static int ww_job_read_settings(WwApp *app, WwJob *job)
{
    uint32_t cpi = 0;
    uint32_t hertz = 0;
    uint8_t brightness = 0;
    int result;

    job->read_back = job->snapshot;
    result = wwc_core_read_dpi(&app->transport, 1, &cpi);
    if (result == WWC_CORE_OK) {
        job->read_back.cpi1 = (int)cpi;
        result = wwc_core_read_dpi(&app->transport, 2, &cpi);
    }
    if (result == WWC_CORE_OK) {
        job->read_back.cpi2 = (int)cpi;
        result = wwc_core_read_polling_rate(&app->transport, &hertz);
    }
    if (result == WWC_CORE_OK) {
        job->read_back.polling = (int)hertz;
        result = wwc_core_read_brightness(&app->transport, &brightness);
    }
    if (result == WWC_CORE_OK) {
        job->read_back.brightness = brightness;
    }
    return result;
}

static int ww_job_apply_settings(WwApp *app, const WwSettings *settings)
{
    int result;

    result = wwc_core_write_dpi(&app->transport, 1, (uint32_t)settings->cpi1);
    if (result == WWC_CORE_OK) {
        result = wwc_core_write_dpi(
            &app->transport, 2, (uint32_t)settings->cpi2);
    }
    if (result == WWC_CORE_OK) {
        result = wwc_core_write_polling_rate(
            &app->transport, (uint32_t)settings->polling);
    }
    if (result == WWC_CORE_OK) {
        result = wwc_core_write_lift_distance(
            &app->transport, (uint32_t)settings->lift);
    }
    if (result == WWC_CORE_OK) {
        result = wwc_core_write_brightness(
            &app->transport, 1, (uint32_t)settings->brightness);
    }
    if (result == WWC_CORE_OK) {
        result = wwc_core_write_pulsation(
            &app->transport, 1, (uint32_t)settings->pulsation);
    }
    return result;
}

static gpointer ww_worker_thread(gpointer data)
{
    WwJob *job = (WwJob *)data;
    WwApp *app = job->app;

    g_mutex_lock(&app->device_mutex);
    if (!app->device_open) {
        if (!ww_transport_open(&app->device)) {
            job->not_found = 1;
            job->result = WWC_CORE_ERR_TRANSPORT;
            g_mutex_unlock(&app->device_mutex);
            g_idle_add(ww_job_finished, job);
            return NULL;
        }
        ww_transport_init(&app->device, &app->transport);
        app->device_open = TRUE;
    }
    job->product_id = app->device.product_id;

    if (job->operation == WW_OP_APPLY) {
        job->result = ww_job_apply_settings(app, &job->snapshot);
    }
    else if (job->operation == WW_OP_READ) {
        job->result = ww_job_read_settings(app, job);
    }
    else {
        job->result = WWC_CORE_OK;
    }
    if (job->result == WWC_CORE_OK) {
        job->result = wwc_core_read_status_pair(
            &app->transport,
            &job->charge_mode,
            &job->battery_status,
            &job->rf_mode,
            &job->rf_status);
    }
    if (job->result == WWC_CORE_ERR_TRANSPORT) {
        ww_transport_close(&app->device);
        app->device_open = FALSE;
    }
    g_mutex_unlock(&app->device_mutex);
    g_idle_add(ww_job_finished, job);
    return NULL;
}

static void ww_start_job(WwApp *app, int operation)
{
    WwJob *job;

    if (app->busy) {
        return;
    }
    app->busy = TRUE;
    gtk_widget_set_sensitive(app->refresh_button, FALSE);
    gtk_widget_set_sensitive(app->read_button, FALSE);
    gtk_widget_set_sensitive(app->apply_button, FALSE);

    job = g_new0(WwJob, 1);
    job->app = app;
    job->operation = operation;
    job->snapshot = ww_ui_settings(app);
    g_thread_new("ww-worker", ww_worker_thread, job);
}

static void ww_on_refresh(GtkButton *button, gpointer user_data)
{
    (void)button;
    ww_start_job((WwApp *)user_data, WW_OP_STATUS);
}

static void ww_on_read(GtkButton *button, gpointer user_data)
{
    (void)button;
    ww_start_job((WwApp *)user_data, WW_OP_READ);
}

static void ww_on_apply(GtkButton *button, gpointer user_data)
{
    (void)button;
    ww_start_job((WwApp *)user_data, WW_OP_APPLY);
}

static gboolean ww_on_timer(gpointer user_data)
{
    ww_start_job((WwApp *)user_data, WW_OP_STATUS);
    return G_SOURCE_CONTINUE;
}

static gboolean ww_on_close_request(GtkWindow *window, gpointer user_data)
{
    WwApp *app = (WwApp *)user_data;

    (void)window;
    ww_save_settings(ww_ui_settings(app));
    return FALSE;
}

static GtkWidget *ww_left_label(const char *text)
{
    GtkWidget *label = gtk_label_new(text);

    gtk_label_set_xalign(GTK_LABEL(label), 0);
    return label;
}

static void ww_grid_row(
    GtkGrid *grid,
    int row,
    const char *text,
    GtkWidget *control)
{
    gtk_widget_set_hexpand(control, TRUE);
    gtk_grid_attach(grid, ww_left_label(text), 0, row, 1, 1);
    gtk_grid_attach(grid, control, 1, row, 1, 1);
}

static GtkWidget *ww_level_dropdown(void)
{
    static const char *const levels[] = {"1", "2", "3", "4", NULL};

    return gtk_drop_down_new_from_strings(levels);
}

static void ww_build_ui(WwApp *app)
{
    GtkWidget *root;
    GtkWidget *status_box;
    GtkWidget *status_frame;
    GtkWidget *pointer_grid;
    GtkWidget *pointer_frame;
    GtkWidget *light_grid;
    GtkWidget *light_frame;
    GtkWidget *buttons;
    GtkGrid *grid;
    static const char *const polling_labels[] = {
        "125 Hz", "250 Hz", "500 Hz", "1000 Hz", NULL
    };

    root = gtk_box_new(GTK_ORIENTATION_VERTICAL, 12);
    gtk_widget_set_margin_start(root, 16);
    gtk_widget_set_margin_end(root, 16);
    gtk_widget_set_margin_top(root, 16);
    gtk_widget_set_margin_bottom(root, 16);

    status_box = gtk_box_new(GTK_ORIENTATION_VERTICAL, 6);
    app->device_label = ww_left_label("设备：—");
    app->battery_bar = gtk_progress_bar_new();
    gtk_progress_bar_set_show_text(GTK_PROGRESS_BAR(app->battery_bar), TRUE);
    gtk_progress_bar_set_text(GTK_PROGRESS_BAR(app->battery_bar), "未连接");
    app->connection_label = ww_left_label("连接：未连接");
    app->rf_label = ww_left_label("RF：无数据");
    gtk_box_append(GTK_BOX(status_box), app->device_label);
    gtk_box_append(GTK_BOX(status_box), app->battery_bar);
    gtk_box_append(GTK_BOX(status_box), app->connection_label);
    gtk_box_append(GTK_BOX(status_box), app->rf_label);
    status_frame = gtk_frame_new("设备状态");
    gtk_widget_set_margin_start(status_box, 10);
    gtk_widget_set_margin_end(status_box, 10);
    gtk_widget_set_margin_top(status_box, 10);
    gtk_widget_set_margin_bottom(status_box, 10);
    gtk_frame_set_child(GTK_FRAME(status_frame), status_box);
    gtk_box_append(GTK_BOX(root), status_frame);

    pointer_grid = gtk_grid_new();
    gtk_grid_set_row_spacing(GTK_GRID(pointer_grid), 8);
    gtk_grid_set_column_spacing(GTK_GRID(pointer_grid), 12);
    gtk_widget_set_margin_start(pointer_grid, 10);
    gtk_widget_set_margin_end(pointer_grid, 10);
    gtk_widget_set_margin_top(pointer_grid, 10);
    gtk_widget_set_margin_bottom(pointer_grid, 10);
    grid = GTK_GRID(pointer_grid);
    app->cpi1_spin = gtk_spin_button_new_with_range(100, 10000, 100);
    app->cpi2_spin = gtk_spin_button_new_with_range(100, 10000, 100);
    app->polling_drop = gtk_drop_down_new_from_strings(polling_labels);
    app->lift_spin = gtk_spin_button_new_with_range(1, 5, 1);
    ww_grid_row(grid, 0, "CPI 档位 1", app->cpi1_spin);
    ww_grid_row(grid, 1, "CPI 档位 2", app->cpi2_spin);
    ww_grid_row(grid, 2, "回报率", app->polling_drop);
    ww_grid_row(grid, 3, "离地高度", app->lift_spin);
    pointer_frame = gtk_frame_new("指针");
    gtk_frame_set_child(GTK_FRAME(pointer_frame), pointer_grid);
    gtk_box_append(GTK_BOX(root), pointer_frame);

    light_grid = gtk_grid_new();
    gtk_grid_set_row_spacing(GTK_GRID(light_grid), 8);
    gtk_grid_set_column_spacing(GTK_GRID(light_grid), 12);
    gtk_widget_set_margin_start(light_grid, 10);
    gtk_widget_set_margin_end(light_grid, 10);
    gtk_widget_set_margin_top(light_grid, 10);
    gtk_widget_set_margin_bottom(light_grid, 10);
    grid = GTK_GRID(light_grid);
    app->brightness_drop = ww_level_dropdown();
    app->pulsation_drop = ww_level_dropdown();
    ww_grid_row(grid, 0, "亮度", app->brightness_drop);
    ww_grid_row(grid, 1, "呼吸速度", app->pulsation_drop);
    light_frame = gtk_frame_new("灯光");
    gtk_frame_set_child(GTK_FRAME(light_frame), light_grid);
    gtk_box_append(GTK_BOX(root), light_frame);

    buttons = gtk_box_new(GTK_ORIENTATION_HORIZONTAL, 8);
    app->refresh_button = gtk_button_new_with_label("刷新状态");
    app->read_button = gtk_button_new_with_label("从设备读取");
    app->apply_button = gtk_button_new_with_label("应用设置");
    g_signal_connect(app->refresh_button, "clicked",
        G_CALLBACK(ww_on_refresh), app);
    g_signal_connect(app->read_button, "clicked",
        G_CALLBACK(ww_on_read), app);
    g_signal_connect(app->apply_button, "clicked",
        G_CALLBACK(ww_on_apply), app);
    gtk_box_append(GTK_BOX(buttons), app->refresh_button);
    gtk_box_append(GTK_BOX(buttons), app->read_button);
    gtk_widget_set_hexpand(app->apply_button, TRUE);
    gtk_box_append(GTK_BOX(buttons), app->apply_button);
    gtk_box_append(GTK_BOX(root), buttons);

    app->error_label = ww_left_label("");
    gtk_label_set_wrap(GTK_LABEL(app->error_label), TRUE);
    gtk_widget_set_visible(app->error_label, FALSE);
    gtk_box_append(GTK_BOX(root), app->error_label);

    gtk_window_set_child(GTK_WINDOW(app->window), root);
}

static void ww_on_activate(GtkApplication *application, gpointer user_data)
{
    WwApp *app = (WwApp *)user_data;

    app->window = gtk_application_window_new(application);
    gtk_window_set_title(GTK_WINDOW(app->window), "WoW Wireless Studio");
    gtk_window_set_default_size(GTK_WINDOW(app->window), 380, 540);
    g_signal_connect(app->window, "close-request",
        G_CALLBACK(ww_on_close_request), app);

    ww_build_ui(app);
    ww_ui_set_settings(app, ww_load_settings());
    gtk_window_present(GTK_WINDOW(app->window));

    g_timeout_add_seconds(30, ww_on_timer, app);
    ww_start_job(app, WW_OP_READ);
}

int main(int argc, char **argv)
{
    WwApp app;
    int status;

    memset(&app, 0, sizeof(app));
    app.device.hidraw_fd = -1;
    g_mutex_init(&app.device_mutex);
    app.application = gtk_application_new(
        "io.github.WoWWirelessStudio", G_APPLICATION_DEFAULT_FLAGS);
    g_signal_connect(app.application, "activate",
        G_CALLBACK(ww_on_activate), &app);
    status = g_application_run(G_APPLICATION(app.application), argc, argv);
    g_object_unref(app.application);
    ww_transport_close(&app.device);
    g_mutex_clear(&app.device_mutex);
    return status;
}
