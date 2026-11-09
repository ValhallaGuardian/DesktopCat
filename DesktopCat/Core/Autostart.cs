using Microsoft.Win32;

namespace DesktopCat;

public static class Autostart
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "DesktopCat";

    /// <summary>HKCU\...\Run – nie wymaga uprawnień administratora. Wywoływane przy każdym starcie (aktualizuje ścieżkę).</summary>
    public static void Set(bool enabled)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key, writable: true);
            if (k is null) return;
            if (enabled && Environment.ProcessPath is { } exe) k.SetValue(ValueName, $"\"{exe}\"");
            else k.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch (Exception ex) { Log.Error(ex); }
    }
}
