using Microsoft.Win32;

namespace DesktopCat;

/// <summary>
/// Wpisy w klasycznym menu prawego przycisku na pulpicie ("Przywołaj kotka", "Nowy fence tutaj").
/// To zwykłe wpisy rejestru w HKCU (bez uprawnień administratora i bez biblioteki rozszerzeń powłoki).
/// Na Windows 11 klasyczne menu to "Pokaż więcej opcji" (Shift+F10) albo menu domyślne, jeśli masz je przywrócone.
/// Nowe menu Windows 11 da się rozszerzyć wyłącznie podpisaną paczką MSIX z rozszerzeniem powłoki.
/// </summary>
public static class ShellVerbs
{
    private const string Base = @"Software\Classes\DesktopBackground\Shell";
    private const string SummonKey = "DesktopCat1Summon";
    private const string NewFenceKey = "DesktopCat2NewFence";
    private const string ListKey = "DesktopCat3List";

    public static void Register(bool enabled)
    {
        try
        {
            if (!enabled)
            {
                Registry.CurrentUser.DeleteSubKeyTree($@"{Base}\{SummonKey}", throwOnMissingSubKey: false);
                Registry.CurrentUser.DeleteSubKeyTree($@"{Base}\{NewFenceKey}", throwOnMissingSubKey: false);
                Registry.CurrentUser.DeleteSubKeyTree($@"{Base}\{ListKey}", throwOnMissingSubKey: false);
                return;
            }

            var exe = Environment.ProcessPath;
            if (exe is null || Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return;

            Add(SummonKey, "Przywołaj kotka", "--summon", exe);
            Add(NewFenceKey, "Nowy fence tutaj…", "--newfence", exe);
            Add(ListKey, "Spis fence'ów…", "--fences", exe);
        }
        catch (Exception ex) { Log.Error(ex); }
    }

    private static void Add(string key, string title, string argument, string exe)
    {
        using var k = Registry.CurrentUser.CreateSubKey($@"{Base}\{key}");
        k.SetValue("", title);
        k.SetValue("Icon", $"\"{exe}\"");
        k.SetValue("Position", "Top");
        using var c = k.CreateSubKey("command");
        c.SetValue("", $"\"{exe}\" {argument}");   // ścieżka odświeżana przy każdym starcie (jak autostart)
    }
}
