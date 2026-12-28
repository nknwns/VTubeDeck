using System.Windows.Media.Imaging;
using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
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
        Add(m, "Свой цвет…", MenuIcons.Color, () =>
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
    void Camera(object s, RoutedEventArgs e) => Capture(null);
    async void Capture(Tile? target)
    {
        if (!Deck.IsEnabled) return;
        Lock("Снимок");
        try
        {
            do
            {
                for (int i = 3; i > 0; i--)
                {
                    Progress.Text = (target == null ? "Снимок" : "Превью · " + DisplayLabel(target)) + "   " + i;
                    await Task.Delay(1000);
                    if (exit) return;
                }
                Progress.Text = "Получение кадра…";
                var frame = await Task.Run(CaptureFrame);
                if (exit) return;
                var crop = new CropWindow(frame, Photos, target == null ? null : DisplayLabel(target)) { Owner = this };
                Progress.Text = "Кадрирование";
                if (crop.ShowDialog() != true || crop.SavedFile is not string file) break;
                if (target != null)
                {
                    cfg[target.Key] = file;
                    cache.Remove(target.Key);
                    Draw(); Save();
                }
                Status.Text = "Сохранено · " + Path.GetFileName(file);
                if (!crop.Again) break;
            } while (!exit);
        }
        catch (Exception e) { Status.Text = e.Message; }
        finally { until = DateTime.Now.AddSeconds(5); Unlock(); }
    }
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out D.Rectangle rect);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    static BitmapSource CaptureFrame()
    {
        using var studio = Process.GetProcessesByName("VTube Studio").FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
        var hwnd = studio?.MainWindowHandle ?? IntPtr.Zero;
        if (hwnd == IntPtr.Zero || IsIconic(hwnd) || !GetClientRect(hwnd, out var rect) || rect.Width <= 0 || rect.Height <= 0)
            throw new IOException("Откройте окно VTube Studio");
        using var bitmap = new D.Bitmap(rect.Width, rect.Height, D.Imaging.PixelFormat.Format24bppRgb);
        using (var g = D.Graphics.FromImage(bitmap))
        {
            var dc = g.GetHdc();
            try
            {
                if (!PrintWindow(hwnd, dc, 3)) throw new IOException("Не удалось получить кадр VTube Studio");
            }
            finally { g.ReleaseHdc(dc); }
        }
        var data = bitmap.LockBits(rect, D.Imaging.ImageLockMode.ReadOnly, D.Imaging.PixelFormat.Format24bppRgb);
        try
        {
            var result = BitmapSource.Create(rect.Width, rect.Height, 96, 96, PixelFormats.Bgr24, null,
                data.Scan0, data.Stride * rect.Height, data.Stride);
            result.Freeze();
            return result;
        }
        finally { bitmap.UnlockBits(data); }
    }
}
