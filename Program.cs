using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DesktopCat;

public static class Program
{
    private const string MutexName = @"Local\DesktopCat.SingleInstance";

    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(uint processId);

    public static string EventName(string command) => @"Local\DesktopCat.Cmd." + command.TrimStart('-');

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--uninstall"))
        {
            Autostart.Set(false);
            ShellVerbs.Register(false);
            DesktopIcons.Restore();
            return 0;
        }

        // Tryb pomocniczy (bez WPF, kilkanaście MB): czeka na koniec głównego procesu i przywraca ikony pulpitu.
        // Dzięki temu ikony wracają także wtedy, gdy kotek zostanie zabity w Menedżerze zadań albo się wywróci.
        if (args.Length >= 2 && args[0] == "--watch" && int.TryParse(args[1], out int pid))
        {
            try { using var parent = Process.GetProcessById(pid); parent.WaitForExit(); }
            catch { /* proces już nie istnieje */ }
            DesktopIcons.Restore();
            return 0;
        }

        // Polecenia z menu pulpitu: jeśli kotek już działa, przekaż mu polecenie i zakończ
        var command = args.FirstOrDefault(a => a is "--summon" or "--newfence" or "--fences");
        if (command is not null && Mutex.TryOpenExisting(MutexName, out var existing))
        {
            existing.Dispose();
            AllowSetForegroundWindow(0xFFFFFFFF);   // ASFW_ANY: ten proces dostał kliknięcie, więc oddaje prawo do pierwszego planu
            for (var attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    using var ev = EventWaitHandle.OpenExisting(EventName(command));
                    ev.Set();
                    break;
                }
                catch (WaitHandleCannotBeOpenedException)
                {
                    Thread.Sleep(50);
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                    break;
                }
            }
            return 0;
        }

        App.StartupCommand = command;      // kotek nie działał: wystartuje i wykona polecenie
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
