using System.Windows.Automation;

namespace Pult;

// Keep hue separate from RGB so dragging through black or grey doesn't reset the hue.
readonly record struct Hsv(double Hue, double Saturation, double Value)
{
    public static Hsv FromRgb(Color color, double previousHue = 0)
    {
        double r = color.R, g = color.G, b = color.B;
        var top = Math.Max(r,Math.Max(g,b));
        var range = top - Math.Min(r,Math.Min(g,b));
        if (range == 0) return new(previousHue,0,top / 255);
        var sector = top == r ? (g-b)/range : top == g ? 2+(b-r)/range : 4+(r-g)/range;
        return new((sector+6)%6 / 6,range/top,top/255);
    }

    public Color Rgb()
    {
        double h = Hue * 6;
        double c = Value * Saturation;
        double x = c * (1-Math.Abs(h%2-1));
        var (r,g,b) = (int)h switch
        {
            1 => (x,c,0d), 2 => (0d,c,x), 3 => (0d,x,c),
            4 => (x,0d,c), 5 => (c,0d,x), _ => (c,x,0d)
        };
        double offset = Value - c;
        byte Channel(double v) => (byte)Math.Round(Math.Clamp(v+offset,0,1)*255);
        return Color.FromRgb(Channel(r),Channel(g),Channel(b));
    }
    public string Hex
    {
        get
        {
            var c = Rgb();
            return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        }
    }
}

sealed class ColorSurface : FrameworkElement
{
    readonly bool hueOnly;
    public event Action<Hsv>? Changed;
    Hsv color;
    static readonly LinearGradientBrush rainbow = Rainbow();
    static readonly LinearGradientBrush shade = new(Color.FromArgb(0,0,0,0), Colors.Black, 90);

    static LinearGradientBrush Rainbow()
    {
        var brush = new LinearGradientBrush { StartPoint = new(0,0), EndPoint = new(1,0) };
        for (int i=0;i<=6;i++)
            brush.GradientStops.Add(new GradientStop(new Hsv(i/6d,1,1).Rgb(),i/6d));
        brush.Freeze();
        return brush;
    }

    public ColorSurface(bool hueOnly)
    {
        this.hueOnly = hueOnly;
        Height = hueOnly ? 26 : 188;
        Focusable = true;
        Cursor = Cursors.Cross;
        ToolTip = hueOnly ? "Оттенок · ← →" : "Насыщенность и яркость · ← → ↑ ↓";
        AutomationProperties.SetName(this,ToolTip.ToString());
    }

    public void Show(Hsv value) { color = value; InvalidateVisual(); }
    Rect Area => hueOnly ? new Rect(0,6,ActualWidth,14) : new Rect(RenderSize);

    protected override void OnRender(DrawingContext dc)
    {
        var a = Area;
        if (a.Width <= 0 || a.Height <= 0) return;
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        var edge = IsKeyboardFocused ? new Pen(B(Green),1.5) : null;
        if (hueOnly) dc.DrawRoundedRectangle(rainbow,edge,a,7,7);
        else
        {
            var tone = new Hsv(color.Hue,1,1).Rgb();
            dc.DrawRoundedRectangle(new LinearGradientBrush(Colors.White,tone,0),null,a,9,9);
            dc.DrawRoundedRectangle(shade,edge,a,9,9);
        }
        var center = hueOnly ? new Point(a.Width*color.Hue,Height/2) :
            new Point(a.Width*color.Saturation,a.Height*(1-color.Value));
        var fill = hueOnly ? new Hsv(color.Hue,1,1).Rgb() : color.Rgb();
        double radius = hueOnly ? 9 : 7;
        dc.DrawEllipse(new SolidColorBrush(fill),new Pen(B("#99000000"),4),center,radius,radius);
        dc.DrawEllipse(null,new Pen(Brushes.White,2.4),center,radius,radius);
    }
    protected override void OnIsKeyboardFocusedChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusedChanged(e);
        InvalidateVisual();
    }

    internal void Pick(Point point)
    {
        var a = Area;
        if (a.Width <= 0 || a.Height <= 0) return;
        double x = Math.Clamp(point.X/a.Width,0,1);
        Changed?.Invoke(hueOnly ? color with { Hue = x } :
            new Hsv(color.Hue,x,1-Math.Clamp(point.Y/a.Height,0,1)));
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus(); CaptureMouse(); Pick(e.GetPosition(this)); e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) Pick(e.GetPosition(this));
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured) { Pick(e.GetPosition(this)); ReleaseMouseCapture(); }
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
        int direction = e.Key is Key.Left or Key.Down ? -1 : 1;
        double step = direction * (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1);
        Changed?.Invoke(hueOnly ? color with { Hue = Math.Clamp(color.Hue+step/360,0,1) } :
            e.Key is Key.Left or Key.Right ? color with { Saturation = Math.Clamp(color.Saturation+step/100,0,1) } :
            color with { Value = Math.Clamp(color.Value+step/100,0,1) });
        e.Handled = true;
    }
}

