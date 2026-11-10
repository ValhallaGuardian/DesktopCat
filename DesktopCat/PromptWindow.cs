using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DesktopCat;

/// <summary>Małe okienko z polem tekstowym (nazwa fence'a).</summary>
public sealed class PromptWindow : Window
{
    private readonly TextBox _box;
    private string? _result;

    private PromptWindow(string title, string label, string initial)
    {
        Title = title;
        Width = 340;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;               // fence'e leżą na dole, dialog ma być zawsze widoczny
        ShowInTaskbar = false;

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });

        _box = new TextBox { Text = initial, MaxLength = 60, Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(_box);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Anuluj", Width = 80, IsCancel = true };
        ok.Click += (_, _) => { _result = _box.Text; DialogResult = true; };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;

        Loaded += (_, _) =>
        {
            DesktopLayer.ForceForeground(this);     // bez tego okno otwarte z menu nie dostaje klawiatury
            _box.Focus();
            Keyboard.Focus(_box);
            _box.SelectAll();
        };
    }

    public static string? Ask(string title, string label, string initial)
    {
        var w = new PromptWindow(title, label, initial);
        return w.ShowDialog() == true ? w._result : null;
    }
}
