using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace DesktopCat;

/// <summary>Spis wszystkich fence'ów: tworzenie, zmiana nazwy, pokazanie na ekranie i usuwanie (z potwierdzeniem).</summary>
public sealed class FenceListWindow : Window
{
    public sealed class Row
    {
        public FenceModel Model { get; init; } = null!;
        public string Name { get; init; } = "";
        public int Count { get; init; }
        public string State { get; init; } = "";
    }

    private static FenceListWindow? _instance;

    private readonly FenceManager _mgr;
    private readonly ListView _list = new();
    private readonly TextBlock _hint;
    private readonly Button _renameBtn, _showBtn, _deleteBtn;

    private FenceModel? Selected => (_list.SelectedItem as Row)?.Model;

    public static void ShowOrActivate(FenceManager mgr)
    {
        if (_instance is null)
        {
            _instance = new FenceListWindow(mgr);
            _instance.Closed += (_, _) => _instance = null;
            _instance.Show();
        }
        DesktopLayer.ForceForeground(_instance);
    }

    private FenceListWindow(FenceManager mgr)
    {
        _mgr = mgr;
        Title = "Spis fence'ów";
        Width = 540;
        Height = 400;
        MinWidth = 460;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;               // fence'e leżą pod oknami, spis ma być zawsze widoczny

        var grid = new Grid { Margin = new Thickness(12) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _hint = new TextBlock { Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap, Opacity = 0.8 };
        Grid.SetRow(_hint, 0);
        grid.Children.Add(_hint);

        var view = new GridView();
        view.Columns.Add(new GridViewColumn { Header = "Nazwa", Width = 250, DisplayMemberBinding = new Binding(nameof(Row.Name)) });
        view.Columns.Add(new GridViewColumn { Header = "Ikony", Width = 70, DisplayMemberBinding = new Binding(nameof(Row.Count)) });
        view.Columns.Add(new GridViewColumn { Header = "Stan", Width = 130, DisplayMemberBinding = new Binding(nameof(Row.State)) });
        _list.View = view;
        _list.SelectionMode = SelectionMode.Single;
        _list.SelectionChanged += (_, _) => UpdateButtons();
        _list.MouseDoubleClick += (_, _) => ShowSelected();
        Grid.SetRow(_list, 1);
        grid.Children.Add(_list);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(MakeButton("Nowy fence…", CreateNew));
        _renameBtn = MakeButton("Zmień nazwę…", () => { if (Selected is { } m) _mgr.RenameFence(m); });
        _showBtn = MakeButton("Pokaż", ShowSelected);
        _deleteBtn = MakeButton("Usuń…", () => { if (Selected is { } m) _mgr.DeleteFence(m, this); });
        buttons.Children.Add(_renameBtn);
        buttons.Children.Add(_showBtn);
        buttons.Children.Add(_deleteBtn);
        buttons.Children.Add(MakeButton("Zamknij", Close));
        Grid.SetRow(buttons, 2);
        grid.Children.Add(buttons);

        Content = grid;

        _mgr.LayoutChanged += Refresh;                       // spis odświeża się sam po każdej zmianie
        Closed += (_, _) => _mgr.LayoutChanged -= Refresh;   // bez odpięcia byłby wyciek
        Refresh();
    }

    private void CreateNew()
    {
        var wa = DesktopLayer.PrimaryWorkArea();
        var m = _mgr.RequestNewFence(((wa.Left + wa.Right) / 2 - 160, (wa.Top + wa.Bottom) / 2 - 120));
        if (m is not null) _mgr.ShowFence(m);
    }

    private void ShowSelected()
    {
        if (Selected is { } m) _mgr.ShowFence(m);
    }

    private void Refresh()
    {
        var selectedId = Selected?.Id;
        var rows = _mgr.Fences.Select(m => new Row
        {
            Model = m,
            Name = m.IsDefault ? $"{m.Name}  (domyślny)" : m.Name,
            Count = _mgr.CountFor(m),
            State = m.Collapsed ? "zwinięty" : "rozwinięty"
        }).ToList();

        _list.ItemsSource = rows;
        _list.SelectedItem = rows.FirstOrDefault(r => r.Model.Id == selectedId);

        _hint.Text = App.Settings.FencesEnabled
            ? "Usunięcie fence'a oddaje jego ikony do domyślnego fence'a (kuwety). Żadne pliki nie są kasowane."
            : "Fence'e są teraz wyłączone. Pokazanie fence'a włączy je z powrotem.";
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var m = Selected;
        _renameBtn.IsEnabled = m is not null;
        _showBtn.IsEnabled = m is not null;
        _deleteBtn.IsEnabled = m is { IsDefault: false };   // domyślnego (kuwety) nie można usunąć
    }

    private static Button MakeButton(string text, Action action)
    {
        var b = new Button { Content = text, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 4, 10, 4) };
        b.Click += (_, _) => action();
        return b;
    }
}
