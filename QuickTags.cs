using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace VTubeDeck;

public partial class MainWindow
{

    void SetupTagBar(bool left)
    {
        var input = left ? ModelSearch : Search;
        var lens = left ? ModelLens : Lens;
        var bar = left ? ModelTagsBar : TagsBar;
        lens.Click += (_, _) => input.Focus();
        input.GotKeyboardFocus += (_, _) => ShowTags(left);
        input.LostKeyboardFocus += (_, _) => ShowTags(left);
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            input.Clear();
            lens.Focus();
            e.Handled = true;
        };
        bar.SizeChanged += (_, e) => { if (e.WidthChanged) RefreshTags(left); };
    }

    void ShowTags(bool left)
    {
        var input = left ? ModelSearch : Search;
        var bar = left ? ModelTagsBar : TagsBar;
        bool empty = input.Text.Length == 0;
        bool show = empty && !input.IsKeyboardFocused && bar.Children.Count > 0;
        bar.Visibility = show ? Visibility.Visible : Visibility.Hidden;
        (left ? ModelHint : Hint).Visibility = empty && !show ? Visibility.Visible : Visibility.Hidden;
    }

    void RefreshTags(bool left)
    {
        var bar = left ? ModelTagsBar : TagsBar;
        var group = Group(left);
        bar.Children.Clear();
        double space = Math.Floor(bar.ActualWidth);
        if (space <= 0) return;
        var tags = group.Labels.Keys.OrderByDescending(group.Selected.Contains).ThenBy(x => x)
            .Select(x => (Name: x, Untagged: false)).ToList();
        if (group.Untagged) tags.Insert(0, (L.T("Без тегов"), true));

        Button Chip(string label, bool selected)
        {
            var b = new Button
            {
                Style = (Style)FindResource(typeof(Button)),
                Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis },
                Background = selected ? accent : panel,
                Foreground = selected ? Brushes.White : Brushes.Lavender,
                FontSize = TagFont(12), Height = 23, Padding = new Thickness(6, 0, 6, 0),
                Margin = new Thickness(0, 0, 3, 0), ToolTip = label
            };
            b.Measure(new Size(double.PositiveInfinity, 24));
            return b;
        }

        for (int i = 0; i < tags.Count; i++)
        {
            var tag = tags[i];
            var chip = Chip(tag.Name, tag.Untagged || group.Selected.Contains(tag.Name));
            double reserve = i + 1 == tags.Count ? 0 : 30 + TagFont(12) * 0.6 * (tags.Count - i - 1).ToString().Length;
            double width = Math.Min(Math.Ceiling(chip.DesiredSize.Width), Math.Min(154, space - reserve));
            if (width < Math.Min(48, chip.DesiredSize.Width))
            {
                var more = Chip("+" + (tags.Count - i), tags.Skip(i).Any(x => group.Selected.Contains(x.Name)));
                more.Tag = left ? "Model" : "Action";
                more.ToolTip = L.T(left ? "Фильтр моделей" : "Фильтр эмоций");
                more.Click += Filters;
                bar.Children.Add(more);
                break;
            }
            chip.Width = width - 3;
            chip.Click += (_, _) =>
            {
                group.Untagged = false;
                if (!tag.Untagged && !group.Selected.Remove(tag.Name)) group.Selected.Add(tag.Name);
                CommitGroups(left);
                (left ? ModelScroll : Scroll).ScrollToTop();
            };
            bar.Children.Add(chip);
            space -= width;
        }
        ShowTags(left);
    }
}
