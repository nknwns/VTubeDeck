using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace VTubeDeck;

sealed class Groups
{
    public List<string> Pins { get; set; } = [];
    public Dictionary<string, HashSet<string>> Labels { get; set; } = new();
    public HashSet<string> Selected { get; set; } = [];
    public bool All { get; set; }
    public bool Untagged { get; set; }
    public int Rank(string key) { var i = Pins.IndexOf(key); return i < 0 ? int.MaxValue : i; }
    public void Clear() { Selected.Clear(); Untagged = false; }
    public bool Accept(string key)
    {
        if (Untagged) return !Labels.Values.Any(set => set.Contains(key));
        bool Has(string tag) => Labels.TryGetValue(tag, out var set) && set.Contains(key);
        return Selected.Count == 0 || (All ? Selected.All(Has) : Selected.Any(Has));
    }
}

public partial class MainWindow
{
    Groups modelGroups = new(), actionGroups = new();
    Groups Group(bool left) => left ? modelGroups : actionGroups;
    void LoadGroups()
    {
        Groups Read(string key)
        {
            try { return cfg.TryGetValue(key, out var data) ? JsonSerializer.Deserialize<Groups>(data) ?? new() : new(); }
            catch (JsonException) { return new(); }
        }
        modelGroups = Read("modelGroups");
        actionGroups = Read("actionGroups");
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && Shade.IsVisible) { CloseTags(this, e); e.Handled = true; } };
    }
    void CommitGroups(bool left, bool reorder = false)
    {
        cfg[left ? "modelGroups" : "actionGroups"] = JsonSerializer.Serialize(Group(left));
        Save();
        if (reorder) Draw(); else Highlight(left);
    }
    void TogglePin(bool left, Tile t)
    {
        var pins = Group(left).Pins;
        if (!pins.Remove(t.Key)) pins.Add(t.Key);
        CommitGroups(left, true);
        (left ? ModelScroll : Scroll).ScrollToTop();
    }
    void CloseTags(object s, RoutedEventArgs e)
    {
        Shade.Visibility = Visibility.Collapsed;
        Deck.IsEnabled = true;
    }
    void Dismiss(object s, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == Shade) CloseTags(s, e);
    }
    void ShowSheet(string title)
    {
        Caption.Text = title;
        Caption.ToolTip = title;
        Commands.Children.Clear();
        Rows.Children.Clear();
        Shade.Visibility = Visibility.Visible;
        Deck.IsEnabled = false;
        TagScroll.ScrollToTop();
    }
    Button Choice(string label, Action click, bool on = false)
    {
        var b = new Button { Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis }, ToolTip = label, Background = on ? accent : panel };
        b.Click += (_, _) => click();
        return b;
    }
    static TextBlock Guide(string text) => new()
    {
        Text = text,
        Foreground = Brushes.LightSteelBlue,
        Margin = new Thickness(6, 4, 6, 6),
        TextWrapping = TextWrapping.Wrap
    };
    void Entry(Action<string> submit)
    {
        var input = new TextBox { Background = panel, Foreground = Brushes.White, CaretBrush = Brushes.White, BorderThickness = new Thickness(0), Padding = new Thickness(8), Margin = new Thickness(3), MaxLength = 50 };
        var dock = new DockPanel();
        void AddTag()
        {
            var text = input.Text.Trim();
            if (text != "") { input.Clear(); submit(text); }
        }
        var plus = Choice("+ Создать", AddTag);
        DockPanel.SetDock(plus, Dock.Right);
        dock.Children.Add(plus);
        var field = new Grid();
        field.Children.Add(input);
        var hint = Guide("Название нового тега");
        hint.Margin = new Thickness(13, 0, 0, 0);
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.IsHitTestVisible = false;
        field.Children.Add(hint);
        dock.Children.Add(field);
        System.Windows.Automation.AutomationProperties.SetName(input, "Название нового тега");
        void Update()
        {
            hint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            plus.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
            plus.Opacity = plus.IsEnabled ? 1 : .45;
            plus.Background = accent;
        }
        input.TextChanged += (_, _) => Update();
        Update();
        input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; AddTag(); } };
        Commands.Children.Add(dock);
        input.Dispatcher.InvokeAsync(() => input.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }
    void Filters(object s, RoutedEventArgs e)
    {
        bool left = (string)((Button)s).Tag == "Model";
        var g = Group(left);
        ShowSheet(left ? "Фильтр моделей" : "Фильтр эмоций");
        void Render()
        {
            Commands.Children.Clear(); Rows.Children.Clear();
            void Update()
            {
                CommitGroups(left);
                (left ? ModelScroll : Scroll).ScrollToTop();
                Render();
            }
            var bar = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
            bar.Children.Add(Choice("И", () => { g.All = true; Update(); }, g.All));
            bar.Children.Add(Choice("ИЛИ", () => { g.All = false; Update(); }, !g.All));
            bar.Children.Add(Choice("Без тегов", () => { var val = !g.Untagged; g.Clear(); g.Untagged = val; Update(); }, g.Untagged));
            Commands.Children.Add(bar);
            Commands.Children.Add(Choice("Очистить фильтр", () =>
            {
                g.Clear(); (left ? ModelSearch : Search).Clear(); CommitGroups(left); CloseTags(s, e);
            }));
            foreach (var tag in g.Labels.Keys.Order())
            {
                bool selected = g.Selected.Contains(tag);
                Rows.Children.Add(Choice((selected ? "✓  " : "") + tag, () =>
                {
                    g.Untagged = false;
                    if (!g.Selected.Remove(tag)) g.Selected.Add(tag);
                    Update();
                }, selected));
            }
            if (g.Labels.Count == 0) Rows.Children.Add(Choice("+ Создать тег", () => Manage(left)));
        }
        Render();
    }
    void Tags(object s, RoutedEventArgs e) => Manage((string)((Button)s).Tag == "Model");
    void Manage(bool left, Tile? tile = null)
    {
        var g = Group(left);
        ShowSheet(tile == null ? (left ? "Теги моделей" : "Теги эмоций") : "Теги · " + DisplayLabel(tile));
        Commands.Children.Add(Guide(tile == null
            ? "Введите название и нажмите «Создать». Затем отметьте нужные карточки."
            : "Выберите теги ниже или создайте новый. Он сразу добавится к карточке."));
        void Toggle(string tag)
        {
            var set = g.Labels[tag];
            if (tile == null) { Members(left, tag, false); return; }
            if (!set.Remove(tile.Key)) set.Add(tile.Key);
            CommitGroups(left); Render();
        }
        Entry(text =>
        {
            var tag = g.Labels.Keys.FirstOrDefault(x => string.Equals(x, text, StringComparison.OrdinalIgnoreCase)) ?? text;
            g.Labels.TryAdd(tag, []);
            if (tile != null) g.Labels[tag].Add(tile.Key);
            CommitGroups(left);
            if (tile == null) Members(left, tag, true); else Render();
        });
        void Render()
        {
            Rows.Children.Clear();
            foreach (var tag in g.Labels.Keys.Order())
            {
                var selected = tile != null && g.Labels[tag].Contains(tile.Key);
                var row = new DockPanel();
                if (tile == null)
                {
                    var plus = Choice(left ? "+ Модели" : "+ Эмоции", () => Members(left, tag, true));
                    DockPanel.SetDock(plus, Dock.Right); row.Children.Add(plus);
                }
                row.Children.Add(Choice((selected ? "✓  " : "") + tag, () => Toggle(tag), selected));
                Rows.Children.Add(row);
            }
            if (g.Labels.Count == 0) Rows.Children.Add(Guide("Пока нет тегов"));
            if (tile != null && g.Labels.Values.Any(set => set.Contains(tile.Key))) Rows.Children.Add(Choice("Снять все теги", () =>
            {
                foreach (var set in g.Labels.Values) set.Remove(tile.Key);
                CommitGroups(left); Render();
            }));
        }
        Render();
    }

    void Members(bool left, string tag, bool edit)
    {
        var g = Group(left);
        var set = g.Labels[tag];
        ShowSheet(tag);
        var bar = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        bar.Children.Add(Choice("← Теги", () => Manage(left)));
        bar.Children.Add(Choice(edit ? "Готово" : "Изменить", () => Members(left, tag, !edit), edit));
        bar.Children.Add(Choice("Удалить", () =>
        {
            ShowSheet("Удалить тег «" + tag + "»?");
            Rows.Children.Add(Choice("Удалить со всех карточек", () =>
            {
                g.Selected.Remove(tag); g.Labels.Remove(tag); CommitGroups(left); Manage(left);
            }));
            Rows.Children.Add(Choice("Отмена", () => Members(left, tag, edit)));
        }));
        Commands.Children.Add(bar);
        if (!edit) Commands.Children.Add(Choice("Показать в списке", () =>
        {
            g.Clear(); g.Selected.Add(tag); (left ? ModelSearch : Search).Clear();
            CommitGroups(left); (left ? ModelScroll : Scroll).ScrollToTop(); CloseTags(this, new());
        }));
        var items = left ? models : actions;
        var summary = Guide("");
        Commands.Children.Add(summary);
        void CountSelected() => summary.Text = edit
            ? $"Выбрано {items.Count(t => set.Contains(t.Key))} из {items.Count} · Нажмите строку для выбора"
            : $"В теге · {items.Count(t => set.Contains(t.Key))}";
        CountSelected();
        foreach (var t in items.OrderBy(t => g.Rank(t.Key)))
        {
            if (!edit && !set.Contains(t.Key)) continue;
            var row = new DockPanel();
            var button = new Button { Content = row, ToolTip = DisplayLabel(t), Padding = new Thickness(8, 5, 8, 5) };
            button.SizeChanged += (_, _) => row.Width = Math.Max(1, button.ActualWidth - 17);
            System.Windows.Automation.AutomationProperties.SetName(button, DisplayLabel(t));
            if (left)
            {
                var preview = new Border
                {
                    Width = 36,
                    Height = 36,
                    CornerRadius = new CornerRadius(7),
                    Margin = new Thickness(0, 0, 10, 0),
                    Background = new SolidColorBrush(Color.FromRgb(54, 57, 76))
                };
                if (Picture(t) is { } img) preview.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
                else preview.Child = new TextBlock { Text = "◈", FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                row.Children.Add(preview);
            }
            var check = new CheckBox
            {
                Template = (ControlTemplate)FindResource("EmotionCheck"),
                Foreground = Brushes.White,
                IsHitTestVisible = false,
                Focusable = false,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            if (edit)
            {
                DockPanel.SetDock(check, Dock.Right);
                row.Children.Add(check);
            }
            row.Children.Add(new TextBlock
            {
                Text = DisplayLabel(t),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontSize = 13,
                Margin = new Thickness(0, 4, 0, 4)
            });
            void Paint()
            {
                check.IsChecked = set.Contains(t.Key);
                button.Background = edit && set.Contains(t.Key) ? accent : panel;
                check.Background = button.Background;
            }
            button.Click += (_, _) =>
            {
                if (!edit) { Members(left, tag, true); return; }
                if (!set.Remove(t.Key)) set.Add(t.Key);
                Paint(); CountSelected(); CommitGroups(left);
            };
            Paint(); Rows.Children.Add(button);
        }
        if (Rows.Children.Count == 0) Rows.Children.Add(Guide(edit ? "Нет доступных карточек" : "Нажмите «Изменить», чтобы добавить карточки."));
    }
}
