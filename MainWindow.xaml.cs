using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using F = System.Windows.Forms;

namespace VTubeDeck;

record Tile(string Key, string Label, string Id, string Kind, bool Active, string Icon = "", string File = "");
public partial class MainWindow : Window
{
    readonly string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VTubeDeck", "settings.json");
    Dictionary<string, string> cfg = new();
    readonly F.NotifyIcon tray = new();
    readonly F.ToolStripMenuItem pin = new("Поверх окон");
    List<Tile> models = [], actions = [];
    readonly Dictionary<string, BitmapImage> cache = new();
    readonly Brush accent = new SolidColorBrush(Color.FromRgb(101, 83, 187));
    readonly Brush panel = new SolidColorBrush(Color.FromRgb(39, 42, 55));
    Studio? api;
    bool busy, exit, denied;
    string current = "";
    DateTime until;
    public MainWindow()
    {
        InitializeComponent();
        try { if (File.Exists(path)) cfg = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new(); } catch { MessageBox.Show("Не удалось прочитать настройки."); }
        if (cfg.ContainsKey("x")) { Left = int.Parse(cfg["x"]); Top = int.Parse(cfg["y"]); }
        LoadGroups();
        Width = SizeOf("deckWidth", 680);
        Height = SizeOf("deckHeight", 525);
        Sidebar.Width = new GridLength(SizeOf("sidebar", 175));
        Scroll.SizeChanged += (_, _) => ResizeCards();
        SetPin(cfg.ContainsKey("pin"));
        tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        tray.Text = "VTube Deck";
        var menu = tray.ContextMenuStrip = new();
        menu.Items.Add("Вернуть", null, (_, _) => Restore());
        menu.Items.Add("Показать на текущем экране", null, (_, _) => Restore(true));
        menu.Items.Add(pin);
        pin.Click += (_, _) => SetPin(!Topmost);
        menu.Items.Add("Модели", null, (_, _) => Open(false));
        menu.Items.Add("Эмоции", null, (_, _) => Open(true));
        menu.Items.Add("Выйти", null, (_, _) => { exit = true; Close(); });
        tray.DoubleClick += (_, _) => Restore();
        tray.Visible = true;
        Closing += (_, e) => { Save(); if (!exit) { e.Cancel = true; Hide(); } else { tray.Dispose(); api?.Dispose(); } };
        Loaded += async (_, _) =>
        {
            var p = PointToScreen(new Point(40, 20));
            if (!F.Screen.AllScreens.Any(s => s.WorkingArea.Contains((int)p.X, (int)p.Y))) Restore(true);
            var area = F.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle).WorkingArea;
            var edge = PresentationSource.FromVisual(this)!.CompositionTarget.TransformFromDevice.Transform(new Point(area.Right, area.Bottom));
            Left = Math.Min(Left, edge.X - ActualWidth);
            Top = Math.Min(Top, edge.Y - ActualHeight);
            ModelSearch.Focus();
            while (!exit) { if (IsVisible && editor == null && !busy && !denied) await Run(null); await Task.Delay(1800); }
        };
    }
    void Save()
    {
        try
        {
            if (IsLoaded) { Remember(); cfg["x"] = ((int)Left).ToString(); cfg["y"] = ((int)Top).ToString(); }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(cfg));
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception e) { Status.Text = e.Message; }
    }
    void Restore(bool center = false)
    {
        Show(); WindowState = WindowState.Normal;
        if (center)
        {
            var r = F.Screen.FromPoint(F.Cursor.Position).WorkingArea;
            var p = PresentationSource.FromVisual(this)!.CompositionTarget.TransformFromDevice.Transform(new Point(r.Left + r.Width / 2, r.Top + r.Height / 2));
            Left = p.X - Width / 2; Top = p.Y - Height / 2;
        }
        Topmost = true; Activate(); Topmost = pin.Checked; Search.Focus();
    }
    int SizeOf(string key, int fallback) => int.TryParse(cfg.GetValueOrDefault(key), out var n) ? n : fallback;
    void Remember()
    {
        cfg["deckWidth"] = ((int)ActualWidth).ToString();
        cfg["deckHeight"] = ((int)ActualHeight).ToString();
        cfg["sidebar"] = ((int)Sidebar.ActualWidth).ToString();
    }
    void SplitDone(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e) => Save();
    void Open(bool tab) { Restore(); (tab ? Search : ModelSearch).Focus(); }
    void HideClick(object s, RoutedEventArgs e) => Hide();
    void Drag(object s, MouseButtonEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }
    void SetPin(bool value) { Topmost = pin.Checked = value; Pin.Background = value ? accent : Brushes.Transparent; if (value) cfg["pin"] = "1"; else cfg.Remove("pin"); }
    void TogglePin(object s, RoutedEventArgs e) => SetPin(!Topmost);
    void Filter(object s, TextChangedEventArgs e)
    {
        if (Cards == null || ModelCards == null) return;
        if (s == ModelSearch) ModelScroll.ScrollToTop();
        Highlight(s == ModelSearch);
    }

    readonly List<Grid> orderedModels = new();
    void ClearModelFilters(object sender, RoutedEventArgs e)
    {
        modelGroups.Clear();
        CommitGroups(true);
        ModelScroll.ScrollToTop();
    }

    void Highlight(bool left)
    {
        var input = left ? ModelSearch : Search;
        var panel = left ? ModelCards : Cards;
        (left ? ModelHint : Hint).Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        var terms = CardSearch.Terms(input.Text);
        var visible = 0;
        var group = Group(left);
        if (left)
        {
            ModelCards.Children.Clear();
            HiddenModels.Children.Clear();
            foreach (var card in orderedModels)
            {
                var tile = (Tile)card.Tag;
                var match = CardSearch.Matches(CardSearch.Normalize(DisplayLabel(tile)), terms);
                bool hidden = !group.Accept(tile.Key);
                bool extra = hidden && match && terms.Length > 0;
                card.Visibility = match && (!hidden || extra) ? Visibility.Visible : Visibility.Collapsed;
                (extra ? HiddenModels : ModelCards).Children.Add(card);
                if (match && !hidden) visible++;
            }
            int extras = HiddenModels.Children.Count;
            HiddenSection.Visibility = extras > 0 ? Visibility.Visible : Visibility.Collapsed;
            HiddenTitle.Text = $"Скрыты фильтром · {extras}";
            NoTagHits.Visibility = visible == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (orderedModels.Count > 0) ModelEmpty.Text = visible + extras == 0 ? "Нет совпадений" : "";
        }
        else
        {
            foreach (Grid card in panel.Children)
            {
                var tile = (Tile)card.Tag;
                var hit = CardSearch.Matches(CardSearch.Normalize(DisplayLabel(tile)), terms);
                var show = group.Accept(tile.Key);
                card.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                card.Opacity = hit ? 1 : 0.24;
                if (show) visible++;
            }
            if (panel.Children.Count > 0) Empty.Text = visible == 0 ? "Нет совпадений" : "";
        }
        var badge = left ? ModelCount : ActionCount;
        int count = group.Selected.Count + (group.Untagged ? 1 : 0);
        badge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ((TextBlock)badge.Child).Text = count.ToString();
    }
    ContextMenu NewMenu() => new() { Style = (Style)FindResource("PopupMenu") };
    static class MenuIcons
    {
        public static readonly Geometry Check = Geometry.Parse("M2,8 L6,12 14,4");
        public static readonly Geometry Folder = Geometry.Parse("M1,4 Q1,3 2,3 H6 L8,5 H14 Q15,5 15,6 V12 Q15,13 14,13 H2 Q1,13 1,12 Z");
        public static readonly Geometry Refresh = Geometry.Parse("M14,6 A6,6 0 1 0 14,10 M14,2 V6 H10");
        public static readonly Geometry Download = Geometry.Parse("M8,1 V10 M4,6 L8,10 12,6 M2,11 V14 H14 V11");
        public static readonly Geometry Edit = Geometry.Parse("M2,14 L3,10 12,1 15,4 6,13 Z M10,3 L13,6");
        public static readonly Geometry Color = Geometry.Parse("M8,1 Q1,1 1,8 Q1,14 7,15 Q10,15 9,12 Q8,10 12,10 Q15,10 15,7 Q15,1 8,1 Z M5,6 h0.5 M8,4 h0.5 M11,6 h0.5");
        public static readonly Geometry Camera = Geometry.Parse("M1,5 H5 L6,3 H10 L11,5 H15 V14 H1 Z M5,9 A3,3 0 1 0 11,9 A3,3 0 1 0 5,9");
        public static readonly Geometry Image = Geometry.Parse("M1,2 H15 V14 H1 Z M1,12 L6,7 10,11 12,9 15,12 M11,5 h1");
        public static readonly Geometry Reset = Geometry.Parse("M2,2 V7 H7 M2,7 Q5,3 10,4 C16,5 16,14 8,14");
    }
    void Add(ContextMenu menu, string label, Geometry? icon, Action act)
    {
        var item = new MenuItem { Header = label, Tag = icon, Style = (Style)FindResource("PopupItem") }; item.Click += (_, _) => act(); menu.Items.Add(item);
    }
    static readonly Version AppVersion = Version.Parse(typeof(MainWindow).Assembly.GetName().Version!.ToString(3));
    bool SmallModels => cfg.ContainsKey("smallModels");
    void DisplaySettings()
    {
        ShowSheet("Настройки отображения");
        void Section(string title, string first, string second, bool selected, Action<bool> set)
        {
            Rows.Children.Add(new TextBlock { Text = title, Margin = new Thickness(5, 9, 0, 4), Foreground = Brushes.Lavender });
            var buttons = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            buttons.Children.Add(Choice(first, () => { set(false); DisplaySettings(); }, !selected));
            buttons.Children.Add(Choice(second, () => { set(true); DisplaySettings(); }, selected));
            Rows.Children.Add(buttons);
        }
        Section("Модели", "Карточки", "Компактный список", SmallModels, small =>
        {
            if (small) cfg["smallModels"] = "1"; else cfg.Remove("smallModels");
            Draw(); Save();
        });
        Section("Эмоции", "С превью", "Цветные названия", Compact, Mode);
    }

    void SupportClick(object sender, RoutedEventArgs e) => Support();
    void Support()
    {
        const string url = "https://www.donationalerts.com/r/ocean_chan";
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { MessageBox.Show(this, "Не удалось открыть браузер. Ссылка для поддержки: " + url, "DonationAlerts"); }
    }

    void Options(object s, RoutedEventArgs e)
    {
        var m = NewMenu();
        Add(m, "Настройки отображения", Geometry.Parse("M1,2 H15 V14 H1 Z M6,2 V14 M6,8 H15"), DisplaySettings);
        Add(m, "Открыть папку снимков", MenuIcons.Folder, OpenPhotos);
        Add(m, "Папка Live2DModels…", MenuIcons.Folder, () =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog();
            if (dlg.ShowDialog() == true) { cfg["folder"] = dlg.FolderName; Save(); RefreshIcons(); }
        });
        Add(m, "Обновить превью моделей", MenuIcons.Refresh, RefreshIcons);
        Add(m, "Подключиться заново", MenuIcons.Refresh, () => { api?.Dispose(); api = null; denied = false; });
        Add(m, $"Проверить обновления · v{AppVersion}", MenuIcons.Download, Updates);
        Add(m, "Сказать спасибо", (Geometry)FindResource("Heart"), Support);
        m.IsOpen = true;
    }
    async void Updates()
    {
        try
        {
            using var http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"VTubeDeck/{AppVersion}");
            var tag = JsonNode.Parse(await http.GetStringAsync("https://api.github.com/repos/nknwns/VTubeDeck/releases/latest"))!["tag_name"]!.ToString();
            if (Version.Parse(tag.TrimStart('v')) <= AppVersion) { MessageBox.Show("Установлена последняя версия.", "VTube Deck"); return; }
            if (MessageBox.Show($"Доступна {tag}. Открыть страницу загрузки?", "VTube Deck", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        }
        catch { if (MessageBox.Show("Проверка не удалась. Открыть релизы?", "VTube Deck", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return; }
        try { Process.Start(new ProcessStartInfo("https://github.com/nknwns/VTubeDeck/releases/latest") { UseShellExecute = true }); } catch { MessageBox.Show("Не удалось открыть браузер"); }
    }
    void ResizeCards() => Cards.Columns = Compact ? 2 : Math.Clamp((int)(Scroll.ActualWidth / 112), 2, 10);
    string DisplayLabel(Tile t) => cfg.GetValueOrDefault("name" + t.Key, string.IsNullOrWhiteSpace(t.Label) ? "Без названия" : t.Label);
    readonly Dictionary<string, string> icons = new();
    void RefreshIcons()
    {
        foreach (var t in models) cache.Remove(t.Key);
        icons.Clear();
        var roots = new List<string>();
        if (cfg.TryGetValue("folder", out var folder)) roots.Add(folder);
        try
        {
            using var vts = Process.GetProcessesByName("VTube Studio").FirstOrDefault();
            if (vts?.MainModule?.FileName is string exe)
                roots.Add(Path.Combine(Path.GetDirectoryName(exe)!, "VTube Studio_Data", "StreamingAssets", "Live2DModels"));
        }
        catch (Exception ex) { Debug.WriteLine(ex.Message); }
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    MaxRecursionDepth = 3,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint
                };
                foreach (var file in Directory.EnumerateFiles(root, "*.vtube.json", options))
                {
                    try
                    {
                        using var json = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                        var data = json.RootElement;
                        if (!data.TryGetProperty("ModelID", out var id)) continue;
                        var tile = models.FirstOrDefault(t => string.Equals(t.Id, id.GetString(), StringComparison.OrdinalIgnoreCase));
                        if (tile == null || icons.ContainsKey(tile.Key)) continue;
                        var dir = Path.GetDirectoryName(file)!;
                        var local = data.TryGetProperty("FileReferences", out var refs) && refs.TryGetProperty("Icon", out var icon) ? icon.GetString() : null;
                        foreach (var name in new[] { tile.Icon, local })
                        {
                            if (string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name)) continue;
                            var path = Path.GetFullPath(name, dir);
                            if (!path.StartsWith(Path.TrimEndingDirectorySeparator(dir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) continue;
                            icons[tile.Key] = path;
                            break;
                        }
                    }
                    catch (Exception ex) { Debug.WriteLine(ex.Message); }
                }
            }
            catch (Exception ex) { Debug.WriteLine(ex.Message); }
        }
        Draw();
    }
    BitmapImage? Picture(Tile t)
    {
        try
        {
            if (cache.TryGetValue(t.Key, out var img)) return img;
            var file = cfg.GetValueOrDefault(t.Key);
            if (!File.Exists(file)) file = icons.GetValueOrDefault(t.Key);
            if (!File.Exists(file)) return null;
            using var stream = File.OpenRead(file);
            img = new(); img.BeginInit(); img.CacheOption = BitmapCacheOption.OnLoad; img.DecodePixelWidth = 160; img.StreamSource = stream; img.EndInit(); img.Freeze();
            return cache[t.Key] = img;
        }
        catch { return null; }
    }
    TextBox? editor;
    void Rename(Grid card, Button button, Tile tile)
    {
        if (!card.IsLoaded || editor != null) return;
        var input = editor = new TextBox
        {
            Text = DisplayLabel(tile),
            Foreground = Brushes.White,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CaretBrush = Brushes.White,
            SelectionBrush = accent,
            SelectionOpacity = 0.45,
            TextAlignment = TextAlignment.Center,
            Padding = new Thickness(1, 2, 1, 2)
        };
        var frame = new Border
        {
            Child = input,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(5),
            Background = Background,
            BorderBrush = Brushes.MediumPurple,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6)
        };
        void Finish(bool commit)
        {
            if (editor != input) return;
            editor = null;
            card.Children.Remove(frame);
            button.IsEnabled = true;
            var text = input.Text.Trim();
            if (commit && text.Length > 0)
            {
                cfg["name" + tile.Key] = text;
                if (tile.Kind == "model" && tile.Active) Status.Text = text;
                Save();
                Draw();
            }
        }
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true;
            Finish(e.Key == Key.Enter);
            Search.Focus();
        };
        input.LostKeyboardFocus += (_, _) => Finish(false);
        button.IsEnabled = false;
        card.Children.Add(frame);
        input.Focus();
        input.SelectAll();
    }
    void Draw()
    {
        ResizeCards();
        orderedModels.Clear();
        ModelCards.Children.Clear();
        HiddenModels.Children.Clear();
        ModelEmpty.Text = models.Count > 0 ? "" : api == null ? "Проверьте API VTube Studio" : "Нет моделей";
        Cards.Children.Clear();
        DrawList(models, true); DrawList(actions, false);
    }
    void DrawList(List<Tile> list, bool left)
    {
        if (!left) Empty.Text = list.Count > 0 ? "" : api == null ? "Запустите VTube Studio и включите API плагинов" : current != "" ? "Нет выражений или горячих клавиш" : "Выберите модель слева";
        foreach (var t in list.OrderBy(t => Group(left).Rank(t.Key)))
        {
            var name = DisplayLabel(t);
            var stack = new StackPanel();
            var compact = !left && Compact;
            var b = new Button { Content = stack, Padding = new Thickness(5), ToolTip = name + " · ПКМ для настройки", Background = t.Active ? accent : panel };
            if (compact)
            {
                var color = TileColor(t);
                b.Background = new SolidColorBrush(color);
                b.Foreground = Ink(color);
                var row = new DockPanel { Height = 32, Margin = new Thickness(7, 0, 7, 0) };
                row.Children.Add(new CheckBox
                {
                    IsChecked = t.Active,
                    IsHitTestVisible = false,
                    Focusable = false,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 10, 0),
                    Foreground = b.Foreground,
                    Background = b.Background,
                    Template = (ControlTemplate)FindResource("EmotionCheck")
                });
                row.Children.Add(new TextBlock
                {
                    Text = name,
                    VerticalAlignment = VerticalAlignment.Center,
                    FontSize = 15,
                    FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                stack.Children.Add(row);
            }
            else
            {
                var img = Picture(t);
                var box = new Border { Height = left ? 76 : 57, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromRgb(54, 57, 76)) };
                if (img != null) box.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
                else box.Child = new TextBlock { Text = t.Kind == "model" ? "◈" : t.Kind == "hot" ? "ϟ" : "☺", Foreground = Brushes.Lavender, FontSize = 26, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                if (left && SmallModels)
                {
                    var row = new DockPanel();
                    box.Width = box.Height = 32;
                    box.CornerRadius = new CornerRadius(6);
                    if (box.Child is TextBlock glyph) glyph.FontSize = 17;
                    row.Children.Add(box);
                    row.Children.Add(new TextBlock
                    {
                        Text = name,
                        FontSize = 13,
                        Margin = new Thickness(8, 0, 3, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    stack.Children.Add(row);
                }
                else
                {
                    stack.Children.Add(box);
                    stack.Children.Add(new TextBlock { Text = name, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 5, 0, 0) });
                }
            }
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            b.SizeChanged += (_, _) => stack.Width = Math.Max(1, b.ActualWidth - 11);
            b.Click += async (_, _) => { if (left && t.Active) return; while (busy && Deck.IsEnabled) await Task.Delay(30); if (Deck.IsEnabled && api != null && list == (left ? models : actions)) await Run(t); };
            var card = new Grid { Tag = t };
            card.Children.Add(b);
            var menu = b.ContextMenu = NewMenu();
            var pinned = Group(left).Pins.Contains(t.Key);
            if (pinned) card.Children.Add(new Border { Background = accent, CornerRadius = new CornerRadius(7), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Child = new TextBlock { Text = "●", FontSize = 10, Margin = new Thickness(3, 0, 3, 1), Foreground = Brushes.White } });
            Add(menu, pinned ? "Открепить" : "Закрепить", Geometry.Parse("M2,14 L7,9 M4,6 L10,12 10,9 14,5 11,2 7,6 Z"), () => TogglePin(left, t));
            Add(menu, "Теги…", Geometry.Parse("M1,1 H8 L15,8 8,15 1,8 Z M4,5 H6"), () => Manage(left, t));
            Add(menu, "Переименовать", MenuIcons.Edit, () =>
                Dispatcher.InvokeAsync(() => Rename(card, b, t), System.Windows.Threading.DispatcherPriority.Input));
            if (!left) Add(menu, "Сменить цвет…", MenuIcons.Color, () => ChooseColor(t));
            if (!compact) Add(menu, "Превью из снимка", MenuIcons.Camera, () => Capture(t));
            Add(menu, "Выбрать превью…", MenuIcons.Image, () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Изображения|*.png;*.jpg;*.jpeg;*.bmp" };
                if (dlg.ShowDialog() == true) { cfg[t.Key] = dlg.FileName; cache.Remove(t.Key); Save(); Draw(); }
            });
            Add(menu, "Сбросить оформление", MenuIcons.Reset, () => { cfg.Remove("name" + t.Key); cfg.Remove("color" + t.Key); cfg.Remove(t.Key); cache.Remove(t.Key); Save(); Draw(); });
            if (left) orderedModels.Add(card); else Cards.Children.Add(card);
        }
        Highlight(left);
    }
    static string S(JsonNode? n, string k) => n?[k]?.ToString() ?? "";
    async Task Run(Tile? tile)
    {
        busy = true;
        try
        {
            const string pluginName = "VTube Deck", pluginDeveloper = "nknwns";
            if (api == null)
            {
                api = new Studio();
                await api.Connect(8001);
                if (!cfg.TryGetValue("token", out var token))
                {
                    Status.Text = "Разрешите подключение в VTube Studio";
                    denied = true;
                    token = S(await api.Call("AuthenticationToken", new { pluginName, pluginDeveloper }), "authenticationToken");
                    denied = false;
                }
                var auth = await api.Call("Authentication", new { pluginName, pluginDeveloper, authenticationToken = token });
                if (auth["authenticated"]?.GetValue<bool>() != true) { cfg.Remove("token"); Save(); throw new IOException(); }
                cfg["token"] = token; Save();
            }
            if (tile != null)
            {
                if (tile.Kind == "model")
                {
                    Lock("Загрузка · " + DisplayLabel(tile));
                    var response = await api.Call("ModelLoad", new { modelID = tile.Id });
                    if (S(response, "modelID") != tile.Id) throw new InvalidOperationException("Студия не подтвердила выбор модели");
                    var timer = Stopwatch.StartNew();
                    while (true)
                    {
                        var active = await api.Call("CurrentModel");
                        if (active["modelLoaded"]?.GetValue<bool>() == true && S(active, "modelID") == tile.Id) break;
                        if (timer.Elapsed.TotalMinutes > 2) throw new TimeoutException();
                        await Task.Delay(250);
                    }
                }
                else
                {
                    var state = await api.Call("ExpressionState", new { details = false });
                    if (S(state, "modelID") != current) throw new InvalidOperationException("Модель изменилась");
                    if (tile.Kind == "hot") await api.Call("HotkeyTrigger", new { hotkeyID = tile.Id });
                    else
                    {
                        var exp = state["expressions"]!.AsArray().First(n => S(n, "file") == tile.Id);
                        await api.Call("ExpressionActivation", new { expressionFile = tile.Id, active = !exp!["active"]!.GetValue<bool>() });
                    }
                }
            }
            var all = (await api.Call("AvailableModels"))["availableModels"]!.AsArray();
            List<Tile> next = [], buttons = [];
            foreach (var n in all)
            {
                var id = S(n, "modelID"); var label = S(n, "modelName"); var file = S(n, "vtsModelName");
                next.Add(new("m" + id, label == "" ? file.Replace(".vtube.json", "") : label, id, "model", n!["modelLoaded"]!.GetValue<bool>(), S(n, "vtsModelIconName"), file));
            }
            var loaded = next.FirstOrDefault(t => t.Active);
            if (loaded != null)
            {
                var state = await api.Call("ExpressionState", new { details = false });
                var hot = await api.Call("HotkeysInCurrentModel");
                if (S(state, "modelID") == loaded.Id && S(hot, "modelID") == loaded.Id)
                {
                    var expressions = state["expressions"]!.AsArray();
                    foreach (var n in hot["availableHotkeys"]!.AsArray())
                    {
                        var id = S(n, "hotkeyID");
                        var exp = S(n, "type") == "ToggleExpression" ? expressions.FirstOrDefault(x => S(x, "file") == S(n, "file")) : null;
                        buttons.Add(new(loaded.Id + "h" + id, string.IsNullOrWhiteSpace(S(n, "name")) ? S(n, "type") : S(n, "name"), id, "hot", exp?["active"]?.GetValue<bool>() ?? false));
                    }
                    foreach (var n in expressions)
                    {
                        var id = S(n, "file");
                        if (!hot["availableHotkeys"]!.AsArray().Any(h => S(h, "type") == "ToggleExpression" && S(h, "file") == id))
                            buttons.Add(new(loaded.Id + "e" + id, S(n, "name"), id, "exp", n!["active"]!.GetValue<bool>()));
                    }
                }
            }
            Dot.Fill = Brushes.Aquamarine;
            if (current != (loaded?.Id ?? "")) Scroll.ScrollToTop();
            current = loaded?.Id ?? "";
            if (editor == null && (!models.SequenceEqual(next) || !actions.SequenceEqual(buttons) || models.Count == 0))
            {
                var changed = !models.Select(t => (t.Id, t.File, t.Icon)).SequenceEqual(next.Select(t => (t.Id, t.File, t.Icon)));
                models = next; actions = buttons;
                if (changed) RefreshIcons(); else Draw();
            }
            if (DateTime.Now > until || tile != null) Status.Text = loaded == null ? "Нет активной модели" : DisplayLabel(loaded);
        }
        catch (Exception e)
        {
            if (e is InvalidOperationException && !denied && tile != null) { Status.Text = e.Message; until = DateTime.Now.AddSeconds(4); }
            else { api?.Dispose(); api = null; Dot.Fill = Brushes.DarkGray; models.Clear(); actions.Clear(); Draw(); Status.Text = denied ? "Нет разрешения · меню → Подключиться заново" : e is InvalidOperationException ? e.Message : "Нет связи с VTube Studio"; }
        }
        finally { if (tile?.Kind == "model") Unlock(); busy = false; }
    }
}
