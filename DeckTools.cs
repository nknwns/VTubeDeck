using System;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using F = System.Windows.Forms;
using D = System.Drawing;

namespace VTubeDeck;

public partial class MainWindow
{
    static readonly string[] palette = [
        "#F2BABF","#ECC0DD","#D3BFFA","#BBBFFD",
        "#AACFF5","#A6DDE8","#9CDFD1","#B1E4BA",
        "#D3E5A4","#F4E2A3","#FFD09F","#F5B59F"
    ];
    bool Compact => cfg.ContainsKey("compactColors");
    void Mode(bool compact)
    {
        if (compact) cfg["compactColors"] = "1";
        else cfg.Remove("compactColors");
        Draw(); Save();
    }
    Color TileColor(Tile t)
    {
        if (cfg.TryGetValue("color" + t.Key, out var value)) return (Color)ColorConverter.ConvertFromString(value);
        return (Color)ColorConverter.ConvertFromString(palette[(uint)BitConverter.ToInt32(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(t.Key))) % palette.Length]);
    }
    static Brush Ink(Color c) => 0.2126 * c.ScR + 0.7152 * c.ScG + 0.0722 * c.ScB > 0.179 ? Brushes.Black : Brushes.White;
    void ChooseColor(Tile t)
    {
        var m = NewMenu();
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
        void Pick(string hex)
        {
            m.IsOpen = false;
            cfg["color" + t.Key] = hex;
            Mode(true);
        }
        foreach (var hex in palette)
        {
            var b = new Button { Width = 34, Height = 30, ToolTip = hex, Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)) };
            b.Click += (_, _) => Pick(hex);
            grid.Children.Add(b);
        }
        m.Items.Add(new MenuItem { Header = grid, Style = (Style)FindResource("PopupItem"), StaysOpenOnClick = true });
        Add(m, L.T("Свой цвет…"), MenuIcons.Color, () =>
        {
            var c = TileColor(t);
            using var picker = new F.ColorDialog { FullOpen = true, Color = D.Color.FromArgb(c.R, c.G, c.B) };
            if (picker.ShowDialog(new DialogOwner(new System.Windows.Interop.WindowInteropHelper(this).Handle)) == F.DialogResult.OK)
                Pick($"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}");
        });
        m.IsOpen = true;
    }
    record DialogOwner(IntPtr Handle) : F.IWin32Window;
    void Lock(string text)
    {
        Deck.IsEnabled = false;
        Progress.Text = text;
        Overlay.Visibility = Visibility.Visible;
    }
    void Unlock()
    {
        Overlay.Visibility = Visibility.Collapsed;
        Deck.IsEnabled = true;
    }
    static string Photos => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "VTube Deck");
    void OpenPhotos()
    {
        try
        {
            Directory.CreateDirectory(Photos);
            Process.Start(new ProcessStartInfo(Photos) { UseShellExecute = true });
        }
        catch (Exception e) { Status.Text = e.Message; }
    }
    async void Capture(Tile? target)
    {
        if (!Deck.IsEnabled) return;
        Lock(L.T("Снимок"));
        try
        {
            do
            {
                if (!SpoutCapture.Available()) throw new FileNotFoundException();
                for (int i = 3; i > 0; i--)
                {
                    Progress.Text = (target == null ? L.T("Снимок") : L.T("Превью · ") + DisplayLabel(target)) + "   " + i;
                    await Task.Delay(1000);
                    if (exit) return;
                }
                Progress.Text = L.T("Получение кадра…");
                var frame = await Task.Run(SpoutCapture.Read);
                if (exit) return;
                var crop = new CropWindow(frame, Photos, target == null ? null : DisplayLabel(target)) { Owner = this };
                Progress.Text = L.T("Кадрирование");
                if (crop.ShowDialog() != true || crop.SavedFile is not string file) break;
                if (target != null)
                {
                    cfg[target.Key] = file;
                    cache.Remove(target.Key);
                    Draw(); Save();
                }
                Status.Text = L.T("Сохранено · ") + Path.GetFileName(file);
                if (!crop.Again) break;
            } while (!exit);
        }
        catch (Exception error) when (!exit)
        {
            Unlock();
            ShowSheet("Spout2");
            Rows.Children.Add(Guide(error is FileNotFoundException
                ? L.T("В настройках VTube Studio включите вывод Spout2.")
                : L.T("Не удалось получить кадр VTube Studio")));
            Rows.Children.Add(Guide(L.T("Для прозрачного PNG выберите фон Color Picker, чёрный цвет и включите Transparent in capture.")));
            Rows.Children.Add(Choice(L.T("Повторить"), () =>
            {
                CloseTags(this, new());
                Capture(target);
            }, true));
        }
        catch (Exception) when (exit) { }
        finally { until = DateTime.Now.AddSeconds(5); if (Shade.Visibility != Visibility.Visible) Unlock(); }
    }
}
