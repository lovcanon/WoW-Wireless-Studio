using System;
using System.IO;
using Microsoft.Win32;

namespace WoWWirelessStudio.Services;

public static class StartupService
{
    public const string StartMinimizedArgument = "--minimized";

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "WoWWirelessStudio";
    private const string ExecutableName = "WoWWirelessStudio.exe";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(RunValueName) is string command &&
                   !string.IsNullOrWhiteSpace(command);
        }
        catch
        {
            return false;
        }
    }

    public static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
            ?? throw new InvalidOperationException("Could not open the Windows startup registry key.");

        if (enabled)
        {
            key.SetValue(RunValueName, BuildLaunchCommand(), RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(RunValueName, throwOnMissingValue: false);
        }
    }

    public static void RefreshPathIfEnabled()
    {
        if (!IsEnabled())
        {
            return;
        }

        try
        {
            SetEnabled(true);
        }
        catch
        {
        }
    }

    private static string BuildLaunchCommand()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) ||
            !string.Equals(Path.GetFileName(exePath), ExecutableName, StringComparison.OrdinalIgnoreCase))
        {
            exePath = Path.Combine(AppContext.BaseDirectory, ExecutableName);
        }

        return $"\"{exePath}\" {StartMinimizedArgument}";
    }
}
