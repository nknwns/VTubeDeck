using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VTubeDeck;

public partial class MainWindow
{
    const string ModelFontKey = "fontModels", ActionFontKey = "fontActions", TagFontKey = "fontTags";
    int CardFont(bool left) => Math.Clamp(left
        ? SizeOf(ModelFontKey, SmallModels ? 13 : 12)
        : SizeOf(ActionFontKey, Compact ? 14 : 12), 10, 18);
    int TagFont(int fallback) => Math.Clamp(SizeOf(TagFontKey, fallback), 10, 16);

    void FontSettings()
    {
        var header = new DockPanel { Margin = new Thickness(5, 8, 3, 3) };
        var controls = new StackPanel();
        var reset = Choice(L.T("По умолчанию"), () =>
        {
            cfg.Remove(ModelFontKey);
            cfg.Remove(ActionFontKey);
            cfg.Remove(TagFontKey);
            Apply();
            Populate();
        });
        reset.Padding = new Thickness(7, 4, 7, 4);
        reset.Foreground = Brushes.Lavender;
        DockPanel.SetDock(reset, Dock.Right);
        header.Children.Add(reset);
        header.Children.Add(new TextBlock { Text = L.T("Размер шрифта"), Foreground = Brushes.Lavender, VerticalAlignment = VerticalAlignment.Center });
        Rows.Children.Add(header);
        Rows.Children.Add(controls);
        Populate();

        void Populate()
        {
            controls.Children.Clear();
            Row(ModelFontKey, L.T("Модели"), CardFont(true), 18);
            Row(ActionFontKey, L.T("Эмоции"), CardFont(false), 18);
            Row(TagFontKey, L.T("Теги"), TagFont(12), 16);
        }

        void Apply()
        {
            RefreshTags(true);
            RefreshTags(false);
            Draw();
            Save();
        }

        void Row(string key, string label, int size, int max)
        {
            var line = new DockPanel { Height = 36, Margin = new Thickness(6, 0, 0, 0) };
            var sample = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            var number = new TextBlock { Width = 36, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var plus = new Button { Content = "+" };
            var minus = new Button { Content = "−" };
            plus.Click += (_, _) => Change(1);
            minus.Click += (_, _) => Change(-1);
            plus.ToolTip = L.T("Увеличить") + " · " + label;
            minus.ToolTip = L.T("Уменьшить") + " · " + label;
            plus.Width = minus.Width = 32;
            plus.Padding = minus.Padding = new Thickness(0);
            plus.FontSize = minus.FontSize = 16;
            foreach (var item in new FrameworkElement[] { plus, number, minus })
            {
                DockPanel.SetDock(item, Dock.Right);
                line.Children.Add(item);
            }
            line.Children.Add(sample);
            controls.Children.Add(line);
            Update();

            void Change(int delta)
            {
                size = Math.Clamp(size + delta, 10, max);
                cfg[key] = size.ToString();
                Update();
                Apply();
            }
            void Update()
            {
                sample.FontSize = size;
                number.Text = size.ToString();
                plus.IsEnabled = size < max;
                minus.IsEnabled = size > 10;
                plus.Opacity = plus.IsEnabled ? 1 : .35;
                minus.Opacity = minus.IsEnabled ? 1 : .35;
            }
        }
    }
}
