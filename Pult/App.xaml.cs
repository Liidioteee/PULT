using System.Windows.Interop;
using System.Windows.Shell;
using System.ComponentModel;

namespace Pult;

public partial class App : Application
{
    Mutex? instance;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (MainWindow != null) return; // A host can supply an existing editor.
        if (e.Args is ["--frame-worker", var name, var ownerId] &&
            Guid.TryParseExact(name, "N", out var pipe) && uint.TryParse(ownerId, out uint editor))
        {
            FrameAccess.Serve(pipe, editor);
            Shutdown();
            return;
        }
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
        instance = new Mutex(true, @"Local\Pult.Overlay.Desktop", out bool owner);
        if (!owner)
        {
            if (EventWaitHandle.TryOpenExisting(@"Local\Pult.Overlay.Open", out var signal))
            {
                signal.Set(); signal.Dispose();
            }
            Shutdown(); return;
        }
        var prefs = Store.Load(Store.Settings, out string? warning);
        var window = new MainWindow(prefs);
        MainWindow = window;
        bool trayOnly = e.Args is ["--tray"] && warning == null;
        window.ShowActivated = !trayOnly;
        window.Show();
        if (trayOnly) window.Hide();
        if (warning != null) window.Notify(warning);
    }
    protected override void OnExit(ExitEventArgs e) { instance?.Dispose(); base.OnExit(e); }
}

