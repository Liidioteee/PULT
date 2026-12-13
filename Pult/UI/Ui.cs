namespace Pult;

static class UI
{
    public const string Green = Sensor.Lime, White = "#F2F4F7", Muted = "#A0A7B4",
        Dim = "#818998", PanelColor = "#17191E", Line = "#2D3037", FieldColor = "#22252C", Ink = "#131619";
    static readonly Dictionary<string, SolidColorBrush> cache = new();
    public static SolidColorBrush B(string color)
    {
        if (cache.TryGetValue(color, out var cached)) return cached;
        SolidColorBrush b = new((Color)ColorConverter.ConvertFromString(color));
        b.Freeze();
        if (cache.Count < 256) cache[color] = b;
        return b;
    }
    public static TextBlock T(string text, double size = 13, string color = White, bool bold = false) => new()
    {
        Text = text, FontSize = size, Foreground = B(color), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };
    public static TextBlock Paragraph(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 20, Foreground = B(Muted), FontSize = 13
    };
    public static TextBlock Caption(string text) => T(text.ToUpperInvariant(), 11, Muted, true);
    public static TElement Space<TElement>(this TElement e, double left = 0, double top = 0, double right = 0, double bottom = 0)
        where TElement : FrameworkElement
    {
        e.Margin = new(left, top, right, bottom); return e;
    }
    public static StackPanel Stack(params UIElement[] elements)
    {
        var stack = new StackPanel();
        foreach (var e in elements) stack.Children.Add(e);
        return stack;
    }
    public static StackPanel Row(params UIElement[] elements)
    {
        var row = Stack(elements); row.Orientation = Orientation.Horizontal; row.VerticalAlignment = VerticalAlignment.Center;
        return row;
    }
    public static Grid Split(params (double units, UIElement e)[] elements)
    {
        var grid = new Grid();
        foreach (var (units, e) in elements)
        {
            Grid.SetColumn(e, grid.ColumnDefinitions.Count);
            var length = units == 0 ? GridLength.Auto :
                units < 0 ? new GridLength(-units, GridUnitType.Star) : new GridLength(units);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = length });
            grid.Children.Add(e);
        }
        return grid;
    }
    public static Grid Pair(UIElement left, UIElement right) => Split((-1, left), (0, right));
    public static Border Box(UIElement? content, string color = PanelColor, int radius = 8, double pad = 0, string? edge = null) =>
        new() { Child = content, Background = B(color), CornerRadius = new(radius), Padding = new(pad),
            BorderBrush = edge == null ? null : B(edge), BorderThickness = new(edge == null ? 0 : 1) };
    public static Border Rule() => new() { Background = B(Line), Height = 1 };
    public static Border Sep() => new Border { Background = B("#363942"), Width = 1, Height = 20 }.Space(8,0,8);
    public static ScrollViewer Scroll(UIElement child) => new()
    {
        Content = child, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly
    };
    public static Button Btn(object content, Action click, string? tip = null, string? fill = null)
    {
        var b = new Button { Content = content, ToolTip = tip };
        if (fill != null) b.Background = B(fill);
        b.Click += (_, _) => click();
        return b;
    }
    public static Button IconButton(string icon, Action click, string tip, string color = Muted)
    {
        var b = Btn(I(icon, 17, color), click, tip); b.Width = 32; b.Padding = new Thickness(0); return b;
    }
    public static ComboBox Select(IEnumerable<string> names, int index, Action<int> change)
    {
        var c = new ComboBox { ItemsSource = names.ToArray(), SelectedIndex = index };
        c.SelectionChanged += (_, _) => { if (c.SelectedIndex >= 0) change(c.SelectedIndex); };
        return c;
    }
    public static CheckBox Toggle(string label, bool check, Action<bool> change)
    {
        var c = new CheckBox { Content = label, IsChecked = check };
        c.Click += (_, _) => change(c.IsChecked == true);
        return c;
    }
    public static FrameworkElement Field(string label, FrameworkElement control) =>
        Stack(T(label, 12, Muted).Space(0,0,0,6), control).Space(0,0,0,13);
    public static TextBox Entry(string text, Action<string> change, int length = 512)
    {
        var box = new TextBox { Text = text, MaxLength = length };
        box.TextChanged += (_, _) => change(box.Text);
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Keyboard.ClearFocus(); };
        return box;
    }
    public static FrameworkElement Number(string label, double value, double min, double max, Action<double> change, bool whole = true)
    {
        string Format(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        var box = new TextBox { Text = Format(value), MaxLength = 16 };
        void Commit()
        {
            if (double.TryParse(box.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d))
            {
                d = Math.Clamp(whole ? Math.Round(d) : d, min, max);
                if (d != value) change(value = d);
            }
            box.Text = Format(value);
        }
        box.LostKeyboardFocus += (_, _) => Commit();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); box.SelectAll(); } };
        return Field(label, box);
    }
    public static FrameworkElement RangeField(string name, int min, int max, int value, Action<int> change, string unit = "%")
    {
        var text = T(value + unit, 12, White, true);
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, IsSnapToTickEnabled = true, TickFrequency = 1 };
        slider.ValueChanged += (_, _) => { text.Text = (int)slider.Value + unit; change((int)slider.Value); };
        return Stack(Pair(T(name, 12, Muted), text), slider.Space(0,5)).Space(0,2,0,10);
    }

    static readonly Dictionary<string,string> Paths = new()
    {
        ["pulse"]="M2,12 H7 L10,3 14,21 17,12 H22",
        ["disk"]="M3,13 L6,5 H18 L21,13 V19 H3Z M3,13 H21 M16,16 H17",
        ["fan"]="M12,12 C-3,9 10,-4 12,12 C15,-3 28,10 12,12 C27,15 14,28 12,12 C9,27 -4,14 12,12Z",
        ["chip"]="M5,5 H19 V19 H5Z M9,9 H15 V15 H9Z M9,2 V5 M15,2 V5 M9,19 V22 M15,19 V22 M2,9 H5 M2,15 H5 M19,9 H22 M19,15 H22",
        ["gpu"]="M2,5 H22 V17 H2Z M6,17 V20 H15 V17 M12,11 A3,3 0 1 1 6,11 A3,3 0 1 1 12,11 M16,9 H19 M16,13 H19",
        ["memory"]="M2,6 H22 V17 H2Z M6,10 V13 M10,10 V13 M14,10 V13 M18,10 V13 M6,17 V20 M10,17 V20 M14,17 V20 M18,17 V20",
        ["signal"]="M4,19 V17 M9,19 V13 M14,19 V9 M19,19 V5",
        ["clock"]="M22,12 A10,10 0 1 1 2,12 A10,10 0 1 1 22,12 M12,6 V12 L16,14",
        ["timer"]="M21,14 A9,9 0 1 1 3,14 A9,9 0 1 1 21,14 M12,14 L15,10 M9,1 H15 M12,1 V4 M20,4 L18,7",
        ["heat"]="M9,14 V5 A3,3 0 0 1 15,5 V14 A5,5 0 1 1 9,14 M12,11 V19",
        ["power"]="M14,2 L4,14 H11 L10,22 20,9 H13Z",
        ["battery"]="M2,6 H19 V18 H2Z M22,10 V14 M6,10 V14 M10,10 V14",
        ["calendar"]="M3,5 H21 V21 H3Z M3,10 H21 M8,2 V7 M16,2 V7",
        ["down"]="M12,3 V21 M5,14 L12,21 19,14", ["up"]="M12,21 V3 M5,10 L12,3 19,10",
        ["braces"]="M9,3 H6 V10 L3,12 6,14 V21 H9 M15,3 H18 V10 L21,12 18,14 V21 H15",
        ["text"]="M4,7 V4 H20 V7 M12,4 V20 M8,20 H16",
        ["chart"]="M2,18 L8,10 12,14 21,4 M3,21 H21",
        ["graph"]="M2,18 L7,9 11,14 15,5 19,12 22,8", ["bar"]="M2,9 H22 V15 H2Z M5,12 H13",
        ["ring"]="M12,3 A9,9 0 1 1 3,12 M3,8 L4,6 M7,4 L8,3",
        ["check"]="M4,12 L10,18 20,6", ["plus"]="M5,12 H19 M12,5 V19", ["minus"]="M5,12 H19",
        ["play"]="M6,3 L21,12 6,21 Z", ["stop"]="M5,5 H19 V19 H5Z",
        ["copy"]="M9,9 H21 V21 H9Z M5,15 H3 V3 H15 V5",
        ["trash"]="M3,6 H21 M9,6 V3 H15 V6 M6,6 L7,21 H17 L18,6 M10,10 V17 M14,10 V17",
        ["eye"]="M2,12 Q12,-4 22,12 Q12,28 2,12 M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12",
        ["hide"]="M3,3 L21,21 M5,8 L2,12 Q8,21 15,19 M9,5 Q16,3 22,12 L19,16",
        ["monitor"]="M2,4 H22 V17 H2Z M12,17 V21 M8,21 H16",
        ["edit"]="M3,3 H21 V21 H3Z M9,3 V21 M9,10 H21",
        ["settings"]="M3,6 H6 M10,6 H21 M3,18 H13 M17,18 H21 M3,12 H10 M14,12 H21 M10,6 A2,2 0 1 1 6,6 A2,2 0 1 1 10,6 M17,18 A2,2 0 1 1 13,18 A2,2 0 1 1 17,18 M14,12 A2,2 0 1 1 10,12 A2,2 0 1 1 14,12",
        ["undo"]="M9,5 L3,11 9,17 M4,11 H14 Q21,11 21,19",
        ["redo"]="M15,5 L21,11 15,17 M20,11 H10 Q3,11 3,19",
        ["grid"]="M3,3 H21 V21 H3Z M9,3 V21 M15,3 V21 M3,9 H21 M3,15 H21",
        ["magnet"]="M3,4 H9 V13 A3,3 0 0 0 15,13 V4 H21 V13 A9,9 0 0 1 3,13Z M3,8 H9 M15,8 H21",
        ["fit"]="M3,9 V3 H9 M15,3 H21 V9 M21,15 V21 H15 M9,21 H3 V15",
        ["image"]="M3,3 H21 V21 H3Z M3,17 L9,11 19,21 M13,15 L17,11 21,15 M17,7 A1,1 0 1 1 15,7 A1,1 0 1 1 17,7",
        ["more"]="M4,12 H4.3 M12,12 H12.3 M20,12 H20.3",
        ["layers"]="M2,8 L12,3 22,8 12,13Z M2,12 L12,17 22,12 M2,16 L12,21 22,16",
        ["close"]="M5,5 L19,19 M5,19 L19,5", ["square"]="M5,5 H19 V19 H5Z",
        ["keys"]="M2,5 H22 V19 H2Z M6,9 H6.5 M10,9 H10.5 M14,9 H14.5 M18,9 H18.5 M8,14 H16",
        ["grip"]="M9,5 V5.1 M15,5 V5.1 M9,12 V12.1 M15,12 V12.1 M9,19 V19.1 M15,19 V19.1",
        ["file"]="M3,6 H10 L12,8 H21 V20 H3Z",
        ["left"]="M20,12 H4 M10,6 L4,12 10,18",
        ["menu"]="M6,9 L12,15 18,9",
        ["info"]="M22,12 A10,10 0 1 1 2,12 A10,10 0 1 1 22,12 M12,11 V17 M12,7 V7.5"
    };

    static readonly Dictionary<string, Geometry> geometries = new();
    public static Geometry Glyph(string name)
    {
        if (!geometries.TryGetValue(name, out var g))
        {
            g = Geometry.Parse(Paths[name]); g.Freeze(); geometries[name] = g;
        }
        return g;
    }
    public static FrameworkElement I(string name, double size = 18, string color = White)
    {
        var shape = new System.Windows.Shapes.Path
        {
            Data = Glyph(name), Stroke = B(color), StrokeThickness = name is "more" or "grip" ? 3.5 : 1.85,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            Fill = name is "play" or "stop" ? B(color) : null, Width = 24, Height = 24
        };
        return new Viewbox { Child = shape, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
    }
}
