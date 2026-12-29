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
        SetupTagBar(true);
        SetupTagBar(false);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && Shade.IsVisible) { CloseTags(this, e); e.Handled = true; } };
    }
    void CommitGroups(bool left, bool reorder = false)
    {
        cfg[left ? "modelGroups" : "actionGroups"] = JsonSerializer.Serialize(Group(left));
        Save();
        RefreshTags(left);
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
        Sheet.Width = 350;
        FilterTools.Visibility = Visibility.Collapsed;
        Caption.Visibility = Visibility.Visible;
        TagFooter.Child = null;
        TagFooter.Visibility = Visibility.Collapsed;
        TagScroll.MaxHeight = double.PositiveInfinity;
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
        var plus = Choice(L.T("+ Создать"), AddTag);
        DockPanel.SetDock(plus, Dock.Right);
        dock.Children.Add(plus);
        var field = new Grid();
        field.Children.Add(input);
        var hint = Guide(L.T("Название нового тега"));
        hint.Margin = new Thickness(13, 0, 0, 0);
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.IsHitTestVisible = false;
        field.Children.Add(hint);
        dock.Children.Add(field);
        System.Windows.Automation.AutomationProperties.SetName(input, L.T("Название нового тега"));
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
    bool filteringModels;

    void Filters(object s, RoutedEventArgs e)
    {
        filteringModels = (string)((Button)s).Tag == "Model";
        ShowSheet(L.T(filteringModels ? "Фильтр моделей" : "Фильтр эмоций"));
        Sheet.Width = 288;
        Caption.Visibility = Visibility.Collapsed;
        FilterTools.Visibility = Visibility.Visible;
        TagScroll.MaxHeight = 8 * 32;
        RenderFilters();
    }

    void ResetFilter(object sender, RoutedEventArgs e)
    {
        Group(filteringModels).Clear();
        (filteringModels ? ModelSearch : Search).Clear();
        ApplyFilters();
    }

    void MatchMode(object sender, RoutedEventArgs e)
    {
        Group(filteringModels).All = sender == MatchAll;
        ApplyFilters();
    }

    void ApplyFilters()
    {
        CommitGroups(filteringModels);
        (filteringModels ? ModelScroll : Scroll).ScrollToTop();
        RenderFilters();
    }

    void RenderFilters()
    {
        bool left = filteringModels;
        var g = Group(left);
        var items = left ? models : actions;
        MatchAll.Background = g.All ? accent : panel;
        MatchAny.Background = g.All ? panel : accent;
        Rows.Children.Clear();
        foreach (var tag in g.Labels.Keys.Order())
        {
            int count = items.Count(item => g.Labels[tag].Contains(item.Key));
            AddRow(tag, count, g.Selected.Contains(tag), () =>
            {
                g.Untagged = false;
                if (!g.Selected.Remove(tag)) g.Selected.Add(tag);
            });
        }
        AddRow(L.T("Без тегов"), items.Count(item => !g.Labels.Values.Any(set => set.Contains(item.Key))), g.Untagged, () =>
        {
            bool enable = !g.Untagged;
            g.Clear();
            g.Untagged = enable;
        });
        if (g.Labels.Count == 0) Rows.Children.Add(Choice(L.T("+ Создать тег"), () => Manage(left)));

        void AddRow(string label, int count, bool selected, Action toggle)
        {
            var line = new DockPanel();
            var badge = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(42, 13, 14, 26)),
                CornerRadius = new CornerRadius(5), MinWidth = 26, Height = 20,
                Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(4, 0, 4, 0),
                Child = new TextBlock { Text = count.ToString(), FontSize = 11, Foreground = Brushes.Lavender,
                    TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            line.Children.Add(badge);
            var tick = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M1,5 L4,8 11,1"), Stroke = Brushes.Lavender, StrokeThickness = 1.6,
                StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 2, 0), Visibility = selected ? Visibility.Visible : Visibility.Hidden
            };
            DockPanel.SetDock(tick, Dock.Right);
            line.Children.Add(tick);
            line.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, FontSize = TagFont(13) });
            var button = new Button
            {
                Content = line, ToolTip = label, Height = 30, Margin = new Thickness(0, 1, 0, 1),
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(6, 0, 8, 0),
                Background = selected ? accent : panel
            };
            System.Windows.Automation.AutomationProperties.SetName(button, label + " (" + count + ")");
            button.Click += (_, _) => { toggle(); ApplyFilters(); };
            Rows.Children.Add(button);
        }
    }
    void Tags(object s, RoutedEventArgs e) => Manage((string)((Button)s).Tag == "Model");
    void Manage(bool left, Tile? tile = null)
    {
        var g = Group(left);
        ShowSheet(tile == null ? (left ? L.T("Теги моделей") : L.T("Теги эмоций")) : L.T("Теги · ") + DisplayLabel(tile));
        Commands.Children.Add(Guide(tile == null
            ? L.T("Введите название и нажмите «Создать». Затем отметьте нужные карточки.")
            : L.T("Отметьте теги или создайте новый.")));
        var clear = new Button { Content = L.T("Снять все теги") };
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
        clear.Click += (_, _) =>
        {
            if (tile == null) return;
            foreach (var set in g.Labels.Values) set.Remove(tile.Key);
            CommitGroups(left);
            Render();
        };
        if (tile != null)
        {
            clear.Foreground = Brushes.MistyRose;
            clear.Background = Brushes.Transparent;
            clear.Margin = new Thickness(0);
            TagFooter.Child = clear;
            TagFooter.Visibility = Visibility.Visible;
            TagScroll.MaxHeight = 8 * 32;
        }

        void Render()
        {
            Rows.Children.Clear();
            foreach (var tag in g.Labels.Keys.Order())
            {
                var selected = tile != null && g.Labels[tag].Contains(tile.Key);
                var tagButton = Choice(tag, () => Toggle(tag), selected);
                tagButton.FontSize = TagFont(12);
                if (tile == null)
                {
                    var row = new DockPanel();
                    var plus = Choice(left ? L.T("+ Модели") : L.T("+ Эмоции"), () => Members(left, tag, true));
                    DockPanel.SetDock(plus, Dock.Right);
                    row.Children.Add(plus);
                    row.Children.Add(tagButton);
                    Rows.Children.Add(row);
                    continue;
                }

                var line = new DockPanel();
                line.Children.Add(new CheckBox
                {
                    IsChecked = selected, IsHitTestVisible = false, Focusable = false,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 9, 0),
                    Foreground = selected ? Brushes.White : Brushes.LightSteelBlue,
                    Background = tagButton.Background,
                    Template = (ControlTemplate)FindResource("EmotionCheck")
                });
                line.Children.Add(new TextBlock
                {
                    Text = tag, TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                });
                tagButton.Content = line;
                tagButton.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                tagButton.Height = 30;
                tagButton.Padding = new Thickness(8, 0, 8, 0);
                tagButton.Margin = new Thickness(3, 1, 3, 1);
                System.Windows.Automation.AutomationProperties.SetName(tagButton, tag);
                Rows.Children.Add(tagButton);
            }
            if (g.Labels.Count == 0) Rows.Children.Add(Guide(L.T("Пока нет тегов")));
            clear.IsEnabled = tile != null && g.Labels.Values.Any(set => set.Contains(tile.Key));
            clear.Opacity = clear.IsEnabled ? 1 : .4;
        }
        Render();
    }
    void Members(bool left, string tag, bool edit)
    {
        var g = Group(left);
        var set = g.Labels[tag];
        ShowSheet(tag);
        var bar = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        bar.Children.Add(Choice(L.T("← Теги"), () => Manage(left)));
        bar.Children.Add(Choice(edit ? L.T("Готово") : L.T("Изменить"), () => Members(left, tag, !edit), edit));
        bar.Children.Add(Choice(L.T("Удалить"), () =>
        {
            ShowSheet(L.T("Удалить тег «") + tag + "»?");
            Rows.Children.Add(Choice(L.T("Удалить со всех карточек"), () =>
            {
                g.Selected.Remove(tag); g.Labels.Remove(tag); CommitGroups(left); Manage(left);
            }));
            Rows.Children.Add(Choice(L.T("Отмена"), () => Members(left, tag, edit)));
        }));
        Commands.Children.Add(bar);
        if (!edit) Commands.Children.Add(Choice(L.T("Показать в списке"), () =>
        {
            g.Clear(); g.Selected.Add(tag); (left ? ModelSearch : Search).Clear();
            CommitGroups(left); (left ? ModelScroll : Scroll).ScrollToTop(); CloseTags(this, new());
        }));
        var items = left ? models : actions;
        var summary = Guide("");
        Commands.Children.Add(summary);
        void CountSelected() => summary.Text = edit
            ? (L.English ? $"{items.Count(t => set.Contains(t.Key))} of {items.Count} selected · Click a row to toggle" : $"Выбрано {items.Count(t => set.Contains(t.Key))} из {items.Count} · Нажмите строку для выбора")
            : (L.English ? $"Tagged · {items.Count(t => set.Contains(t.Key))}" : $"В теге · {items.Count(t => set.Contains(t.Key))}");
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
                else preview.Child = Placeholder("model");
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
                FontSize = CardFont(left),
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
        if (Rows.Children.Count == 0) Rows.Children.Add(Guide(edit ? L.T("Нет доступных карточек") : L.T("Нажмите «Изменить», чтобы добавить карточки.")));
    }
}
