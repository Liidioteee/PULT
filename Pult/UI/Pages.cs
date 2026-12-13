namespace Pult;

sealed partial class MainWindow
{
    readonly Dictionary<Widget,TextBlock> readouts = [];
    TextBlock frameNote = null!;
    Button accessButton = null!;
    static ScrollViewer Page(string title,string description,params UIElement[] content)
    {
        var items = Stack(T(title,26,White,true),Paragraph(description).Space(0,8,0,23));
        items.MaxWidth = 1050;
        foreach (var e in content) items.Children.Add(e);
        return Scroll(items.Space(36,28,36,32));
    }
    static Border Card(string heading, params UIElement[] children)
    {
        var group = Stack(T(heading,16,White,true).Space(0,0,0,13));
        foreach (var item in children) group.Children.Add(item);
        return Box(group,PanelColor,12,20,Line).Space(0,0,0,14);
    }

    ScrollViewer SensorsPage()
    {
        frameNote = T("",12,Muted);
        var groups = Stack();
        var sensors = Sensor.Catalog.Where(s => !s.Custom).ToArray();
        var categories = sensors.Select(s => s.Category).Distinct().Prepend("Все группы").ToArray();
        int group = 0;
        var count = T("",12,Muted);
        void Filter(string query)
        {
            readouts.Clear();
            groups.Children.Clear();
            var visible = sensors.Where(s => (group == 0 || s.Category == categories[group]) && s.Matches(query));
            foreach (var category in visible.GroupBy(s => s.Category))
            {
                var rows = new UniformGrid { Columns = 2 };
                foreach (var sensor in category)
                {
                    var w = Widget.Create(sensor.Id);
                    var label = T("—",15,White,true);
                    readouts.Add(w,label);
                    var add = IconButton("plus",() => { Navigate(0); Add(Widget.Create(sensor.Id)); },"Добавить на холст",Green);
                    var row = Split((0,I(sensor.Icon,19,sensor.Color).Space(0,0,10)),(-1,T(sensor.Name)),
                        (0,label),(0,add.Space(12)));
                    rows.Children.Add(Stack(Rule(),row.Space(0,6,0,6)).Space(0,0,22));
                }
                groups.Children.Add(Card(category.Key,rows));
            }
            count.Text = $"{readouts.Count} из {sensors.Length}";
            if (readouts.Count == 0) groups.Children.Add(Paragraph("По вашему запросу датчиков нет.").Space(0,8,0,18));
            UpdateReadings();
        }
        var folder = Btn("Папка данных",OpenFolder,Store.Folder,FieldColor);
        var file = Stack(Paragraph("Поле game.score прочитает число 42 из файла metrics.json в папке данных. Допускаются числа, строки и логические значения."),
            Box(T("{ \"game\": { \"score\": 42 } }",14,Green),"#101215",7,12).Space(0,12,0,10),
            Pair(T(Store.Data,12,Muted),folder));
        accessButton = Btn("Разрешить доступ к FPS", () =>
        {
            retryFrames = true;
            Poll();
        }, "Windows запросит разрешение только для модуля FPS", FieldColor);
        var search = Entry("",Filter);
        var filter = Select(categories,0,i => { group = i; Filter(search.Text); });
        Filter("");
        return Page("Датчики","Кнопка «+» добавляет виджет в профиль. Прочерк означает, что данных пока нет.",
            Split((-1,Field("Поиск датчика",search).Space(0,0,14)),(260,Field("Группа",filter).Space(0,0,16)),(0,count)),
            Pair(frameNote,accessButton).Space(0,10,0,16),groups,
            Card("Доступность показателей",Paragraph("Для статистики кадров включите оверлей с виджетом группы «Кадры» и переключитесь в игру. Если Windows ограничила доступ к ETW, PULT по умолчанию запросит разрешение для модуля FPS. Данные активного приложения доступны при переключении в другое окно. Расширенные датчики GPU требуют совместимого драйвера NVIDIA. Пинг по умолчанию измеряется до шлюза локальной сети.")),
            Card("Данные из других приложений",file));
    }
    void UpdateReadings()
    {
        foreach (var (w, label) in readouts)
        {
            string value = feed.Read(w).Format(w.Precision);
            label.Text = value == "—" ? value : (value + " " + w.Unit).Trim();
        }
        frameNote.Text = "PresentMon   ·   " + sampler.FrameStatus;
        accessButton.Visibility = running && sampler.Frames.AccessDenied &&
            (framePermission.Attempted || !prefs.AutoRequestFps) ? Visibility.Visible : Visibility.Collapsed;
    }

