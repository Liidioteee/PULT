using System.Windows.Interop;

namespace Pult;

static class Native
{
    [DllImport("user32")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32", EntryPoint="GetWindowLongW")] public static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32", EntryPoint="SetWindowLongW")] public static extern int SetWindowLong(IntPtr hwnd, int index, int style);
    [DllImport("user32")] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint key);
    [DllImport("user32")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] public static extern IntPtr WindowFromPoint(System.Drawing.Point point);
}

// Limit transparent surfaces to the widget rectangles, even on a large desktop.
sealed class OverlayTile : Window
{
    public MeterView View { get; }
    public IntPtr Handle => new WindowInteropHelper(this).Handle;
    const int ExStyle = -20;
    public const int Required = 0x08000000 | 0x00000080 | 0x00000020 | 0x00080000; // NOACTIVATE | TOOLWINDOW | TRANSPARENT | LAYERED

    public OverlayTile(Widget widget, DataFeed feed)
    {
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true; Background = Brushes.Transparent;
        ShowActivated = false; ShowInTaskbar = false; Topmost = true;
        Focusable = false; IsHitTestVisible = false;
        Width = Height = 1;
        Content = View = new(widget, feed);
        SourceInitialized += (_, _) => Native.SetWindowLong(Handle, ExStyle,
            (Native.GetWindowLong(Handle, ExStyle) & ~0x40000) | Required);
    }

    public void Position(System.Drawing.Rectangle screen)
    {
        var scale = screen.Height / 1080d;
        var bounds = View.Widget.Bounds(screen.Width / scale);
        var x = screen.X + (int)Math.Round(bounds.Left * scale);
        var y = screen.Y + (int)Math.Round(bounds.Top * scale);
        var w = (int)Math.Round(bounds.Width * scale);
        var h = (int)Math.Round(bounds.Height * scale);
        if (!IsVisible) Show();
        Native.SetWindowPos(Handle, -1, x, y, w, h, 0x10 | 0x200);
        View.InvalidateVisual();
    }
}

sealed class Desktop(DataFeed feed) : IDisposable
{
    readonly List<OverlayTile> tiles = [];
    IntPtr foreground;
    public void Sync(Profile profile, System.Drawing.Rectangle monitor)
    {
        var widgets = profile.Widgets.Where(w => w.Visible).Reverse().ToArray();
        if (!tiles.Select(t => t.View.Widget).SequenceEqual(widgets))
        {
            Dispose();
            tiles.AddRange(widgets.Select(w => new OverlayTile(w, feed)));
        }
        foreach (var t in tiles) t.Position(monitor);
        foreground = Native.GetForegroundWindow();
    }
    public void Refresh()
    {
        if (tiles.Count == 0) return;
        var active = Native.GetForegroundWindow();
        foreach (var t in tiles)
        {
            // A borderless game can move to the front of the topmost group on Alt+Tab.
            if (active != foreground) Native.SetWindowPos(t.Handle, -1, 0, 0, 0, 0, 0x213);
            t.View.InvalidateVisual();
        }
        foreground = active;
    }
    public void Dispose()
    {
        foreach (var tile in tiles) tile.Close();
        tiles.Clear();
    }
}
