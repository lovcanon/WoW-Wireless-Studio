using System;
using System.Windows;
using System.Windows.Controls;
using WoWWirelessStudio.Models;
using WoWWirelessStudio.Services;
using Localization = WoWWirelessStudio.Services.Localization;

namespace WoWWirelessStudio.Views;

public partial class TraySettingsWindow : Window
{
    public event EventHandler? PreviewRequested;

    public string TrayDisplay { get; private set; } = "Battery + charging";
    public string BatteryAlert { get; private set; } = "20%";
    public bool ChargingToast { get; private set; } = true;
    public bool FullToast { get; private set; } = true;
    public bool StartWithWindows { get; private set; }
    public string LanguageCode { get; private set; } = "en";

    public TraySettingsWindow(MouseSettings settings)
    {
        InitializeComponent();

        SelectByTag(DisplayBox, settings.TrayDisplay);
        SelectByTag(AlertBox, settings.BatteryAlert);
        SelectByTag(LanguageBox, settings.Language);
        ChargingToastBox.IsChecked = settings.ChargingToast;
        FullToastBox.IsChecked = settings.FullToast;
        StartWithWindowsBox.IsChecked = StartupService.IsEnabled();
        ApplyLocalizedText();
    }

    private void ApplyLocalizedText()
    {
        Title = Localization.T("Settings.Title");
        HeadingText.Text = Localization.T("Settings.Title");
        LanguageLabel.Content = Localization.T("Settings.Language");
        DisplayLabel.Content = Localization.T("Settings.ShowInTray");
        TrayBatteryChargingItem.Content = Localization.T("Settings.Tray.BatteryCharging");
        TrayBatteryOnlyItem.Content = Localization.T("Settings.Tray.BatteryOnly");
        TrayIconOnlyItem.Content = Localization.T("Settings.Tray.IconOnly");
        AlertLabel.Content = Localization.T("Settings.LowBatteryAlert");
        AlertOffItem.Content = Localization.T("Settings.Alert.Off");
        Alert10Item.Content = Localization.T("Settings.Alert.At10");
        Alert20Item.Content = Localization.T("Settings.Alert.At20");
        Alert30Item.Content = Localization.T("Settings.Alert.At30");
        ChargingToastBox.Content = Localization.T("Settings.Toast.Charging");
        FullToastBox.Content = Localization.T("Settings.Toast.Full");
        PreviewButton.Content = Localization.T("Settings.PreviewToast");
        ToastHintText.Text = Localization.T("Settings.ToastHint");
        StartupHeadingText.Text = Localization.T("Settings.Startup");
        StartWithWindowsBox.Content = Localization.T("Settings.StartupCheck");
        StartupHintText.Text = Localization.T("Settings.StartupHint");
        CancelButton.Content = Localization.T("Common.Cancel");
        SaveButton.Content = Localization.T("Common.Save");
    }

    private static void SelectByTag(ComboBox box, string? tag)
    {
        foreach (ComboBoxItem item in box.Items)
        {
            if (item.Tag is string value && value == tag)
            {
                box.SelectedItem = item;
                return;
            }
        }

        box.SelectedIndex = 0;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        TrayDisplay = (DisplayBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "Battery + charging";
        BatteryAlert = (AlertBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "20%";
        ChargingToast = ChargingToastBox.IsChecked == true;
        FullToast = FullToastBox.IsChecked == true;
        StartWithWindows = StartWithWindowsBox.IsChecked == true;
        LanguageCode = (LanguageBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "en";

        try
        {
            StartupService.SetEnabled(StartWithWindows);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                Localization.Format("Settings.StartupError", ex.Message),
                "WoW Wireless Studio",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void Preview_Click(object sender, RoutedEventArgs e)
    {
        PreviewRequested?.Invoke(this, EventArgs.Empty);
    }
}