    ScrollViewer SettingsPage()
    {
        var intervals = new[]{250,500,1000,2000,5000};
        var poll = Select(intervals.Select(i => i+" мс"),Array.IndexOf(intervals,prefs.Interval),i =>
        {
            prefs.Interval=intervals[i]; timer.Interval=TimeSpan.FromMilliseconds(prefs.Interval); Changed();
        });
        poll.Width = 176;
        var keys = Enumerable.Range(1,12).Select(i=>$"Ctrl + Shift + F{i}").ToArray();
        ComboBox KeyList(bool overlayKey)
        {
            var c = Select(keys,(overlayKey ? prefs.ToggleKey : prefs.EditorKey)-1,i=>
            {
                if (i+1 == (overlayKey ? prefs.EditorKey : prefs.ToggleKey))
                {
                    Notify("Это сочетание уже назначено другой команде");
                    Dispatcher.BeginInvoke(() => Navigate(2)); return;
                }
                if (overlayKey) prefs.ToggleKey=i+1; else prefs.EditorKey=i+1;
                Hotkeys(); Changed();
            });
            c.Width = 176; return c;
        }
        var prefsPanel = Card("Поведение",
            Pair(T("Интервал обновления показателей"),poll).Space(0,0,0,10),
            Toggle("Скрывать оверлей над активным редактором и сворачивать редактор при запуске", prefs.HideEditor,v=>
                { prefs.HideEditor=v; SyncOverlay(); Changed(); }).Space(0,4,0,8),
            Toggle("При закрытии окна оставлять PULT в трее",prefs.MinimizeOnClose,v=>{ prefs.MinimizeOnClose=v; Changed(); }),
            Toggle("Автоматически запрашивать доступ к FPS, если он ограничен",prefs.AutoRequestFps,v=>
                { prefs.AutoRequestFps=v; Changed(); }).Space(0,8),
            Paragraph("Если у PresentMon нет доступа к событиям Windows, система один раз за запуск предложит открыть модуль FPS с правами администратора. Редактор продолжит работать с обычными правами.").Space(0,4));
        var shortcutsPanel = Card("Глобальные сочетания",
            Pair(T("Включить или выключить оверлей"),KeyList(true)).Space(0,0,0,10),
            Pair(T("Открыть редактор"),KeyList(false)));
        return Page("Настройки","Параметры приложения действуют для всех профилей.",prefsPanel,shortcutsPanel,
            Card("Управление холстом",
                Paragraph("Перетаскивайте виджеты мышью. Потяните за правый нижний угол, чтобы изменить размеры. Стрелки перемещают виджет на единицу, Shift увеличивает шаг до 12. Удерживайте Alt для свободного движения. Размеры заданы для высоты 1080 и масштабируются под экран. Порядок в списке определяет перекрытие виджетов."),
                Paragraph("Колесо меняет масштаб, средняя кнопка двигает холст. Ctrl+0 возвращает весь экран. Ctrl+D создаёт копию, Del удаляет, Ctrl+Z и Ctrl+Y отменяют и повторяют правки. G переключает сетку, S переключает привязку.").Space(0,9)),
            Card($"PULT  {typeof(App).Assembly.GetName().Version?.ToString(3)}   ·   Windows x64",
                Paragraph("Оверлей выводится отдельными окнами Windows и не принимает клики. Для игры используйте оконный или безрамочный режим. В эксклюзивном полноэкранном режиме или на защищённом экране виджеты могут быть скрыты."),
                Pair(T(Store.Folder,12,Muted),Btn("Папка данных",OpenFolder,null,FieldColor)).Space(0,14)));
    }
}
