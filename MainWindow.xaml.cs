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
    bool emotions, busy, exit, denied;
    string current = "";
    DateTime until;
    public MainWindow()
    {
        InitializeComponent();
        try { if (File.Exists(path)) cfg = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new(); } catch { MessageBox.Show("Не удалось прочитать настройки."); }
        if (cfg.ContainsKey("width")) { Width = int.Parse(cfg["width"]); Height = int.Parse(cfg["height"]); Left = int.Parse(cfg["x"]); Top = int.Parse(cfg["y"]); }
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
            Open(false);
            while (!exit) { if (IsVisible && !busy && !denied) await Run(null); await Task.Delay(1800); }
        };
    }
    void Save()
    {
        try
        {
            if (IsLoaded) { cfg["width"] = ((int)Width).ToString(); cfg["height"] = ((int)Height).ToString(); cfg["x"] = ((int)Left).ToString(); cfg["y"] = ((int)Top).ToString(); }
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
    void Open(bool tab) { emotions = tab; Restore(); Search.Clear(); Scroll.ScrollToTop(); Draw(); }
    void Switch(object s, RoutedEventArgs e) => Open(s == Actions);
    void HideClick(object s, RoutedEventArgs e) => Hide();
    void Drag(object s, MouseButtonEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }
    void SetPin(bool value) { Topmost = pin.Checked = value; Pin.Background = value ? accent : panel; if (value) cfg["pin"] = "1"; else cfg.Remove("pin"); }
    void TogglePin(object s, RoutedEventArgs e) => SetPin(!Topmost);
    void Filter(object s, TextChangedEventArgs e) { if (Cards != null) { Scroll.ScrollToTop(); Draw(); } }
    static void Add(ContextMenu menu, string label, Action act)
    {
        var item = new MenuItem { Header = label }; item.Click += (_, _) => act(); menu.Items.Add(item);
    }
    void Options(object s, RoutedEventArgs e)
    {
        var m = new ContextMenu();
        Add(m, "Папка Live2DModels…", () =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog();
            if (dlg.ShowDialog() == true) { cfg["folder"] = dlg.FolderName; cache.Clear(); Save(); Draw(); }
        });
        Add(m, "Подключиться заново", () => { api?.Dispose(); api = null; denied = false; });
        Add(m, "Проверить обновления · v1.0.0", Updates);
        m.IsOpen = true;
    }
    async void Updates()
    {
        try
        {
            using var http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("VTubeDeck/1.0");
            var tag = JsonNode.Parse(await http.GetStringAsync("https://api.github.com/repos/nknwns/VTubeDeck/releases/latest"))!["tag_name"]!.ToString();
            if (Version.Parse(tag.TrimStart('v')) <= new Version(1, 0, 0)) { MessageBox.Show("Установлена последняя версия.", "VTube Deck"); return; }
            if (MessageBox.Show($"Доступна {tag}. Открыть страницу загрузки?", "VTube Deck", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        }
        catch { if (MessageBox.Show("Проверка не удалась. Открыть релизы?", "VTube Deck", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return; }
        try { Process.Start(new ProcessStartInfo("https://github.com/nknwns/VTubeDeck/releases/latest") { UseShellExecute = true }); } catch { MessageBox.Show("Не удалось открыть браузер"); }
    }
    string DisplayLabel(Tile t) => cfg.GetValueOrDefault("name" + t.Key, t.Label);
    BitmapImage? Picture(Tile t)
    {
        try
        {
            if (cache.TryGetValue(t.Key, out var img)) return img;
            var file = cfg.GetValueOrDefault(t.Key);
            if (file == null && t.Icon != "" && cfg.TryGetValue("folder", out var root))
            {
                var folder = Directory.EnumerateDirectories(root).FirstOrDefault(d => File.Exists(Path.Combine(d, Path.GetFileName(t.File))));
                if (folder != null) file = Path.Combine(folder, Path.GetFileName(t.Icon));
            }
            if (!File.Exists(file)) return null;
            using var stream = File.OpenRead(file);
            img = new(); img.BeginInit(); img.CacheOption = BitmapCacheOption.OnLoad; img.DecodePixelWidth = 160; img.StreamSource = stream; img.EndInit(); img.Freeze();
            return cache[t.Key] = img;
        }
        catch { return null; }
    }
    void Draw()
    {
        Models.Background = emotions ? panel : accent; Actions.Background = emotions ? accent : panel;
        Hint.Visibility = Search.Text == "" ? Visibility.Visible : Visibility.Hidden;
        Cards.Children.Clear();
        var list = emotions ? actions : models;
        Empty.Text = list.Count > 0 ? "" : api == null ? "Запустите VTube Studio и включите API плагинов" : emotions ? "Нет выражений или горячих клавиш" : "Нет доступных моделей";
        foreach (var t in list.OrderByDescending(t => DisplayLabel(t).Contains(Search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)))
        {
            var name = DisplayLabel(t);
            var stack = new StackPanel();
            var img = Picture(t);
            var box = new Border { Height = 57, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromRgb(54, 57, 76)) };
            if (img != null) box.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
            else box.Child = new TextBlock { Text = t.Kind == "model" ? "◈" : t.Kind == "hot" ? "ϟ" : "☺", Foreground = Brushes.Lavender, FontSize = 26, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(box);
            stack.Children.Add(new TextBlock { Text = name, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 5, 0, 0) });
            var b = new Button { Content = stack, Padding = new Thickness(5), ToolTip = name + " · ПКМ для настройки", Background = t.Active ? accent : panel };
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            b.SizeChanged += (_, _) => stack.Width = Math.Max(1, b.ActualWidth - 11);
            b.Click += async (_, _) => { if (!busy && api != null) await Run(t); };
            var menu = b.ContextMenu = new();
            Add(menu, "Переименовать…", () =>
            {
                var label = Microsoft.VisualBasic.Interaction.InputBox("Название", "VTube Deck", name).Trim();
                if (label != "") { cfg["name" + t.Key] = label; Save(); Draw(); }
            });
            Add(menu, "Выбрать превью…", () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Изображения|*.png;*.jpg;*.jpeg;*.bmp" };
                if (dlg.ShowDialog() == true) { cfg[t.Key] = dlg.FileName; cache.Remove(t.Key); Save(); Draw(); }
            });
            Add(menu, "Сбросить оформление", () => { cfg.Remove("name" + t.Key); cfg.Remove(t.Key); cache.Remove(t.Key); Save(); Draw(); });
            Cards.Children.Add(b);
        }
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
                    Status.Text = "Загрузка · " + DisplayLabel(tile);
                    await api.Call("ModelLoad", new { modelID = tile.Id });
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
                        buttons.Add(new(loaded.Id + "h" + id, S(n, "name"), id, "hot", exp?["active"]?.GetValue<bool>() ?? false));
                    }
                    foreach (var n in expressions)
                    {
                        var id = S(n, "file");
                        if (!hot["availableHotkeys"]!.AsArray().Any(h => S(h, "type") == "ToggleExpression" && S(h, "file") == id))
                            buttons.Add(new(loaded.Id + "e" + id, S(n, "name"), id, "exp", n!["active"]!.GetValue<bool>()));
                    }
                }
            }
            current = loaded?.Id ?? "";
            if (!models.SequenceEqual(next) || !actions.SequenceEqual(buttons) || models.Count == 0) { models = next; actions = buttons; Draw(); }
            if (DateTime.Now > until || tile != null) Status.Text = "●  " + (loaded == null ? "Подключено · выберите модель" : DisplayLabel(loaded));
        }
        catch (Exception e)
        {
            if (e is InvalidOperationException && !denied && tile != null) { Status.Text = e.Message; until = DateTime.Now.AddSeconds(4); }
            else { api?.Dispose(); api = null; models.Clear(); actions.Clear(); Draw(); Status.Text = denied ? "Нет разрешения · меню → Подключиться заново" : e is InvalidOperationException ? e.Message : "Ожидание VTube Studio · порт 8001"; }
        }
        finally { busy = false; }
    }
}

