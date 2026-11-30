using System.Windows;
using System.Windows.Controls;

namespace DesktopCat;

public sealed class SettingsWindow : Window
{
    private static SettingsWindow? _instance;

    public static void ShowOrActivate()
    {
        if (_instance is null)
        {
            _instance = new SettingsWindow();
            _instance.Closed += (_, _) => _instance = null;
            _instance.Show();
        }
        DesktopLayer.ForceForeground(_instance);
    }

    private SettingsWindow()
    {
        Title = "Ustawienia kotka";
        Width = 400;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height * 0.92;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = false;
        Topmost = true;

        var panel = new StackPanel { Margin = new Thickness(16) };

        panel.Children.Add(Header("Kotek"));
        panel.Children.Add(Option("Uruchamiaj razem z Windows", App.Settings.Autostart,
            v => { App.Settings.Autostart = v; Autostart.Set(v); }));
        panel.Children.Add(Option("Miauczenie", App.Settings.Sound,
            v => App.Settings.Sound = v));
        panel.Children.Add(Option("Kotek żyje własnym życiem (spacery, drzemki, animacje)", App.Settings.Walk,
            v => { App.Settings.Walk = v; App.Cat.SetWalking(v); }));
        panel.Children.Add(Option("Kotek chodzi spać do łóżeczka", App.Settings.SleepEnabled,
            v => App.Settings.SleepEnabled = v));
        panel.Children.Add(Option("Pokaż łóżeczko dla kota", App.Settings.BedVisible,
            v => App.SetBedVisible(v)));
        panel.Children.Add(Option("Używaj animacji z folderów (idle, sen, zdarzenia…)", App.Settings.FolderAnimations,
            v => { App.Settings.FolderAnimations = v; App.Cat.RefreshAnimations(); }));

        var personalization = new Button
        {
            Content = "🎨 Personalizacja kotka i łóżeczka…",
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(0, 4, 0, 8)
        };
        personalization.Click += (_, _) => App.Guard("Personalizacja", PersonalizationWindow.ShowOrActivate);
        panel.Children.Add(personalization);

        var openAnimations = new Button
        {
            Content = "Otwórz folder animacji (zaawansowane)",
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 3, 10, 3),
            Margin = new Thickness(0, 2, 0, 0)
        };
        openAnimations.Click += (_, _) => AnimationLibrary.OpenFolder();
        panel.Children.Add(openAnimations);

        panel.Children.Add(Header("Fence'e"));
        panel.Children.Add(Option("Fence'e włączone (ukrywa ikony pulpitu)", App.Settings.FencesEnabled,
            v => App.SetFencesEnabled(v)));
        panel.Children.Add(Option("Menu ikon w fence'ach jak w Eksploratorze", App.Settings.NativeItemMenu,
            v => App.Settings.NativeItemMenu = v));

        var transparencyLabel = new TextBlock { Margin = new Thickness(0, 6, 0, 2) };
        var slider = new Slider
        {
            Minimum = 0,
            Maximum = 85,
            TickFrequency = 5,
            IsSnapToTickEnabled = true,
            SmallChange = 5,
            LargeChange = 10,
            Value = Math.Clamp(App.Settings.FenceTransparency, 0, 85)
        };
        void UpdateLabel() => transparencyLabel.Text = $"Przezroczystość fence'ów: {(int)slider.Value}%";
        slider.ValueChanged += (_, e) =>
        {
            App.Settings.FenceTransparency = (int)e.NewValue;        // podgląd na żywo
            App.Fences?.ApplyAppearance();
            UpdateLabel();
        };
        UpdateLabel();
        panel.Children.Add(transparencyLabel);
        panel.Children.Add(slider);

        panel.Children.Add(Header("Pulpit"));
        panel.Children.Add(Option("Wpisy „Przywołaj kotka”, „Nowy fence” i „Spis fence'ów” w menu pulpitu", App.Settings.DesktopMenu,
            v => { App.Settings.DesktopMenu = v; ShellVerbs.Register(v); }));
        panel.Children.Add(new TextBlock
        {
            Text = "Przywołanie kotka do kursora: Ctrl + Alt + K",
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        });

        var uninstall = new Button
        {
            Content = "Wyczyść wpisy z systemu i zamknij…",
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(0, 12, 0, 0)
        };
        uninstall.Click += (_, _) => App.UninstallAndExit(this);
        panel.Children.Add(uninstall);

        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Closed += (_, _) => { if (!App.IsUninstalling) App.Settings.Save(); }; // suwak zmienia ustawienia na żywo, zapis na końcu
    }

    private static TextBlock Header(string text) => new()
    {
        Text = text,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 10, 0, 6)
    };

    private static CheckBox Option(string text, bool initial, Action<bool> apply)
    {
        var cb = new CheckBox { Content = text, IsChecked = initial, Margin = new Thickness(0, 0, 0, 8) };
        void Handler(object s, RoutedEventArgs e) { apply(cb.IsChecked == true); App.Settings.Save(); }
        cb.Checked += Handler;
        cb.Unchecked += Handler;
        return cb;
    }
}
