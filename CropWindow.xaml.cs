using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VTubeDeck;

public partial class CropWindow : Window
{
    readonly BitmapSource frame;
    readonly string folder;
    Rect selection, initial;
    Point anchor;
    [Flags] enum Handle { New = 0, Left = 1, Right = 2, Top = 4, Bottom = 8, Move = 16 }
    Handle handle;
    public string? SavedFile { get; private set; }
    public bool Again { get; private set; }
    Rect Full => new(0, 0, frame.PixelWidth, frame.PixelHeight);
    double Scale => Board.ActualWidth / frame.PixelWidth;
    public CropWindow(BitmapSource image, string directory, string? label)
    {
        frame = image;
        folder = directory;
        selection = Full;
        InitializeComponent();
        Resources[typeof(Button)] = Application.Current.MainWindow.FindResource(typeof(Button));
        if (label != null) Heading.Text = L.T("Превью · ") + label;
        Photo.Source = image;
    }
    void Drag(object sender, MouseButtonEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }
    void Reset(object sender, RoutedEventArgs e) { selection = Full; Paint(); }
    void ResizeBoard(object sender, SizeChangedEventArgs e) => Paint();
    Int32Rect Pixels()
    {
        var x = Math.Clamp((int)Math.Round(selection.X), 0, frame.PixelWidth - 1);
        var y = Math.Clamp((int)Math.Round(selection.Y), 0, frame.PixelHeight - 1);
        return new(x, y, Math.Clamp((int)Math.Round(selection.Right) - x, 1, frame.PixelWidth - x),
            Math.Clamp((int)Math.Round(selection.Bottom) - y, 1, frame.PixelHeight - y));
    }
    void Paint()
    {
        if (Scale <= 0) return;
        var r = selection;
        r.Scale(Scale, Scale);
        Mask.Data = new CombinedGeometry(GeometryCombineMode.Exclude,
            new RectangleGeometry(new Rect(0, 0, Board.ActualWidth, Board.ActualHeight)), new RectangleGeometry(r));
        Canvas.SetLeft(Outline, r.Left); Canvas.SetTop(Outline, r.Top);
        Outline.Width = r.Width; Outline.Height = r.Height;
        var px = Pixels();
        Dimensions.Text = $"{px.Width} × {px.Height}";
    }
    Point Position(MouseEventArgs e)
    {
        var p = e.GetPosition(Board);
        return new(Math.Clamp(p.X / Scale, 0, frame.PixelWidth), Math.Clamp(p.Y / Scale, 0, frame.PixelHeight));
    }
    Handle Hit(Point p)
    {
        var r = selection;
        double d = 8 / Scale;
        var area = r; area.Inflate(d, d);
        if (!area.Contains(p)) return Handle.New;
        var h = Math.Abs(p.X - r.Left) < d ? Handle.Left : Math.Abs(p.X - r.Right) < d ? Handle.Right : Handle.New;
        h |= Math.Abs(p.Y - r.Top) < d ? Handle.Top : Math.Abs(p.Y - r.Bottom) < d ? Handle.Bottom : Handle.New;
        return h == Handle.New && selection != Full && r.Contains(p) ? Handle.Move : h;
    }
    void Start(object sender, MouseButtonEventArgs e)
    {
        anchor = Position(e); initial = selection; handle = Hit(anchor);
        Board.CaptureMouse();
    }
    void MoveSelection(object sender, MouseEventArgs e)
    {
        var p = Position(e);
        if (!Board.IsMouseCaptured)
        {
            Board.Cursor = Hit(p) switch
            {
                Handle.Left or Handle.Right => Cursors.SizeWE,
                Handle.Top or Handle.Bottom => Cursors.SizeNS,
                Handle.Move => Cursors.SizeAll,
                Handle.New => Cursors.Cross,
                (Handle.Top | Handle.Left) or (Handle.Bottom | Handle.Right) => Cursors.SizeNWSE,
                _ => Cursors.SizeNESW
            };
            return;
        }
        var r = initial;
        if (handle == Handle.Move)
        {
            var diff = p - anchor;
            r.X = Math.Clamp(r.X + diff.X, 0, Math.Max(0, Full.Width - r.Width));
            r.Y = Math.Clamp(r.Y + diff.Y, 0, Math.Max(0, Full.Height - r.Height));
        }
        else if (handle == Handle.New) r = new Rect(anchor, p);
        else r = new Rect(new Point(handle.HasFlag(Handle.Left) ? p.X : r.Left, handle.HasFlag(Handle.Top) ? p.Y : r.Top),
            new Point(handle.HasFlag(Handle.Right) ? p.X : r.Right, handle.HasFlag(Handle.Bottom) ? p.Y : r.Bottom));
        if (r.Width >= 1 && r.Height >= 1) { selection = r; Paint(); }
    }
    void End(object sender, MouseButtonEventArgs e) => Board.ReleaseMouseCapture();
    void Release(object sender, MouseEventArgs e) { if (selection.Width * Scale < 3 || selection.Height * Scale < 3) { selection = initial; Paint(); } }
    void SaveClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(new CroppedBitmap(frame, Pixels())));
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, $"VTS-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
            using (var output = File.Open(file, FileMode.CreateNew, FileAccess.Write)) encoder.Save(output);
            SavedFile = file;
            Again = sender == Repeat;
            DialogResult = true;
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, L.T("Не удалось сохранить снимок")); }
    }
}
