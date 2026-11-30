using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace DesktopCat;

public sealed class AboutWindow : Window
{
    private static AboutWindow? _instance;

    public static void ShowOrActivate()
    {
        if (_instance is null)
        {
            _instance = new AboutWindow();
            _instance.Closed += (_, _) => _instance = null;
            _instance.Show();
        }
        DesktopLayer.ForceForeground(_instance);
    }

    private AboutWindow()
    {
        Title = "Informacje o Desktop Cat";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;

        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "🐱 Desktop Cat", FontSize = 22, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(Line($"Wersja {version}", 4));
        panel.Children.Add(Line("Lekki kotek na pulpicie, który porządkuje ikony w wirtualnych fence'ach. " +
                                "Pliki zostają tam, gdzie są: kotek tylko zapamiętuje, która ikona należy do którego fence'a.", 12));
        panel.Children.Add(Line("Licencja: MIT (open source). Wolno używać, kopiować, zmieniać i rozpowszechniać program, " +
                                "także komercyjnie, pod warunkiem zachowania informacji o licencji. Program jest dostarczany " +
                                "bez gwarancji. Pełny tekst znajdziesz w pliku LICENSE.", 12));
        panel.Children.Add(Line($"Dane, ustawienia i logi: {AppSettings.Dir}", 12));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var open = new Button { Content = "Otwórz folder danych", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
        open.Click += (_, _) =>
        {
            try { Directory.CreateDirectory(AppSettings.Dir); Process.Start("explorer.exe", $"\"{AppSettings.Dir}\""); }
            catch (Exception ex) { Log.Error(ex); }
        };
        // uwaga: IsCancel/IsDefault zamykają tylko okna modalne (ShowDialog); to okno jest zwykłe, więc zamykamy je jawnie
        var close = new Button { Content = "Zamknij", Padding = new Thickness(10, 4, 10, 4) };
        close.Click += (_, _) => Close();
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
        buttons.Children.Add(open);
        buttons.Children.Add(close);
        panel.Children.Add(buttons);
        Content = panel;
    }

    private static TextBlock Line(string text, double top)
        => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
}