sealed partial class MainWindow
{
    void PickColor(Widget widget, string title, string initial, Action<Widget,string> apply, bool warning)
    {
        var dialog = Dialog(title,572,540);
        dialog.SizeToContent = SizeToContent.Height;
        dialog.MaxHeight = SystemParameters.WorkArea.Height*.94;
        var layout = (DockPanel)dialog.Tag;
        var sample = widget.Clone();
        sample.Alert = warning;
        if (warning) { sample.Below = false; sample.Threshold = -1; }
        var meter = new MeterView(sample,feed) { Demo = true, Width = sample.Width, Height = sample.Height };
        var preview = new Viewbox { Child = meter, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left,
            Width = 222, Height = 50 };
        var state = Hsv.FromRgb(B(initial).Color);
        bool changing = false;
        var square = new ColorSurface(false);
        var hue = new ColorSurface(true);
        var before = Box(null,initial,6);
        var after = Box(null,initial,6);
        before.Height = after.Height = 45;
        var hex = new TextBox { Name="Hex", MaxLength=7, FontFamily = new FontFamily("Consolas"), FontSize=15 };
        var channels = new[] { "R","G","B" }.Select(c => new TextBox
            { Name=c, MaxLength=3, TextAlignment=TextAlignment.Center, Padding=new Thickness(3,0,3,0) }).ToArray();
        foreach (var box in channels.Append(hex)) AutomationProperties.SetName(box,box.Name);
        var status = T("",12,Sensor.Pink);
        var cancel = Btn("Отмена", dialog.Close);
        cancel.Width = 86;
        var confirm = Btn(T("Применить",13,Ink,true),() => dialog.DialogResult=true,null,Green);
        confirm.Width = 118; confirm.Height = cancel.Height = 38;
        confirm.IsDefault = true;
        var copy = IconButton("copy",() =>
        {
            try { Clipboard.SetText(state.Hex); status.Text = "HEX скопирован"; status.Foreground = B(Green); }
            catch (ExternalException) { status.Text = "Буфер обмена занят"; status.Foreground = B(Sensor.Pink); }
        },"Копировать HEX");
        copy.Background = B(FieldColor);
        var swatches = new List<(string Hex, Border Rim)>();

        void Refresh(Hsv next, TextBox? editing = null)
        {
            changing = true;
            state = next;
            var rgb = state.Rgb();
            square.Show(state); hue.Show(state);
            after.Background = new SolidColorBrush(rgb);
            if (editing != hex) hex.Text = state.Hex;
            byte[] components = [rgb.R,rgb.G,rgb.B];
            for (int i=0;i<3;i++)
                if (editing != channels[i]) channels[i].Text = components[i].ToString();
            foreach (var (value,rim) in swatches)
                rim.BorderBrush = value.Equals(state.Hex,StringComparison.OrdinalIgnoreCase) ? Brushes.White : Brushes.Transparent;
            apply(sample,state.Hex);
            meter.InvalidateVisual();
            confirm.IsEnabled = copy.IsEnabled = true;
            status.Text = "";
            changing = false;
        }
        void SelectColor(string code) => Refresh(Hsv.FromRgb(B(code).Color,state.Hue));
        void Invalid(string hint)
        {
            status.Foreground = B(Sensor.Pink); status.Text = hint;
            confirm.IsEnabled = copy.IsEnabled = false;
        }
        hex.TextChanged += (_,_) =>
        {
            if (changing) return;
            var code = hex.Text.Trim();
            if (!code.StartsWith('#')) code = "#" + code;
            if (!Widget.IsColor(code)) { Invalid("Введите 6 знаков HEX"); return; }
            Refresh(Hsv.FromRgb(B(code).Color,state.Hue),hex);
        };
        foreach (var input in channels)
        {
            input.TextChanged += (_,_) =>
            {
                if (changing) return;
                if (!byte.TryParse(channels[0].Text,out var r) || !byte.TryParse(channels[1].Text,out var g) ||
                    !byte.TryParse(channels[2].Text,out var b)) { Invalid("RGB от 0 до 255"); return; }
                Refresh(Hsv.FromRgb(Color.FromRgb(r,g,b),state.Hue),input);
            };
        }
        FrameworkElement Swatches(IEnumerable<string> colors)
        {
            var row = new UniformGrid { Columns = 10, Rows = 1 };
            foreach (var code in colors)
            {
                var tile = Box(null,code,6);
                tile.Height = 27;
                var rim = Box(tile,PanelColor,9,3,PanelColor);
                swatches.Add((code,rim));
                var button = Btn(rim,() => SelectColor(code),code);
                button.Padding = new Thickness(0);
                button.Height = 38;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                row.Children.Add(button);
            }
            return row.Space(-4,5,-4,0);
        }

        square.Changed += v => Refresh(v);
        hue.Changed += v => Refresh(v);
        var restore = Btn(before,() => SelectColor(initial),"Вернуть исходный цвет");
        restore.Height = 47;
        restore.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        restore.Padding = new Thickness(0);
        var inputs = Stack(
            Split((-1,Field("Было",restore).Space(0,0,5,12)),(-1,Field("Стало",after).Space(5,0,0,12))),
            Field("HEX",Pair(hex,copy.Space(6))),
            Split((-1,Field("R",channels[0]).Space(0,0,5)),(-1,Field("G",channels[1]).Space(0,0,5)),(-1,Field("B",channels[2]))));
        var top = Split((-1,Stack(square,hue.Space(0,12)).Space(0,0,22)),(190,inputs));
        var palette = Swatches([Green,Sensor.Mint,Sensor.Blue,Sensor.Lilac,Sensor.Pink,"#FF635A",Sensor.Orange,
            "#FFDE66",Sensor.Snow,"#0C1017"]);
        var lastColors = prefs.RecentColors.Concat(
            Layout.Widgets.SelectMany(w => new[] {w.Accent,w.Foreground,w.Background}))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(10);
        var content = Stack(top,
            Pair(T("Палитра",13,White,true),status).Space(0,14),
            palette,T(prefs.RecentColors.Count > 0 ? "Недавние и цвета профиля" : "Цвета профиля",13,White,true).Space(0,12),
            Swatches(lastColors), Rule().Space(0,18,0,15),
            Pair(preview,Row(cancel,confirm.Space(9))));
        layout.Children.Add(Scroll(content.Space(23,10,23,19)));
        Refresh(state);
        if (dialog.ShowDialog() != true) return;
        apply(widget,state.Hex);
        prefs.RememberColor(state.Hex);
        Changed();
        Commit();
    }
}
