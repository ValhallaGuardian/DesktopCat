using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace DesktopCat;

/// <summary>
/// Okno jednego fence'a: półprzezroczyste tło (suwak w ustawieniach), nagłówek z nazwą (przeciąganie, dwuklik = płynne zwinięcie),
/// wyszukiwarka plików, ikony, zmiana rozmiaru za krawędzie i rogi. Ikony można przeciągać między fence'ami (Ctrl+klik = wiele).
/// </summary>
public sealed class FenceWindow : Window
{
    private const double HeaderHeight = 28;
    private const double MinExpandedHeight = 120;
    private const string DragFormat = "DesktopCat.Items";

    private static readonly Brush SelectedBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x66, 0x3B, 0x82, 0xF6)));
    private static readonly Brush HoverBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x33, 0x80, 0x80, 0x80)));

    // Uchwyty zmiany rozmiaru mają być całkowicie niewidoczne: domyślny szablon Thumb rysował białe ramki i kwadraty w rogach
    private static readonly ControlTemplate HandleTemplate = CreateHandleTemplate();

    private static ControlTemplate CreateHandleTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);   // przezroczysty, ale łapie mysz
        return new ControlTemplate(typeof(Thumb)) { VisualTree = border };
    }

    private readonly FenceManager _mgr;
    private readonly WrapPanel _items = new() { Margin = new Thickness(6) };
    private readonly ScrollViewer _scroll;
    private readonly Grid _body;
    private readonly Border _root, _header;
    private readonly TextBlock _title, _chevron, _searchHint, _noResults;
    private readonly TextBox _search;
    private readonly List<(Thumb Thumb, bool Vertical)> _handles = new();
    private readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    private DispatcherTimer? _spotlightTimer;

    private List<string> _keys = new();
    private string _filter = "";
    private double _expandedHeight;
    private bool _suppressGeometry;
    private Point? _dragStart;
    private string? _dragKey;
    private (int X, int Y) _resizeCursor;
    private DesktopLayer.RECT _resizeRect;

    public FenceModel Model { get; }

    private IntPtr Hwnd => new WindowInteropHelper(this).Handle;

    public FenceWindow(FenceManager mgr, FenceModel model)
    {
        _mgr = mgr;
        Model = model;

        // okno z per-pikselową przezroczystością: tło fence'a ma regulowaną nieprzezroczystość, ikony zostają wyraźne
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;            // rozmiar zmieniamy własnymi uchwytami
        ShowInTaskbar = false;
        ShowActivated = false;                       // nie kradnij fokusu
        WindowStartupLocation = WindowStartupLocation.Manual;
        AllowDrop = true;
        MinWidth = 170;
        Width = Math.Max(MinWidth, model.Width);
        _expandedHeight = Math.Max(MinExpandedHeight, model.Height);

        // nagłówek
        _title = new TextBlock
        {
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 6, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        _chevron = new TextBlock
        {
            Text = "▾",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 10, 0),
            Cursor = Cursors.Hand
        };
        _chevron.MouseLeftButtonDown += (_, e) => { ToggleCollapsed(); e.Handled = true; };

        var headerPanel = new DockPanel { Height = HeaderHeight, LastChildFill = true };
        DockPanel.SetDock(_chevron, Dock.Right);
        headerPanel.Children.Add(_chevron);
        headerPanel.Children.Add(_title);

        _header = new Border { Child = headerPanel, Cursor = Cursors.SizeAll, CornerRadius = new CornerRadius(5, 5, 0, 0) };
        _header.MouseLeftButtonDown += OnHeaderDown;
        _header.ContextMenuOpening += OnHeaderMenu;

        // wyszukiwarka plików (widoczna tylko w rozwiniętym fence'u)
        _search = new TextBox
        {
            Height = 22,
            FontSize = 11,
            Padding = new Thickness(4, 1, 4, 1),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        _searchHint = new TextBlock
        {
            Text = "Szukaj plików…",
            FontSize = 11,
            Opacity = 0.55,
            IsHitTestVisible = false,
            Margin = new Thickness(7, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        _search.TextChanged += (_, _) =>
        {
            _filter = _search.Text.Trim();
            _searchHint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            ApplyFilter();
        };
        _search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { _search.Clear(); e.Handled = true; }
        };

        var searchGrid = new Grid { Margin = new Thickness(8, 6, 8, 2) };
        searchGrid.Children.Add(_search);
        searchGrid.Children.Add(_searchHint);

        _scroll = new ScrollViewer
        {
            Content = _items,
            Background = Brushes.Transparent,   // puste miejsca też łapią kliknięcia
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        _scroll.MouseLeftButtonDown += (_, _) => { _selected.Clear(); RefreshSelection(); };   // klik w pustkę
        _scroll.ContextMenuOpening += OnBodyMenu;

        _noResults = new TextBlock
        {
            Text = "Brak wyników",
            Opacity = 0.6,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 14, 0, 0)
        };

        _body = new Grid();
        _body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(searchGrid, 0);
        Grid.SetRow(_scroll, 1);
        Grid.SetRow(_noResults, 1);
        _body.Children.Add(searchGrid);
        _body.Children.Add(_scroll);
        _body.Children.Add(_noResults);

        var dock = new DockPanel();
        DockPanel.SetDock(_header, Dock.Top);
        dock.Children.Add(_header);
        dock.Children.Add(_body);

        _root = new Border { Child = dock, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };

        var outer = new Grid();
        outer.Children.Add(_root);
        AddResizeHandles(outer);
        Content = outer;

        ApplyTheme();
        ApplyCollapsed(model.Collapsed, animate: false);

        // pozycja w pikselach ustawiana, zanim okno się pokaże (bez migotania)
        SourceInitialized += (_, _) =>
        {
            if (model.X != int.MinValue) DesktopLayer.MoveTo(Hwnd, model.X, model.Y);
        };
        LocationChanged += (_, _) => ReportGeometry();
        SizeChanged += (_, _) => ReportGeometry();

        // przeciąganie ikon między fence'ami
        DragEnter += OnDragCheck;
        DragOver += OnDragCheck;
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DragFormat) is string[] keys) _mgr.MoveItems(keys, Model.Id);
        };

        DesktopLayer.PinToBottom(this, noActivate: false, tier: 0);
        DesktopLayer.WatchDisplayChanges(this, EnsureOnScreen);
    }

    // ---------- wygląd ----------

    /// <summary>
    /// Przezroczystość jako gradient od góry w dół: góra fence'a jest prawie nieprzezroczysta (czytelny nagłówek i wyszukiwarka),
    /// a dół przezroczysty w stopniu wybranym suwakiem w ustawieniach. Przy 0% całość jest nieprzezroczysta.
    /// </summary>
    public void ApplyTheme()
    {
        double t = Math.Clamp(App.Settings.FenceTransparency, 0, 85) / 100.0;
        double top = 1 - t * 0.25;          // góra: tylko ćwierć wybranej przezroczystości
        double bottom = 1 - t;              // dół: pełna wartość z suwaka
        double searchOpacity = top + (bottom - top) * 0.18;   // wyszukiwarka leży tuż pod nagłówkiem: dziedziczy wartość z gradientu

        _root.Background = Theme.VerticalFade(Theme.BackgroundColor, top, bottom);
        _root.BorderBrush = Theme.Translucent(Theme.HeaderColor, Math.Min(1, (top + bottom) / 2 + 0.3));
        _header.Background = Theme.Translucent(Theme.HeaderColor, Math.Min(1, top + 0.15));
        Foreground = Theme.Foreground;

        // pole wyszukiwania ma własne kolory (jasny tekst z motywu ciemnego byłby niewidoczny na jasnym polu)
        // i też jest półprzezroczyste, tak jak tło fence'a w tym miejscu
        _search.Background = Theme.Translucent(Theme.FieldColor, searchOpacity);
        _search.Foreground = Theme.Foreground;
        _search.CaretBrush = Theme.Foreground;
        _search.BorderBrush = Theme.Translucent(Theme.HeaderColor, Math.Min(1, searchOpacity + 0.2));
        _searchHint.Foreground = Theme.Foreground;
    }

    /// <summary>Aktualizuje nazwę i zawartość. Przebudowuje ikony tylko wtedy, gdy lista się zmieniła.</summary>
    public void Update(IReadOnlyList<string> keys)
    {
        _title.Text = Model.Name;

        if (_keys.SequenceEqual(keys, StringComparer.OrdinalIgnoreCase)) return;
        _keys = keys.ToList();
        _selected.RemoveWhere(k => !_keys.Contains(k, StringComparer.OrdinalIgnoreCase));

        _items.Children.Clear();
        foreach (var k in _keys) _items.Children.Add(CreateItem(k));
        ApplyFilter();
        IconCache.TrimIfLarge();
    }

    // ---------- wyszukiwanie ----------

    private bool Matches(string path)
        => _filter.Length == 0 || FenceManager.DisplayName(path).Contains(_filter, StringComparison.OrdinalIgnoreCase);

    private void ApplyFilter()
    {
        int shown = 0;
        foreach (FrameworkElement el in _items.Children)
        {
            bool ok = Matches((string)el.Tag);
            el.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
            if (ok) shown++;
        }
        _noResults.Visibility = _filter.Length > 0 && shown == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- zwijanie (płynna animacja) / geometria ----------

    private void ToggleCollapsed()
    {
        Model.Collapsed = !Model.Collapsed;
        ApplyCollapsed(Model.Collapsed, animate: true);
        _mgr.NotifyChanged();
    }

    private void ApplyCollapsed(bool collapsed, bool animate)
    {
        _chevron.Text = collapsed ? "▸" : "▾";
        UpdateHandles();

        if (!animate)
        {
            if (collapsed)
            {
                _body.Visibility = Visibility.Collapsed;
                MinHeight = HeaderHeight;
                MaxHeight = HeaderHeight;
                Height = HeaderHeight;               // zostaje sam nagłówek z nazwą
            }
            else
            {
                _body.Visibility = Visibility.Visible;
                MaxHeight = double.PositiveInfinity;
                MinHeight = MinExpandedHeight;
                Height = _expandedHeight;
            }
            return;
        }

        _suppressGeometry = true;
        if (collapsed)
        {
            MinHeight = HeaderHeight;                // pozwól oknu zejść poniżej dotychczasowego minimum
            AnimateHeight(HeaderHeight, () =>
            {
                MaxHeight = HeaderHeight;
                _body.Visibility = Visibility.Collapsed;
            });
        }
        else
        {
            _body.Visibility = Visibility.Visible;
            MaxHeight = double.PositiveInfinity;
            MinHeight = HeaderHeight;
            AnimateHeight(_expandedHeight, () => MinHeight = MinExpandedHeight);
        }
    }

    private void AnimateHeight(double target, Action done)
    {
        var animation = new DoubleAnimation(ActualHeight, target, TimeSpan.FromMilliseconds(190))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        animation.Completed += (_, _) =>
        {
            Height = target;                         // najpierw wartość docelowa, potem zdjęcie animacji (bez mignięcia)
            BeginAnimation(HeightProperty, null);
            done();
            _suppressGeometry = false;
            ReportGeometry();
        };
        BeginAnimation(HeightProperty, animation);
    }

    private void ReportGeometry()
    {
        if (!IsLoaded || _suppressGeometry) return;
        var r = DesktopLayer.GetRect(Hwnd);
        if (r.Left <= -30000) return;        // okno zminimalizowane przez system

        Model.X = r.Left;
        Model.Y = r.Top;
        Model.Width = ActualWidth;
        if (!Model.Collapsed)
        {
            Model.Height = ActualHeight;
            _expandedHeight = ActualHeight;
        }
        _mgr.NotifyChanged();
    }

    /// <summary>Po odłączeniu monitora fence wraca na główny ekran.</summary>
    private void EnsureOnScreen()
    {
        var h = Hwnd;
        if (h == IntPtr.Zero) return;
        var r = DesktopLayer.GetRect(h);
        if (DesktopLayer.PointOnAnyMonitor(r.Left + 24, r.Top + 12)) return;

        var (x, y) = _mgr.DefaultPositionFor(Model);
        DesktopLayer.MoveTo(h, x, y);
        ReportGeometry();
    }

    // ---------- zmiana rozmiaru (uchwyty przy krawędziach i rogach) ----------

    private void AddResizeHandles(Grid host)
    {
        const double edge = 6, corner = 12;
        // krawędzie
        Handle(host, HorizontalAlignment.Left, VerticalAlignment.Stretch, edge, double.NaN, Cursors.SizeWE, true, false, false, false, new Thickness(0, corner, 0, corner));
        Handle(host, HorizontalAlignment.Right, VerticalAlignment.Stretch, edge, double.NaN, Cursors.SizeWE, false, false, true, false, new Thickness(0, corner, 0, corner));
        Handle(host, HorizontalAlignment.Stretch, VerticalAlignment.Top, double.NaN, edge, Cursors.SizeNS, false, true, false, false, new Thickness(corner, 0, corner, 0));
        Handle(host, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, double.NaN, edge, Cursors.SizeNS, false, false, false, true, new Thickness(corner, 0, corner, 0));
        // rogi
        Handle(host, HorizontalAlignment.Left, VerticalAlignment.Top, corner, corner, Cursors.SizeNWSE, true, true, false, false, default);
        Handle(host, HorizontalAlignment.Right, VerticalAlignment.Top, corner, corner, Cursors.SizeNESW, false, true, true, false, default);
        Handle(host, HorizontalAlignment.Left, VerticalAlignment.Bottom, corner, corner, Cursors.SizeNESW, true, false, false, true, default);
        Handle(host, HorizontalAlignment.Right, VerticalAlignment.Bottom, corner, corner, Cursors.SizeNWSE, false, false, true, true, default);
    }

    private void Handle(Grid host, HorizontalAlignment ha, VerticalAlignment va, double width, double height, Cursor cursor,
                        bool left, bool top, bool right, bool bottom, Thickness margin)
    {
        var thumb = new Thumb
        {
            Width = width,
            Height = height,
            HorizontalAlignment = ha,
            VerticalAlignment = va,
            Margin = margin,
            Cursor = cursor,
            Background = Brushes.Transparent,
            Template = HandleTemplate,
            Focusable = false,
            FocusVisualStyle = null
        };
        thumb.DragStarted += (_, _) =>
        {
            _resizeCursor = DesktopLayer.CursorPos();
            _resizeRect = DesktopLayer.GetRect(Hwnd);
            _suppressGeometry = true;
        };
        thumb.DragDelta += (_, _) => DoResize(left, top, right, bottom);
        thumb.DragCompleted += (_, _) =>
        {
            _suppressGeometry = false;
            ReportGeometry();
        };

        host.Children.Add(thumb);
        _handles.Add((thumb, top || bottom));
    }

    /// <summary>Rozmiar liczymy z położenia kursora na ekranie (w pikselach), więc działa poprawnie przy dowolnym DPI.</summary>
    private void DoResize(bool left, bool top, bool right, bool bottom)
    {
        var cursor = DesktopLayer.CursorPos();
        int dx = cursor.X - _resizeCursor.X, dy = cursor.Y - _resizeCursor.Y;

        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int minW = (int)(MinWidth * scale), minH = (int)(HeaderHeight * 4 * scale);

        int l = _resizeRect.Left, t = _resizeRect.Top, r = _resizeRect.Right, b = _resizeRect.Bottom;
        if (left) l += dx;
        if (right) r += dx;
        if (top) t += dy;
        if (bottom) b += dy;

        if (r - l < minW) { if (left) l = r - minW; else r = l + minW; }
        if (b - t < minH) { if (top) t = b - minH; else b = t + minH; }

        DesktopLayer.SetBounds(Hwnd, l, t, r - l, b - t);
    }

    /// <summary>Zwinięty fence można tylko poszerzać: uchwyty pionowe są wyłączone.</summary>
    private void UpdateHandles()
    {
        foreach (var (thumb, vertical) in _handles) thumb.IsHitTestVisible = !(vertical && Model.Collapsed);
    }

    // ---------- nagłówek i menu ----------

    private void OnHeaderDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { ToggleCollapsed(); return; }
        try { DragMove(); } catch (InvalidOperationException) { }
    }

    private void OnHeaderMenu(object sender, ContextMenuEventArgs e)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item("Zmień nazwę…", () => _mgr.RenameFence(Model)));
        menu.Items.Add(Item(Model.Collapsed ? "Rozwiń" : "Zwiń", ToggleCollapsed));
        menu.Items.Add(Item("Sortuj A–Z", () => _mgr.SortFence(Model)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Nowy fence…", () => _mgr.RequestNewFence(DesktopLayer.CursorPos())));
        menu.Items.Add(Item("Przywołaj kotka tutaj", SummonCat));
        if (!Model.IsDefault)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Usuń fence", () => _mgr.DeleteFence(Model)));
        }
        Open(menu, (UIElement)sender, e);
    }

    private void OnBodyMenu(object sender, ContextMenuEventArgs e)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item("Nowy fence tutaj…", () => _mgr.RequestNewFence(DesktopLayer.CursorPos())));
        menu.Items.Add(Item("Przywołaj kotka tutaj", SummonCat));
        menu.Items.Add(Item("Sortuj A–Z", () => _mgr.SortFence(Model)));
        Open(menu, (UIElement)sender, e);
    }

    private static void SummonCat()
    {
        var p = DesktopLayer.CursorPos();
        App.Cat?.SummonTo(p.X, p.Y);
    }

    // ---------- ikony ----------

    private UIElement CreateItem(string path)
    {
        var sp = new StackPanel
        {
            Width = 84,
            Margin = new Thickness(2),
            Background = Brushes.Transparent,
            Tag = path,
            ToolTip = Path.GetFileName(path),
            Visibility = Matches(path) ? Visibility.Visible : Visibility.Collapsed
        };
        var image = new Image { Width = 32, Height = 32, Margin = new Thickness(0, 4, 0, 0) };
        image.Source = IconCache.GetOrLoad(path, loaded =>
        {
            if (loaded is null) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsLoaded) image.Source = loaded;
            }));
        });
        sp.Children.Add(image);
        sp.Children.Add(new TextBlock
        {
            Text = FenceManager.DisplayName(path),
            FontSize = 11,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxHeight = 30,
            Margin = new Thickness(0, 2, 0, 2)
        });

        sp.MouseLeftButtonDown += OnItemDown;
        sp.MouseMove += OnItemMove;
        sp.MouseEnter += (_, _) => { if (!_selected.Contains(path)) sp.Background = HoverBrush; };       // podświetlenie pod myszką
        sp.MouseLeave += (_, _) => { if (!_selected.Contains(path)) sp.Background = Brushes.Transparent; };
        sp.ContextMenuOpening += OnItemMenu;
        sp.Background = _selected.Contains(path) ? SelectedBrush : Brushes.Transparent;
        return sp;
    }

    private void OnItemDown(object sender, MouseButtonEventArgs e)
    {
        var path = (string)((FrameworkElement)sender).Tag;
        e.Handled = true;                          // nie czyść zaznaczenia w ScrollViewer

        if (e.ClickCount == 2) { Open(path); return; }

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            if (!_selected.Remove(path)) _selected.Add(path);
        }
        else if (!_selected.Contains(path))
        {
            _selected.Clear();
            _selected.Add(path);
        }
        RefreshSelection();

        _dragStart = e.GetPosition(this);
        _dragKey = path;
    }

    private void OnItemMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragStart is not { } start || _dragKey is null) return;

        var p = e.GetPosition(this);
        if (Math.Abs(p.X - start.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(p.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var keys = _selected.Contains(_dragKey) ? _selected.ToArray() : new[] { _dragKey };
        _dragStart = null;
        _dragKey = null;

        // Własny format danych (bez FileDrop): upuszczenie poza fence nigdy nie ruszy plików na dysku
        DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(DragFormat, keys), DragDropEffects.Move);
    }

    /// <summary>
    /// Prawy klik na ikonie = to samo menu, co na pulpicie (menu powłoki Windows) plus nasze pozycje
    /// (przenoszenie do fence'a, zmiana nazwy). Gdyby menu systemowe zawiodło, pokazujemy menu zapasowe.
    /// </summary>
    private void OnItemMenu(object sender, ContextMenuEventArgs e)
    {
        var path = (string)((FrameworkElement)sender).Tag;
        if (!_selected.Contains(path))
        {
            _selected.Clear();
            _selected.Add(path);
            RefreshSelection();
        }
        var keys = _selected.ToArray();
        e.Handled = true;

        var actions = new Dictionary<int, Action>();
        var custom = new List<ShellContextMenu.CustomEntry>();
        int id = 1;
        const string moveTitle = "Przenieś do fence'a";

        foreach (var f in _mgr.Fences.Where(f => f.Id != Model.Id))
        {
            var fid = f.Id;
            custom.Add(new ShellContextMenu.CustomEntry(id, f.Name, moveTitle));
            actions[id++] = () => _mgr.MoveItems(keys, fid);
        }
        custom.Add(new ShellContextMenu.CustomEntry(id, "Nowy fence…", moveTitle));
        actions[id++] = () => _mgr.MoveToNewFence(keys);

        if (keys.Length == 1)
        {
            custom.Add(new ShellContextMenu.CustomEntry(id, "Zmień nazwę…"));
            actions[id++] = () => _mgr.RenameItem(path);
        }
        custom.Add(new ShellContextMenu.CustomEntry(id, "Pokaż w Eksploratorze"));
        actions[id++] = () => Reveal(path);

        int? result = null;
        if (App.Settings.NativeItemMenu)
        {
            try { result = ShellContextMenu.Show(this, keys, custom, DesktopLayer.CursorPos()); }
            catch (Exception ex) { Log.Error(ex); }
        }

        if (result is null) { ShowFallbackItemMenu((UIElement)sender, path, keys); return; }
        if (result > 0 && actions.TryGetValue(result.Value, out var action)) action();
    }

    private void ShowFallbackItemMenu(UIElement target, string path, string[] keys)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item("Otwórz", () => Open(path)));

        var move = new MenuItem { Header = keys.Length > 1 ? $"Przenieś zaznaczone ({keys.Length}) do" : "Przenieś do" };
        foreach (var f in _mgr.Fences.Where(f => f.Id != Model.Id))
        {
            var id = f.Id;
            move.Items.Add(Item(f.Name, () => _mgr.MoveItems(keys, id)));
        }
        if (move.Items.Count > 0) move.Items.Add(new Separator());
        move.Items.Add(Item("Nowy fence…", () => _mgr.MoveToNewFence(keys)));
        menu.Items.Add(move);

        if (keys.Length == 1) menu.Items.Add(Item("Zmień nazwę…", () => _mgr.RenameItem(path)));
        menu.Items.Add(Item("Pokaż w Eksploratorze", () => Reveal(path)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Usuń do kosza", () => _mgr.RecycleItems(keys)));

        menu.PlacementTarget = target;
        menu.IsOpen = true;
    }

    /// <summary>Wyciąga fence na wierzch na 5 s i upewnia się, że jest na jakimś monitorze.</summary>
    public void Spotlight()
    {
        if (!IsVisible) Show();
        EnsureOnScreen();
        DesktopLayer.Raise(this, true);

        if (_spotlightTimer is null)
        {
            _spotlightTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _spotlightTimer.Tick += (_, _) =>
            {
                _spotlightTimer.Stop();
                DesktopLayer.Raise(this, false);
            };
        }
        _spotlightTimer.Stop();
        _spotlightTimer.Start();
    }

    private void RefreshSelection()
    {
        foreach (FrameworkElement el in _items.Children)
            if (el is Panel p) p.Background = _selected.Contains((string)p.Tag) ? SelectedBrush : Brushes.Transparent;
    }

    // ---------- drag & drop ----------

    private static void OnDragCheck(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DragFormat) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    // ---------- pomocnicze ----------

    private static MenuItem Item(string header, Action action)
    {
        var mi = new MenuItem { Header = header };
        mi.Click += (_, _) => action();
        return mi;
    }

    private static void Open(ContextMenu menu, UIElement target, ContextMenuEventArgs e)
    {
        menu.PlacementTarget = target;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error(ex); }
    }

    private static void Reveal(string path)
    {
        try { Process.Start("explorer.exe", $"/select,\"{path}\""); }
        catch (Exception ex) { Log.Error(ex); }
    }

    private static Brush Freeze(SolidColorBrush b) { b.Freeze(); return b; }
}
