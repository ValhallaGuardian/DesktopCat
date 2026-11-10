using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace DesktopCat;

/// <summary>
/// Okno "Personalizacja": suwaki zachowania kotka (rozmiar, prędkość, częstotliwość aktywności, zdarzeń i snu),
/// wybór animacji z biblioteki dla poszczególnych miejsc (z animowanym podglądem) oraz wybór łóżeczka (z podglądem).
/// </summary>
public sealed class PersonalizationWindow : Window
{
    private static PersonalizationWindow? _instance;

    // zakładka "Animacje"
    private readonly ListBox _slotList = new();
    private readonly ListBox _libList = new();
    private readonly Image _previewImage = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _previewTitle = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _previewInfo = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _animStatus = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Foreground = Brushes.SeaGreen };
    private readonly TextBlock _libHint = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(2, 6, 2, 0), Visibility = Visibility.Collapsed };
    private readonly FramePlayer _previewPlayer;
    private Button _applyButton = null!, _clearButton = null!;
    private string _slot = "idle";

    // zakładka "Łóżeczko"
    private readonly ListBox _bedList = new();
    private readonly Image _bedImage = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Image _catImage = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TranslateTransform _catShift = new();
    private readonly TextBlock _bedStatus = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Foreground = Brushes.SeaGreen };
    private readonly FramePlayer _catPlayer;
    private Button _useBedButton = null!;

    public static void ShowOrActivate()
    {
        if (_instance is null)
        {
            _instance = new PersonalizationWindow();
            _instance.Closed += (_, _) => _instance = null;
            _instance.Show();
        }
        DesktopLayer.ForceForeground(_instance);
    }

    private PersonalizationWindow()
    {
        Title = "Personalizacja";
        Width = 980;
        Height = 780;
        MinWidth = 880;
        MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;                                       // fence'e i kotek leżą pod oknami, to okno ma być zawsze widoczne

        _previewPlayer = new FramePlayer((clip, frame) =>
        {
            RenderOptions.SetBitmapScalingMode(_previewImage, clip.Pixelated ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
            _previewImage.Source = frame;
        });
        _catPlayer = new FramePlayer((clip, frame) =>
        {
            _catImage.Width = frame.PixelWidth;
            _catImage.Height = frame.PixelHeight;
            _catImage.Source = frame;
        });

        var tabs = new TabControl { Margin = new Thickness(10) };
        tabs.Items.Add(new TabItem { Header = "   Zachowanie   ", Content = BuildBehaviorTab() });
        tabs.Items.Add(new TabItem { Header = "   Animacje   ", Content = BuildAnimationsTab() });
        tabs.Items.Add(new TabItem { Header = "   Łóżeczko   ", Content = BuildBedTab() });
        tabs.SelectionChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, tabs)) return;     // zdarzenie z list wewnątrz zakładek nie jest zmianą zakładki
            if (tabs.SelectedIndex == 2) RefreshCatPreview();
        };
        Content = tabs;

        Closed += (_, _) =>
        {
            _previewPlayer.Stop();
            _catPlayer.Stop();
            App.Settings.Save();                              // suwaki działają na żywo, zapis na końcu
        };
    }

    // =====================================================================================
    // Zakładka: Zachowanie
    // =====================================================================================

    private UIElement BuildBehaviorTab()
    {
        var panel = new StackPanel { Margin = new Thickness(20, 14, 20, 14) };

        panel.Children.Add(Section("Kotek"));
        panel.Children.Add(new TextBlock { Text = "Imię kotka", FontWeight = FontWeights.SemiBold });
        var nameBox = new TextBox { Text = App.Settings.CatName ?? "", MaxLength = 24, Padding = new Thickness(5, 4, 5, 4), Margin = new Thickness(0, 4, 0, 4) };
        nameBox.TextChanged += (_, _) =>
        {
            var trimmed = nameBox.Text.Trim();
            App.Settings.CatName = trimmed.Length == 0 ? null : trimmed;
        };
        panel.Children.Add(nameBox);
        panel.Children.Add(new TextBlock
        {
            Text = "Imię pojawia się nad kotkiem, gdy najedziesz na niego kursorem.",
            Opacity = 0.65, FontSize = 11, Margin = new Thickness(0, 0, 0, 16)
        });

        panel.Children.Add(Section("Wygląd"));
        panel.Children.Add(SliderRow("Rozmiar kotka",
            "Pixel art wygląda najostrzej w wielokrotnościach 64 (np. 128 = dwukrotne powiększenie).",
            64, 256, 16, App.Settings.CatSize, v => $"{(int)v} px",
            v =>
            {
                App.Settings.CatSize = (int)v;
                App.Cat.ApplySize((int)v);
                App.Bed?.Reload();                            // łóżeczko skaluje się razem z kotkiem
            }));

        panel.Children.Add(Section("Ruch"));
        panel.Children.Add(SliderRow("Prędkość chodu",
            "Jak szybko kotek spaceruje po pulpicie.",
            20, 250, 10, App.Settings.WalkSpeed, v => $"{(int)v} px/s",
            v => App.Settings.WalkSpeed = (int)v));
        panel.Children.Add(SliderRow("Jak często kotek coś robi",
            "Średni odstęp między kolejnymi czynnościami kotka (spacer, animacja zdarzenia, drzemka).",
            10, 180, 5, App.Settings.ActionIntervalSeconds, v => $"co ok. {(int)v} s",
            v => { App.Settings.ActionIntervalSeconds = (int)v; App.Cat.RescheduleBehaviors(); }));

        panel.Children.Add(Section("Zdarzenia i sen"));
        panel.Children.Add(SliderRow("Częstotliwość zdarzeń",
            "Jak często zamiast spaceru kotek odgrywa jedną ze swoich animacji zdarzeń (0% = nigdy).",
            0, 100, 5, App.Settings.EventChancePercent, v => $"{(int)v}%",
            v => App.Settings.EventChancePercent = (int)v));
        panel.Children.Add(SliderRow("Jak często kotek idzie spać",
            "Średnio co ile minut kotek idzie do łóżeczka na drzemkę.",
            1, 60, 1, App.Settings.SleepEveryMinutes, v => $"co ok. {(int)v} min",
            v => { App.Settings.SleepEveryMinutes = (int)v; App.Cat.RescheduleBehaviors(); }));
        panel.Children.Add(SliderRow("Długość snu",
            "Jak długo trwa jedna drzemka (z niewielkim losowym rozrzutem).",
            10, 300, 5, App.Settings.SleepSeconds, v => $"ok. {(int)v} s",
            v => App.Settings.SleepSeconds = (int)v));
        panel.Children.Add(SliderRow("Tempo animacji snu",
            "100% = tempo z pliku animacji, 50% = dwa razy wolniej. Podgląd zobaczysz w zakładce Łóżeczko.",
            20, 100, 5, App.Settings.SleepAnimSpeedPercent, v => $"{(int)v}%",
            v => App.Settings.SleepAnimSpeedPercent = (int)v));

        panel.Children.Add(Section("Miauczenie"));
        panel.Children.Add(SliderRow("Dymki z miauczeniem",
            "Co jakiś czas obok kotka (na północny wschód) pojawia się na kilka sekund dymek z „meoow” i innymi kocimi dźwiękami. 0 = wyłączone.",
            0, 180, 5, App.Settings.BubbleEverySeconds, v => (int)v == 0 ? "wyłączone" : $"co ok. {(int)v} s",
            v => { App.Settings.BubbleEverySeconds = (int)v; App.Cat.RescheduleBubbles(); }));

        return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    // =====================================================================================
    // Zakładka: Animacje
    // =====================================================================================

    private UIElement BuildAnimationsTab()
    {
        var root = new Grid { Margin = new Thickness(14) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // --- lewa kolumna: miejsca animacji ---
        var left = new DockPanel { Margin = new Thickness(0, 0, 16, 0) };
        var leftTitle = Section("Miejsca animacji");
        DockPanel.SetDock(leftTitle, Dock.Top);
        left.Children.Add(leftTitle);
        foreach (var slot in AnimationLibrary.Slots)
            _slotList.Items.Add(new ListBoxItem { Tag = slot, Padding = new Thickness(8, 6, 8, 6) });
        left.Children.Add(_slotList);
        Grid.SetColumn(left, 0);
        root.Children.Add(left);

        // --- prawa kolumna: podgląd, lista, przyciski ---
        var right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var previewFrame = new Border
        {
            Width = 190,
            Height = 190,
            Background = new SolidColorBrush(Color.FromRgb(0xE9, 0xE9, 0xE9)),
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Child = _previewImage,
            Padding = new Thickness(8)
        };
        var info = new StackPanel { Margin = new Thickness(16, 4, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        info.Children.Add(new TextBlock { Text = "PODGLĄD", FontSize = 11, Opacity = 0.55 });
        info.Children.Add(_previewTitle);
        info.Children.Add(_previewInfo);
        info.Children.Add(_animStatus);

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(previewFrame, Dock.Left);
        top.Children.Add(previewFrame);
        top.Children.Add(info);
        Grid.SetRow(top, 0);
        right.Children.Add(top);

        var listTitle = Section("Dostępne animacje (wbudowane w program)");
        Grid.SetRow(listTitle, 1);
        right.Children.Add(listTitle);

        var libHost = new DockPanel();
        DockPanel.SetDock(_libHint, Dock.Bottom);
        libHost.Children.Add(_libHint);
        libHost.Children.Add(_libList);
        Grid.SetRow(libHost, 2);
        right.Children.Add(libHost);

        _applyButton = MakeButton("✔ Użyj tej animacji", () => App.Guard("Wybór animacji", ApplySelectedAnimation), accent: true);
        _clearButton = MakeButton("Wyczyść miejsce", () => App.Guard("Czyszczenie animacji", ClearSlot));
        var addButton = MakeButton("Dodaj z pliku…", () => App.Guard("Dodawanie animacji", AddAnimationFromFile));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(_applyButton);
        buttons.Children.Add(_clearButton);
        buttons.Children.Add(addButton);
        Grid.SetRow(buttons, 3);
        right.Children.Add(buttons);

        Grid.SetColumn(right, 1);
        root.Children.Add(right);

        _slotList.SelectionChanged += (_, _) =>
        {
            if (_slotList.SelectedItem is ListBoxItem { Tag: string slot }) { _slot = slot; PopulateLibrary(); }
        };
        _libList.SelectionChanged += (_, _) => PreviewSelected();
        _libList.MouseDoubleClick += (_, _) => App.Guard("Wybór animacji", ApplySelectedAnimation);

        RefreshSlotList();
        _slotList.SelectedIndex = 0;
        return root;
    }

    private void RefreshSlotList()
    {
        foreach (ListBoxItem item in _slotList.Items)
        {
            var slot = (string)item.Tag;
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = AnimationLibrary.SlotLabel(slot), FontWeight = FontWeights.SemiBold });
            text.Children.Add(new TextBlock { Text = ChoiceText(slot), FontSize = 11, Opacity = 0.65, TextTrimming = TextTrimming.CharacterEllipsis });
            item.Content = text;
        }
    }

    private static string ChoiceText(string slot)
    {
        var choice = LibraryCatalog.ChoiceOf(slot);
        if (choice is not null)
        {
            if (choice.StartsWith("plik:", StringComparison.Ordinal)) return "własny plik: " + choice[5..];
            var name = LibraryCatalog.In(AnimationLibrary.CategoryOf(slot))
                .FirstOrDefault(i => string.Equals(i.FileName, choice, StringComparison.OrdinalIgnoreCase))?.Name;
            return name ?? choice;
        }
        return AnimationLibrary.HasFrames(slot) ? "własne pliki w folderze" : "— brak —";
    }

    private void PopulateLibrary()
    {
        _libList.Items.Clear();
        var items = LibraryCatalog.In(AnimationLibrary.CategoryOf(_slot));
        var current = LibraryCatalog.ChoiceOf(_slot);

        ListBoxItem? selected = null;
        foreach (var item in items)
        {
            bool applied = string.Equals(item.FileName, current, StringComparison.OrdinalIgnoreCase);
            var row = new ListBoxItem
            {
                Tag = item,
                Padding = new Thickness(8, 5, 8, 5),
                Content = (applied ? "✓   " : "      ") + item.Name,
                FontWeight = applied ? FontWeights.SemiBold : FontWeights.Normal
            };
            _libList.Items.Add(row);
            if (applied) selected = row;
        }

        bool empty = items.Count == 0;
        _libHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        _libHint.Text = empty
            ? $"Biblioteka nie ma jeszcze animacji dla tego miejsca. Dodaj pliki do folderu Library\\{AnimationLibrary.CategoryOf(_slot)} w projekcie przed zbudowaniem programu albo użyj „Dodaj z pliku…”."
            : "";
        _applyButton.IsEnabled = !empty;

        _libList.SelectedItem = selected;           // zaznacza aktualnie ustawioną (jej podgląd odpali się sam)
        if (selected is null) PreviewSelected();
        _clearButton.IsEnabled = AnimationLibrary.HasFrames(_slot) || current is not null;
    }

    private void PreviewSelected()
    {
        if (_libList.SelectedItem is ListBoxItem { Tag: LibraryItem item })
            ShowPreview(LibraryCatalog.PreviewClip(item), item.Name);
        else
            ShowPreview(AnimationLibrary.LoadDirectory(AnimationLibrary.FolderOf(_slot), _slot, cache: false), "Aktualnie ustawione");
    }

    private void ShowPreview(Clip? clip, string title)
    {
        _previewTitle.Text = title;
        if (clip is null)
        {
            _previewPlayer.Stop();
            _previewImage.Source = null;
            _previewInfo.Text = "To miejsce jest puste: kotek użyje ruchu awaryjnego albo nic nie zrobi.";
            return;
        }

        _ = _previewPlayer.Play(clip, loop: true);
        _previewInfo.Text = $"{clip.Frames.Length} klatek  ·  {clip.Fps:0} kl./s" + (clip.FacesLeft ? "  ·  patrzy w lewo" : "");
    }

    private void ApplySelectedAnimation()
    {
        if (_libList.SelectedItem is not ListBoxItem { Tag: LibraryItem item }) return;
        LibraryCatalog.Apply(_slot, item);
        AfterAnimationChange($"Ustawiono „{item.Name}”: {AnimationLibrary.SlotLabel(_slot)}.");
    }

    private void ClearSlot()
    {
        LibraryCatalog.Clear(_slot);
        AfterAnimationChange($"Wyczyszczono: {AnimationLibrary.SlotLabel(_slot)}.");
    }

    private void AddAnimationFromFile()
    {
        var dialog = new OpenFileDialog { Filter = "Obrazy (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp", Title = "Wybierz arkusz animacji lub klatkę" };
        if (dialog.ShowDialog(this) != true) return;
        LibraryCatalog.ApplyFile(_slot, dialog.FileName);
        AfterAnimationChange($"Dodano własny plik: {System.IO.Path.GetFileName(dialog.FileName)}.");
    }

    private void AfterAnimationChange(string message)
    {
        App.Cat.RefreshAnimations();
        RefreshSlotList();
        PopulateLibrary();
        _animStatus.Text = message;
    }

    // =====================================================================================
    // Zakładka: Łóżeczko
    // =====================================================================================

    private BitmapSource? _bedBitmap;

    private UIElement BuildBedTab()
    {
        var root = new Grid { Margin = new Thickness(14) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(410) });

        // --- lewa strona: siatka łóżeczek ---
        var left = new DockPanel { Margin = new Thickness(0, 0, 16, 0) };
        var leftTitle = Section("Dostępne łóżeczka");
        DockPanel.SetDock(leftTitle, Dock.Top);
        left.Children.Add(leftTitle);

        _bedList.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
        ScrollViewer.SetHorizontalScrollBarVisibility(_bedList, ScrollBarVisibility.Disabled);
        _bedList.SelectionChanged += (_, _) => PreviewBed();
        _bedList.MouseDoubleClick += (_, _) => App.Guard("Wybór łóżeczka", UseSelectedBed);
        left.Children.Add(_bedList);
        Grid.SetColumn(left, 0);
        root.Children.Add(left);

        // --- prawa strona: podgląd (kotek śpi), suwaki, przyciski ---
        var right = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        right.Children.Add(Section("Podgląd: kotek śpi w łóżeczku"));

        var stage = new Grid { Width = 170, Height = 170 };          // jednostki = piksele grafiki kotka; Viewbox powiększa
        stage.Children.Add(_bedImage);
        _catImage.RenderTransform = _catShift;
        stage.Children.Add(_catImage);
        var zoom = new Viewbox { Stretch = Stretch.Uniform, Child = stage };
        RenderOptions.SetBitmapScalingMode(zoom, BitmapScalingMode.NearestNeighbor);
        right.Children.Add(new Border
        {
            Width = 300,
            Height = 300,
            Background = new SolidColorBrush(Color.FromRgb(0xE9, 0xE9, 0xE9)),
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Child = zoom,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 14)
        });

        right.Children.Add(SliderRow("Rozmiar łóżeczka",
            "Skaluje samo łóżeczko; rozmiar kotka zostaje bez zmian (ten ustawiasz w zakładce Zachowanie).",
            25, 300, 5, App.Settings.BedScalePercent, v => $"{(int)v}%",
            v =>
            {
                App.Settings.BedScalePercent = (int)v;
                App.Bed?.Reload();
                UpdateBedPreview();
            }));
        right.Children.Add(SliderRow("Pozycja kotka: lewo / prawo",
            "Przesuwa kotka w poziomie, gdy leży w łóżeczku (dodatnie = w prawo).",
            -120, 120, 2, App.Settings.BedCatOffsetX, v => $"{(int)v:+#;-#;0} px",
            v => { App.Settings.BedCatOffsetX = (int)v; UpdateCatShift(); }));
        right.Children.Add(SliderRow("Pozycja kotka: góra / dół",
            "Przesuwa kotka w pionie (dodatnie = niżej).",
            -100, 100, 2, App.Settings.BedCatOffset, v => $"{(int)v:+#;-#;0} px",
            v => { App.Settings.BedCatOffset = (int)v; UpdateCatShift(); }));

        _useBedButton = MakeButton("✔ Użyj tego łóżeczka", () => App.Guard("Wybór łóżeczka", UseSelectedBed), accent: true);
        var defaultButton = MakeButton("Domyślne", () => App.Guard("Łóżeczko", UseDefaultBed));
        var addButton = MakeButton("Dodaj z pliku…", () => App.Guard("Dodawanie łóżeczka", AddBedFromFile));
        var buttons = new WrapPanel();
        buttons.Children.Add(_useBedButton);
        buttons.Children.Add(defaultButton);
        buttons.Children.Add(addButton);
        right.Children.Add(buttons);
        right.Children.Add(_bedStatus);

        var rightScroll = new ScrollViewer { Content = right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetColumn(rightScroll, 1);
        root.Children.Add(rightScroll);

        PopulateBeds();
        RefreshCatPreview();
        return root;
    }

    private void PopulateBeds()
    {
        _bedList.Items.Clear();
        var beds = LibraryCatalog.In("beds");
        var current = App.Settings.BedChoice;

        ListBoxItem? selected = null;
        foreach (var bed in beds)
        {
            bool applied = string.Equals(bed.FileName, current, StringComparison.OrdinalIgnoreCase);
            var image = new Image { Width = 128, Height = 128, Source = LibraryCatalog.LoadBitmap(bed), Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);

            var card = new StackPanel { Width = 136 };
            card.Children.Add(image);
            card.Children.Add(new TextBlock
            {
                Text = (applied ? "✓ " : "") + bed.Name,
                HorizontalAlignment = HorizontalAlignment.Center,
                FontWeight = applied ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 4, 0, 0)
            });

            var item = new ListBoxItem { Tag = bed, Content = card, Margin = new Thickness(3), Padding = new Thickness(4) };
            _bedList.Items.Add(item);
            if (applied) selected = item;
        }

        _bedList.SelectedItem = selected;
        if (selected is null) PreviewBed();

        _useBedButton.IsEnabled = beds.Count > 0;
        if (beds.Count == 0)
            _bedStatus.Text = "Biblioteka nie ma jeszcze łóżeczek. Dodaj pliki PNG do folderu Library\\beds w projekcie przed zbudowaniem programu albo użyj „Dodaj z pliku…”.";
    }

    private void PreviewBed()
    {
        BitmapSource? bitmap = null;
        if (_bedList.SelectedItem is ListBoxItem { Tag: LibraryItem item }) bitmap = LibraryCatalog.LoadBitmap(item);
        else if (File.Exists(LibraryCatalog.BedFile)) bitmap = LoadFile(LibraryCatalog.BedFile);

        _bedBitmap = bitmap;
        UpdateBedPreview();
    }

    /// <summary>Łóżeczko w podglądzie ma ten sam rozmiar względem kotka, co na pulpicie (suwak rozmiaru łóżeczka).</summary>
    private void UpdateBedPreview()
    {
        if (_bedBitmap is null)
        {
            _bedImage.Source = null;
            return;
        }
        double k = Math.Clamp(App.Settings.BedScalePercent, 25, 400) / 100.0;
        _bedImage.Width = _bedBitmap.PixelWidth * k;
        _bedImage.Height = _bedBitmap.PixelHeight * k;
        _bedImage.Source = _bedBitmap;
    }

    private static BitmapSource? LoadFile(string path)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    /// <summary>Kotek w podglądzie śpi (animacja snu w tempie z ustawień); bez animacji snu pokazujemy idle.</summary>
    private void RefreshCatPreview()
    {
        var clip = AnimationLibrary.Resolve("sleep") ?? AnimationLibrary.Resolve("idle");
        if (clip is null)
        {
            _catPlayer.Stop();
            _catImage.Source = null;
            return;
        }

        double speed = clip.Name == "sleep" ? Math.Clamp(App.Settings.SleepAnimSpeedPercent, 10, 100) / 100.0 : 1.0;
        _ = _catPlayer.Play(clip, loop: true, speed: speed);
        UpdateCatShift();
    }

    private void UpdateCatShift()
    {
        double scale = Math.Max(1, App.Settings.CatSize / 64.0);
        _catShift.X = App.Settings.BedCatOffsetX / scale;            // te same przeliczenia co przy prawdziwym łóżeczku
        _catShift.Y = (App.Settings.BedCatOffset - 10) / scale;
    }

    private void UseSelectedBed()
    {
        if (_bedList.SelectedItem is not ListBoxItem { Tag: LibraryItem item }) return;
        LibraryCatalog.ApplyBed(item);
        AfterBedChange($"Ustawiono łóżeczko „{item.Name}”.");
    }

    private void UseDefaultBed()
    {
        LibraryCatalog.ClearBed();
        AfterBedChange("Przywrócono domyślne, rysowane łóżeczko.");
    }

    private void AddBedFromFile()
    {
        var dialog = new OpenFileDialog { Filter = "Obrazy (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp", Title = "Wybierz obrazek łóżeczka" };
        if (dialog.ShowDialog(this) != true) return;
        LibraryCatalog.ApplyBedFile(dialog.FileName);
        AfterBedChange($"Dodano własne łóżeczko: {System.IO.Path.GetFileName(dialog.FileName)}.");
    }

    private void AfterBedChange(string message)
    {
        App.Bed?.Reload();
        PopulateBeds();
        _bedStatus.Text = message;
    }

    // =====================================================================================
    // Elementy wspólne
    // =====================================================================================

    private static UIElement Section(string text)
    {
        return new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8)),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Margin = new Thickness(0, 4, 0, 10),
            Padding = new Thickness(0, 0, 0, 4),
            Child = new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold }
        };
    }

    /// <summary>Wiersz z suwakiem: tytuł, wartość po prawej, suwak i opis. Zmiany działają od razu.</summary>
    private static UIElement SliderRow(string title, string description, double min, double max, double step, double value,
                                       Func<double, string> format, Action<double> apply)
    {
        var titleText = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold };
        var valueText = new TextBlock { FontWeight = FontWeights.SemiBold, Foreground = Brushes.SteelBlue, HorizontalAlignment = HorizontalAlignment.Right };

        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(valueText, 1);
        head.Children.Add(titleText);
        head.Children.Add(valueText);

        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            TickFrequency = step,
            IsSnapToTickEnabled = true,
            SmallChange = step,
            LargeChange = step * 2,
            Value = Math.Clamp(value, min, max),
            Margin = new Thickness(0, 4, 0, 2)
        };
        valueText.Text = format(slider.Value);
        slider.ValueChanged += (_, e) =>
        {
            valueText.Text = format(e.NewValue);
            apply(e.NewValue);
        };

        var box = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        box.Children.Add(head);
        box.Children.Add(slider);
        box.Children.Add(new TextBlock { Text = description, Opacity = 0.65, FontSize = 11, TextWrapping = TextWrapping.Wrap });
        return box;
    }

    private static Button MakeButton(string text, Action action, bool accent = false)
    {
        var button = new Button
        {
            Content = text,
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(0, 0, 8, 0),
            FontWeight = accent ? FontWeights.SemiBold : FontWeights.Normal
        };
        button.Click += (_, _) => action();
        return button;
    }
}
