using System.Windows.Media.Imaging;

namespace Pult;

sealed partial class MainWindow
{
    Forms.Screen Screen => Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == prefs.Monitor) ?? Forms.Screen.PrimaryScreen!;
    double Span => Math.Round(Screen.Bounds.Width * 1080d / Screen.Bounds.Height);
    StackPanel layers = null!, properties = null!;
    ScrollViewer inspector = null!;
    Grid workspace = null!;
    Canvas canvas = null!;
    Button undoButton = null!, redoButton = null!, gridButton = null!, snapButton = null!;
    TextBlock zoomLabel = null!, layerCount = null!;
    ComboBox profileBox = null!;
    bool demo = true;
    double zoom = 1;
    Vector offset;
    Point? drag, pan;
    Rect initial;
    bool resize;
    readonly BitmapImage wallpaper = new(new Uri("pack://application:,,,/Pult;component/Assets/Orbit.png"));

    Grid Editor()
    {
        var left = new DockPanel();
        var menu = IconButton("more", Profiles, "Управление профилями");
        var heading = Pair(Caption("Профиль"),menu);
        profileBox = Select(prefs.Profiles.Select(p => p.Name), prefs.Active, Choose);
        profileBox.FontWeight = FontWeights.SemiBold; profileBox.Height = 40;
        var profiles = Stack(heading, profileBox.Space(0,4,0,20),Rule()).Space(17,12,17);
        DockPanel.SetDock(profiles, Dock.Top); left.Children.Add(profiles);
        layerCount = T("",12,Muted,true);
        var count = Box(layerCount, FieldColor,5,0);
        count.Padding = new Thickness(7,3,7,3);
        var title = Row(T("Виджеты",16,White,true), count.Space(9)).Space(18,20,0,15);
        DockPanel.SetDock(title,Dock.Top); left.Children.Add(title);
        layers = Stack();
        var add = Btn(Row(I("plus",18,Green),T("Добавить виджет",13,Green,true).Space(7)), AddDialog,
            "Выбрать датчик или текст", "#222B20").Space(6,13,6,16);
        add.BorderBrush = B("#425037"); add.Height = 41;
        left.Children.Add(Scroll(Stack(layers,add).Space(10,0,10)));
        properties = Stack();
        inspector = Scroll(properties.Space(18,0,18,16));
        var right = new DockPanel();
        var copy = IconButton("copy", Duplicate,"Дублировать   Ctrl+D");
        var delete = IconButton("trash", Delete,"Удалить   Del");
        var header = Stack(Pair(T("Свойства",16,White,true),Row(copy,delete)).Space(18,12,12,12),Rule());
        DockPanel.SetDock(header,Dock.Top); right.Children.Add(header); right.Children.Add(inspector);
        var result = Split((236,Box(left, PanelColor,0)),(1,Box(null,Line,0)),(-1,Workspace()),(1,Box(null,Line,0)),(300,Box(right,PanelColor,0)));
        void FitColumns()
        {
            result.ColumnDefinitions[0].Width = new GridLength(Math.Clamp(ActualWidth * .17,213,260));
            result.ColumnDefinitions[4].Width = new GridLength(Math.Clamp(ActualWidth * .218,270,321));
        }
        result.SizeChanged += (_,_) => FitColumns();
        FitColumns();
        return result;
    }

    DockPanel Workspace()
    {
        var area = new DockPanel { LastChildFill = true };
        var screens = Forms.Screen.AllScreens;
        var monitor = Select(screens.Select((s,i) => $"Экран {i+1}   ·   {s.Bounds.Width} × {s.Bounds.Height}"),
            Array.IndexOf(screens, Screen), i => { prefs.Monitor = screens[i].DeviceName; Changed(); Zoom(1); Rebuild(); SyncOverlay(); });
        monitor.Background = Brushes.Transparent; monitor.BorderBrush = Brushes.Transparent;
        monitor.MaxWidth = 212; monitor.HorizontalAlignment = HorizontalAlignment.Left;
        undoButton = IconButton("undo",() => History(false),"Отменить   Ctrl+Z");
        redoButton = IconButton("redo",() => History(true),"Повторить   Ctrl+Y");
        gridButton = IconButton("grid",() => { prefs.Grid = !prefs.Grid; Changed(); Paint(); },"Сетка   G");
        snapButton = IconButton("magnet",() => { prefs.Snap = !prefs.Snap; Changed(); Paint(); },"Привязка к шагу 12   S");
        var tools = Row(undoButton, redoButton, Sep(), gridButton, snapButton.Space(4));
        var bar = Box(Split((0,I("monitor",18,Muted)),(-1,monitor),(0,tools)).Space(18,0,17), "#15171C",0);
        bar.Height = 59; bar.BorderBrush = B(Line); bar.BorderThickness = new(0,0,0,1);
        DockPanel.SetDock(bar,Dock.Top); area.Children.Add(bar);

        var dots = new DrawingGroup();
        using (var d = dots.Open())
        {
            d.DrawRectangle(B("#101216"),null,new Rect(0,0,18,18));
            d.DrawEllipse(B("#292C32"),null,new Point(9,9),.84,.84);
        }
        var pattern = new DrawingBrush(dots){ ViewportUnits=BrushMappingMode.Absolute, Viewport = new(0,0,18,18), TileMode=TileMode.Tile };
        var center = new DockPanel { Background = pattern };
        zoomLabel = T("100%",12,White,true); zoomLabel.Width = 46; zoomLabel.TextAlignment = TextAlignment.Center;
        var zoomPanel = Row(IconButton("minus",() => Zoom(zoom-.25),"Уменьшить"),zoomLabel,
            IconButton("plus",() => Zoom(zoom+.25),"Увеличить"),Sep(),
            IconButton("fit",() => Zoom(1),"Вписать экран   Ctrl+0"), IconButton("image",() => {
                prefs.Background = (prefs.Background + 1) % 3; Paint(); Changed();
            },"Сменить фон предпросмотра"));
        var bottom = Box(zoomPanel,"#1C1F25",10,4,"#353940").Space(0,0,0,19);
        bottom.HorizontalAlignment = HorizontalAlignment.Center;
        DockPanel.SetDock(bottom,Dock.Bottom); center.Children.Add(bottom);
        var mode = Toggle("Демо",demo,b => { demo = b; Paint(); Poll(); });
        mode.Width = 85; mode.ToolTip = "В деморежиме на холсте показаны примеры. Оверлей всегда использует реальные показания.";
        var caption = Pair(T("Предпросмотр",15,White,true), mode).Space(23,16,24,0);
        DockPanel.SetDock(caption,Dock.Top); center.Children.Add(caption);

        canvas = new Canvas { ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, RenderTransform = new TranslateTransform() };
        workspace = new Grid { ClipToBounds = true, Background = Brushes.Transparent };
        workspace.Children.Add(canvas);
        workspace.SizeChanged += (_,_) => Paint();
        workspace.MouseWheel += (_,e) => { Zoom(zoom + Math.Sign(e.Delta)*.25); e.Handled = true; };
        workspace.MouseDown += (_,e) =>
        {
            if (e.ChangedButton == MouseButton.Middle || (e.ChangedButton == MouseButton.Left && zoom > 1))
            {
                pan = e.GetPosition(workspace); workspace.CaptureMouse(); workspace.Cursor = Cursors.ScrollAll;
            }
        };
        workspace.MouseMove += Pointer;
        workspace.MouseUp += (_,_) => EndDrag();
        workspace.LostMouseCapture += (_,_) => EndDrag();
        center.Children.Add(workspace);
        area.Children.Add(center);
        return area;
    }

    void Rebuild()
    {
        if (page != 0) return;
        HistoryButtons(); Layers(); Inspect(); Paint();
    }
    void HistoryButtons()
    {
        if (page != 0) return;
        undoButton.IsEnabled = undo.Count > 0;
        redoButton.IsEnabled = redo.Count > 0;
    }
    void FocusWidget(Widget w)
    {
        if (selected == w) return;
        lastGroup = ""; selected = w; inspector.ScrollToTop(); Rebuild();
    }
    void Layers()
    {
        layers.Children.Clear(); layerCount.Text = Layout.Widgets.Count.ToString();
        foreach (var w in Layout.Widgets)
        {
            var active = selected == w;
            var eye = IconButton(w.Visible ? "eye" : "hide",() => { w.Visible = !w.Visible; Commit(); },
                w.Visible ? "Скрыть" : "Показать", active ? Green : Muted);
            var grip = I("grip",15,Dim).Space(0,0,8);
            var icon = I(w.Info.Icon,19,w.Accent).Space(0,0,10);
            var label = T(w.Label.Length > 0 ? w.Label : w.Info.Name,14,active ? White : "#CAD0DA",true);
            var content = Split((0,grip),(0,icon),(-1,label));
            content.Opacity = w.Visible ? 1 : .5;
            var b = Btn(content,() => FocusWidget(w), w.Info.Name + "   ·   Перетащите для смены порядка");
            b.Height = 44; b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Point? down = null;
            b.PreviewMouseLeftButtonDown += (_,e) => down = e.GetPosition(layers);
            b.PreviewMouseMove += (_,e) =>
            {
                if (e.LeftButton == MouseButtonState.Pressed && down.HasValue && (e.GetPosition(layers)-down.Value).Length > 6)
                {
                    down = null;
                    DragDrop.DoDragDrop(b,new DataObject("Pult.Layer",Layout.Widgets.IndexOf(w)), DragDropEffects.Move);
                }
            };
            var box = Box(Pair(b,eye.Space(0,0,4)),active ? "#283122" : PanelColor,8,0,active ? "#455936" : PanelColor).Space(0,0,0,4);
            box.AllowDrop = true;
            box.Drop += (_,e) =>
            {
                if (e.Data.GetData("Pult.Layer") is int index && index >= 0 && index < Layout.Widgets.Count)
                {
                    int destination = Layout.Widgets.IndexOf(w); selected = Layout.Widgets[index];
                    Layout.Widgets.RemoveAt(index); Layout.Widgets.Insert(destination,selected); Commit();
                }
            };
            layers.Children.Add(box);
        }
        if (Layout.Widgets.Count == 0) layers.Children.Add(Paragraph("Профиль пуст. Добавьте первый виджет.").Space(8,5,8,5));
    }
    void Zoom(double factor)
    {
        zoom = Math.Clamp(factor,.5,4);
        if (zoom <= 1) offset = new();
        Paint();
    }
    void Translate()
    {
        double maxX = Math.Max(0,(canvas.Width-workspace.ActualWidth)/2+24);
        double maxY = Math.Max(0,(canvas.Height-workspace.ActualHeight)/2+24);
        offset = new(Math.Clamp(offset.X,-maxX,maxX),Math.Clamp(offset.Y,-maxY,maxY));
        canvas.RenderTransform = new TranslateTransform(offset.X,offset.Y);
    }
    void RedrawValues()
    {
        foreach (var v in canvas.Children.OfType<MeterView>()) v.InvalidateVisual();
    }
    void Paint()
    {
        if (page != 0 || workspace == null) return;
        zoomLabel.Text = $"{zoom*100:0}%";
        gridButton.Background = prefs.Grid ? B("#303D29") : Brushes.Transparent;
        gridButton.Content = I("grid",17,prefs.Grid ? Green : Muted);
        snapButton.Background = prefs.Snap ? B("#303D29") : Brushes.Transparent;
        snapButton.Content = I("magnet",17,prefs.Snap ? Green : Muted);
        double span = Span;
        double scale = Math.Max(.01, Math.Min((workspace.ActualWidth-46)/span,(workspace.ActualHeight-36)/1080)) * zoom;
        canvas.Width = span * scale; canvas.Height = 1080 * scale;
        Translate();
        canvas.Background = prefs.Background switch
        {
            1 => B("#202630"), 2 => B("#BBC2CE"),
            _ => new ImageBrush(wallpaper) { Stretch = Stretch.UniformToFill }
        };
        canvas.Children.Clear();
        void Add(FrameworkElement element, double x, double y, double width, double height)
        {
            element.Width = width; element.Height = height; Canvas.SetLeft(element,x); Canvas.SetTop(element,y);
            canvas.Children.Add(element);
        }
        if (prefs.Grid)
        {
            var grid = new DrawingGroup();
            using (var c = grid.Open())
            {
                var pen = new Pen(B("#4AFFFFFF"),.8);
                var step = 60 * scale;
                for (double x = step; x < canvas.Width; x += step) c.DrawLine(pen,new(x,0),new(x,canvas.Height));
                for (double y = step; y < canvas.Height; y += step) c.DrawLine(pen,new(0,y),new(canvas.Width,y));
                c.DrawRectangle(Brushes.Transparent,null,new(0,0,canvas.Width,canvas.Height));
            }
            Add(new Border { Background = new DrawingBrush(grid), IsHitTestVisible = false },0,0,canvas.Width,canvas.Height);
        }
        foreach (var w in Layout.Widgets.Where(w => w.Visible).Reverse())
        {
            var rect = w.Bounds(span);
            var view = new MeterView(w,feed) { Demo = demo, Cursor = Cursors.SizeAll };
            TextOptions.SetTextFormattingMode(view,TextFormattingMode.Ideal);
            Add(view,rect.Left*scale,rect.Top*scale,rect.Width*scale,rect.Height*scale);
            view.MouseLeftButtonDown += (_,e) => BeginDrag(w,e,false);
        }
        if (selected is not { Visible:true } item) return;
        var r = item.Bounds(span);
        var left = r.Left*scale; var top = r.Top*scale; var width = r.Width*scale; var height = r.Height*scale;
        Add(new Border { BorderBrush = B(Green), BorderThickness = new(1.5), CornerRadius = new(3),
            IsHitTestVisible = false },left-2,top-2,width+4,height+4);
        for (int i=0;i<4;i++)
        {
            var dot = Box(null,Green,1,0,Ink);
            dot.IsHitTestVisible = false;
            Add(dot,left+(i%2 == 0 ? -5 : width-1),top+(i<2 ? -5 : height-1),7,7);
        }
        var handle = new Border { Background = Brushes.Transparent, Cursor = Cursors.SizeNWSE };
        handle.MouseLeftButtonDown += (_,e) => BeginDrag(item,e,true);
        Add(handle,left+width-9,top+height-9,17,17);
    }
    void BeginDrag(Widget w, MouseButtonEventArgs e, bool sizing)
    {
        e.Handled = true;
        drag = e.GetPosition(workspace); initial = w.Bounds(Span); resize = sizing;
        FocusWidget(w); workspace.CaptureMouse();
        workspace.Cursor = resize ? Cursors.SizeNWSE : Cursors.SizeAll;
    }
    void Pointer(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(workspace);
        if (pan is { } from)
        {
            offset += p - from; pan = p; Translate(); return;
        }
        if (drag == null || selected is not { } w) return;
        double span = Span;
        var delta = (p - drag.Value) / (canvas.Height / 1080);
        if (delta.Length < 1) return;
        bool snap = prefs.Snap && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        if (resize)
        {
            int step = snap ? 12 : 1;
            w.Width = Math.Clamp((int)Math.Round((initial.Width + delta.X)/step)*step,80,Math.Max(80,(int)Math.Min(1920,span-initial.Left)));
            w.Height = Math.Clamp((int)Math.Round((initial.Height + delta.Y)/step)*step,30,Math.Min(600,(int)(1080-initial.Top)));
            w.Move(initial.Left,initial.Top,span);
        }
        else w.Move(initial.Left+delta.X,initial.Top+delta.Y, span, snap);
        Paint();
    }
    void EndDrag()
    {
        bool edit = drag != null;
        drag = pan = null;
        workspace.Cursor = null;
        if (workspace.IsMouseCaptured) workspace.ReleaseMouseCapture();
        if (edit) Commit();
    }
    void Keys(object sender, KeyEventArgs e)
    {
        if (page != 0 || Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is ComboBox { IsDropDownOpen:true }) return;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (ctrl && e.Key == Key.Z) History(false);
        else if (ctrl && e.Key == Key.Y) History(true);
        else if (ctrl && e.Key == Key.D) Duplicate();
        else if (ctrl && e.Key == Key.D0) Zoom(1);
        else if (e.Key == Key.Delete) Delete();
        else if (e.Key is Key.S or Key.G && !ctrl)
        {
            if (e.Key == Key.S) prefs.Snap = !prefs.Snap; else prefs.Grid = !prefs.Grid;
            Changed(); Paint();
        }
        else if (selected is { } w && e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 12 : 1;
            var r = w.Bounds(Span);
            w.Move(r.X+(e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0),
                r.Y+(e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0),Span);
            Commit("move");
        }
        else return;
        e.Handled = true;
    }
    void Delete()
    {
        if (selected == null) return;
        Layout.Widgets.Remove(selected); selected = Layout.Widgets.FirstOrDefault(); Commit();
    }
    void Duplicate()
    {
        if (selected is { } w) Add(w.Clone(),true);
    }
    void Add(Widget w, bool duplicate = false)
    {
        if (Layout.Widgets.Count >= 64) { Notify("В профиле уже 64 виджета"); return; }
        var r = w.Bounds(Span);
        if (duplicate) w.Move(r.Left+24,r.Top+24,Span);
        else
        {
            w.Move((Span-w.Width)/2,(1080-w.Height)/2,Span,true);
            for (int y=48; y<=1080-w.Height; y+=12)
            {
                var rect = new Rect(48,y,w.Width,w.Height); rect.Inflate(0,10);
                if (Layout.Widgets.Where(v => v.Visible).All(v => !v.Bounds(Span).IntersectsWith(rect)))
                { w.Move(48,y,Span); break; }
            }
        }
        Layout.Widgets.Insert(0,w); selected = w; inspector.ScrollToTop(); Commit();
    }
}