sealed partial class MainWindow : Window
{
    readonly Preferences prefs;
    Profile Layout => prefs.Current;
    Widget? selected;
    readonly DataFeed feed = new();
    readonly Desktop overlay;
    readonly bool testing;
    readonly Sampler sampler = new();
    readonly DispatcherTimer timer = new(), saveTimer = new(), noticeTimer = new();
    readonly Stack<string> redo = new();
    readonly List<string> undo = [];
    string checkpoint;
    bool running, busy, closing, dirty, retryFrames;
    readonly FramePermission framePermission = new();
    long lastEdit;
    string lastGroup = "";
    int page;
    Forms.NotifyIcon? tray;
    System.Drawing.Icon? trayIcon;
    EventWaitHandle? open;
    RegisteredWaitHandle? listener;
    IntPtr handle;
    readonly Grid shell = new();
    readonly ContentControl body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    readonly TextBlock saveText = T("Сохранено", 12, Muted);
    readonly TextBlock status = T("", 12, Muted);
    readonly TextBlock shortcuts = T("", 12, Muted);
    readonly TextBlock message = T("", 13, White, true);
    readonly Border toast;
    readonly Button start;
    readonly StackPanel tabs = Row();
    public MainWindow(Preferences settings, bool testMode = false)
    {
        prefs = settings; testing = testMode;
        selected = Layout.Widgets.FirstOrDefault();
        checkpoint = Store.Pack(Layout);
        overlay = new(feed);
        Title = "PULT  ·  Игровой оверлей";
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Pult;component/Assets/Pult.ico"));
        Background = B("#101216"); Foreground = B(White);
        FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        MinWidth = 960; MinHeight = 570;
        Width = Math.Min(1460, SystemParameters.WorkArea.Width * .95);
        Height = Math.Min(904, SystemParameters.WorkArea.Height * .94);
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight=0, GlassFrameThickness = new(0),
            CornerRadius = new(0), ResizeBorderThickness = new(6), UseAeroCaptionButtons = false });
        Content = shell;
        shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(68) });
        shell.RowDefinitions.Add(new RowDefinition());
        shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
        start = Btn("", () => ToggleOverlay(true));
        start.Height = 36; start.Padding = new Thickness(15,0,15,0);
        var header = Header();
        var foot = Box(Split((0, Row(I("check",15,Green), saveText.Space(6)).Space(20,0,24)),
            (-1, status), (0, Row(I("keys",16,Muted), shortcuts.Space(8)).Space(8,0,20))), PanelColor, 0);
        foot.BorderBrush = B(Line); foot.BorderThickness = new(0,1,0,0);
        shell.Children.Add(header); Grid.SetRow(body,1); shell.Children.Add(body); Grid.SetRow(foot,2); shell.Children.Add(foot);
        toast = Box(message, "#30363F", 10, 14,"#535A66").Space(20,10,20,24);
        toast.VerticalAlignment = VerticalAlignment.Bottom; toast.HorizontalAlignment = HorizontalAlignment.Center;
        toast.Visibility = Visibility.Collapsed; toast.IsHitTestVisible = false;
        Grid.SetRow(toast,1); shell.Children.Add(toast);
        noticeTimer.Interval = TimeSpan.FromSeconds(4);
        noticeTimer.Tick += (_,_) => { toast.Visibility = Visibility.Collapsed; noticeTimer.Stop(); };
        saveTimer.Interval = TimeSpan.FromMilliseconds(450);
        saveTimer.Tick += (_,_) => Save();
        timer.Interval = TimeSpan.FromMilliseconds(prefs.Interval);
        timer.Tick += (_,_) => Poll();
        SourceInitialized += (_,_) => { if (!testing) InitDesktop(); };
        Loaded += (_,_) => { if (!testing) { timer.Start(); Poll(); } };
        StateChanged += (_,_) =>
        {
            shell.Margin = WindowState == WindowState.Maximized ? SystemParameters.WindowResizeBorderThickness : new(0);
            if (WindowState == WindowState.Minimized && running && !testing) Hide();
            SyncOverlay();
        };
        Activated += (_,_) => SyncOverlay();
        Deactivated += (_,_) => SyncOverlay();
        PreviewKeyDown += Keys;
        Closing += OnClosing;
        Navigate(0);
        UpdateStatus();
    }

    Border Header()
    {
        var logo = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M86,48 L211,48 229,68 203,145 176,163 109,163 123,123 158,123 170,89 119,89 78,208 31,208Z"),
            Fill = B(Green), Stretch = Stretch.Fill, Width = 33, Height = 28
        };
        var brand = T("PULT", 22, White, true).Space(9);
        brand.FontFamily = new FontFamily("Segoe UI Black");
        var parts = Split((0, Row(logo, brand).Space(22,0,45)), (-1,tabs), (0,start.Space(10,0,18)),
            (0,Row(Sep(), IconButton("minus", () => WindowState = WindowState.Minimized, "Свернуть"),
                IconButton("square", Maximize,"Развернуть"), IconButton("close", Close,"Закрыть")).Space(0,0,12)));
        var b = Box(parts,PanelColor,0);
        b.BorderBrush = B(Line); b.BorderThickness = new(0,0,0,1);
        b.MouseLeftButtonDown += (_,e) =>
        {
            if (e.ClickCount == 2) Maximize();
            else if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };
        return b;
    }
    void Maximize() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    internal void Navigate(int index)
    {
        page = index; tabs.Children.Clear();
        var names = new[]{"Редактор","Датчики","Настройки"};
        for (int i=0; i<3; i++)
        {
            int n=i;
            var color = n == page ? Green : Muted;
            var b = Btn(Row(I(new[]{"edit","pulse","settings"}[i],18,color), T(names[i],14,color,true).Space(8)),
                () => Navigate(n));
            b.Height = 43; b.Padding = new(14,0,14,0);
            var border = new Border { Child = b, Padding = new(0,11,0,11), BorderThickness = new(0,0,0,2),
                BorderBrush = n == page ? B(Green) : Brushes.Transparent };
            tabs.Children.Add(border);
        }
        body.Content = page switch { 0 => Editor(), 1 => SensorsPage(), _ => SettingsPage() };
        if (page == 0) Rebuild();
        if (page == 1) UpdateReadings();
    }

    public void Notify(string text)
    {
        message.Text = text; toast.Visibility = Visibility.Visible; noticeTimer.Stop(); noticeTimer.Start();
    }
    void Save()
    {
        saveTimer.Stop();
        if (testing || !dirty) return;
        try { Store.Save(Store.Settings, Store.Pack(prefs)); saveText.Text = "Сохранено"; dirty = false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { saveText.Text = "Ошибка записи"; Notify("Не удалось сохранить настройки в " + Store.Folder); }
    }
    void Changed()
    {
        saveText.Text = "Сохранение…"; dirty = true;
        saveTimer.Stop(); saveTimer.Start();
    }
    void Commit(string group = "", bool redraw = true)
    {
        var next = Store.Pack(Layout);
        if (next != checkpoint)
        {
            long tick = Environment.TickCount64;
            if (group.Length == 0 || lastGroup != group || tick - lastEdit > 700)
            {
                undo.Add(checkpoint); if (undo.Count > 60) undo.RemoveAt(0);
            }
            lastGroup = group; lastEdit = tick; checkpoint = next; redo.Clear();
            Changed(); HistoryButtons(); SyncOverlay();
        }
        if (redraw) Rebuild();
        else { Paint(); Layers(); }
    }
    void History(bool forward)
    {
        int index = selected == null ? -1 : Layout.Widgets.IndexOf(selected);
        if (forward)
        {
            if (!redo.TryPop(out var next)) return;
            undo.Add(checkpoint); checkpoint = next;
        }
        else
        {
            if (undo.Count == 0) return;
            redo.Push(checkpoint); checkpoint = undo[^1]; undo.RemoveAt(undo.Count - 1);
        }
        lastGroup = "";
        prefs.Profiles[prefs.Active] = Store.Unpack<Profile>(checkpoint);
        selected = Layout.Widgets.ElementAtOrDefault(index) ?? Layout.Widgets.FirstOrDefault();
        Changed(); Rebuild(); SyncOverlay();
    }
    void UpdateStatus()
    {
        var on = running;
        start.Content = Row(I(on ? "stop" : "play",16,Ink),T(on ? "Остановить" : "Запустить",13,Ink,true).Space(7));
        start.Background = B(on ? Sensor.Orange : Green);
        start.ToolTip = on ? "Выключить оверлей" : "Вывести виджеты на выбранный монитор";
        status.Text = on ? (Paused ? "Оверлей включён  ·  Скрыт над редактором" : "Оверлей включён") : "Оверлей выключен";
        status.Foreground = B(on ? Green : Muted);
        shortcuts.Text = $"Оверлей   Ctrl + Shift + F{prefs.ToggleKey}       •       Редактор   Ctrl + Shift + F{prefs.EditorKey}";
        if (tray != null) tray.Text = on ? "PULT · Оверлей включён" : "PULT · Оверлей выключен";
    }
    bool Paused => prefs.HideEditor && IsActive && IsVisible && WindowState != WindowState.Minimized;
    void ToggleOverlay(bool fromEditor)
    {
        if (!running && Layout.Widgets.All(w => !w.Visible)) { Notify("Добавьте или включите хотя бы один виджет"); return; }
        running = !running;
        if (running)
        {
            Interlocked.Exchange(ref sampler.Started, Environment.TickCount64);
            if (fromEditor && prefs.HideEditor) Hide();
        }
        SyncOverlay(); Poll();
    }
    void SyncOverlay()
    {
        if (closing) return;
        if (running && !Paused) overlay.Sync(Layout, Screen.Bounds);
        else overlay.Dispose();
        UpdateStatus();
    }

    async void Poll()
    {
        if (busy || closing || testing) return;
        busy = true;
        var list = Layout.Widgets.Where(w => w.Visible).Select(w => w.Clone()).ToArray();
        var enabled = running;
        var dashboard = page == 1 && IsVisible;
        try
        {
            var data = await Task.Run(() => sampler.Sample(list,enabled,dashboard));
            if (closing) return;
            feed.Update(data);
            overlay.Refresh();
            if (page == 0 && !demo && IsVisible) RedrawValues();
            if (dashboard && page == 1) UpdateReadings();
            var retry = retryFrames;
            retryFrames = false;
            if (framePermission.TryBegin(prefs, running && enabled, sampler.Frames.AccessDenied, retry))
            {
                if (page == 1) accessButton.Visibility = Visibility.Collapsed;
                var result = await sampler.Frames.Request();
                if (closing) return;
                Notify(result);
                if (page == 1) UpdateReadings();
            }
        }
        catch (Exception ex) { Notify("Сбой чтения датчика · " + ex.GetType().Name); }
        finally
        {
            busy = false;
            if (closing) { Finish(); Close(); }
            else if (enabled != running || retryFrames) Poll();
        }
    }

    void ShowEditor()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate(); SyncOverlay();
    }
    void InitDesktop()
    {
        handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)!.AddHook((IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled) =>
        {
            if (msg == 0x312)
            {
                handled = true;
                Dispatcher.BeginInvoke(() => { if (wp == 1) ToggleOverlay(false); else ShowEditor(); });
            }
            if (msg == 0x7e) Dispatcher.BeginInvoke(() => { Navigate(page); SyncOverlay(); });
            return IntPtr.Zero;
        });
        Hotkeys();
        trayIcon = new System.Drawing.Icon(Application.GetResourceStream(new Uri("pack://application:,,,/Pult;component/Assets/Pult.ico")).Stream);
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Открыть редактор",null,(_,_) => ShowEditor());
        menu.Items.Add("Включить / выключить оверлей",null,(_,_) => ToggleOverlay(false));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Выйти из PULT",null,(_,_) => { forceExit = true; Close(); });
        tray = new Forms.NotifyIcon { Visible = true, Icon = trayIcon, ContextMenuStrip = menu, Text = "PULT" };
        tray.DoubleClick += (_,_) => ShowEditor();
        open = new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Pult.Overlay.Open");
        listener = ThreadPool.RegisterWaitForSingleObject(open,(_,_) => Dispatcher.BeginInvoke(ShowEditor),null,-1,false);
    }
    void Hotkeys()
    {
        if (testing) return;
        Native.UnregisterHotKey(handle,1); Native.UnregisterHotKey(handle,2);
        var a = Native.RegisterHotKey(handle,1,0x4006,(uint)(111+prefs.ToggleKey));
        var b = Native.RegisterHotKey(handle,2,0x4006,(uint)(111+prefs.EditorKey));
        if (!a || !b) Notify($"Ctrl + Shift + F{(!a ? prefs.ToggleKey : prefs.EditorKey)} занято. Смените сочетание в настройках.");
        UpdateStatus();
    }
    bool forceExit;
    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (closing) { e.Cancel = busy; return; }
        if (!forceExit && prefs.MinimizeOnClose && !testing) { e.Cancel = true; Hide(); return; }
        closing = true; timer.Stop(); noticeTimer.Stop(); Save();
        overlay.Dispose();
        if (busy) { e.Cancel = true; Hide(); }
        else Finish();
    }
    void Finish()
    {
        listener?.Unregister(null); open?.Dispose();
        if (tray != null)
        {
            Native.UnregisterHotKey(handle,1); Native.UnregisterHotKey(handle,2);
            tray.Visible = false; tray.ContextMenuStrip?.Dispose(); tray.Dispose(); trayIcon?.Dispose();
        }
        sampler.Dispose();
    }
}
