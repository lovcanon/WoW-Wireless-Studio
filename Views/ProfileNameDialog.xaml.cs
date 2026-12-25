using System;
using System.Collections.Generic;
using System.Windows;
using Localization = WoWWirelessStudio.Services.Localization;

namespace WoWWirelessStudio.Views;

public partial class ProfileNameDialog : Window
{
    private readonly HashSet<string> _existingNames;

    public string ProfileName { get; private set; } = string.Empty;

    public ProfileNameDialog(IEnumerable<string> existingNames)
    {
        InitializeComponent();
        _existingNames = new HashSet<string>(existingNames, StringComparer.OrdinalIgnoreCase);

        Title = Localization.T("ProfileDialog.Title");
        KickerText.Text = Localization.T("ProfileDialog.Kicker");
        HeadingText.Text = Localization.T("ProfileDialog.Title");
        HintText.Text = Localization.T("ProfileDialog.Hint");
        NameLabel.Content = Localization.T("ProfileDialog.NameLabel");
        CancelButton.Content = Localization.T("Common.Cancel");
        SaveButton.Content = Localization.T("Common.Save");
        Loaded += (_, _) => NameBox.Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string name = NameBox.Text.Trim();
        string? error = null;
        if (name.Length == 0)
        {
            error = Localization.T("Error.ProfileEmpty");
        }
        else if (name.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
                 name.Equals("Original replica", StringComparison.OrdinalIgnoreCase))
        {
            error = Localization.T("Error.ProfileReserved");
        }
        else if (_existingNames.Contains(name))
        {
            error = Localization.T("Error.ProfileDuplicate");
        }

        if (error != null)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        ProfileName = name;
        DialogResult = true;
    }
}
